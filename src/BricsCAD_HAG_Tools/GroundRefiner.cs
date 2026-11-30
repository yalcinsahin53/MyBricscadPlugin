namespace BricsCadHag;

internal sealed record GroundRefinementResult(
    long ReviewedCellCount,
    long AdaptiveCandidateCellCount,
    long AdaptiveRescueCellCount,
    long StrictCandidateCellCount,
    long StrictRescueCellCount,
    long SuspiciousAboveOneMeterCount,
    long SuspiciousUnresolvedCount,
    double BaselineMeanGroundMinusMin,
    double BaselineMaxGroundMinusMin,
    long BaselineAbove030Count,
    long BaselineAbove050Count,
    long BaselineAbove100Count,
    double FinalMeanGroundMinusMin,
    double FinalMaxGroundMinusMin,
    long FinalAbove030Count,
    long FinalAbove050Count,
    long FinalAbove100Count,
    double MeanLoweringAllCells,
    double MeanLoweringChangedCells,
    double MaxLowering
);

internal static class GroundRefiner
{
    private const double Epsilon = 1e-9;
    private const double ReviewThreshold = 0.30;
    private const double StrictThreshold = 1.00;
    private const double MinimumUsefulLowering = 0.05;

    private sealed class ReviewCell
    {
        public required CellInfo Cell { get; init; }
        public required int[] Histogram { get; init; }
        public required double BaselineGroundZ { get; init; }
        public int AdaptiveSupport { get; set; }
        public double AdaptiveZ { get; set; } = double.PositiveInfinity;
        public int StrictCoreSupport { get; set; }
        public int StrictExtendedSupport { get; set; }
        public double StrictZ { get; set; } = double.PositiveInfinity;
    }

    public static GroundRefinementResult Refine(
        HagOptions options,
        string scanLasPath,
        LasHeaderInfo sourceHeader,
        GroundGridResult grid,
        IProgress<HagProgress>? progress,
        CancellationToken ct,
        bool excludeNoise = false)
    {
        var reviews = new Dictionary<CellKey, ReviewCell>();
        int stableBins = Math.Max(1, (int)Math.Ceiling(options.StableWindow / options.HistogramBin));
        int extendedBins = Math.Max(stableBins, (int)Math.Ceiling(Math.Max(0.20, options.StableWindow * 2.5) / options.HistogramBin));

        double baselineSum = 0;
        double baselineMax = 0;
        long baseline030 = 0, baseline050 = 0, baseline100 = 0;

        foreach (var pair in grid.Cells)
        {
            var cell = pair.Value;
            double delta = Math.Max(0.0, cell.GroundZ - cell.MinZ);
            baselineSum += delta;
            if (delta > baselineMax) baselineMax = delta;
            if (delta > 0.30) baseline030++;
            if (delta > 0.50) baseline050++;
            if (delta > 1.00) baseline100++;

            if (cell.UsedFallback || delta <= ReviewThreshold + Epsilon)
                continue;

            // Baseline GroundZ'nin hemen üstüne çıkmaya gerek yok; düşük aday araması yalnız baseline'ın altında yapılır.
            int bins = Math.Max(
                stableBins + 1,
                (int)Math.Ceiling(delta / options.HistogramBin) + extendedBins + 1
            );
            reviews[pair.Key] = new ReviewCell
            {
                Cell = cell,
                BaselineGroundZ = cell.GroundZ,
                Histogram = new int[bins]
            };
        }

        progress?.Report(new HagProgress(34,
            $"v0.4.3 ikinci kontrol: {reviews.Count:N0} hücre tek ek LAS taramasında yeniden inceleniyor..."));

        if (reviews.Count > 0)
        {
            var scanHeader = LasRawReader.ReadHeader(scanLasPath);
            if (scanHeader.PointCount != sourceHeader.PointCount)
                throw new InvalidOperationException("Ground refinement taramasında kaynak nokta sayısı değişti.");

            LasRawReader.ScanRecords(
                scanLasPath,
                scanHeader,
                (buffer, offset, point, _) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (excludeNoise && LasPointRecord.Classification(buffer, offset, scanHeader.PointFormat) == 7) return;
                    var key = GroundGridBuilder.Key(point.X, point.Y, options.CellSize);
                    if (!reviews.TryGetValue(key, out var review)) return;

                    double dz = point.Z - review.Cell.MinZ;
                    if (dz < -Epsilon) return;
                    if (point.Z >= review.BaselineGroundZ + Math.Max(0.20, options.StableWindow * 2.5) + Epsilon) return;

                    int bin = (int)Math.Floor(Math.Max(0.0, dz) / options.HistogramBin);
                    if ((uint)bin < (uint)review.Histogram.Length)
                        review.Histogram[bin]++;
                },
                progress,
                34,
                2,
                "Adaptive/strict düşük-Z kontrolü",
                ct
            );
        }

