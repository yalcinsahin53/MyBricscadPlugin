using System.Buffers.Binary;

namespace BricsCadHag;

internal sealed record VegetationClassificationResult(ulong LowCount, ulong HighCount);

internal static class VegetationClassificationWriter
{
    private const byte LowVegetationClass = 3;
    private const byte HighVegetationClass = 5;

    public static VegetationClassificationResult Apply(
        string basePath,
        string hagPath,
        string outputPath,
        bool classifyLow,
        double lowMinimum,
        double lowMaximum,
        bool classifyHigh,
        double highMinimum,
        bool preserveNoiseClass,
        bool preserveExistingNonVegetationClasses,
        IProgress<HagProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!classifyLow && !classifyHigh)
            throw new ArgumentException("En az bir bitki sınıfı seçilmelidir.");
        if (classifyLow && (!double.IsFinite(lowMinimum) || !double.IsFinite(lowMaximum) || lowMinimum >= lowMaximum))
            throw new ArgumentOutOfRangeException(nameof(lowMaximum), "Low Vegetation için alt sınır üst sınırdan küçük olmalıdır.");
        if (classifyHigh && (!double.IsFinite(highMinimum) || highMinimum < 0))
            throw new ArgumentOutOfRangeException(nameof(highMinimum), "High Vegetation alt sınırı geçersiz.");
        if (classifyLow && classifyHigh && lowMaximum > highMinimum)
            throw new ArgumentException("Low Vegetation üst sınırı High Vegetation alt sınırını aşamaz.");

        string baseFile = Path.GetFullPath(basePath);
        string hagFile = Path.GetFullPath(hagPath);
        string outputFile = Path.GetFullPath(outputPath);
        if (StringComparer.OrdinalIgnoreCase.Equals(baseFile, outputFile) ||
            StringComparer.OrdinalIgnoreCase.Equals(hagFile, outputFile))
            throw new InvalidOperationException("Bitki sınıflandırma çıktısı kaynak veya HAG stage dosyasının üzerine yazamaz.");

        var baseHeader = LasRawReader.ReadHeader(baseFile);
        var hagHeader = LasRawReader.ReadHeader(hagFile);
        if (baseHeader.IsCompressed || hagHeader.IsCompressed)
            throw new NotSupportedException("Bitki sınıflandırması sıkıştırılmamış LAS dosyası gerektirir.");
        if (baseHeader.PointCount != hagHeader.PointCount)
            throw new InvalidDataException("HAG stage nokta sayısı kaynak LAS ile uyuşmuyor.");

        int hagBaseLength = hagHeader.PointFormat switch
        {
            0 => 20,
            1 => 28,
            2 => 26,
            3 => 34,
            4 => 57,
            5 => 63,
            6 => 30,
            7 => 36,
            8 => 38,
            9 => 59,
            10 => 67,
            _ => throw new NotSupportedException($"HAG stage Point Format {hagHeader.PointFormat} desteklenmiyor.")
        };
        if (hagHeader.PointRecordLength < hagBaseLength + sizeof(double))
            throw new InvalidDataException("HAG stage dosyasında HAG Extra Bytes alanı bulunamadı.");

        string? outputDirectory = Path.GetDirectoryName(outputFile);
        if (!string.IsNullOrWhiteSpace(outputDirectory)) Directory.CreateDirectory(outputDirectory);

        int baseRecordLength = baseHeader.PointRecordLength;
        int hagRecordLength = hagHeader.PointRecordLength;
        int recordsPerBlock = Math.Max(1, (8 << 20) / Math.Max(baseRecordLength, hagRecordLength));
        byte[] baseBlock = new byte[checked(recordsPerBlock * baseRecordLength)];
        byte[] hagBlock = new byte[checked(recordsPerBlock * hagRecordLength)];
        byte[] copyBuffer = new byte[4 << 20];
        int classOffset = baseHeader.PointFormat <= 5 ? 15 : 16;
        int hagOffset = hagRecordLength - sizeof(double);
        ulong lowCount = 0;
        ulong highCount = 0;

