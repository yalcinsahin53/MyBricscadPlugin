using System.Buffers.Binary;

namespace BricsCadHag;

/// <summary>
/// Nokta bulutunu LAS 1.4 formatına dönüştürüp sınıflandırır.
/// Legacy formatlar (0-5) LAS 1.4 formatına (6/7/8) çevrilir (tam 8-bit sınıf kodu için).
/// Her noktaya sınıf kodu yazılır ve HAG değeri Extra Bytes (double) olarak eklenir.
/// Header sonrasına Classification Lookup + Extra Bytes + custom metadata VLR'leri yazılır.
/// </summary>
internal sealed class LasClassifiedWriter : IClassifiedLasWriter
{
    public const int ExtraBytesPerPoint = 8; // HAG (double)

    private readonly FileStream _stream;
    private readonly LasHeaderInfo _source;
    private readonly byte _targetFormat;
    private readonly int _targetRecordLength;
    private readonly ulong[] _byReturn = new ulong[15];
    private ulong _count;
    private long _pointOffset;
    private bool _closed;
    private double _minX = double.PositiveInfinity, _maxX = double.NegativeInfinity;
    private double _minY = double.PositiveInfinity, _maxY = double.NegativeInfinity;
    private double _minZ = double.PositiveInfinity, _maxZ = double.NegativeInfinity;

    public string Path { get; }
    public ulong Count => _count;