        long adaptiveCandidates = 0;
        long adaptiveRescues = 0;
        long strictCandidates = 0;
        long strictRescues = 0;
        long suspiciousAboveOne = 0;
        long suspiciousUnresolved = 0;
        double totalLowering = 0;
        double changedLowering = 0;
        double maxLowering = 0;
        long changedCells = 0;

        foreach (var review in reviews.Values)
        {
            ct.ThrowIfCancellationRequested();
            var cell = review.Cell;
            double baselineDelta = review.BaselineGroundZ - cell.MinZ;
            int normalRequired = RequiredSupport(cell, options.MinStablePoints);
            int adaptiveRequired = AdaptiveRequiredSupport(cell, normalRequired);

            FindAdaptiveCandidate(review, stableBins, adaptiveRequired, options.HistogramBin);
            if (double.IsFinite(review.AdaptiveZ)) adaptiveCandidates++;

            FindStrictCandidate(review, stableBins, extendedBins, normalRequired, options.HistogramBin);
            if (double.IsFinite(review.StrictZ)) strictCandidates++;

            if (baselineDelta > StrictThreshold + Epsilon)
            {
                suspiciousAboveOne++;

                // Deneme 3: >1 m sıçramada yalnız sıkı iki-ölçekli alt yüzey kabul edilir.
                if (double.IsFinite(review.StrictZ) && review.StrictZ + MinimumUsefulLowering < review.BaselineGroundZ)
                {
                    ApplyGround(cell, review.StrictZ, review.StrictCoreSupport, options.StableWindow);
                    strictRescues++;
                }
                else
                {
                    // Yetersiz kanıt varsa zorla aşağı çekmiyoruz; raporda şüpheli bırakıyoruz.
                    suspiciousUnresolved++;
                }
            }
            else
            {
                // Deneme 1+2: 0.30-1.00 m aralığında normal 5 yerine yoğun hücrede 3,
                // çok seyrek hücrede 2 noktalık kompakt en düşük yüzey ikinci kez değerlendirilir.
                if (double.IsFinite(review.AdaptiveZ) && review.AdaptiveZ + MinimumUsefulLowering < review.BaselineGroundZ)
                {
                    ApplyGround(cell, review.AdaptiveZ, review.AdaptiveSupport, options.StableWindow);
                    adaptiveRescues++;
                }
            }

            double lowering = Math.Max(0.0, review.BaselineGroundZ - cell.GroundZ);
            totalLowering += lowering;
            if (lowering > Epsilon)
            {
                changedCells++;
                changedLowering += lowering;
                if (lowering > maxLowering) maxLowering = lowering;
            }
        }

        double finalSum = 0;
        double finalMax = 0;
        long final030 = 0, final050 = 0, final100 = 0;
        foreach (var cell in grid.Cells.Values)
        {
            double delta = Math.Max(0.0, cell.GroundZ - cell.MinZ);
            finalSum += delta;
            if (delta > finalMax) finalMax = delta;
            if (delta > 0.30) final030++;
            if (delta > 0.50) final050++;
            if (delta > 1.00) final100++;
        }

