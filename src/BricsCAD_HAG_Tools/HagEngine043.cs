using System.Globalization;
using System.Text;

namespace BricsCadHag;

public static class HagEngine043
{
    private const string Version = "0.4.3";

    public static HagResult Process(
        HagOptions options,
        IProgress<HagProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ValidateOptions(options);

        string source = Path.GetFullPath(options.SourceFile);
        var sourceHeader = LasRawReader.ReadHeader(source);
        if (sourceHeader.IsCompressed || !Path.GetExtension(source).Equals(".las", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException(
                "HAG Tools v0.4.3 Pure LAS yalnız sıkıştırılmamış .LAS dosyası kabul eder."
            );
        }

        LasVersionPolicy.ValidateReadPreference(sourceHeader, LasReadVersionPreference.Auto);
        byte outputMinor = LasVersionPolicy.ResolveOutputMinor(sourceHeader, options.WriteVersion);
        LasVersionPolicy.ValidateOutputCompatibility(sourceHeader, outputMinor);

        string runToken = DateTime.Now.ToString("yyyyMMdd_HHmmssfff", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..6];
        string sourceDir = Path.GetDirectoryName(source) ?? Environment.CurrentDirectory;
        string baseName = Path.GetFileNameWithoutExtension(source);
        string output = Path.Combine(sourceDir, baseName + $"_HAG_OUTPUT_V043_LAS1{outputMinor}_{runToken}");
        Directory.CreateDirectory(output);

        string prefix = baseName + "__" + runToken;
        string groundGrid = Path.Combine(output, prefix + "__GROUND_GRID_1M.asc");
        string diagnostics = Path.Combine(output, prefix + "__GROUND_CELL_DIAGNOSTICS.csv");
        string hagCache = Path.Combine(output, prefix + "__HAG_VALUES_F32.bin");
        string negative = Path.Combine(output, prefix + "__HAG_NEGATIVE.las");
        string h0030 = Path.Combine(output, prefix + "__HAG_000_030.las");
        string h0310 = Path.Combine(output, prefix + "__HAG_030_100.las");
        string h1020 = Path.Combine(output, prefix + "__HAG_100_200.las");
        string h20p = Path.Combine(output, prefix + "__HAG_200_PLUS.las");
        string report = Path.Combine(output, "HAG_REPORT_V043_" + runToken + ".txt");

        progress?.Report(new HagProgress(2,
            $"Kaynak LAS 1.{sourceHeader.VersionMinor}/PF{sourceHeader.PointFormat}. v0.4.2 baseline GroundZ oluşturuluyor..."));

        GroundGridResult grid = GroundGridBuilder.Build(options, source, sourceHeader, progress, cancellationToken);

        long expectedCols = checked((long)Math.Floor(sourceHeader.MaxX / options.CellSize) - (long)Math.Floor(sourceHeader.MinX / options.CellSize) + 1);
        long expectedRows = checked((long)Math.Floor(sourceHeader.MaxY / options.CellSize) - (long)Math.Floor(sourceHeader.MinY / options.CellSize) + 1);
        if (Math.Abs(grid.Columns - expectedCols) > 1 || Math.Abs(grid.Rows - expectedRows) > 1)
            throw new InvalidOperationException($"GroundGrid geometri doğrulaması başarısız. Beklenen={expectedCols}×{expectedRows}, Gerçek={grid.Columns}×{grid.Rows}.");

        // v0.4.3'ün üç yeni denemesi burada uygulanır. Hücreler hâlâ tamamen bağımsızdır.
        GroundRefinementResult refinement = GroundRefiner.Refine(
            options, source, sourceHeader, grid, progress, cancellationToken);

        GroundGridBuilder.WriteAsciiRaster(grid, groundGrid);

        progress?.Report(new HagProgress(38,
            $"Final HAG = Z - aynı 1×1 m hücrenin refine edilmiş GroundZ değeri; LAS 1.{outputMinor} bantları yazılıyor..."));

        ulong cNeg = 0, c0030 = 0, c0310 = 0, c1020 = 0, c20p = 0;
        double minHag = double.PositiveInfinity;
        double maxHag = double.NegativeInfinity;
        double sumHag = 0;

        using var wNeg = new LasSubsetWriter(source, sourceHeader, negative, outputMinor);
        using var w0030 = new LasSubsetWriter(source, sourceHeader, h0030, outputMinor);
        using var w0310 = new LasSubsetWriter(source, sourceHeader, h0310, outputMinor);
        using var w1020 = new LasSubsetWriter(source, sourceHeader, h1020, outputMinor);
        using var w20p = new LasSubsetWriter(source, sourceHeader, h20p, outputMinor);
        using var cacheStream = new FileStream(hagCache, FileMode.Create, FileAccess.Write, FileShare.None, 4 << 20, FileOptions.SequentialScan);
        using var cache = new BinaryWriter(cacheStream, Encoding.ASCII, leaveOpen: false);

        cache.Write(Encoding.ASCII.GetBytes("BCHAGF32"));
        cache.Write(5); // v0.4.3 adaptive + strict ground refinement
        cache.Write(sourceHeader.PointCount);
        cache.Write(options.CellSize);
        cache.Write(sourceHeader.PointRecordLength);
        cache.Write((ushort)sourceHeader.PointFormat);
        cache.Write(sourceHeader.ScaleZ);
        cache.Write(new byte[24]);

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

                if (hag < 0.0)
                {
                    wNeg.WriteRecord(buffer, offset, point); cNeg++; cell.NegativeCount++;
                }
                else if (hag < 0.30)
                {
                    w0030.WriteRecord(buffer, offset, point); c0030++; cell.Hag000030Count++;
                }
                else if (hag < 1.00)
                {
                    w0310.WriteRecord(buffer, offset, point); c0310++; cell.Hag030100Count++;
                }
                else if (hag < 2.00)
                {
                    w1020.WriteRecord(buffer, offset, point); c1020++; cell.Hag100200Count++;
                }
                else
                {
                    w20p.WriteRecord(buffer, offset, point); c20p++; cell.Hag200PlusCount++;
                }
            },
            progress,
            38,
            40,
            $"v0.4.3 HAG + LAS 1.{outputMinor} export",
            cancellationToken
        );

