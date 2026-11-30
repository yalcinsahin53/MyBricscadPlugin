using System.Buffers.Binary;

namespace BricsCadHag;

internal sealed record LasHeaderInfo(
    byte VersionMajor,
    byte VersionMinor,
    ushort HeaderSize,
    uint OffsetToPointData,
    uint VlrCount,
    byte RawPointDataFormat,
    int PointFormat,
    ushort PointRecordLength,
    ulong PointCount,
    double ScaleX,
    double ScaleY,
    double ScaleZ,
    double OffsetX,
    double OffsetY,
    double OffsetZ,
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    double MinZ,
    double MaxZ,
    bool IsCompressed,
    ulong StartWaveformDataPacketRecord,
    ulong StartFirstEvlr,
    uint EvlrCount,
    long FileLength,
    long PointDataEnd,
    long TailLength
);

internal readonly record struct XyzPoint(double X, double Y, double Z);

internal static class LasRawReader
{
    private static readonly ushort[] MinimumPointRecordLengths =
    {
        20, 28, 26, 34, 57, 63, 30, 36, 38, 59, 67
    };

    public static LasHeaderInfo ReadHeader(string path, bool allowZeroPoints = false)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        long fileLength = fs.Length;
        if (fileLength < 227)
            throw new InvalidDataException("LAS başlığı çok kısa (minimum 227 byte). ");

        // Önceki v0.3 burada checked((int)fs.Length) kullandığı için 2 GB üzeri LAS dosyalarında
        // dosyanın başlığını bile okumadan OverflowException oluşuyordu. Başlık için en fazla 375 byte gerekir.
        int initialHeaderBytes = (int)Math.Min(375L, fileLength);
        byte[] header = new byte[initialHeaderBytes];
        ReadExactly(fs, header, 0, header.Length);

        if (header[0] != (byte)'L' || header[1] != (byte)'A' || header[2] != (byte)'S' || header[3] != (byte)'F')
            throw new InvalidDataException("Dosya LASF imzası taşımıyor.");

        byte vMajor = header[24];
        byte vMinor = header[25];
        if (vMajor != 1 || vMinor < 2 || vMinor > 4)
            throw new NotSupportedException($"HAG Tools v0.3.1 LAS 1.2, 1.3 ve 1.4 destekler. Kaynak: LAS {vMajor}.{vMinor}");

        int requiredHeaderSize = vMinor switch
        {
            2 => 227,
            3 => 235,
            4 => 375,
            _ => 227
        };

        if (fileLength < requiredHeaderSize || header.Length < requiredHeaderSize)
            throw new InvalidDataException($"LAS {vMajor}.{vMinor} için başlık en az {requiredHeaderSize} byte olmalıdır.");

        ushort headerSize = U16(header, 94);
        uint pointOffset = U32(header, 96);
        uint vlrCount = U32(header, 100);
        byte rawFormat = header[104];
        int pointFormat = rawFormat & 0x3F;
        ushort recordLength = U16(header, 105);
        uint legacyCount = U32(header, 107);

        if (headerSize < requiredHeaderSize)
            throw new InvalidDataException($"LAS {vMajor}.{vMinor} header size geçersiz: {headerSize}; minimum {requiredHeaderSize}.");
        if (pointOffset < headerSize)
            throw new InvalidDataException($"Point Data Offset ({pointOffset}) Header Size ({headerSize}) değerinden küçük.");
        if ((ulong)pointOffset > (ulong)fileLength)
            throw new InvalidDataException($"Point Data Offset dosya boyutunu aşıyor: offset={pointOffset:N0}, file={fileLength:N0}.");

        ValidatePointFormat(vMinor, pointFormat);
        ushort minimumRecordLength = MinimumPointRecordLengths[pointFormat];
        if (recordLength < minimumRecordLength)
            throw new InvalidDataException(
                $"LAS {vMajor}.{vMinor} Point Format {pointFormat} için record length en az {minimumRecordLength} byte olmalı; kaynak={recordLength}."
            );