        int cellCount = Math.Max(1, grid.Cells.Count);
        return new GroundRefinementResult(
            reviews.Count,
            adaptiveCandidates,
            adaptiveRescues,
            strictCandidates,
            strictRescues,
            suspiciousAboveOne,
            suspiciousUnresolved,
            baselineSum / cellCount,
            baselineMax,
            baseline030,
            baseline050,
            baseline100,
            finalSum / cellCount,
            finalMax,
            final030,
            final050,
            final100,
            totalLowering / cellCount,
            changedCells == 0 ? 0 : changedLowering / changedCells,
            maxLowering
        );
    }

    private static void FindAdaptiveCandidate(ReviewCell review, int stableBins, int required, double binSize)
    {
        if (required <= 0) return;
        int baselineLastBin = Math.Min(
            review.Histogram.Length - 1,
            Math.Max(0, (int)Math.Floor((review.BaselineGroundZ - review.Cell.MinZ) / binSize))
        );

        for (int start = 0; start <= baselineLastBin; start++)
        {
            int end = Math.Min(review.Histogram.Length, start + stableBins);
            int sum = Sum(review.Histogram, start, end);
            if (sum < required) continue;

            review.AdaptiveZ = QuantileGround(review.Cell.MinZ, review.Histogram, start, end, sum, binSize);
            review.AdaptiveSupport = sum;
            return;
        }
    }

    private static void FindStrictCandidate(ReviewCell review, int stableBins, int extendedBins, int normalRequired, double binSize)
    {
        if (review.Cell.PointCount < 3) return;
        int coreRequired = Math.Min(normalRequired, 3);
        int extendedRequired = (int)Math.Min(review.Cell.PointCount, (ulong)Math.Max(5, coreRequired + 1));
        int strongCoreRequired = Math.Min(normalRequired, 4);
        int baselineLastBin = Math.Min(
            review.Histogram.Length - 1,
            Math.Max(0, (int)Math.Floor((review.BaselineGroundZ - review.Cell.MinZ) / binSize))
        );

        for (int start = 0; start <= baselineLastBin; start++)
        {
            int coreEnd = Math.Min(review.Histogram.Length, start + stableBins);
            int core = Sum(review.Histogram, start, coreEnd);
            if (core < coreRequired) continue;

            int extEnd = Math.Min(review.Histogram.Length, start + extendedBins);
            int extended = Sum(review.Histogram, start, extEnd);
            bool strongCore = core >= strongCoreRequired;
            bool twoScale = extended >= extendedRequired;
            if (!strongCore && !twoScale) continue;

            review.StrictZ = QuantileGround(review.Cell.MinZ, review.Histogram, start, coreEnd, core, binSize);
            review.StrictCoreSupport = core;
            review.StrictExtendedSupport = extended;
            return;
        }
    }

    private static int RequiredSupport(CellInfo cell, int minimumStablePoints)
    {
        int normal = Math.Max(
            minimumStablePoints,
            (int)Math.Ceiling(Math.Min(cell.PointCount, 500UL) * 0.01)
        );
        return (int)Math.Min((ulong)normal, cell.PointCount);
    }

    private static int AdaptiveRequiredSupport(CellInfo cell, int normalRequired)
    {
        if (cell.PointCount < 2) return normalRequired;
        int adaptive = cell.PointCount <= 10 ? 2 : 3;
        return Math.Min(normalRequired, adaptive);
    }

    private static int Sum(int[] histogram, int start, int end)
    {
        int sum = 0;
        for (int i = start; i < end; i++) sum += histogram[i];
        return sum;
    }

    private static double QuantileGround(double minZ, int[] histogram, int start, int end, int count, double binSize)
    {
        int target = Math.Max(1, (int)Math.Ceiling(count * 0.25));
        int cumulative = 0;
        int chosen = start;
        for (int i = start; i < end; i++)
        {
            cumulative += histogram[i];
            if (cumulative >= target)
            {
                chosen = i;
                break;
            }
        }
        return minZ + (chosen + 0.5) * binSize;
    }

    private static void ApplyGround(CellInfo cell, double groundZ, int support, double stableWindow)
    {
        cell.GroundZ = Math.Clamp(groundZ, cell.MinZ, cell.MaxZ);
        cell.StableSupport = support;
        cell.GroundClusterStartZ = Math.Max(cell.MinZ, cell.GroundZ - stableWindow * 0.5);
        cell.GroundClusterEndZ = Math.Min(cell.MaxZ, cell.GroundZ + stableWindow * 0.5);
    }
}
