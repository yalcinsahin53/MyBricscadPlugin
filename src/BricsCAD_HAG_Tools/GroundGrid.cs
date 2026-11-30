using System.Globalization;

namespace BricsCadHag;

internal readonly record struct CellKey(long X, long Y);

internal sealed class CellInfo
{
    public required int Index { get; init; }
    public double MinZ { get; set; }
    public double MaxZ { get; set; }
    public ulong PointCount { get; set; }

    public double GroundZ { get; set; }
    public bool UsedFallback { get; set; }
    public string FallbackReason { get; set; } = "";
    public int StableSupport { get; set; }
    public bool GroundResolved { get; set; }
    public double SearchBaseZ { get; set; }
    public double NextObservedZ { get; set; } = double.PositiveInfinity;
    public int SearchPasses { get; set; }
    public int RejectedSearchBlocks { get; set; }
    public double GroundClusterStartZ { get; set; }
    public double GroundClusterEndZ { get; set; }

    public ulong NegativeCount { get; set; }
    public ulong Hag000030Count { get; set; }
    public ulong Hag030100Count { get; set; }
    public ulong Hag100200Count { get; set; }
    public ulong Hag200PlusCount { get; set; }
}

internal sealed record GroundGridResult(
    LasHeaderInfo SourceHeader,
    ulong SourcePointCount,
    Dictionary<CellKey, CellInfo> Cells,
    long MinCellX,
    long MaxCellX,
    long MinCellY,
    long MaxCellY,
    int HistogramBins,
    long FallbackCellCount,
    long StalledFallbackCellCount,
    long CellsResolvedAfterFirstBlock,
    long RejectedSearchBlockCount,
    int MaxSearchPasses,
    double CellSize,
    double BinSize,
    double StableWindow,
    double SearchBlockDepth,
    int MinStablePoints
)
{
    public long Columns => MaxCellX - MinCellX + 1;
    public long Rows => MaxCellY - MinCellY + 1;
}

internal static class GroundGridBuilder
{
    private const double Epsilon = 1e-9;
    private const int MaxGlobalSearchPasses = 4096;