        using var baseStream = new FileStream(baseFile, FileMode.Open, FileAccess.Read, FileShare.Read,
            4 << 20, FileOptions.SequentialScan);
        using var hagStream = new FileStream(hagFile, FileMode.Open, FileAccess.Read, FileShare.Read,
            4 << 20, FileOptions.SequentialScan);
        using var output = new FileStream(outputFile, FileMode.Create, FileAccess.Write, FileShare.None,
            4 << 20, FileOptions.SequentialScan);

        long headerBytesRemaining = baseHeader.OffsetToPointData;
        while (headerBytesRemaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int bytesToCopy = (int)Math.Min(copyBuffer.Length, headerBytesRemaining);
            baseStream.ReadExactly(copyBuffer.AsSpan(0, bytesToCopy));
            output.Write(copyBuffer, 0, bytesToCopy);
            headerBytesRemaining -= bytesToCopy;
        }

        hagStream.Position = hagHeader.OffsetToPointData;
        ulong index = 0;
        progress?.Report(new HagProgress(98, "HAG değerlerine göre LAS class 3/5 uygulanıyor; diğer sınıflar ve metadata korunuyor..."));
        while (index < baseHeader.PointCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int records = (int)Math.Min((ulong)recordsPerBlock, baseHeader.PointCount - index);
            int baseBytes = checked(records * baseRecordLength);
            int hagBytes = checked(records * hagRecordLength);
            baseStream.ReadExactly(baseBlock.AsSpan(0, baseBytes));
            hagStream.ReadExactly(hagBlock.AsSpan(0, hagBytes));

            for (int record = 0; record < records; record++)
            {
                int baseOffset = record * baseRecordLength;
                byte existingClass = LasPointRecord.Classification(baseBlock, baseOffset, baseHeader.PointFormat);
                if (existingClass == 6 || (preserveNoiseClass && existingClass == 7))
                    continue;
                if (preserveExistingNonVegetationClasses && existingClass is not (0 or 1 or 3 or 4 or 5))
                    continue;

                double hag = BinaryPrimitives.ReadDoubleLittleEndian(
                    hagBlock.AsSpan(record * hagRecordLength + hagOffset, sizeof(double)));
                byte vegetationClass = 0;
                if (classifyLow && hag >= lowMinimum && hag < lowMaximum)
                {
                    vegetationClass = LowVegetationClass;
                    lowCount++;
                }
                else if (classifyHigh && hag >= highMinimum)
                {
                    vegetationClass = HighVegetationClass;
                    highCount++;
                }

                if (vegetationClass == 0) continue;
                if (baseHeader.PointFormat <= 5)
                    baseBlock[baseOffset + classOffset] = (byte)((baseBlock[baseOffset + classOffset] & 0xE0) | vegetationClass);
                else
                    baseBlock[baseOffset + classOffset] = vegetationClass;
            }

            output.Write(baseBlock, 0, baseBytes);
            index += (uint)records;
        }

        int trailingBytesRead;
        while ((trailingBytesRead = baseStream.Read(copyBuffer, 0, copyBuffer.Length)) > 0)
            output.Write(copyBuffer, 0, trailingBytesRead);

        output.Flush();
        output.Dispose();
        var outputHeader = LasRawReader.ReadHeader(outputFile);
        if (outputHeader.FileLength != baseHeader.FileLength || outputHeader.PointCount != baseHeader.PointCount ||
            outputHeader.VersionMinor != baseHeader.VersionMinor || outputHeader.PointFormat != baseHeader.PointFormat ||
            outputHeader.PointRecordLength != baseHeader.PointRecordLength)
            throw new InvalidDataException("Bitki sınıflandırma çıktısı kaynak LAS yapısını koruyamadı.");

        progress?.Report(new HagProgress(99, "Low/High Vegetation sınıfları tamamlandı."));
        return new VegetationClassificationResult(lowCount, highCount);
    }
}