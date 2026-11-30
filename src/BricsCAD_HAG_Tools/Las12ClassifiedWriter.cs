using System.Buffers.Binary;
using System.Text;

namespace BricsCadHag;

internal interface IClassifiedLasWriter : IDisposable
{
    void WriteClassified(byte[] buffer, int offset, double hag, byte classCode, XyzPoint point);
}

internal sealed class Las12ClassifiedWriter : IClassifiedLasWriter
{
    private const int OutputRecordLength = 42;
    private readonly FileStream _stream;
    private readonly LasHeaderInfo _source;
    private readonly byte[] _outputHeader;
    private readonly uint[] _byReturn = new uint[5];
    private long _pointOffset;
    private ulong _count;
    private bool _closed;
    private double _minX = double.PositiveInfinity, _maxX = double.NegativeInfinity;
    private double _minY = double.PositiveInfinity, _maxY = double.NegativeInfinity;
    private double _minZ = double.PositiveInfinity, _maxZ = double.NegativeInfinity;

    public Las12ClassifiedWriter(
        string outputPath,
        string sourcePath,
        LasHeaderInfo source,
        IReadOnlyDictionary<byte, string> classNames)
    {
        ValidateSource(source);
        ValidateClassNames(classNames);

        _source = source;
        _outputHeader = new byte[227];
        using (var sourceStream = File.OpenRead(sourcePath)) sourceStream.ReadExactly(_outputHeader);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outputPath))!);
        _stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4 << 20, FileOptions.SequentialScan);
        WriteHeaderAndVlrs(classNames);
    }

    public static void ValidateSource(LasHeaderInfo source)
    {
        if (source.IsCompressed)
            throw new NotSupportedException("Sınıflandırma yalnız sıkıştırılmamış .LAS dosyası kabul eder.");
        if (source.PointCount > uint.MaxValue)
            throw new NotSupportedException("LAS 1.2 en fazla 4.294.967.295 nokta destekler.");
        int baseLength = source.PointFormat switch
        {
            0 => 20,
            1 => 28,
            2 => 26,
            3 => 34,
            6 => 30,
            7 => 36,
            _ => throw new NotSupportedException($"Kaynak Point Format {source.PointFormat}, LAS 1.2 / PF3 uyumluluk çıktısına dönüştürülemiyor.")
        };
        if (source.PointRecordLength != baseLength)
            throw new NotSupportedException("Kaynak LAS ek nokta boyutları içeriyor; legacy çıktı bu boyutları kayıpsız koruyamaz.");
    }

    private static void ValidateClassNames(IReadOnlyDictionary<byte, string> classNames)
    {
        if (classNames.Count is < 1 or > 12 || classNames.Keys.Any(code => code is < 20 or > 31))
            throw new ArgumentException("LAS 1.2 çıktısı için 1-12 sınıfı 20-31 kod aralığına eşleyin.", nameof(classNames));
    }

    public void WriteClassified(byte[] buffer, int offset, double hag, byte classCode, XyzPoint point)
    {
        if (_closed) throw new ObjectDisposedException(nameof(Las12ClassifiedWriter));
        if (classCode != 7 && (classCode < 20 || classCode > 31)) throw new ArgumentOutOfRangeException(nameof(classCode));

        Span<byte> record = stackalloc byte[OutputRecordLength];
        record.Clear();
        ConvertRecord(buffer, offset, hag, classCode, record);
        _stream.Write(record);
        _count++;

        if (point.X < _minX) _minX = point.X;
        if (point.X > _maxX) _maxX = point.X;
        if (point.Y < _minY) _minY = point.Y;
        if (point.Y > _maxY) _maxY = point.Y;
        if (point.Z < _minZ) _minZ = point.Z;
        if (point.Z > _maxZ) _maxZ = point.Z;
        int returnNumber = record[14] & 0x07;
        if (returnNumber is >= 1 and <= 5) _byReturn[returnNumber - 1]++;
    }

    private void ConvertRecord(byte[] source, int offset, double hag, byte classCode, Span<byte> target)
    {
        int format = _source.PointFormat;
        source.AsSpan(offset, 14).CopyTo(target);

        byte returnInfo = source[offset + 14];
        byte sourceFlags;
        int returnNumber;
        int numberOfReturns;
        bool scanDirection;
        bool edgeOfFlightLine;
        byte legacyFlags;
        sbyte scanAngleRank;

        if (format <= 3)
        {
            sourceFlags = source[offset + 15];
            returnNumber = returnInfo & 0x07;
            numberOfReturns = (returnInfo >> 3) & 0x07;
            scanDirection = (returnInfo & 0x40) != 0;
            edgeOfFlightLine = (returnInfo & 0x80) != 0;
            legacyFlags = (byte)(sourceFlags & 0xE0);
            scanAngleRank = unchecked((sbyte)source[offset + 16]);
            target[17] = source[offset + 17];
            source.AsSpan(offset + 18, 2).CopyTo(target[18..20]);
        }
        else
        {
            sourceFlags = source[offset + 15];
            returnNumber = returnInfo & 0x0F;
            numberOfReturns = (returnInfo >> 4) & 0x0F;
            scanDirection = (sourceFlags & 0x40) != 0;
            edgeOfFlightLine = (sourceFlags & 0x80) != 0;
            legacyFlags = (byte)((sourceFlags & 0x07) << 5);
            short scanAngle = BinaryPrimitives.ReadInt16LittleEndian(source.AsSpan(offset + 18, 2));
            scanAngleRank = (sbyte)Math.Clamp((int)Math.Round(scanAngle * 0.006), -90, 90);
            target[17] = source[offset + 17];
            source.AsSpan(offset + 20, 2).CopyTo(target[18..20]);
            source.AsSpan(offset + 22, 8).CopyTo(target[20..28]);
            if (format == 7) source.AsSpan(offset + 30, 6).CopyTo(target[28..34]);
        }

        if (returnNumber > 5 || numberOfReturns > 5)
            throw new NotSupportedException("LAS 1.2 / PF3 en fazla 5 dönüş destekler.");

        target[14] = (byte)(returnNumber | (numberOfReturns << 3) |
            (scanDirection ? 0x40 : 0) | (edgeOfFlightLine ? 0x80 : 0));
        target[15] = (byte)(legacyFlags | classCode);
        target[16] = unchecked((byte)scanAngleRank);

        if (format is 1 or 3)
            source.AsSpan(offset + 20, 8).CopyTo(target[20..28]);
        if (format == 2)
            source.AsSpan(offset + 20, 6).CopyTo(target[28..34]);
        else if (format == 3)
            source.AsSpan(offset + 28, 6).CopyTo(target[28..34]);

        BinaryPrimitives.WriteInt64LittleEndian(target[34..42], BitConverter.DoubleToInt64Bits(hag));
    }

    private void WriteHeaderAndVlrs(IReadOnlyDictionary<byte, string> classNames)
    {
        _stream.Write(_outputHeader);
        long position = 227;
        position = VlrBuilder.WriteVlr(_stream, position, "LASF_Spec", 0,
            VlrBuilder.BuildClassificationLookup(classNames), "Classification Lookup");
        position = VlrBuilder.WriteVlr(_stream, position, "LASF_Spec", 4,
            VlrBuilder.BuildExtraBytesVlr(), "Extra Bytes (HAG)");
        _pointOffset = position;
    }

    private void FinalizeHeader()
    {
        byte[] header = (byte[])_outputHeader.Clone();
        header[24] = 1; header[25] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6, 2), (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6, 2)) & 1));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(94, 2), 227);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(96, 4), checked((uint)_pointOffset));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(100, 4), 2);
        header[104] = 3;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(105, 2), OutputRecordLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(107, 4), checked((uint)_count));
        for (int i = 0; i < _byReturn.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(111 + i * 4, 4), _byReturn[i]);

        WriteF64(header, 179, _maxX); WriteF64(header, 187, _minX);
        WriteF64(header, 195, _maxY); WriteF64(header, 203, _minY);
        WriteF64(header, 211, _maxZ); WriteF64(header, 219, _minZ);
        _stream.Position = 0;
        _stream.Write(header);
    }

    private static void WriteF64(byte[] bytes, int offset, double value) =>
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset, 8), BitConverter.DoubleToInt64Bits(value));

    public void Dispose()
    {
        if (_closed) return;
        FinalizeHeader();
        _stream.Dispose();
        _closed = true;
    }
}