        wNeg.Close(); w0030.Close(); w0310.Close(); w1020.Close(); w20p.Close(); cache.Flush();
        GroundGridBuilder.WriteDiagnosticsCsv(grid, diagnostics);

        ulong sourceCount = sourceHeader.PointCount;
        ulong bucketTotal = checked(cNeg + c0030 + c0310 + c1020 + c20p);
        if (bucketTotal != sourceCount)
            throw new InvalidOperationException($"HAG bucket toplamı kaynakla uyuşmuyor. Kaynak={sourceCount:N0}, Toplam={bucketTotal:N0}.");

        progress?.Report(new HagProgress(80, "LAS header/byte bütünlüğü doğrulanıyor..."));
        ValidateOutput(negative, sourceHeader, outputMinor, cNeg);
        ValidateOutput(h0030, sourceHeader, outputMinor, c0030);
        ValidateOutput(h0310, sourceHeader, outputMinor, c0310);
        ValidateOutput(h1020, sourceHeader, outputMinor, c1020);
        ValidateOutput(h20p, sourceHeader, outputMinor, c20p);

        progress?.Report(new HagProgress(85, "Beş LAS yeniden açılıp final GroundZ'ye göre fiziksel HAG bandı denetleniyor..."));
        var audits = new List<BucketAudit>
        {
            AuditBucket(negative, grid, "NEGATIVE", h => h < 0.0, cancellationToken),
            AuditBucket(h0030, grid, "0.00-0.30", h => h >= 0.0 && h < 0.30, cancellationToken),
            AuditBucket(h0310, grid, "0.30-1.00", h => h >= 0.30 && h < 1.00, cancellationToken),
            AuditBucket(h1020, grid, "1.00-2.00", h => h >= 1.00 && h < 2.00, cancellationToken),
            AuditBucket(h20p, grid, "2.00+", h => h >= 2.00, cancellationToken)
        };
        if (audits.Any(a => a.ViolationCount != 0))
            throw new InvalidOperationException("HAG BUCKET VALIDATION FAILED: en az bir çıktı yanlış fiziksel HAG bandında nokta içeriyor.");

