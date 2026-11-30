using System.Buffers.Binary;

namespace BricsCadHag;

/// <summary>
/// Sıkıştırılmamış LAS kaynak point record'larını yeniden serileştirmeden byte-byte kopyalar.
/// Kullanıcı seçimine göre LAS 1.2 / 1.3 / 1.4 header üretir. Point format dönüşümü yapılmaz;
/// yalnız hedef LAS sürümü kaynak point formatını veri kaybı olmadan taşıyabiliyorsa sürüm dönüşümüne izin verilir.
/// </summary>
internal sealed class LasSubsetWriter : IDisposable
{
    private readonly FileStream _stream;
    private readonly string _sourceLas;
    private readonly LasHeaderInfo _sourceHeader;
    private readonly byte _targetMinor;
    private readonly ushort _targetHeaderSize;
    private readonly uint _targetPointOffset;
    private readonly ulong[] _byReturn = new ulong[15];
    private ulong _count;
    private bool _closed;
    private double _minX = double.PositiveInfinity;
    private double _maxX = double.NegativeInfinity;
    private double _minY = double.PositiveInfinity;
    private double _maxY = double.NegativeInfinity;
    private double _minZ = double.PositiveInfinity;
    private double _maxZ = double.NegativeInfinity;

    public string Path { get; }
    public ulong Count => _count;
    public byte TargetVersionMinor => _targetMinor;
    public uint TargetPointOffset => _targetPointOffset;