        double sx = F64(header, 131);
        double sy = F64(header, 139);
        double sz = F64(header, 147);
        double ox = F64(header, 155);
        double oy = F64(header, 163);
        double oz = F64(header, 171);
        double maxX = F64(header, 179);
        double minX = F64(header, 187);
        double maxY = F64(header, 195);
        double minY = F64(header, 203);
        double maxZ = F64(header, 211);
        double minZ = F64(header, 219);

        if (!Finite(sx) || !Finite(sy) || !Finite(sz) || sx <= 0 || sy <= 0 || sz <= 0)
            throw new InvalidDataException("LAS scale değerleri geçersiz.");
        if (!Finite(ox) || !Finite(oy) || !Finite(oz))
            throw new InvalidDataException("LAS offset değerleri geçersiz.");
        if (!Finite(minX) || !Finite(maxX) || !Finite(minY) || !Finite(maxY) || !Finite(minZ) || !Finite(maxZ))
            throw new InvalidDataException("LAS XYZ bounds değerleri geçersiz.");

        ulong startWaveform = vMinor >= 3 ? U64(header, 227) : 0;
        ulong startFirstEvlr = vMinor >= 4 ? U64(header, 235) : 0;
        uint evlrCount = vMinor >= 4 ? U32(header, 243) : 0;
        ulong extendedCount = vMinor >= 4 ? U64(header, 247) : 0;

        ulong count = vMinor >= 4 && extendedCount != 0
            ? extendedCount
            : legacyCount;

