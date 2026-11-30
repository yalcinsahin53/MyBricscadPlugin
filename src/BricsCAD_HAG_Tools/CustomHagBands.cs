using System.Globalization;
using System.Text;

namespace BricsCadHag;

public sealed record CustomHagBand(double? Minimum, double? Maximum, string DisplayName, string FileToken)
{
    public bool Contains(double value) =>
        (!Minimum.HasValue || value >= Minimum.Value) &&
        (!Maximum.HasValue || value < Maximum.Value);
}

public sealed record CustomHagBandResult(
    CustomHagBand Band,
    string FilePath,
    ulong PointCount
);

public sealed record CustomHagResult(
    string OutputFolder,
    string GroundGridFile,
    string HagCacheFile,
    string ReportFile,
    string DiagnosticsFile,
    ulong SourcePointCount,
    IReadOnlyList<CustomHagBandResult> Bands,
    double MinHag,
    double MaxHag,
    double MeanHag
);

public static class CustomHagBandFactory
{
    public static IReadOnlyList<CustomHagBand> Create(IReadOnlyList<double> boundaries)
    {
        if (boundaries.Count > 31)
            throw new ArgumentException("En fazla 31 sınır değeriyle 32 çıktı grubu oluşturulabilir.");

        var values = boundaries.ToArray();
        for (int i = 0; i < values.Length; i++)
        {
            if (!double.IsFinite(values[i]))
                throw new ArgumentException("Tüm HAG sınırları sonlu sayılar olmalıdır.");
            if (i > 0 && values[i] <= values[i - 1])
                throw new ArgumentException("HAG sınırları küçükten büyüğe ve birbirinden farklı olmalıdır.");
        }

        var bands = new List<CustomHagBand>(values.Length + 1);
        if (values.Length == 0)
        {
            bands.Add(new CustomHagBand(null, null, "Tüm HAG değerleri", "ALL"));
            return bands;
        }

        bands.Add(new CustomHagBand(null, values[0], $"HAG < {Format(values[0])}", "LT_" + Token(values[0])));
        for (int i = 0; i < values.Length - 1; i++)
        {
            bands.Add(new CustomHagBand(
                values[i],
                values[i + 1],
                $"{Format(values[i])} ≤ HAG < {Format(values[i + 1])}",
                Token(values[i]) + "_TO_" + Token(values[i + 1])));
        }
        bands.Add(new CustomHagBand(values[^1], null, $"HAG ≥ {Format(values[^1])}", "GE_" + Token(values[^1])));
        return bands;
    }

    public static string Preview(IReadOnlyList<double> boundaries) =>
        string.Join("  |  ", Create(boundaries).Select(b => b.DisplayName));

    private static string Format(double value) =>
        value.ToString("0.###############", CultureInfo.InvariantCulture);

    private static string Token(double value)
    {
        string text = Format(value).Replace("-", "M", StringComparison.Ordinal)
                                   .Replace(".", "P", StringComparison.Ordinal);
        return text == "-0" ? "0" : text;
    }
}

public static class HagEngine046Custom
{
    private const string Version = "0.4.6.1";