        if (sourceCount > (ulong)((long.MaxValue - 64L) / sizeof(float)))
            throw new NotSupportedException("Kaynak point count HAG sidecar Int64 sınırını aşıyor.");
        long expectedCacheBytes = checked(64L + (long)sourceCount * sizeof(float));
        if (new FileInfo(hagCache).Length != expectedCacheBytes)
            throw new InvalidOperationException("HAG cache byte uzunluğu doğrulaması başarısız.");

        double meanHag = sourceCount == 0 ? 0 : sumHag / sourceCount;
        WriteReport(
            options, grid, refinement, outputMinor, report, diagnostics, runToken, audits,
            sourceCount, cNeg, c0030, c0310, c1020, c20p,
            minHag, maxHag, meanHag, hagCache);

        progress?.Report(new HagProgress(100,
            $"v{Version} tamamlandı: baseline/refinement karşılaştırması ve fiziksel bucket audit geçti."));

        return new HagResult(
            output, groundGrid, hagCache, negative, h0030, h0310, h1020, h20p, report,
            sourceCount, cNeg, c0030, c0310, c1020, c20p, minHag, maxHag, meanHag);
    }

    private static BucketAudit AuditBucket(string path, GroundGridResult grid, string name, Func<double, bool> predicate, CancellationToken ct)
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
            if (!predicate(hag)) violations++;
            count++;
        }, null, 0, 0, "audit", ct);

        if (count == 0) minHag = maxHag = minAbove = maxAbove = double.NaN;
        return new BucketAudit(name, count, violations, minHag, maxHag, minAbove, maxAbove);
    }

    private static void ValidateOutput(string path, LasHeaderInfo sourceHeader, byte outputMinor, ulong expectedCount)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Beklenen HAG LAS oluşmadı.", path);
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

    private static void ValidateOptions(HagOptions o)
    {
        if (!File.Exists(o.SourceFile)) throw new FileNotFoundException("Kaynak LAS bulunamadı.", o.SourceFile);
        if (o.CellSize <= 0) throw new ArgumentOutOfRangeException(nameof(o.CellSize));
        if (o.HistogramBin <= 0 || o.HistogramBin > 0.25) throw new ArgumentOutOfRangeException(nameof(o.HistogramBin));
        if (o.StableWindow < o.HistogramBin) throw new ArgumentOutOfRangeException(nameof(o.StableWindow));
        if (o.SearchDepth <= 0) throw new ArgumentOutOfRangeException(nameof(o.SearchDepth));
        if (o.MinStablePoints < 1) throw new ArgumentOutOfRangeException(nameof(o.MinStablePoints));
    }

    private static void WriteReport(
        HagOptions o,
        GroundGridResult g,
        GroundRefinementResult r,
        byte outputMinor,
        string path,
        string diagnosticsPath,
        string runToken,
        IReadOnlyList<BucketAudit> audits,
        ulong source, ulong neg, ulong c0030, ulong c0310, ulong c1020, ulong c20p,
        double minHag, double maxHag, double meanHag,
        string hagCache)
    {
        static string Pct(ulong n, ulong d) => d == 0 ? "0.000" : (100.0 * n / d).ToString("0.000", CultureInfo.InvariantCulture);
        static string F(double v) => double.IsNaN(v) ? "n/a" : v.ToString("0.###", CultureInfo.InvariantCulture);
        var h = g.SourceHeader;
        var inv = CultureInfo.InvariantCulture;
        long tallCells = g.Cells.Values.LongCount(c => c.MaxZ - c.MinZ >= 2.0);
        long tallCellsWithLowAndHigh = g.Cells.Values.LongCount(c => c.MaxZ - c.MinZ >= 2.0 && c.Hag000030Count > 0 && c.Hag200PlusCount > 0);

        var sb = new StringBuilder();
        sb.AppendLine("BricsCAD HAG Tools v0.4.3 Pure LAS - ADAPTIVE GROUND COMPARISON REPORT");
        sb.AppendLine("=======================================================================");
        sb.AppendLine($"Run token: {runToken}");
        sb.AppendLine($"Kaynak: {o.SourceFile}");
        sb.AppendLine($"Algılanan kaynak LAS: 1.{h.VersionMinor} / PF{h.PointFormat}");
        sb.AppendLine($"Gerçek çıktı LAS: 1.{outputMinor}");
        sb.AppendLine();

        sb.AppendLine("GROUND MODEL - INDEPENDENT 1 m CELLS");
        sb.AppendLine($"Cell Size: {o.CellSize.ToString("0.###", inv)} m");
        sb.AppendLine($"Occupied cells: {g.Cells.Count:N0}");
        sb.AppendLine($"Grid Extent: {g.Columns:N0} × {g.Rows:N0}");
        sb.AppendLine($"Histogram Bin: {o.HistogramBin.ToString("0.###", inv)} m");
        sb.AppendLine($"Stable Window: {o.StableWindow.ToString("0.###", inv)} m");
        sb.AppendLine($"Progressive Search Block Depth: {g.SearchBlockDepth.ToString("0.###", inv)} m");
        sb.AppendLine($"Normal Minimum Stable Points: {o.MinStablePoints}");
        sb.AppendLine("No neighbour cell, no smoothing, no bilinear interpolation, no majority-Z selection.");
        sb.AppendLine();

        sb.AppendLine("V0.4.2 BASELINE -> V0.4.3 REFINEMENT");
        sb.AppendLine($"Cells reviewed because baseline GroundZ-MinZ >0.30 m: {r.ReviewedCellCount:N0}");
        sb.AppendLine($"Adaptive compact low-Z candidate cells: {r.AdaptiveCandidateCellCount:N0}");
        sb.AppendLine($"Adaptive rescues (baseline 0.30-1.00 m): {r.AdaptiveRescueCellCount:N0}");
        sb.AppendLine($"Strict two-scale candidate cells: {r.StrictCandidateCellCount:N0}");
        sb.AppendLine($"Baseline cells >1.00 m flagged suspicious: {r.SuspiciousAboveOneMeterCount:N0}");
        sb.AppendLine($"Strict rescues (>1.00 m): {r.StrictRescueCellCount:N0}");
        sb.AppendLine($"Suspicious >1.00 m cells left unchanged (insufficient lower evidence): {r.SuspiciousUnresolvedCount:N0}");
        sb.AppendLine($"Baseline GroundZ-MinZ mean/max: {r.BaselineMeanGroundMinusMin:0.###} / {r.BaselineMaxGroundMinusMin:0.###} m");
        sb.AppendLine($"Final GroundZ-MinZ mean/max: {r.FinalMeanGroundMinusMin:0.###} / {r.FinalMaxGroundMinusMin:0.###} m");
        sb.AppendLine($"Baseline cells >0.30 / >0.50 / >1.00 m: {r.BaselineAbove030Count:N0} / {r.BaselineAbove050Count:N0} / {r.BaselineAbove100Count:N0}");
        sb.AppendLine($"Final cells >0.30 / >0.50 / >1.00 m: {r.FinalAbove030Count:N0} / {r.FinalAbove050Count:N0} / {r.FinalAbove100Count:N0}");
        sb.AppendLine($"Mean GroundZ lowering across all cells: {r.MeanLoweringAllCells:0.###} m");
        sb.AppendLine($"Mean / max lowering among changed cells: {r.MeanLoweringChangedCells:0.###} / {r.MaxLowering:0.###} m");
        sb.AppendLine($"Fallback MinZ cells: {g.FallbackCellCount:N0} ({100.0 * g.FallbackCellCount / Math.Max(1, g.Cells.Count):0.000}%)");
        sb.AppendLine($"Search-stalled MinZ fallback cells: {g.StalledFallbackCellCount:N0} ({100.0 * g.StalledFallbackCellCount / Math.Max(1, g.Cells.Count):0.000}%)");
        sb.AppendLine("FALLBACK INFORMATION:");
        sb.AppendLine("- A fallback means that the cell did not contain enough mutually supporting points to establish a reliable ground cluster.");
        sb.AppendLine("- Only the affected cell uses its own lowest measured Z (MinZ) as GroundZ; resolved cells are not modified.");
        sb.AppendLine("- No neighbour cell, smoothing or interpolation is used. Processing continues and every source point remains in exactly one output bucket.");
        sb.AppendLine("- Search-stalled fallback is reported separately because the progressive Z search could not advance for those cells.");
        sb.AppendLine("- Review rows with UsedFallback=1 and FallbackReason in the cell diagnostics CSV when local ground accuracy is critical.");
        sb.AppendLine($"Tall cells >=2 m: {tallCells:N0}; both 0-0.30 and 2.00+: {tallCellsWithLowAndHigh:N0}");
        sb.AppendLine($"Cell diagnostics: {diagnosticsPath}");
        sb.AppendLine();

        sb.AppendLine("REFINEMENT RULES");
        sb.AppendLine("1) Baseline v0.4.2 GroundZ is computed first and preserved for comparison.");
        sb.AppendLine("2) If GroundZ-MinZ is 0.30-1.00 m, the lower region is rechecked with compact adaptive support: >=3 points in normal cells, >=2 in very sparse cells.");
        sb.AppendLine("3) If GroundZ-MinZ is >1.00 m, it is suspicious and may be lowered only by stricter evidence: >=3 points in the core 0.08 m window AND either >=4 in the core or >=5 in an extended ~0.20 m window.");
        sb.AppendLine("4) If strict evidence is absent, the >1 m baseline GroundZ is not forcibly changed; it remains explicitly countable as unresolved.");
        sb.AppendLine("5) Final HAG(point) = point.Z - FinalGroundZ(point's own 1 m cell).");
        sb.AppendLine();

        sb.AppendLine("HAG STATS");
        sb.AppendLine($"Minimum: {minHag.ToString("0.###", inv)} m");
        sb.AppendLine($"Maximum: {maxHag.ToString("0.###", inv)} m");
        sb.AppendLine($"Mean: {meanHag.ToString("0.###", inv)} m");
        sb.AppendLine($"Cache: {hagCache}");
        sb.AppendLine();

        sb.AppendLine("POINT COUNT VALIDATION");
        sb.AppendLine($"Source: {source:N0}");
        sb.AppendLine($"Negative: {neg:N0} ({Pct(neg, source)}%)");
        sb.AppendLine($"0.00-0.30: {c0030:N0} ({Pct(c0030, source)}%)");
        sb.AppendLine($"0.30-1.00: {c0310:N0} ({Pct(c0310, source)}%)");
        sb.AppendLine($"1.00-2.00: {c1020:N0} ({Pct(c1020, source)}%)");
        sb.AppendLine($"2.00+: {c20p:N0} ({Pct(c20p, source)}%)");
        sb.AppendLine($"Buckets total: {neg + c0030 + c0310 + c1020 + c20p:N0}");
        sb.AppendLine();

        sb.AppendLine("PHYSICAL OUTPUT RE-READ AUDIT");
        foreach (var a in audits)
            sb.AppendLine($"{a.Name}: count={a.PointCount:N0}, violations={a.ViolationCount:N0}, HAG={F(a.MinHag)}..{F(a.MaxHag)} m, Z-RawMinZ={F(a.MinAboveCellMin)}..{F(a.MaxAboveCellMin)} m");
        sb.AppendLine();

        sb.AppendLine("DATA PRESERVATION");
        sb.AppendLine("- Source point record bytes are copied unchanged to exactly one HAG bucket.");
        sb.AppendLine($"- Point Format {h.PointFormat} and record length {h.PointRecordLength} remain unchanged.");
        sb.AppendLine("- LAS version compatibility and trailing-data checks remain enabled.");
        sb.AppendLine("- PDAL/GDAL is not used.");
        sb.AppendLine();

        bool ok = source == neg + c0030 + c0310 + c1020 + c20p && audits.All(a => a.ViolationCount == 0);
        sb.AppendLine(ok
            ? "STATUS: OK - v0.4.3 refinement completed and every output point passed its final HAG-band re-read test."
            : "STATUS: ERROR - HAG partition/audit failed.");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
