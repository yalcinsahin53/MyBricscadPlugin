using Teigha.DatabaseServices;

namespace BricsCadUnifiedMenu;

internal static class HatchTilePeriod
{
    private sealed record Line(double AlongX, double AlongY, double NormalOffset, double AlongOffset,
        double DashPeriod, int DashCount);

    public static (double Width, double Height, bool Approximate) Find(Hatch hatch)
    {
        double scale = hatch.PatternScale;
        if (!double.IsFinite(scale) || scale <= 0)
            throw new InvalidOperationException("Hatch desen ölçeği geçersiz.");
        var lines = new List<Line>();
        for (int i = 0; i < hatch.NumberOfPatternDefinitions; i++)
        {
            var definition = hatch.GetPatternDefinitionAt(i);
            double x = Math.Cos(definition.Angle), y = Math.Sin(definition.Angle);
            double normalOffset = -y * definition.OffsetX + x * definition.OffsetY;
            double alongOffset = x * definition.OffsetX + y * definition.OffsetY;
            var dashes = definition.GetDashes();
            double dashPeriod = dashes.Cast<double>().Sum(Math.Abs);
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(normalOffset) ||
                !double.IsFinite(alongOffset) || !double.IsFinite(dashPeriod) || Math.Abs(normalOffset) <= scale * 1e-12)
                throw new InvalidOperationException("Hatch desen çizgisi parametreleri geçersiz.");
            lines.Add(new Line(x, y, normalOffset, alongOffset, dashPeriod,
                Math.Max(1, dashes.Cast<double>().Count(d => d >= 0))));
        }
        if (lines.Count == 0) throw new InvalidOperationException("Hatch desen tanımı bulunamadı.");
        var width = FindAxis(lines, scale, true);
        var height = FindAxis(lines, scale, false);
        if (width.Exact && width.Length * 4 <= scale * 8) width.Length *= 4;
        if (height.Exact && height.Length * 4 <= scale * 8) height.Length *= 4;
        double estimated = 0;
        foreach (var line in lines)
        {
            double lineCount = 2 + (Math.Abs(line.AlongY) * width.Length + Math.Abs(line.AlongX) * height.Length) /
                Math.Abs(line.NormalOffset);
            double alongLength = Math.Abs(line.AlongX) * width.Length + Math.Abs(line.AlongY) * height.Length;
            double pieces = line.DashPeriod > scale * 1e-12
                ? (2 + alongLength / line.DashPeriod) * line.DashCount : 1;
            estimated += lineCount * pieces;
            if (!double.IsFinite(estimated) || estimated > 100000)
                throw new InvalidOperationException("Hatch karosu çok yoğun; güvenli desen çizgisi sınırı aşılıyor.");
        }
        return (width.Length, height.Length, !width.Exact || !height.Exact);
    }

    private static (double Length, bool Exact) FindAxis(List<Line> lines, double scale, bool horizontal)
    {
        var units = new List<double>();
        foreach (var line in lines)
        {
            double normal = horizontal ? -line.AlongY : line.AlongX;
            double along = horizontal ? line.AlongX : line.AlongY;
            if (Math.Abs(normal) > 1e-10)
                units.Add(Math.Abs(line.NormalOffset / normal));
            else if (line.DashPeriod > scale * 1e-12 && Math.Abs(along) > 1e-10)
                units.Add(Math.Abs(line.DashPeriod / along));
        }
        if (units.Count == 0) return (scale * 8, true);
        double unit = units.Where(double.IsFinite).Min();
        if (unit <= scale * 1e-12) throw new InvalidOperationException("Hatch karo periyodu geçersiz.");
        double best = 0, bestError = double.PositiveInfinity;
        for (int n = 1; n <= 512; n++)
        {
            double length = unit * n;
            if (length > scale * 64) break;
            double error = 0;
            foreach (var line in lines)
            {
                double normal = horizontal ? -line.AlongY : line.AlongX;
                double along = horizontal ? line.AlongX : line.AlongY;
                double repeats = normal * length / line.NormalOffset;
                error = Math.Max(error, Math.Abs(repeats - Math.Round(repeats)));
                if (line.DashPeriod > scale * 1e-12)
                {
                    double phase = (along * length - Math.Round(repeats) * line.AlongOffset) / line.DashPeriod;
                    error = Math.Max(error, Math.Abs(phase - Math.Round(phase)));
                }
            }
            if (error < bestError) { best = length; bestError = error; }
            if (error < 1e-7) return (length, true);
        }
        if (best == 0) return (scale * 8, false);
        return (best, false);
    }
}