        bool compressed =
            (rawFormat & 0x80) != 0 ||
            Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase);

        if (!allowZeroPoints && count == 0)
            throw new InvalidDataException("LAS dosyasında nokta sayısı 0.");

        // pointOffset + count * recordLength hesabını overflow üretmeden dosya boyutuna karşı doğrula.
        long availablePointAndTailBytes = fileLength - pointOffset;
        ulong maximumRecordsThatFit = (ulong)(availablePointAndTailBytes / recordLength);
        if (count > maximumRecordsThatFit)
        {
            throw new InvalidDataException(
                "LAS header nokta sayısı/record length bilgisi dosya boyutuyla uyumlu değil. " +
                $"LAS {vMajor}.{vMinor}, PF={pointFormat}, Count={count:N0}, RecordLength={recordLength}, " +
                $"PointOffset={pointOffset:N0}, FileLength={fileLength:N0}."
            );
        }

        long pointDataBytes = checked((long)count * recordLength);
        long pointDataEnd = checked((long)pointOffset + pointDataBytes);
        long tailLength = fileLength - pointDataEnd;

        ValidateTrailingOffset("Waveform Data Packet Record", startWaveform, fileLength, pointDataEnd, allowInsidePointData: false);
        ValidateTrailingOffset("First EVLR", startFirstEvlr, fileLength, pointDataEnd, allowInsidePointData: false);

        return new LasHeaderInfo(
            vMajor, vMinor, headerSize, pointOffset, vlrCount, rawFormat, pointFormat,
            recordLength, count, sx, sy, sz, ox, oy, oz,
            minX, maxX, minY, maxY, minZ, maxZ, compressed,
            startWaveform, startFirstEvlr, evlrCount,
            fileLength, pointDataEnd, tailLength
        );
    }

    public static void ScanXyz(
        string uncompressedLasPath,
        LasHeaderInfo header,
        Action<XyzPoint, ulong> visitor,
        IProgress<HagProgress>? progress,
        int progressStart,
        int progressSpan,
        string progressLabel,
        CancellationToken ct)
    {
        ScanRecords(
            uncompressedLasPath,
            header,
            (buffer, offset, point, index) => visitor(point, index),
            progress,
            progressStart,
            progressSpan,
            progressLabel,
            ct
        );
    }

    public static void ScanRecords(
        string uncompressedLasPath,
        LasHeaderInfo header,
        Action<byte[], int, XyzPoint, ulong> visitor,
        IProgress<HagProgress>? progress,
        int progressStart,
        int progressSpan,
        string progressLabel,
        CancellationToken ct)
    {
        if (header.IsCompressed)
            throw new InvalidOperationException("Raw LAS tarayıcı yalnız sıkıştırılmamış LAS üzerinde çalışır.");

        int recordLength = header.PointRecordLength;
        const int maxRecordsPerBlock = 65536;
        const int targetBlockBytes = 8 * 1024 * 1024;
        int recordsPerBlock = Math.Max(1, Math.Min(maxRecordsPerBlock, targetBlockBytes / recordLength));
        byte[] buffer = new byte[checked(recordLength * recordsPerBlock)];

        using var fs = new FileStream(
            uncompressedLasPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4 << 20,
            options: FileOptions.SequentialScan
        );

        if (fs.Length < header.PointDataEnd)
            throw new InvalidDataException("LAS dosya boyutu başlık okunduktan sonra değişmiş veya point data eksik.");

        fs.Position = header.OffsetToPointData;
        ulong index = 0;

        while (index < header.PointCount)
        {
            ct.ThrowIfCancellationRequested();
            int records = (int)Math.Min((ulong)recordsPerBlock, header.PointCount - index);
            int bytesNeeded = checked(records * recordLength);
            ReadExactly(fs, buffer, 0, bytesNeeded);

            for (int r = 0; r < records; r++)
            {
                int p = r * recordLength;
                int ix = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(p, 4));
                int iy = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(p + 4, 4));
                int iz = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(p + 8, 4));

                double x = ix * header.ScaleX + header.OffsetX;
                double y = iy * header.ScaleY + header.OffsetY;
                double z = iz * header.ScaleZ + header.OffsetZ;
                visitor(buffer, p, new XyzPoint(x, y, z), index + (ulong)r);
            }

            index += (ulong)records;
            int pct = header.PointCount == 0
                ? progressStart + progressSpan
                : progressStart + (int)(progressSpan * (double)index / header.PointCount);
            progress?.Report(new HagProgress(pct, $"{progressLabel}: {index:N0}/{header.PointCount:N0}"));
        }
    }

    private static void ValidatePointFormat(byte minor, int format)
    {
        bool valid = minor switch
        {
            2 => format is >= 0 and <= 3,
            3 => format is >= 0 and <= 5,
            4 => format is >= 0 and <= 10,
            _ => false
        };

        if (!valid)
        {
            string supported = minor switch
            {
                2 => "0-3",
                3 => "0-5",
                4 => "0-10",
                _ => "-"
            };
            throw new NotSupportedException($"LAS 1.{minor} için Point Format {format} desteklenmiyor/geçersiz. Geçerli aralık: {supported}.");
        }
    }

    private static void ValidateTrailingOffset(string label, ulong offset, long fileLength, long pointDataEnd, bool allowInsidePointData)
    {
        if (offset == 0) return;
        if (offset > (ulong)fileLength)
            throw new InvalidDataException($"{label} offset dosya boyutunu aşıyor: {offset:N0} > {fileLength:N0}.");
        if (!allowInsidePointData && offset < (ulong)pointDataEnd)
            throw new InvalidDataException($"{label} offset point data sonundan önce: {offset:N0} < {pointDataEnd:N0}.");
    }

    private static ushort U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o, 2));
    private static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o, 4));
    private static ulong U64(byte[] b, int o) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(o, 8));
    private static double F64(byte[] b, int o) => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(o, 8)));
    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private static void ReadExactly(Stream s, byte[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count)
        {
            int n = s.Read(buffer, offset + done, count - done);
            if (n <= 0)
                throw new EndOfStreamException($"LAS verisi beklenenden erken bitti ({done}/{count} byte). ");
            done += n;
        }
    }
}
