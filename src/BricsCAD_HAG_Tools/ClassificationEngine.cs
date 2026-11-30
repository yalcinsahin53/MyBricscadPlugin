namespace BricsCadHag;

public enum ClassificationExportFormat
{
    Las14Extended,
    Las12Legacy
}

public sealed record ClassificationClass(
    byte Code,
    string NameTr,
    string NameEn,
    string Method,
    double Confidence,
    ulong PointCount,
    string BandDisplay);

public sealed record ClassificationResult(
    string OutputFile,
    ulong SourcePointCount,
    IReadOnlyList<ClassificationClass> Classes,
    double MinHag,
    double MaxHag,
    double MeanHag,
    IReadOnlyList<string> CollisionWarnings);

/// <summary>
/// Mevcut HAG motor fonksiyonlarını (GroundGridBuilder, GroundRefiner, LasRawReader)
/// hiç değiştirmeden yeniden kullanır. Farkı: noktaları parçalamak yerine sınıflandırır
/// ve tek bir LAS 1.4 dosyasına sınıf kodu + HAG Extra Bytes + VLR metadata yazar.
/// </summary>
public static class HagEngineClassify
{
    public const string MethodName = "HAGTools_Classify_v1";
    public const double DefaultConfidence = 0.90;

    public static ClassificationResult Process(
        HagOptions options,
        IReadOnlyList<double> boundaries,
        string outputFile,
        ClassificationExportFormat exportFormat = ClassificationExportFormat.Las14Extended,
        IProgress<HagProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string source = Path.GetFullPath(options.SourceFile);
        var header = LasRawReader.ReadHeader(source);
        if (header.IsCompressed || !Path.GetExtension(source).Equals(".las", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Sınıflandırma yalnız sıkıştırılmamış .LAS dosyası kabul eder.");
        if (exportFormat == ClassificationExportFormat.Las12Legacy)
            Las12ClassifiedWriter.ValidateSource(header);

        ulong eligibleCount = 0;
        var existing = new HashSet<byte>();
        LasRawReader.ScanRecords(source, header, (buffer, offset, point, index) =>
        {
            byte code = LasPointRecord.Classification(buffer, offset, header.PointFormat);
            existing.Add(code);
            if (code != 7) eligibleCount++;
        }, progress, 0, 3, "Noise dışındaki noktalar sayılıyor", cancellationToken);

        GroundGridResult? grid = null;
        if (eligibleCount > 0)
        {
            grid = GroundGridBuilder.Build(options, source, header, progress, cancellationToken, excludeNoise: true);
            GroundRefiner.Refine(options, source, header, grid, progress, cancellationToken, excludeNoise: true);
        }

        // 2) Bantlardan sınıflar ve seçilen çıktıya uygun sınıf kodları.
        var bands = CustomHagBandFactory.Create(boundaries);
        var codes = new List<byte>(bands.Count);
        IReadOnlyList<string> collisionWarnings;
        if (exportFormat == ClassificationExportFormat.Las12Legacy)
        {
            if (bands.Count > 12)
                throw new NotSupportedException("LAS 1.2 / PF3 en fazla 12 özel HAG sınıfını (20-31) destekler; sınır değerlerini azaltın.");
            for (int i = 0; i < bands.Count; i++) codes.Add((byte)(20 + i));
            collisionWarnings = Array.Empty<string>();
        }
        else
        {
            var codeManager = new ClassCodeManager(existing);
            foreach (var band in bands) codes.Add(codeManager.AssignNextCode(band.DisplayName));
            collisionWarnings = codeManager.CollisionWarnings;
        }

        var classMeta = new List<(byte Code, string NameTr, string NameEn, string Method, double Confidence)>();
        var lookup = new Dictionary<byte, string>();
        for (int i = 0; i < bands.Count; i++)
        {
            classMeta.Add((codes[i], bands[i].DisplayName, bands[i].DisplayName, MethodName, DefaultConfidence));
            lookup.Add(codes[i], bands[i].DisplayName);
        }

        // 3) Seçilen profile göre tek geçişte sınıflandırılmış LAS yaz.
        IClassifiedLasWriter writer = exportFormat switch
        {
            ClassificationExportFormat.Las14Extended => new LasClassifiedWriter(outputFile, header, lookup, classMeta),
            ClassificationExportFormat.Las12Legacy => new Las12ClassifiedWriter(outputFile, source, header, lookup),
            _ => throw new ArgumentOutOfRangeException(nameof(exportFormat))
        };

        var counts = new ulong[bands.Count];
        double minHag = double.PositiveInfinity;
        double maxHag = double.NegativeInfinity;
        double sumHag = 0;

        try
        {
            // 4) Mevcut motorun HAG formülü (hag = Z - GroundZ) + sınıflandırma.
            LasRawReader.ScanRecords(source, header,
                (buffer, offset, point, index) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (LasPointRecord.Classification(buffer, offset, header.PointFormat) == 7)
                    {
                        writer.WriteClassified(buffer, offset, double.NaN, 7, point);
                        return;
                    }
                    var key = GroundGridBuilder.Key(point.X, point.Y, options.CellSize);
                    if (grid == null || !grid.Cells.TryGetValue(key, out var cell))
                        throw new InvalidOperationException($"Point #{index:N0} için GroundGrid hücresi bulunamadı.");

                    double hag = point.Z - cell.GroundZ;
                    if (!double.IsFinite(hag))
                        throw new InvalidOperationException($"Point #{index:N0} için HAG sonlu değil.");

                    int bandIndex = FindBandIndex(boundaries, hag);
                    writer.WriteClassified(buffer, offset, hag, codes[bandIndex], point);
                    counts[bandIndex]++;

                    if (hag < minHag) minHag = hag;
                    if (hag > maxHag) maxHag = hag;
                    sumHag += hag;
                },
                progress, 42, 55,
                exportFormat == ClassificationExportFormat.Las12Legacy
                    ? "HAG sınıflandırma + LAS 1.2 / PF3 yazımı"
                    : "HAG sınıflandırma + LAS 1.4 yazımı",
                cancellationToken);
        }
        finally
        {
            writer.Dispose();
        }

        var classes = new List<ClassificationClass>(bands.Count);
        for (int i = 0; i < bands.Count; i++)
            classes.Add(new ClassificationClass(
                codes[i], bands[i].DisplayName, bands[i].DisplayName, MethodName, DefaultConfidence,
                counts[i], bands[i].DisplayName));

        if (eligibleCount == 0) minHag = maxHag = double.NaN;
        double meanHag = eligibleCount == 0 ? double.NaN : sumHag / eligibleCount;
        return new ClassificationResult(
            outputFile, header.PointCount, classes, minHag, maxHag, meanHag, collisionWarnings);
    }

    // Bant bulma: band 0 -> hag < b0 ; band i -> b[i-1] <= hag < b[i] ; band n -> hag >= b[n-1].
    private static int FindBandIndex(IReadOnlyList<double> boundaries, double hag)
    {
        int lo = 0, hi = boundaries.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (hag < boundaries[mid]) hi = mid;
            else lo = mid + 1;
        }
        return lo;
    }
}