    public LasClassifiedWriter(
        string outputPath,
        LasHeaderInfo source,
        IReadOnlyDictionary<byte, string> classNames,
        IReadOnlyList<(byte Code, string NameTr, string NameEn, string Method, double Confidence)> classMeta)
    {
        if (source.IsCompressed)
            throw new NotSupportedException("Sınıflandırma yalnız sıkıştırılmamış LAS kaynağı ile çalışır.");

        Path = outputPath;
        _source = source;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputPath)!);

        (_targetFormat, _targetRecordLength) = ResolveTargetFormat(source);

        _stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4 << 20, FileOptions.SequentialScan);

        // Header (375 byte) + VLR'ler
        WriteHeaderAndVlrs(classNames, classMeta);
    }

    public void WriteClassified(byte[] buffer, int offset, double hag, byte classCode, XyzPoint point)
    {
        if (_closed) throw new ObjectDisposedException(nameof(LasClassifiedWriter));

        Span<byte> rec = _targetRecordLength <= 256
            ? stackalloc byte[_targetRecordLength]
            : new byte[_targetRecordLength];
        rec.Clear(); // PF0/PF2 have no GPS time; their new GPS field must be zero.
        int len = ConvertRecord(buffer, offset, hag, classCode, rec);
        _stream.Write(rec[..len]);
        _count++;

        if (point.X < _minX) _minX = point.X;
        if (point.X > _maxX) _maxX = point.X;
        if (point.Y < _minY) _minY = point.Y;
        if (point.Y > _maxY) _maxY = point.Y;
        if (point.Z < _minZ) _minZ = point.Z;
        if (point.Z > _maxZ) _maxZ = point.Z;

        int ret = _source.PointFormat <= 5 ? buffer[offset + 14] & 0x07 : buffer[offset + 14] & 0x0F;
        if (ret >= 1 && ret <= 15) _byReturn[ret - 1]++;
    }

    private int ConvertRecord(byte[] src, int off, double hag, byte classCode, Span<byte> dst)
    {
        int srcFmt = _source.PointFormat;

        for (int i = 0; i < 12; i++) dst[i] = src[off + i];           // X, Y, Z
        dst[12] = src[off + 12]; dst[13] = src[off + 13];             // Intensity

        if (srcFmt <= 5)
        {
            byte srcReturn = src[off + 14];
            byte srcClass = src[off + 15];

            byte returnNumber = (byte)(srcReturn & 0x07);
            byte numReturns = (byte)((srcReturn >> 3) & 0x07);
            bool scanDir = (srcReturn & 0x40) != 0;
            bool edge = (srcReturn & 0x80) != 0;
            bool synthetic = (srcClass & 0x20) != 0;
            bool keypoint = (srcClass & 0x40) != 0;
            bool withheld = (srcClass & 0x80) != 0;

            dst[14] = (byte)((numReturns << 4) | returnNumber);
            dst[15] = (byte)(
                (synthetic ? 0x01 : 0) | (keypoint ? 0x02 : 0) | (withheld ? 0x04 : 0) |
                (scanDir ? 0x40 : 0) | (edge ? 0x80 : 0));
            dst[16] = classCode;
            dst[17] = src[off + 17];

            sbyte rank = unchecked((sbyte)src[off + 16]);
            short scanAngle = (short)Math.Round(rank / 0.006);
            BinaryPrimitives.WriteInt16LittleEndian(dst[18..20], scanAngle);

            dst[20] = src[off + 18]; dst[21] = src[off + 19];

            int gpsSrcOff = srcFmt is 1 or 3 or 4 or 5 ? 20 : -1;
            if (gpsSrcOff >= 0)
                for (int i = 0; i < 8; i++) dst[22 + i] = src[off + gpsSrcOff + i];

            if (srcFmt is 2 or 3 or 5)
            {
                int rgbSrcOff = srcFmt == 2 ? 20 : 28;
                for (int i = 0; i < 6; i++) dst[30 + i] = src[off + rgbSrcOff + i];
                BinaryPrimitives.WriteInt64LittleEndian(dst[36..44], BitConverter.DoubleToInt64Bits(hag));
                return 44; // format 7 (36) + extra 8
            }
            else
            {
                BinaryPrimitives.WriteInt64LittleEndian(dst[30..38], BitConverter.DoubleToInt64Bits(hag));
                return 38; // format 6 (30) + extra 8
            }
        }
        else
        {
            int baseLen = _source.PointRecordLength;
            for (int i = 14; i < baseLen; i++) dst[i] = src[off + i];
            dst[16] = classCode;
            BinaryPrimitives.WriteInt64LittleEndian(dst[baseLen..(baseLen + 8)], BitConverter.DoubleToInt64Bits(hag));
            return baseLen + 8;
        }
    }
    private static (byte Format, int RecordLength) ResolveTargetFormat(LasHeaderInfo src)
    {
        if (src.PointFormat <= 5)
            return src.PointFormat is 2 or 3 or 5
                ? ((byte)7, 36 + ExtraBytesPerPoint)
                : ((byte)6, 30 + ExtraBytesPerPoint);
        return ((byte)src.PointFormat, src.PointRecordLength + ExtraBytesPerPoint);
    }

    private void WriteHeaderAndVlrs(
        IReadOnlyDictionary<byte, string> classNames,
        IReadOnlyList<(byte Code, string NameTr, string NameEn, string Method, double Confidence)> classMeta)
    {
        // VLR'leri header'dan sonra yaz
        long pos = 375;
        pos = VlrBuilder.WriteVlr(_stream, pos, "LASF_Spec", 0, VlrBuilder.BuildClassificationLookup(classNames), "Classification Lookup");
        pos = VlrBuilder.WriteVlr(_stream, pos, "LASF_Spec", 4, VlrBuilder.BuildExtraBytesVlr(), "Extra Bytes (HAG)");
        pos = VlrBuilder.WriteVlr(_stream, pos, VlrBuilder.CustomUserId, VlrBuilder.CustomRecordId, BuildCustomMetadataAll(classMeta), "HAGTools classification metadata");

        _pointOffset = pos;
    }

    private static byte[] BuildCustomMetadataAll(
        IReadOnlyList<(byte Code, string NameTr, string NameEn, string Method, double Confidence)> classMeta)
    {
        var arr = classMeta.Select(c => new
        {
            Code = c.Code,
            NameTR = c.NameTr,
            NameEN = c.NameEn,
            Method = c.Method,
            Confidence = c.Confidence
        }).ToArray();
        return System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(arr));
    }

    private void FinalizeHeader()
    {
        _stream.Position = 0;
        byte[] hdr = new byte[375];

        var sig = System.Text.Encoding.ASCII.GetBytes("LASF");
        Array.Copy(sig, hdr, 4);
        hdr[24] = 1; hdr[25] = 4;
        var gen = System.Text.Encoding.ASCII.GetBytes("HAGTools Classify");
        Array.Copy(gen, 0, hdr, 58, Math.Min(gen.Length, 32));
        var sys = System.Text.Encoding.ASCII.GetBytes("BricsCadHag");
        Array.Copy(sys, 0, hdr, 26, Math.Min(sys.Length, 32));
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(90, 2), (ushort)DateTime.Now.DayOfYear);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(92, 2), (ushort)DateTime.Now.Year);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(94, 2), 375);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(96, 4), (uint)_pointOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(100, 4), 3);
        hdr[104] = _targetFormat;
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(105, 2), (ushort)_targetRecordLength);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr.AsSpan(247, 8), _count);
        for (int i = 0; i < 15; i++)
            BinaryPrimitives.WriteUInt64LittleEndian(hdr.AsSpan(255 + i * 8, 8), _byReturn[i]);

        WriteF64(hdr, 131, _source.ScaleX); WriteF64(hdr, 139, _source.ScaleY); WriteF64(hdr, 147, _source.ScaleZ);
        WriteF64(hdr, 155, _source.OffsetX); WriteF64(hdr, 163, _source.OffsetY); WriteF64(hdr, 171, _source.OffsetZ);
        WriteF64(hdr, 179, _maxX); WriteF64(hdr, 187, _minX);
        WriteF64(hdr, 195, _maxY); WriteF64(hdr, 203, _minY);
        WriteF64(hdr, 211, _maxZ); WriteF64(hdr, 219, _minZ);

        _stream.Write(hdr, 0, 375);
    }

    private static void WriteF64(byte[] b, int o, double v) =>
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o, 8), BitConverter.DoubleToInt64Bits(v));

    public void Dispose()
    {
        if (_closed) return;
        FinalizeHeader();
        _stream.Dispose();
        _closed = true;
    }
}