    public static GroundGridResult Build(
        HagOptions options,
        string scanLasPath,
        LasHeaderInfo sourceHeader,
        IProgress<HagProgress>? progress,
        CancellationToken cancellationToken,
        bool excludeNoise = false)
    {
        if (!File.Exists(scanLasPath))
            throw new FileNotFoundException("Grid tarama LAS dosyası bulunamadı.", scanLasPath);

        var scanHeader = LasRawReader.ReadHeader(scanLasPath);
        if (scanHeader.IsCompressed)
            throw new InvalidOperationException("Grid tarama dosyası sıkıştırılmamış LAS olmalıdır.");

        if (scanHeader.PointCount != sourceHeader.PointCount)
        {
            throw new InvalidOperationException(
                $"Grid tarama LAS nokta sayısı kaynakla uyuşmuyor. Kaynak={sourceHeader.PointCount:N0}, Scan={scanHeader.PointCount:N0}."
            );
        }

        var cells = new Dictionary<CellKey, CellInfo>(capacity: 131072);
        long minCellX = long.MaxValue;
        long maxCellX = long.MinValue;
        long minCellY = long.MaxValue;
        long maxCellY = long.MinValue;
        long allMinCellX = long.MaxValue, allMaxCellX = long.MinValue;
        long allMinCellY = long.MaxValue, allMaxCellY = long.MinValue;
        int nextIndex = 0;

        progress?.Report(new HagProgress(4, "1×1 m bağımsız hücreler: LAS XYZ MinZ/MaxZ değerleri taranıyor..."));

        LasRawReader.ScanRecords(
            scanLasPath,
            scanHeader,
            (buffer, offset, point, _) =>
            {
                var key = Key(point.X, point.Y, options.CellSize);
                allMinCellX = Math.Min(allMinCellX, key.X);
                allMaxCellX = Math.Max(allMaxCellX, key.X);
                allMinCellY = Math.Min(allMinCellY, key.Y);
                allMaxCellY = Math.Max(allMaxCellY, key.Y);
                if (excludeNoise && LasPointRecord.Classification(buffer, offset, scanHeader.PointFormat) == 7) return;
                if (cells.TryGetValue(key, out var info))
                {
                    if (point.Z < info.MinZ) info.MinZ = point.Z;
                    if (point.Z > info.MaxZ) info.MaxZ = point.Z;
                    info.PointCount++;
                }
                else
                {
                    cells.Add(key, new CellInfo
                    {
                        Index = nextIndex++,
                        MinZ = point.Z,
                        MaxZ = point.Z,
                        PointCount = 1,
                        SearchBaseZ = point.Z
                    });
                }

                if (key.X < minCellX) minCellX = key.X;
                if (key.X > maxCellX) maxCellX = key.X;
                if (key.Y < minCellY) minCellY = key.Y;
                if (key.Y > maxCellY) maxCellY = key.Y;
            },
            progress,
            4,
            13,
            "Grid MinZ/MaxZ",
            cancellationToken
        );

        if (cells.Count == 0)
            throw new InvalidOperationException("Grid hücresi oluşturulamadı.");

        ValidateGridGeometry(sourceHeader, options.CellSize, cells.Count,
            allMinCellX, allMaxCellX, allMinCellY, allMaxCellY, excludeNoise);

        // SearchDepth artık MinZ'den itibaren mutlak arama sınırı değildir.
        // Yalnızca her progressive tarama bloğunun yüksekliğidir. Performans için en az 1 m kullanılır;
        // güvenilir küme bulunmazsa aynı hücre kendi Z dağılımında yukarı doğru devam eder.
        double searchBlockDepth = Math.Max(1.0, options.SearchDepth);
        int coreBins = Math.Max(1, (int)Math.Ceiling(searchBlockDepth / options.HistogramBin));
        int windowBins = Math.Max(1, (int)Math.Ceiling(options.StableWindow / options.HistogramBin));
        int binCount = checked(coreBins + windowBins);

        long histogramLength = (long)cells.Count * binCount;
        if (histogramLength > 300_000_000L)
        {
            throw new InvalidOperationException(
                $"Ground histogramı çok büyük ({histogramLength:N0} sayaç). Grid/histogram ayarlarını gözden geçirin."
            );
        }

        var histogram = new int[checked((int)histogramLength)];

        foreach (var info in cells.Values)
        {
            info.SearchBaseZ = info.MinZ;
            info.NextObservedZ = double.PositiveInfinity;
            info.GroundResolved = false;
        }

        int unresolved = cells.Count;
        int globalPass = 0;
        long rejectedBlocks = 0;
        long fallback = 0;
        long stalledFallback = 0;
        long resolvedAfterFirstBlock = 0;
        int maxSearchPasses = 0;

        while (unresolved > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            globalPass++;
            if (globalPass > MaxGlobalSearchPasses)
            {
                throw new InvalidOperationException(
                    $"Ground araması {MaxGlobalSearchPasses} turu aştı. Çözülmemiş hücre={unresolved:N0}. Veri/Z dağılımını kontrol edin."
                );
            }

            Array.Clear(histogram, 0, histogram.Length);
            foreach (var info in cells.Values)
            {
                if (!info.GroundResolved)
                    info.NextObservedZ = double.PositiveInfinity;
            }

            progress?.Report(new HagProgress(
                Math.Min(34, 18 + globalPass),
                $"Ground arama turu {globalPass}: {unresolved:N0} hücre için en düşük tutarlı Z kümesi aranıyor..."
            ));

            int passProgressStart = Math.Min(34, 18 + globalPass);
            LasRawReader.ScanRecords(
                scanLasPath,
                scanHeader,
                (buffer, offset, point, _) =>
                {
                    if (excludeNoise && LasPointRecord.Classification(buffer, offset, scanHeader.PointFormat) == 7) return;
                    var key = Key(point.X, point.Y, options.CellSize);
                    var info = cells[key];
                    if (info.GroundResolved) return;

                    double baseZ = info.SearchBaseZ;
                    double coreEndZ = baseZ + coreBins * options.HistogramBin;
                    double histogramEndZ = baseZ + binCount * options.HistogramBin;

                    // Bir sonraki turu boş Z aralıklarında 1 m 1 m yürütmek yerine doğrudan
                    // mevcut bloğun üstündeki ilk gözlenen Z değerine sıçratmak için tutulur.
                    if (point.Z >= coreEndZ - Epsilon && point.Z < info.NextObservedZ)
                        info.NextObservedZ = point.Z;

                    double dz = point.Z - baseZ;
                    if (dz < -Epsilon || point.Z > histogramEndZ + Epsilon)
                        return;

                    int bin = (int)Math.Floor(Math.Max(0.0, dz) / options.HistogramBin);
                    if (bin >= binCount) bin = binCount - 1;
                    histogram[info.Index * binCount + bin]++;
                },
                progress,
                passProgressStart,
                1,
                $"Ground arama turu {globalPass}",
                cancellationToken
            );

            int resolvedThisPass = 0;

            foreach (var info in cells.Values)
            {
                if (info.GroundResolved) continue;
                cancellationToken.ThrowIfCancellationRequested();

                info.SearchPasses++;
                if (info.SearchPasses > maxSearchPasses) maxSearchPasses = info.SearchPasses;

                int required = RequiredSupport(info, options.MinStablePoints);
                int offset = info.Index * binCount;

                int selectedStart = -1;
                int selectedEnd = -1;
                int selectedCount = 0;

                // Yalnız core bloğunda başlayan pencereler değerlendirilir. Histogramın sonundaki
                // StableWindow kadar fazlalık, blok sınırını kesen gerçek zemin kümelerinin kaçmaması içindir.
                for (int start = 0; start < coreBins; start++)
                {
                    int end = Math.Min(binCount, start + windowBins);
                    int sum = 0;
                    for (int b = start; b < end; b++)
                        sum += histogram[offset + b];

                    if (sum >= required)
                    {
                        selectedStart = start;
                        selectedEnd = end;
                        selectedCount = sum;
                        break;
                    }
                }

                if (selectedStart >= 0)
                {
                    // İlk (en düşük) güvenilir kümenin alt çeyreği GroundZ yapılır.
                    // Hücredeki çoğunluk/tepe değer aranmaz; sadece aşağıdan bulunan ilk tutarlı yüzey kullanılır.
                    int target = Math.Max(1, (int)Math.Ceiling(selectedCount * 0.25));
                    int cumulative = 0;
                    int chosenBin = selectedStart;
                    for (int b = selectedStart; b < selectedEnd; b++)
                    {
                        cumulative += histogram[offset + b];
                        if (cumulative >= target)
                        {
                            chosenBin = b;
                            break;
                        }
                    }

                    double ground = info.SearchBaseZ + (chosenBin + 0.5) * options.HistogramBin;
                    info.GroundZ = Math.Clamp(ground, info.MinZ, info.MaxZ);
                    info.StableSupport = selectedCount;
                    info.GroundClusterStartZ = info.SearchBaseZ + selectedStart * options.HistogramBin;
                    info.GroundClusterEndZ = info.SearchBaseZ + selectedEnd * options.HistogramBin;
                    info.GroundResolved = true;
                    if (info.SearchPasses > 1) resolvedAfterFirstBlock++;
                    unresolved--;
                    resolvedThisPass++;
                    continue;
                }

                // Bu blokta yeterli destek yok: MinZ'yi otomatik Ground yapmıyoruz.
                // Aynı hücrenin Z dağılımında daha yukarıdaki ilk gözlenen noktaya geçiyoruz.
                info.RejectedSearchBlocks++;
                rejectedBlocks++;

                double currentCoreEnd = info.SearchBaseZ + coreBins * options.HistogramBin;
                if (info.NextObservedZ < double.PositiveInfinity && info.NextObservedZ <= info.MaxZ + Epsilon)
                {
                    double nextBase = Math.Max(currentCoreEnd, info.NextObservedZ);
                    if (nextBase <= info.SearchBaseZ + Epsilon)
                        nextBase = info.SearchBaseZ + searchBlockDepth;
                    info.SearchBaseZ = nextBase;
                    continue;
                }

                // Hücrenin tüm gözlenen Z aralığı tüketildi ve hiçbir stabil küme bulunamadı.
                // Bu yalnız çok seyrek/dağınık hücrelerde mümkündür. Komşu hücre kullanılmaz;
                // en düşük ölçüm MinZ düşük güvenli fallback olarak korunur ve raporda işaretlenir.
                info.GroundZ = info.MinZ;
                info.GroundClusterStartZ = info.MinZ;
                info.GroundClusterEndZ = info.MinZ;
                info.StableSupport = 0;
                info.UsedFallback = true;
                info.FallbackReason = "InsufficientStableSupport";
                info.GroundResolved = true;
                fallback++;
                unresolved--;
                resolvedThisPass++;
            }

            if (resolvedThisPass == 0 && unresolved > 0)
            {
                // Normalde SearchBaseZ her turda ilerler. Arama durumu ilerleyemiyorsa yalnız çözülemeyen
                // hücreler kendi MinZ değeriyle tamamlanır. Başarıyla çözülmüş hiçbir hücre değiştirilmez;
                // komşu hücre, smoothing veya interpolasyon kullanılmaz.
                bool canAdvance = cells.Values.Any(c => !c.GroundResolved && c.SearchBaseZ < c.MaxZ - Epsilon);
                if (!canAdvance)
                {
                    int recoveredThisPass = 0;
                    foreach (var info in cells.Values)
                    {
                        if (info.GroundResolved) continue;

                        info.GroundZ = info.MinZ;
                        info.GroundClusterStartZ = info.MinZ;
                        info.GroundClusterEndZ = info.MinZ;
                        info.StableSupport = 0;
                        info.UsedFallback = true;
                        info.FallbackReason = "SearchStalled_MinZ";
                        info.GroundResolved = true;

                        fallback++;
                        stalledFallback++;
                        unresolved--;
                        recoveredThisPass++;
                    }

                    progress?.Report(new HagProgress(
                        Math.Min(35, 18 + globalPass),
                        $"Bilgi: ground araması ilerleyemeyen {recoveredThisPass:N0} seyrek/dağınık hücre kendi MinZ değeriyle tamamlandı; işlem devam ediyor."
                    ));
                }
            }
        }

        progress?.Report(new HagProgress(36,
            $"GroundZ tamamlandı: {cells.Count:N0} hücre, ilk blok sonrası bulunan={resolvedAfterFirstBlock:N0}, fallback={fallback:N0}, arama-kilidi fallback={stalledFallback:N0}."));

        return new GroundGridResult(
            sourceHeader,
            sourceHeader.PointCount,
            cells,
            minCellX,
            maxCellX,
            minCellY,
            maxCellY,
            binCount,
            fallback,
            stalledFallback,
            resolvedAfterFirstBlock,
            rejectedBlocks,
            maxSearchPasses,
            options.CellSize,
            options.HistogramBin,
            options.StableWindow,
            searchBlockDepth,
            options.MinStablePoints
        );
    }