    public LasSubsetWriter(string sourceLas, LasHeaderInfo sourceHeader, string outputPath, byte targetMinor)
    {
        if (sourceHeader.IsCompressed)
            throw new NotSupportedException("Byte-koruyucu writer yalnız sıkıştırılmamış LAS kaynağı ile çalışır.");

        LasVersionPolicy.ValidateOutputCompatibility(sourceHeader, targetMinor);

        Path = outputPath;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputPath)!);

        _sourceLas = sourceLas;
        _sourceHeader = sourceHeader;
        _targetMinor = targetMinor;

        byte[] prefix = BuildOutputPrefix(sourceLas, sourceHeader, targetMinor, out _targetHeaderSize, out _targetPointOffset);
        ResetCountsAndBounds(prefix, targetMinor);

        _stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4 << 20, FileOptions.SequentialScan);
        _stream.Write(prefix, 0, prefix.Length);
    }

    public void WriteRecord(byte[] buffer, int offset, XyzPoint point)
    {
        if (_closed) throw new ObjectDisposedException(nameof(LasSubsetWriter));
        _stream.Write(buffer, offset, _sourceHeader.PointRecordLength);
        _count++;

        if (point.X < _minX) _minX = point.X;
        if (point.X > _maxX) _maxX = point.X;
        if (point.Y < _minY) _minY = point.Y;
        if (point.Y > _maxY) _maxY = point.Y;
        if (point.Z < _minZ) _minZ = point.Z;
        if (point.Z > _maxZ) _maxZ = point.Z;

        int returnNumber = _sourceHeader.PointFormat <= 5
            ? buffer[offset + 14] & 0x07
            : buffer[offset + 14] & 0x0F;

        if (returnNumber >= 1 && returnNumber <= 15)
            _byReturn[returnNumber - 1]++;
    }

    public void Dispose() => Close();

    public void Close()
    {
        if (_closed) return;
        _closed = true;

        try
        {
            _stream.Flush();

            long newPointDataEnd = checked((long)_targetPointOffset + checked((long)_count * _sourceHeader.PointRecordLength));

            // Waveform/EVLR/özel trailing byte'ları kaynakta point data sonrasındaki haliyle aynen koru.
            if (_sourceHeader.TailLength > 0)
            {
                using var src = new FileStream(_sourceLas, FileMode.Open, FileAccess.Read, FileShare.Read, 4 << 20, FileOptions.SequentialScan);
                src.Position = _sourceHeader.PointDataEnd;
                _stream.Position = newPointDataEnd;
                CopyExactly(src, _stream, _sourceHeader.TailLength);
            }

            PatchCounts();
            PatchBounds();
            PatchTrailingOffsets(newPointDataEnd);

            _stream.Flush(true);
        }
        finally
        {
            _stream.Dispose();
        }
    }

    private static byte[] BuildOutputPrefix(
        string sourceLas,
        LasHeaderInfo source,
        byte targetMinor,
        out ushort targetHeaderSize,
        out uint targetPointOffset)
    {
        ushort sourceStandard = LasVersionPolicy.StandardHeaderSize(source.VersionMinor);
        ushort targetStandard = LasVersionPolicy.StandardHeaderSize(targetMinor);

        if (source.HeaderSize < sourceStandard)
            throw new InvalidDataException("Kaynak LAS header size standart minimumdan küçük.");
        if (source.OffsetToPointData < source.HeaderSize)
            throw new InvalidDataException("Kaynak LAS point offset/header size ilişkisi geçersiz.");
        if (source.OffsetToPointData > int.MaxValue)
            throw new NotSupportedException("LAS VLR/header bölümü 2 GB üzeri; bu sıra dışı dosya yapısı henüz desteklenmiyor.");

        int extraHeaderBytes = source.HeaderSize - sourceStandard;
        int prePointPayloadBytes = checked((int)source.OffsetToPointData - source.HeaderSize);
        int targetHeaderSizeInt = checked(targetStandard + extraHeaderBytes);
        if (targetHeaderSizeInt > ushort.MaxValue)
            throw new NotSupportedException("Dönüştürülmüş LAS header size UInt16 sınırını aşıyor.");

        long targetPointOffsetLong = checked((long)targetHeaderSizeInt + prePointPayloadBytes);
        if (targetPointOffsetLong > uint.MaxValue)
            throw new NotSupportedException("Dönüştürülmüş LAS Point Data Offset UInt32 sınırını aşıyor.");

        targetHeaderSize = (ushort)targetHeaderSizeInt;
        targetPointOffset = (uint)targetPointOffsetLong;

        byte[] sourcePrefix = new byte[(int)source.OffsetToPointData];
        using (var src = new FileStream(sourceLas, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
            ReadExactly(src, sourcePrefix, 0, sourcePrefix.Length);

        byte[] output = new byte[(int)targetPointOffset];

        // LAS 1.2'ye kadar ortak olan 227 byte header bölümü birebir korunur.
        Buffer.BlockCopy(sourcePrefix, 0, output, 0, 227);

        // Hedef sürüm ve yeni header/point offset alanları.
        output[24] = 1;
        output[25] = targetMinor;
        WriteU16(output, 94, targetHeaderSize);
        WriteU32(output, 96, targetPointOffset);
        output[104] = (byte)(source.PointFormat & 0x3F); // gerçek LAS, compression flag yok

        // Hedef standard header extension'ını kontrollü kur.
        if (targetMinor >= 3)
            WriteU64(output, 227, 0); // waveform offset Close() sırasında patch edilir.

        if (targetMinor >= 4)
        {
            WriteU64(output, 235, 0); // EVLR offset Close() sırasında patch edilir.
            WriteU32(output, 243, source.VersionMinor >= 4 ? source.EvlrCount : 0);
            WriteU64(output, 247, 0);
            for (int i = 0; i < 15; i++) WriteU64(output, 255 + i * 8, 0);
        }

        // Standard header sonrasındaki üreticiye özel extra-header byte'larını kaybetmeden yeni standard header'ın arkasına taşı.
        if (extraHeaderBytes > 0)
        {
            Buffer.BlockCopy(
                sourcePrefix,
                sourceStandard,
                output,
                targetStandard,
                extraHeaderBytes
            );
        }

        // VLR + padding alanını header sürümünden bağımsız olarak byte-byte koru.
        if (prePointPayloadBytes > 0)
        {
            Buffer.BlockCopy(
                sourcePrefix,
                source.HeaderSize,
                output,
                targetHeaderSize,
                prePointPayloadBytes
            );
        }

        return output;
    }

    private static void ResetCountsAndBounds(byte[] prefix, byte targetMinor)
    {
        WriteU32(prefix, 107, 0);
        for (int i = 0; i < 5; i++) WriteU32(prefix, 111 + i * 4, 0);

        if (targetMinor >= 4)
        {
            WriteU64(prefix, 247, 0);
            for (int i = 0; i < 15; i++) WriteU64(prefix, 255 + i * 8, 0);
        }

        WriteBounds(prefix, 0, 0, 0, 0, 0, 0);
    }

    private void PatchCounts()
    {
        if (_targetMinor <= 3)
        {
            if (_count > uint.MaxValue)
                throw new NotSupportedException($"LAS 1.{_targetMinor} çıktı point count değeri UInt32 sınırını aşıyor.");

            _stream.Position = 107;
            WriteUInt32(_stream, (uint)_count);
            for (int i = 0; i < 5; i++) WriteUInt32(_stream, CheckedU32(_byReturn[i], $"Return {i + 1}"));
            return;
        }

        // LAS 1.4 extended sayaçlar.
        _stream.Position = 247;
        WriteUInt64(_stream, _count);
        for (int i = 0; i < 15; i++) WriteUInt64(_stream, _byReturn[i]);

        bool canWriteLegacy = _sourceHeader.PointFormat <= 5 &&
                              _count <= uint.MaxValue &&
                              _byReturn.Take(5).All(v => v <= uint.MaxValue);

        _stream.Position = 107;
        WriteUInt32(_stream, canWriteLegacy ? (uint)_count : 0);
        for (int i = 0; i < 5; i++)
            WriteUInt32(_stream, canWriteLegacy ? (uint)_byReturn[i] : 0);
    }

    private void PatchBounds()
    {
        double minX = _count == 0 ? 0 : _minX;
        double maxX = _count == 0 ? 0 : _maxX;
        double minY = _count == 0 ? 0 : _minY;
        double maxY = _count == 0 ? 0 : _maxY;
        double minZ = _count == 0 ? 0 : _minZ;
        double maxZ = _count == 0 ? 0 : _maxZ;

        _stream.Position = 179;
        WriteDouble(_stream, maxX);
        WriteDouble(_stream, minX);
        WriteDouble(_stream, maxY);
        WriteDouble(_stream, minY);
        WriteDouble(_stream, maxZ);
        WriteDouble(_stream, minZ);
    }

    private void PatchTrailingOffsets(long newPointDataEnd)
    {
        long shift = newPointDataEnd - _sourceHeader.PointDataEnd;

        if (_targetMinor >= 3 && _sourceHeader.StartWaveformDataPacketRecord != 0)
        {
            ulong shifted = ShiftOffset(_sourceHeader.StartWaveformDataPacketRecord, shift, "Waveform Data Packet Record");
            _stream.Position = 227;
            WriteUInt64(_stream, shifted);
        }

        if (_targetMinor >= 4 && _sourceHeader.StartFirstEvlr != 0)
        {
            ulong shifted = ShiftOffset(_sourceHeader.StartFirstEvlr, shift, "First EVLR");
            _stream.Position = 235;
            WriteUInt64(_stream, shifted);
        }
    }

    private static ulong ShiftOffset(ulong original, long shift, string name)
    {
        if (original > long.MaxValue)
            throw new InvalidDataException($"{name} offset Int64 sınırını aşıyor.");
        long shifted = checked((long)original + shift);
        if (shifted < 0)
            throw new InvalidDataException($"{name} yeni offset negatif oldu.");
        return (ulong)shifted;
    }

    private static uint CheckedU32(ulong value, string label)
    {
        if (value > uint.MaxValue)
            throw new NotSupportedException($"{label} sayısı UInt32 sınırını aşıyor: {value:N0}");
        return (uint)value;
    }

    private static void WriteBounds(byte[] header, double minX, double maxX, double minY, double maxY, double minZ, double maxZ)
    {
        WriteF64(header, 179, maxX);
        WriteF64(header, 187, minX);
        WriteF64(header, 195, maxY);
        WriteF64(header, 203, minY);
        WriteF64(header, 211, maxZ);
        WriteF64(header, 219, minZ);
    }

    private static void WriteU16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), v);
    private static void WriteU32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), v);
    private static void WriteU64(byte[] b, int o, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o, 8), v);

    private static void WriteF64(byte[] b, int o, double v) =>
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o, 8), BitConverter.DoubleToInt64Bits(v));

    private static void WriteUInt32(Stream s, uint value)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, value);
        s.Write(b);
    }

    private static void WriteUInt64(Stream s, ulong value)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, value);
        s.Write(b);
    }

    private static void WriteDouble(Stream s, double value)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(b, BitConverter.DoubleToInt64Bits(value));
        s.Write(b);
    }

    private static void CopyExactly(Stream source, Stream destination, long count)
    {
        byte[] buffer = new byte[4 << 20];
        long remaining = count;
        while (remaining > 0)
        {
            int want = (int)Math.Min(buffer.Length, remaining);
            int n = source.Read(buffer, 0, want);
            if (n <= 0) throw new EndOfStreamException("LAS trailing waveform/EVLR bölümü beklenenden erken bitti.");
            destination.Write(buffer, 0, n);
            remaining -= n;
        }
    }

    private static void ReadExactly(Stream s, byte[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count)
        {
            int n = s.Read(buffer, offset + done, count - done);
            if (n <= 0) throw new EndOfStreamException("LAS header/VLR bölümü beklenenden erken bitti.");
            done += n;
        }
    }
}
