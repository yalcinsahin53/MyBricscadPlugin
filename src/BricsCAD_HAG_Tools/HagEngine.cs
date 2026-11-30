using System.Globalization;
using System.Text;

namespace BricsCadHag;

public sealed record HagOptions(
    string SourceFile,
    double CellSize,
    double HistogramBin,
    double StableWindow,
    double SearchDepth,
    int MinStablePoints,
    LasReadVersionPreference ReadVersion,
    LasWriteVersionPreference WriteVersion
);

public sealed record HagProgress(int Percent, string Message);

public sealed record HagResult(
    string OutputFolder,
    string GroundGridFile,
    string HagCacheFile,
    string NegativeFile,
    string Hag000030,
    string Hag030100,
    string Hag100200,
    string Hag200Plus,
    string ReportFile,
    ulong SourcePointCount,
    ulong NegativeCount,
    ulong Count000030,
    ulong Count030100,
    ulong Count100200,
    ulong Count200Plus,
    double MinHag,
    double MaxHag,
    double MeanHag
);

internal sealed record BucketAudit(
    string Name,
    ulong PointCount,
    ulong ViolationCount,
    double MinHag,
    double MaxHag,
    double MinAboveCellMin,
    double MaxAboveCellMin
);

public static class HagEngine
{
    private const string Version = "0.4.2";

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
                "HAG Tools v0.4.2 Pure LAS motoru yalnız sıkıştırılmamış .LAS dosyası kabul eder. " +
                "Point record'ları byte-byte kopyalanarak RGB, intensity, GPS time, return, classification, extra bytes ve diğer alanlar korunur."
            );
        }

        LasVersionPolicy.ValidateReadPreference(sourceHeader, LasReadVersionPreference.Auto);
        byte outputMinor = LasVersionPolicy.ResolveOutputMinor(sourceHeader, options.WriteVersion);
        LasVersionPolicy.ValidateOutputCompatibility(sourceHeader, outputMinor);

        string runToken = DateTime.Now.ToString("yyyyMMdd_HHmmssfff", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..6];
        string sourceDir = Path.GetDirectoryName(source) ?? Environment.CurrentDirectory;
        string baseName = Path.GetFileNameWithoutExtension(source);
        string outputVersionTag = $"LAS1{outputMinor}";
        string output = Path.Combine(sourceDir, baseName + $"_HAG_OUTPUT_V042_{outputVersionTag}_{runToken}");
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
        string report = Path.Combine(output, "HAG_REPORT_V042_" + runToken + ".txt");

        progress?.Report(new HagProgress(2,
            $"Kaynak otomatik algılandı: LAS 1.{sourceHeader.VersionMinor} / PF{sourceHeader.PointFormat}. " +
            $"Çıktı LAS 1.{outputMinor}. Her 1×1 m hücrede en düşük tutarlı Z kümesi aranıyor..."));

        GroundGridResult grid = GroundGridBuilder.Build(options, source, sourceHeader, progress, cancellationToken);

        long expectedCols = checked((long)Math.Floor(sourceHeader.MaxX / options.CellSize) - (long)Math.Floor(sourceHeader.MinX / options.CellSize) + 1);
        long expectedRows = checked((long)Math.Floor(sourceHeader.MaxY / options.CellSize) - (long)Math.Floor(sourceHeader.MinY / options.CellSize) + 1);
        if (Math.Abs(grid.Columns - expectedCols) > 1 || Math.Abs(grid.Rows - expectedRows) > 1)
        {
            throw new InvalidOperationException(
                $"GroundGrid geometri doğrulaması başarısız. Beklenen={expectedCols}×{expectedRows}, Gerçek={grid.Columns}×{grid.Rows}."
            );
        }

        GroundGridBuilder.WriteAsciiRaster(grid, groundGrid);

        progress?.Report(new HagProgress(38,
            $"HAG = Z - aynı 1×1 m hücrenin GroundZ değeri hesaplanıyor; kayıtlar LAS 1.{outputMinor} bantlarına dağıtılıyor..."));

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
        cache.Write(4); // v0.4.2: progressive lowest-stable-cluster GroundZ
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
                    throw new InvalidOperationException($"Point #{index:N0} için GroundGrid hücresi bulunamadı: X={point.X:R}, Y={point.Y:R}");

                // Tek HAG tanımı: nokta yalnız kendi 1×1 m hücresinin GroundZ'sini kullanır.
                double hag = point.Z - cell.GroundZ;
                if (!double.IsFinite(hag))
                    throw new InvalidOperationException($"Point #{index:N0} için HAG sonlu değil: Z={point.Z:R}, GroundZ={cell.GroundZ:R}");

                cache.Write((float)hag);

                if (hag < minHag) minHag = hag;
                if (hag > maxHag) maxHag = hag;
                sumHag += hag;

                // Birbirini dışlayan bantlar: her kaynak record tam olarak bir writer'a gider.
                if (hag < 0.0)
                {
                    wNeg.WriteRecord(buffer, offset, point);
                    cNeg++;
                    cell.NegativeCount++;
                }
                else if (hag < 0.30)
                {
                    w0030.WriteRecord(buffer, offset, point);
                    c0030++;
                    cell.Hag000030Count++;
                }
                else if (hag < 1.00)
                {
                    w0310.WriteRecord(buffer, offset, point);
                    c0310++;
                    cell.Hag030100Count++;
                }
                else if (hag < 2.00)
                {
                    w1020.WriteRecord(buffer, offset, point);
                    c1020++;
                    cell.Hag100200Count++;
                }
                else
                {
                    w20p.WriteRecord(buffer, offset, point);
                    c20p++;
                    cell.Hag200PlusCount++;
                }
            },
            progress,
            38,
            40,
            $"Bağımsız hücre HAG + LAS 1.{outputMinor} export",
            cancellationToken
        );

        wNeg.Close();
        w0030.Close();
        w0310.Close();
        w1020.Close();
        w20p.Close();
        cache.Flush();

        GroundGridBuilder.WriteDiagnosticsCsv(grid, diagnostics);

        ulong sourceCount = sourceHeader.PointCount;
        ulong bucketTotal = checked(cNeg + c0030 + c0310 + c1020 + c20p);
        if (bucketTotal != sourceCount)
        {
            throw new InvalidOperationException(
                "HAG sınıf bütünlük kontrolü başarısız.\n" +
                $"Kaynak={sourceCount:N0}\nNegative={cNeg:N0}\n0-0.30={c0030:N0}\n0.30-1.00={c0310:N0}\n1.00-2.00={c1020:N0}\n2.00+={c20p:N0}\nToplam={bucketTotal:N0}"
            );
        }

        progress?.Report(new HagProgress(80, "LAS header, point count ve byte uzunluğu doğrulanıyor..."));
        ValidateOutput(negative, sourceHeader, outputMinor, cNeg);
        ValidateOutput(h0030, sourceHeader, outputMinor, c0030);
        ValidateOutput(h0310, sourceHeader, outputMinor, c0310);
        ValidateOutput(h1020, sourceHeader, outputMinor, c1020);
        ValidateOutput(h20p, sourceHeader, outputMinor, c20p);

        progress?.Report(new HagProgress(85,
            "Beş çıktı LAS yeniden açılıyor; XYZ'den HAG tekrar hesaplanıp gerçek bant üyeliği denetleniyor..."));

        var audits = new List<BucketAudit>
        {
            AuditBucket(negative, grid, "NEGATIVE", h => h < 0.0, cancellationToken),
            AuditBucket(h0030, grid, "0.00-0.30", h => h >= 0.0 && h < 0.30, cancellationToken),
            AuditBucket(h0310, grid, "0.30-1.00", h => h >= 0.30 && h < 1.00, cancellationToken),
            AuditBucket(h1020, grid, "1.00-2.00", h => h >= 1.00 && h < 2.00, cancellationToken),
            AuditBucket(h20p, grid, "2.00+", h => h >= 2.00, cancellationToken)
        };

        foreach (var audit in audits)
        {
            if (audit.ViolationCount != 0)
            {
                throw new InvalidOperationException(
                    $"HAG BUCKET VALIDATION FAILED: {audit.Name}. " +
                    $"{audit.PointCount:N0} noktanın {audit.ViolationCount:N0} adedi yanlış HAG bandında. " +
                    "Çıktı güvenilir kabul edilmedi."
                );
            }
        }

        if (sourceCount > (ulong)((long.MaxValue - 64L) / sizeof(float)))
            throw new NotSupportedException("Kaynak point count HAG sidecar dosya boyutu için Int64 sınırını aşıyor.");

        long expectedCacheBytes = checked(64L + (long)sourceCount * sizeof(float));
        if (new FileInfo(hagCache).Length != expectedCacheBytes)
        {
            throw new InvalidOperationException(
                $"HAG cache boyutu doğrulaması başarısız. Beklenen={expectedCacheBytes:N0}, Gerçek={new FileInfo(hagCache).Length:N0}."
            );
        }

        double meanHag = sourceCount == 0 ? 0 : sumHag / sourceCount;
        WriteReport(
            options, grid, outputMinor, report, diagnostics, runToken, audits,
            sourceCount, cNeg, c0030, c0310, c1020, c20p,
            minHag, maxHag, meanHag, hagCache
        );

        progress?.Report(new HagProgress(100,
            $"v{Version} tamamlandı: bağımsız 1×1 m en düşük tutarlı GroundZ + fiziksel HAG bucket audit geçti."));

        return new HagResult(
            output, groundGrid, hagCache, negative, h0030, h0310, h1020, h20p, report,
            sourceCount, cNeg, c0030, c0310, c1020, c20p, minHag, maxHag, meanHag
        );
    }

    private static BucketAudit AuditBucket(
        string path,
        GroundGridResult grid,
        string name,
        Func<double, bool> predicate,
        CancellationToken ct)
    {
        var header = LasRawReader.ReadHeader(path, allowZeroPoints: true);
        ulong count = 0;
        ulong violations = 0;
        double minHag = double.PositiveInfinity;
        double maxHag = double.NegativeInfinity;
        double minAbove = double.PositiveInfinity;
        double maxAbove = double.NegativeInfinity;

        LasRawReader.ScanXyz(
            path,
            header,
            (point, _) =>
            {
                ct.ThrowIfCancellationRequested();
                var key = GroundGridBuilder.Key(point.X, point.Y, grid.CellSize);
                if (!grid.Cells.TryGetValue(key, out var cell))
                    throw new InvalidOperationException($"Audit sırasında GroundGrid hücresi bulunamadı: X={point.X:R}, Y={point.Y:R}");

                double hag = point.Z - cell.GroundZ;
                double aboveMin = point.Z - cell.MinZ;
                if (hag < minHag) minHag = hag;
                if (hag > maxHag) maxHag = hag;
                if (aboveMin < minAbove) minAbove = aboveMin;
                if (aboveMin > maxAbove) maxAbove = aboveMin;
                if (!predicate(hag)) violations++;
                count++;
            },
            progress: null,
            progressStart: 0,
            progressSpan: 0,
            progressLabel: "audit",
            ct
        );

        if (count == 0)
        {
            minHag = double.NaN;
            maxHag = double.NaN;
            minAbove = double.NaN;
            maxAbove = double.NaN;
        }

        return new BucketAudit(name, count, violations, minHag, maxHag, minAbove, maxAbove);
    }

    private static void ValidateOutput(string path, LasHeaderInfo sourceHeader, byte outputMinor, ulong expectedCount)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Beklenen sınıf LAS dosyası oluşmadı.", path);

        var h = LasRawReader.ReadHeader(path, allowZeroPoints: true);
        if (h.PointCount != expectedCount)
            throw new InvalidOperationException($"{Path.GetFileName(path)} point count uyumsuz. Beklenen={expectedCount:N0}, Header={h.PointCount:N0}");

        if (h.VersionMajor != 1 || h.VersionMinor != outputMinor)
            throw new InvalidOperationException($"{Path.GetFileName(path)} LAS sürümü hatalı. Beklenen=1.{outputMinor}, Gerçek={h.VersionMajor}.{h.VersionMinor}");

        if (h.PointRecordLength != sourceHeader.PointRecordLength || h.PointFormat != sourceHeader.PointFormat)
            throw new InvalidOperationException($"{Path.GetFileName(path)} point format/record length kaynakla uyuşmuyor.");

        long expectedPointBytes = checked((long)expectedCount * sourceHeader.PointRecordLength);
        long expectedLength = checked((long)h.OffsetToPointData + expectedPointBytes + sourceHeader.TailLength);
        long actualLength = new FileInfo(path).Length;
        if (actualLength != expectedLength)
        {
            throw new InvalidOperationException(
                $"{Path.GetFileName(path)} byte uzunluğu uyumsuz. Beklenen={expectedLength:N0}, Gerçek={actualLength:N0}."
            );
        }

        if (h.TailLength != sourceHeader.TailLength)
            throw new InvalidOperationException($"{Path.GetFileName(path)} trailing waveform/EVLR byte uzunluğu kaynakla uyuşmuyor.");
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
        byte outputMinor,
        string path,
        string diagnosticsPath,
        string runToken,
        IReadOnlyList<BucketAudit> audits,
        ulong source,
        ulong neg,
        ulong c0030,
        ulong c0310,
        ulong c1020,
        ulong c20p,
        double minHag,
        double maxHag,
        double meanHag,
        string hagCache)
    {
        static string Pct(ulong n, ulong d) => d == 0 ? "0.000" : (100.0 * n / d).ToString("0.000", CultureInfo.InvariantCulture);
        static string F(double v) => double.IsNaN(v) ? "n/a" : v.ToString("0.###", CultureInfo.InvariantCulture);
        var h = g.SourceHeader;
        var inv = CultureInfo.InvariantCulture;

        double maxGroundMinusMin = g.Cells.Values.Max(c => c.GroundZ - c.MinZ);
        double meanGroundMinusMin = g.Cells.Values.Average(c => c.GroundZ - c.MinZ);
        long groundAbove030 = g.Cells.Values.LongCount(c => c.GroundZ - c.MinZ > 0.30);
        long groundAbove100 = g.Cells.Values.LongCount(c => c.GroundZ - c.MinZ > 1.00);
        long tallCells = g.Cells.Values.LongCount(c => c.MaxZ - c.MinZ >= 2.0);
        long tallCellsWithLowAndHigh = g.Cells.Values.LongCount(c =>
            c.MaxZ - c.MinZ >= 2.0 && c.Hag000030Count > 0 && c.Hag200PlusCount > 0);

        var sb = new StringBuilder();
        sb.AppendLine("BricsCAD HAG Tools v0.4.2 Pure LAS - LOWEST STABLE CELL REPORT");
        sb.AppendLine("================================================================");
        sb.AppendLine($"Run token: {runToken}");
        sb.AppendLine($"Kaynak: {o.SourceFile}");
        sb.AppendLine("Kaynak LAS sürümü: header'dan otomatik");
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
        sb.AppendLine($"Minimum Stable Points: {o.MinStablePoints}");
        sb.AppendLine("Ground rule: start at Cell.MinZ, reject unsupported low blocks, continue upward in the SAME cell until the first supported low-Z cluster is found.");
        sb.AppendLine("No majority-Z selection, no neighbour cell, no smoothing, no bilinear interpolation.");
        sb.AppendLine($"Cells resolved after first search block: {g.CellsResolvedAfterFirstBlock:N0}");
        sb.AppendLine($"Rejected lower search blocks: {g.RejectedSearchBlockCount:N0}");
        sb.AppendLine($"Maximum search passes in a cell: {g.MaxSearchPasses:N0}");
        sb.AppendLine($"Fallback MinZ cells (no stable cluster anywhere): {g.FallbackCellCount:N0} ({100.0 * g.FallbackCellCount / Math.Max(1, g.Cells.Count):0.000}%)");
        sb.AppendLine($"GroundZ-MinZ mean/max: {meanGroundMinusMin:0.###} / {maxGroundMinusMin:0.###} m");
        sb.AppendLine($"Cells where stable GroundZ is >0.30 m above raw MinZ: {groundAbove030:N0}");
        sb.AppendLine($"Cells where stable GroundZ is >1.00 m above raw MinZ: {groundAbove100:N0}");
        sb.AppendLine($"Cells with vertical span >=2 m: {tallCells:N0}");
        sb.AppendLine($"Tall cells containing both 0-0.30 and 2.00+ points: {tallCellsWithLowAndHigh:N0}");
        sb.AppendLine("A tall cell may correctly contain ground points in 0-0.30 and tree/building points in 2.00+; these are different source points in the same XY cell.");
        sb.AppendLine($"Cell diagnostics: {diagnosticsPath}");
        sb.AppendLine();

        sb.AppendLine("HAG DEFINITION");
        sb.AppendLine("HAG(point) = point.Z - GroundZ(point's own 1 m cell)");
        sb.AppendLine("GroundZ may be well above raw MinZ when one or more unsupported low outliers were rejected.");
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
        {
            sb.AppendLine(
                $"{a.Name}: count={a.PointCount:N0}, violations={a.ViolationCount:N0}, " +
                $"HAG={F(a.MinHag)}..{F(a.MaxHag)} m, Z-RawMinZ={F(a.MinAboveCellMin)}..{F(a.MaxAboveCellMin)} m"
            );
        }
        sb.AppendLine();

        sb.AppendLine("DATA PRESERVATION");
        sb.AppendLine("- Source point record bytes are copied unchanged to exactly one HAG bucket.");
        sb.AppendLine($"- Point Format {h.PointFormat} and record length {h.PointRecordLength} remain unchanged.");
        sb.AppendLine("- LAS output version compatibility checks remain enabled.");
        sb.AppendLine("- VLR / supported trailing waveform-EVLR data are preserved by the PureLAS writer.");
        sb.AppendLine("- PDAL/GDAL is not used.");
        sb.AppendLine();

        bool ok = source == neg + c0030 + c0310 + c1020 + c20p && audits.All(a => a.ViolationCount == 0);
        sb.AppendLine(ok
            ? "STATUS: OK - source points were partitioned once, output LAS files were reopened, and every point passed its HAG-band test."
            : "STATUS: ERROR - HAG partition/audit failed."
        );

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