    private static int RequiredSupport(CellInfo info, int minimumStablePoints)
    {
        int normalRequired = Math.Max(
            minimumStablePoints,
            (int)Math.Ceiling(Math.Min(info.PointCount, 500UL) * 0.01)
        );

        // Seyrek hücrede var olan tüm noktalar aynı düşük-Z penceresinde toplanıyorsa bunu tutarlı kabul edebilmek için
        // eşik toplam nokta sayısını aşmaz. Bu çoğunluk seçimi değildir; yalnız imkânsız bir destek eşiğini önler.
        return (int)Math.Min((ulong)normalRequired, info.PointCount);
    }

    private static void ValidateGridGeometry(
        LasHeaderInfo sourceHeader,
        double cellSize,
        int cellCount,
        long minCellX,
        long maxCellX,
        long minCellY,
        long maxCellY,
        bool excludeNoise)
    {
        long expectedMinX = checked((long)Math.Floor(sourceHeader.MinX / cellSize));
        long expectedMaxX = checked((long)Math.Floor(sourceHeader.MaxX / cellSize));
        long expectedMinY = checked((long)Math.Floor(sourceHeader.MinY / cellSize));
        long expectedMaxY = checked((long)Math.Floor(sourceHeader.MaxY / cellSize));
        long expectedCols = expectedMaxX - expectedMinX + 1;
        long expectedRows = expectedMaxY - expectedMinY + 1;
        long actualCols = maxCellX - minCellX + 1;
        long actualRows = maxCellY - minCellY + 1;

        if (Math.Abs(actualCols - expectedCols) > 1 || Math.Abs(actualRows - expectedRows) > 1)
        {
            throw new InvalidOperationException(
                "GROUND GRID GEOMETRY VALIDATION FAILED.\n" +
                $"Header extent beklenen grid: {expectedCols:N0} × {expectedRows:N0}\n" +
                $"Okunan noktalardan grid: {actualCols:N0} × {actualRows:N0}\n" +
                "XYZ okuma/grid hesabı güvenilir olmadığından HAG üretimi durduruldu."
            );
        }

        double width = sourceHeader.MaxX - sourceHeader.MinX;
        double height = sourceHeader.MaxY - sourceHeader.MinY;
        if (!excludeNoise && (width > cellSize * 2 || height > cellSize * 2) && cellCount <= 1)
        {
            throw new InvalidOperationException(
                $"Kaynak extent {width:0.###} × {height:0.###} m olmasına rağmen yalnız {cellCount} grid hücresi oluştu. " +
                "HAG üretimi güvenlik amacıyla durduruldu."
            );
        }
    }