    public static CustomHagResult Process(
        HagOptions options,
        IReadOnlyList<double> boundaries,
        IProgress<HagProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ValidateOptions(options);
        var bands = CustomHagBandFactory.Create(boundaries);
        double[] sortedBoundaries = boundaries.ToArray();

        string source = Path.GetFullPath(options.SourceFile);
        var sourceHeader = LasRawReader.ReadHeader(source);
        if (sourceHeader.IsCompressed || !Path.GetExtension(source).Equals(".las", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("HAG Tools v0.4.6.1 Pure LAS yalnız sıkıştırılmamış .LAS dosyası kabul eder.");

        LasVersionPolicy.ValidateReadPreference(sourceHeader, LasReadVersionPreference.Auto);
        byte outputMinor = LasVersionPolicy.ResolveOutputMinor(sourceHeader, options.WriteVersion);
        LasVersionPolicy.ValidateOutputCompatibility(sourceHeader, outputMinor);

        string sourceDir = Path.GetDirectoryName(source) ?? Environment.CurrentDirectory;
        string jobName = GetJobName(Path.GetFileNameWithoutExtension(source));
        string dateTime = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string stem = jobName + "_" + dateTime;
        string output = Path.Combine(sourceDir, stem);
        if (Directory.Exists(output))
        {
            int suffix = 2;
            do
            {
                output = Path.Combine(sourceDir, stem + "_" + suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
            } while (Directory.Exists(output));
            stem = Path.GetFileName(output);
        }
        Directory.CreateDirectory(output);

        string groundGrid = Path.Combine(output, stem + "_GROUND.asc");
        string diagnostics = Path.Combine(output, stem + "_HUCRE.csv");
        string hagCache = Path.Combine(output, stem + "_HAG.bin");
        string report = Path.Combine(output, stem + "_RAPOR.txt");
        string[] outputPaths = bands.Select(b => Path.Combine(output, stem + "_" + b.FileToken + ".las")).ToArray();

        progress?.Report(new HagProgress(2,
            $"Kaynak LAS 1.{sourceHeader.VersionMinor}/PF{sourceHeader.PointFormat}. Mevcut GroundZ algoritması çalıştırılıyor..."));

        GroundGridResult grid = GroundGridBuilder.Build(options, source, sourceHeader, progress, cancellationToken);

        long expectedCols = checked((long)Math.Floor(sourceHeader.MaxX / options.CellSize) - (long)Math.Floor(sourceHeader.MinX / options.CellSize) + 1);
        long expectedRows = checked((long)Math.Floor(sourceHeader.MaxY / options.CellSize) - (long)Math.Floor(sourceHeader.MinY / options.CellSize) + 1);
        if (Math.Abs(grid.Columns - expectedCols) > 1 || Math.Abs(grid.Rows - expectedRows) > 1)
            throw new InvalidOperationException($"GroundGrid geometri doğrulaması başarısız. Beklenen={expectedCols}×{expectedRows}, Gerçek={grid.Columns}×{grid.Rows}.");

        GroundRefinementResult refinement = GroundRefiner.Refine(
            options, source, sourceHeader, grid, progress, cancellationToken);

        GroundGridBuilder.WriteAsciiRaster(grid, groundGrid);
        progress?.Report(new HagProgress(38,
            $"Final HAG değişmeden hesaplanıyor; {bands.Count:N0} kullanıcı tanımlı, çakışmasız LAS grubu yazılıyor..."));

        var writers = outputPaths.Select(p => new LasSubsetWriter(source, sourceHeader, p, outputMinor)).ToArray();
        var counts = new ulong[bands.Count];
        var cellBandCounts = new ulong[grid.Cells.Count][];
        for (int i = 0; i < cellBandCounts.Length; i++)
            cellBandCounts[i] = new ulong[bands.Count];

        double minHag = double.PositiveInfinity;
        double maxHag = double.NegativeInfinity;
        double sumHag = 0;

        try
        {
            using var cacheStream = new FileStream(hagCache, FileMode.Create, FileAccess.Write, FileShare.None, 4 << 20, FileOptions.SequentialScan);
            using var cache = new BinaryWriter(cacheStream, Encoding.ASCII, leaveOpen: false);
            cache.Write(Encoding.ASCII.GetBytes("BCHAGF32"));
            cache.Write(6); // v0.4.6.1 custom bucket metadata; Ground/HAG calculation unchanged
            cache.Write(sourceHeader.PointCount);
            cache.Write(options.CellSize);
            cache.Write(sourceHeader.PointRecordLength);
            cache.Write((ushort)sourceHeader.PointFormat);
            cache.Write(sourceHeader.ScaleZ);
            cache.Write(new byte[24]); // fixed 64-byte header: PointRecordLength and PointFormat are UInt16

            LasRawReader.ScanRecords(
                source,
                sourceHeader,
                (buffer, offset, point, index) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var key = GroundGridBuilder.Key(point.X, point.Y, options.CellSize);
                    if (!grid.Cells.TryGetValue(key, out var cell))
                        throw new InvalidOperationException($"Point #{index:N0} için GroundGrid hücresi bulunamadı.");

                    double hag = point.Z - cell.GroundZ;
                    if (!double.IsFinite(hag))
                        throw new InvalidOperationException($"Point #{index:N0} için HAG sonlu değil.");

                    cache.Write((float)hag);
                    if (hag < minHag) minHag = hag;
                    if (hag > maxHag) maxHag = hag;
                    sumHag += hag;

                    int bandIndex = FindBandIndex(sortedBoundaries, hag);
                    writers[bandIndex].WriteRecord(buffer, offset, point);
                    counts[bandIndex]++;
                    cellBandCounts[cell.Index][bandIndex]++;
                },
                progress,
                38,
                40,
                $"v{Version} özel HAG grupları + LAS 1.{outputMinor} export",
                cancellationToken
            );

            foreach (var writer in writers) writer.Close();
            cache.Flush();
        }
        finally
        {
            foreach (var writer in writers) writer.Dispose();
        }

        WriteCustomDiagnostics(grid, bands, cellBandCounts, diagnostics);

        ulong sourceCount = sourceHeader.PointCount;
        ulong bucketTotal = 0;
        foreach (ulong count in counts) bucketTotal = checked(bucketTotal + count);
        if (bucketTotal != sourceCount)
            throw new InvalidOperationException($"Özel HAG grup toplamı kaynakla uyuşmuyor. Kaynak={sourceCount:N0}, Toplam={bucketTotal:N0}.");

        progress?.Report(new HagProgress(80, $"{bands.Count:N0} LAS çıktısının header/byte bütünlüğü doğrulanıyor..."));
        for (int i = 0; i < bands.Count; i++)
            ValidateOutput(outputPaths[i], sourceHeader, outputMinor, counts[i]);

        progress?.Report(new HagProgress(85,
            $"{bands.Count:N0} LAS yeniden açılıp kullanıcı sınırlarına göre fiziksel HAG grubu denetleniyor..."));

        var audits = new List<BucketAudit>(bands.Count);
        for (int i = 0; i < bands.Count; i++)
            audits.Add(AuditBucket(outputPaths[i], grid, bands[i], cancellationToken));

        if (audits.Any(a => a.ViolationCount != 0))
            throw new InvalidOperationException("ÖZEL HAG GRUP DOĞRULAMASI BAŞARISIZ: en az bir çıktı yanlış fiziksel HAG aralığında nokta içeriyor.");

        long expectedCacheBytes = checked(64L + (long)sourceCount * sizeof(float));
        if (new FileInfo(hagCache).Length != expectedCacheBytes)
            throw new InvalidOperationException("HAG cache byte uzunluğu doğrulaması başarısız.");

        double meanHag = sourceCount == 0 ? 0 : sumHag / sourceCount;
        if (sourceCount == 0) minHag = maxHag = 0;

        WriteReport(options, grid, refinement, outputMinor, report, diagnostics, bands, outputPaths,
            counts, audits, sourceCount, minHag, maxHag, meanHag, hagCache);

        var results = new List<CustomHagBandResult>(bands.Count);
        for (int i = 0; i < bands.Count; i++)
            results.Add(new CustomHagBandResult(bands[i], outputPaths[i], counts[i]));

        progress?.Report(new HagProgress(100,
            $"v{Version} tamamlandı: {bands.Count:N0} özel grup yazıldı ve fiziksel audit geçti."));

        return new CustomHagResult(
            output, groundGrid, hagCache, report, diagnostics, sourceCount,
            results, minHag, maxHag, meanHag);
    }

    private static int FindBandIndex(double[] boundaries, double hag)
    {
        int index = Array.BinarySearch(boundaries, hag);
        return index >= 0 ? index + 1 : ~index;
    }

    private static BucketAudit AuditBucket(
        string path, GroundGridResult grid, CustomHagBand band, CancellationToken ct)
    {
        var header = LasRawReader.ReadHeader(path, allowZeroPoints: true);
        ulong count = 0, violations = 0;
        double minHag = double.PositiveInfinity, maxHag = double.NegativeInfinity;
        double minAbove = double.PositiveInfinity, maxAbove = double.NegativeInfinity;

        LasRawReader.ScanXyz(path, header, (point, _) =>
        {
            ct.ThrowIfCancellationRequested();
            var key = GroundGridBuilder.Key(point.X, point.Y, grid.CellSize);
            if (!grid.Cells.TryGetValue(key, out var cell))
                throw new InvalidOperationException("Audit sırasında GroundGrid hücresi bulunamadı.");
            double hag = point.Z - cell.GroundZ;
            double aboveMin = point.Z - cell.MinZ;
            if (hag < minHag) minHag = hag;
            if (hag > maxHag) maxHag = hag;
            if (aboveMin < minAbove) minAbove = aboveMin;
            if (aboveMin > maxAbove) maxAbove = aboveMin;
            if (!band.Contains(hag)) violations++;
            count++;
        }, null, 0, 0, "custom audit", ct);

        if (count == 0) minHag = maxHag = minAbove = maxAbove = double.NaN;
        return new BucketAudit(band.DisplayName, count, violations, minHag, maxHag, minAbove, maxAbove);
    }

    private static void ValidateOutput(
        string path, LasHeaderInfo sourceHeader, byte outputMinor, ulong expectedCount)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Beklenen özel HAG LAS oluşmadı.", path);
        var h = LasRawReader.ReadHeader(path, allowZeroPoints: true);
        if (h.PointCount != expectedCount) throw new InvalidOperationException($"{Path.GetFileName(path)} point count uyumsuz.");
        if (h.VersionMajor != 1 || h.VersionMinor != outputMinor) throw new InvalidOperationException($"{Path.GetFileName(path)} LAS sürümü hatalı.");
        if (h.PointRecordLength != sourceHeader.PointRecordLength || h.PointFormat != sourceHeader.PointFormat)
            throw new InvalidOperationException($"{Path.GetFileName(path)} point format/record length kaynakla uyuşmuyor.");

        long expectedPointBytes = checked((long)expectedCount * sourceHeader.PointRecordLength);
        long expectedLength = checked((long)h.OffsetToPointData + expectedPointBytes + sourceHeader.TailLength);
        if (new FileInfo(path).Length != expectedLength)
            throw new InvalidOperationException($"{Path.GetFileName(path)} byte uzunluğu uyumsuz.");
        if (h.TailLength != sourceHeader.TailLength)
            throw new InvalidOperationException($"{Path.GetFileName(path)} trailing data kaynakla uyuşmuyor.");
    }

    private static void WriteCustomDiagnostics(
        GroundGridResult grid,
        IReadOnlyList<CustomHagBand> bands,
        ulong[][] cellBandCounts,
        string path)
    {
        var inv = CultureInfo.InvariantCulture;
        using var sw = new StreamWriter(path, false, new UTF8Encoding(false), bufferSize: 1 << 20);
        var headers = new List<string>
        {
            "CellX","CellY","PointCount","MinZ","GroundZ","GroundMinusMin","MaxZ","VerticalSpan",
            "UsedFallback","FallbackReason","StableSupport","SearchPasses","RejectedSearchBlocks",
            "GroundClusterStartZ","GroundClusterEndZ"
        };
        headers.AddRange(bands.Select(b => "COUNT_" + b.FileToken));
        sw.WriteLine(string.Join(',', headers));

        foreach (var pair in grid.Cells.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            var k = pair.Key;
            var c = pair.Value;
            var values = new List<string>
            {
                k.X.ToString(inv), k.Y.ToString(inv), c.PointCount.ToString(inv),
                c.MinZ.ToString("R", inv), c.GroundZ.ToString("R", inv),
                (c.GroundZ - c.MinZ).ToString("R", inv), c.MaxZ.ToString("R", inv),
                (c.MaxZ - c.MinZ).ToString("R", inv), c.UsedFallback ? "1" : "0",
                Csv(c.FallbackReason), c.StableSupport.ToString(inv), c.SearchPasses.ToString(inv),
                c.RejectedSearchBlocks.ToString(inv), c.GroundClusterStartZ.ToString("R", inv),
                c.GroundClusterEndZ.ToString("R", inv)
            };
            values.AddRange(cellBandCounts[c.Index].Select(n => n.ToString(inv)));
            sw.WriteLine(string.Join(',', values));
        }
    }

    private static string Csv(string text) =>
        "\"" + (text ?? "").Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static void WriteReport(
        HagOptions o,
        GroundGridResult g,
        GroundRefinementResult r,
        byte outputMinor,
        string path,
        string diagnosticsPath,
        IReadOnlyList<CustomHagBand> bands,
        IReadOnlyList<string> outputPaths,
        IReadOnlyList<ulong> counts,
        IReadOnlyList<BucketAudit> audits,
        ulong source,
        double minHag,
        double maxHag,
        double meanHag,
        string hagCache)
    {
        static string Pct(ulong n, ulong d) => d == 0 ? "0.000" : (100.0 * n / d).ToString("0.000", CultureInfo.InvariantCulture);
        static string F(double v) => double.IsNaN(v) ? "n/a" : v.ToString("0.###", CultureInfo.InvariantCulture);
        var inv = CultureInfo.InvariantCulture;
        var h = g.SourceHeader;
        var sb = new StringBuilder();

        sb.AppendLine("BricsCAD HAG Tools v0.4.6.1 Pure LAS - CUSTOM HAG GROUP REPORT");
        sb.AppendLine("================================================================");
        sb.AppendLine($"Kaynak: {o.SourceFile}");
        sb.AppendLine($"Kaynak / çıktı LAS: 1.{h.VersionMinor} / PF{h.PointFormat} -> 1.{outputMinor}");
        sb.AppendLine();

        sb.AppendLine("GROUND/HAG ALGORITHM");
        sb.AppendLine("The v0.4.5 GroundZ, adaptive/strict refinement and HAG=Z-GroundZ calculation are unchanged.");
        sb.AppendLine($"Cell Size: {o.CellSize.ToString("0.###", inv)} m; Occupied cells: {g.Cells.Count:N0}");
        sb.AppendLine($"Fallback MinZ cells: {g.FallbackCellCount:N0}; search-stalled fallback: {g.StalledFallbackCellCount:N0}");
        sb.AppendLine($"Refinement reviewed/rescued: {r.ReviewedCellCount:N0} / {r.AdaptiveRescueCellCount + r.StrictRescueCellCount:N0}");
        sb.AppendLine();

        sb.AppendLine("USER-DEFINED HAG GROUPS");
        sb.AppendLine("Rules: lower bound inclusive, upper bound exclusive; first/last groups cover negative/positive infinity.");
        ulong total = 0;
        for (int i = 0; i < bands.Count; i++)
        {
            total = checked(total + counts[i]);
            sb.AppendLine($"{i + 1}. {bands[i].DisplayName} | {counts[i]:N0} ({Pct(counts[i], source)}%) | {outputPaths[i]}");
        }
        sb.AppendLine($"Group total: {total:N0}; Source: {source:N0}");
        sb.AppendLine();

        sb.AppendLine("PHYSICAL OUTPUT RE-READ AUDIT");
        foreach (var a in audits)
            sb.AppendLine($"{a.Name}: count={a.PointCount:N0}, violations={a.ViolationCount:N0}, HAG={F(a.MinHag)}..{F(a.MaxHag)} m");
        sb.AppendLine();

        sb.AppendLine("HAG STATS");
        sb.AppendLine($"Minimum / Maximum / Mean: {F(minHag)} / {F(maxHag)} / {F(meanHag)} m");
        sb.AppendLine($"Cache: {hagCache}");
        sb.AppendLine($"Cell diagnostics: {diagnosticsPath}");
        sb.AppendLine();

        sb.AppendLine("DATA PRESERVATION");
        sb.AppendLine("- Source point record bytes are copied unchanged to exactly one user-defined HAG group.");
        sb.AppendLine($"- Point Format {h.PointFormat}, record length {h.PointRecordLength}, LAS compatibility and trailing-data checks remain enabled.");
        sb.AppendLine("- Ground/HAG calculation is independent of output group boundaries.");
        sb.AppendLine();
        sb.AppendLine(total == source && audits.All(a => a.ViolationCount == 0)
            ? "STATUS: OK - every source point was written once and all custom physical HAG-group audits passed."
            : "STATUS: ERROR - custom HAG grouping or audit failed.");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static void ValidateOptions(HagOptions o)
    {
        if (!File.Exists(o.SourceFile)) throw new FileNotFoundException("Kaynak LAS bulunamadı.", o.SourceFile);
        if (o.CellSize <= 0) throw new ArgumentOutOfRangeException(nameof(o.CellSize));
        if (o.HistogramBin <= 0 || o.HistogramBin > 0.25) throw new ArgumentOutOfRangeException(nameof(o.HistogramBin));
        if (o.StableWindow < o.HistogramBin) throw new ArgumentOutOfRangeException(nameof(o.StableWindow));
        if (o.SearchDepth <= 0) throw new ArgumentOutOfRangeException(nameof(o.SearchDepth));
        if (o.MinStablePoints < 1) throw new ArgumentOutOfRangeException(nameof(o.MinStablePoints));
    }

    private static string GetJobName(string sourceBaseName)
    {
        string normalized = sourceBaseName.Trim();
        if (normalized.Length == 0) return "is";
        int cut = normalized.IndexOfAny(new[] { '_', ' ', '\t' });
        string first = cut > 0 ? normalized[..cut] : normalized;
        foreach (char invalid in Path.GetInvalidFileNameChars())
            first = first.Replace(invalid, '-');
        first = first.Trim(' ', '.', '-', '_');
        return first.Length == 0 ? "is" : first;
    }
}