    public static string WriteAsciiRaster(GroundGridResult grid, string path)
    {
        long colsLong = grid.Columns;
        long rowsLong = grid.Rows;
        long rasterCells = checked(colsLong * rowsLong);

        if (colsLong <= 0 || rowsLong <= 0 || colsLong > int.MaxValue || rowsLong > int.MaxValue)
            throw new InvalidOperationException("Ground raster boyutu geçersiz.");

        if (rasterCells > 25_000_000L)
        {
            throw new InvalidOperationException(
                $"GroundGrid rasterı {colsLong:N0} × {rowsLong:N0} = {rasterCells:N0} hücre. " +
                "Bu extent olağandışı büyük. Olası koordinat outlier'ını kontrol edin."
            );
        }

        int ncols = (int)colsLong;
        int nrows = (int)rowsLong;
        double xll = grid.MinCellX * grid.CellSize;
        double yll = grid.MinCellY * grid.CellSize;
        var inv = CultureInfo.InvariantCulture;

        using var sw = new StreamWriter(path, false, new System.Text.UTF8Encoding(false), bufferSize: 1 << 20);
        sw.WriteLine($"ncols {ncols}");
        sw.WriteLine($"nrows {nrows}");
        sw.WriteLine($"xllcorner {xll.ToString("R", inv)}");
        sw.WriteLine($"yllcorner {yll.ToString("R", inv)}");
        sw.WriteLine($"cellsize {grid.CellSize.ToString("R", inv)}");
        sw.WriteLine("NODATA_value -9999");

        for (long y = grid.MaxCellY; y >= grid.MinCellY; y--)
        {
            var row = new System.Text.StringBuilder(Math.Max(256, ncols * 8));
            for (long x = grid.MinCellX; x <= grid.MaxCellX; x++)
            {
                if (row.Length > 0) row.Append(' ');
                if (grid.Cells.TryGetValue(new CellKey(x, y), out var info))
                    row.Append(info.GroundZ.ToString("0.###", inv));
                else
                    row.Append("-9999");
            }
            sw.WriteLine(row.ToString());
        }

        return path;
    }

    public static string WriteDiagnosticsCsv(GroundGridResult grid, string path)
    {
        var inv = CultureInfo.InvariantCulture;
        using var sw = new StreamWriter(path, false, new System.Text.UTF8Encoding(false), bufferSize: 1 << 20);
        sw.WriteLine("CellX,CellY,PointCount,MinZ,GroundZ,GroundMinusMin,MaxZ,VerticalSpan,UsedFallback,FallbackReason,StableSupport,SearchPasses,RejectedSearchBlocks,GroundClusterStartZ,GroundClusterEndZ,Negative,HAG_000_030,HAG_030_100,HAG_100_200,HAG_200_PLUS");

        foreach (var pair in grid.Cells.OrderBy(p => p.Key.Y).ThenBy(p => p.Key.X))
        {
            var k = pair.Key;
            var c = pair.Value;
            sw.WriteLine(string.Join(',', new[]
            {
                k.X.ToString(inv),
                k.Y.ToString(inv),
                c.PointCount.ToString(inv),
                c.MinZ.ToString("R", inv),
                c.GroundZ.ToString("R", inv),
                (c.GroundZ - c.MinZ).ToString("R", inv),
                c.MaxZ.ToString("R", inv),
                (c.MaxZ - c.MinZ).ToString("R", inv),
                c.UsedFallback ? "1" : "0",
                c.FallbackReason,
                c.StableSupport.ToString(inv),
                c.SearchPasses.ToString(inv),
                c.RejectedSearchBlocks.ToString(inv),
                c.GroundClusterStartZ.ToString("R", inv),
                c.GroundClusterEndZ.ToString("R", inv),
                c.NegativeCount.ToString(inv),
                c.Hag000030Count.ToString(inv),
                c.Hag030100Count.ToString(inv),
                c.Hag100200Count.ToString(inv),
                c.Hag200PlusCount.ToString(inv)
            }));
        }

        return path;
    }

    public static CellKey Key(double x, double y, double cellSize) =>
        new(
            checked((long)Math.Floor(x / cellSize)),
            checked((long)Math.Floor(y / cellSize))
        );
}
