namespace BricsCadUnifiedMenu;

internal readonly record struct TableLine(double X1, double Y1, double X2, double Y2);
internal readonly record struct TableText(double X, double Y, string Value);
internal sealed record TableCell(int Row, int Column, int RowSpan, int ColumnSpan, string Text);
internal sealed record TableGrid(double[] X, double[] Y, IReadOnlyList<TableCell> Cells);

internal static class TableGridBuilder
{
    public static TableGrid Build(IReadOnlyList<TableLine> lines, IReadOnlyList<TableText> texts)
    {
        if (lines.Count == 0) throw new InvalidOperationException("Seçilen alanda tablo çizgisi bulunamadı.");
        double span = Math.Max(lines.Max(l => Math.Max(l.X1, l.X2)) - lines.Min(l => Math.Min(l.X1, l.X2)),
            lines.Max(l => Math.Max(l.Y1, l.Y2)) - lines.Min(l => Math.Min(l.Y1, l.Y2)));
        if (!double.IsFinite(span) || span <= 0) throw new InvalidOperationException("Tablo boyutları geçersiz.");
        double tolerance = Math.Max(span * 1e-6, 1e-8);
        lines = ConnectedGrid(lines, tolerance);
        var horizontal = lines.Where(l => Math.Abs(l.Y1 - l.Y2) <= tolerance && Math.Abs(l.X1 - l.X2) > tolerance).ToArray();
        var vertical = lines.Where(l => Math.Abs(l.X1 - l.X2) <= tolerance && Math.Abs(l.Y1 - l.Y2) > tolerance).ToArray();
        if (horizontal.Length + vertical.Length != lines.Count)
            throw new InvalidOperationException("Tablo çizgileri yatay veya düşey değil; eğik tablolar desteklenmiyor.");
        double[] x = Cluster(vertical.Select(l => (l.X1 + l.X2) / 2), tolerance);
        double[] y = Cluster(horizontal.Select(l => (l.Y1 + l.Y2) / 2), tolerance).OrderByDescending(v => v).ToArray();
        if (x.Length < 2 || y.Length < 2 || x.Length > 257 || y.Length > 10001 ||
            (long)(x.Length - 1) * (y.Length - 1) > 50000 ||
            (long)(x.Length - 1) * (y.Length - 1) * (horizontal.Length + vertical.Length) > 40000000)
            throw new InvalidOperationException("Tablo sınırları bulunamadı veya hücre sayısı güvenli sınırı aşıyor.");
        int rows = y.Length - 1, cols = x.Length - 1;
        if (vertical.Any(l => Math.Min(l.Y1, l.Y2) < y[^1] - tolerance || Math.Max(l.Y1, l.Y2) > y[0] + tolerance) ||
            horizontal.Any(l => Math.Min(l.X1, l.X2) < x[0] - tolerance || Math.Max(l.X1, l.X2) > x[^1] + tolerance))
            throw new InvalidOperationException("Tablonun dış çerçevesi kapalı değil veya çizgiler dışarı taşıyor.");
        bool V(int c, int r) => Covered(vertical.Where(l => Math.Abs(l.X1 - x[c]) <= tolerance)
            .Select(l => (Math.Min(l.Y1, l.Y2), Math.Max(l.Y1, l.Y2))), y[r + 1], y[r], tolerance);
        bool H(int r, int c) => Covered(horizontal.Where(l => Math.Abs(l.Y1 - y[r]) <= tolerance)
            .Select(l => (Math.Min(l.X1, l.X2), Math.Max(l.X1, l.X2))), x[c], x[c + 1], tolerance);
        if (Enumerable.Range(0, rows).Any(r => !V(0, r) || !V(cols, r)) ||
            Enumerable.Range(0, cols).Any(c => !H(0, c) || !H(rows, c)))
            throw new InvalidOperationException("Tablonun dış çerçevesi kapalı değil; köşeleri veya çizgileri kontrol edin.");
        int[] parents = Enumerable.Range(0, rows * cols).ToArray();
        int Root(int n) { while (parents[n] != n) { parents[n] = parents[parents[n]]; n = parents[n]; } return n; }
        void Join(int a, int b) { a = Root(a); b = Root(b); if (a != b) parents[b] = a; }
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (c + 1 < cols && !V(c + 1, r)) Join(r * cols + c, r * cols + c + 1);
                if (r + 1 < rows && !H(r + 1, c)) Join(r * cols + c, (r + 1) * cols + c);
            }
        var groups = Enumerable.Range(0, parents.Length).GroupBy(Root).ToArray();
        var cellMap = new Dictionary<int, int>();
        var result = new List<TableCell>();
        foreach (var group in groups)
        {
            int minR = group.Min(i => i / cols), maxR = group.Max(i => i / cols);
            int minC = group.Min(i => i % cols), maxC = group.Max(i => i % cols);
            if (group.Count() != (maxR - minR + 1) * (maxC - minC + 1))
                throw new InvalidOperationException($"Birleşik hücre dikdörtgen değil veya tablo çizgileri eksik (satır {minR + 1}-{maxR + 1}, sütun {minC + 1}-{maxC + 1}; X {x[minC]:G8}-{x[maxC+1]:G8}, Y {y[minR]:G8}-{y[maxR+1]:G8}).");
            int cellIndex = result.Count;
            foreach (int i in group) cellMap[i] = cellIndex;
            result.Add(new TableCell(minR, minC, maxR - minR + 1, maxC - minC + 1, ""));
        }
        var content = new List<TableText>[result.Count];
        foreach (var text in texts)
        {
            int col = -1, row = -1;
            for (int c = 0; c < cols; c++) if (text.X >= x[c] - tolerance && text.X < x[c + 1] - tolerance) { col = c; break; }
            for (int r = 0; r < rows; r++) if (text.Y <= y[r] + tolerance && text.Y > y[r + 1] + tolerance) { row = r; break; }
            if (col < 0 || row < 0)
                throw new InvalidOperationException($"Tablo hücresi belirlenemeyen metin: {text.Value}");
            int index = cellMap[row * cols + col];
            (content[index] ??= new List<TableText>()).Add(text);
        }
        for (int i = 0; i < result.Count; i++)
            if (content[i] != null)
                result[i] = result[i] with { Text = string.Join("\n", content[i].OrderByDescending(t => t.Y).ThenBy(t => t.X).Select(t => t.Value)) };
        return new TableGrid(x, y, result);
    }

    private static IReadOnlyList<TableLine> ConnectedGrid(IReadOnlyList<TableLine> lines, double tolerance)
    {
        if (lines.Count > 5000) throw new InvalidOperationException("Tablo çizgisi sayısı güvenli sınırı aşıyor.");
        int[] parents = Enumerable.Range(0, lines.Count).ToArray();
        int Root(int n) { while (parents[n] != n) { parents[n] = parents[parents[n]]; n = parents[n]; } return n; }
        bool Overlap(double a, double b, double c, double d) =>
            Math.Max(Math.Min(a, b), Math.Min(c, d)) <= Math.Min(Math.Max(a, b), Math.Max(c, d)) + tolerance;
        for (int i = 0; i < lines.Count; i++)
            for (int j = i + 1; j < lines.Count; j++)
            {
                var a = lines[i]; var b = lines[j];
                if (!Overlap(a.X1, a.X2, b.X1, b.X2) || !Overlap(a.Y1, a.Y2, b.Y1, b.Y2)) continue;
                int ra = Root(i), rb = Root(j);
                if (ra != rb) parents[rb] = ra;
            }
        var groups = Enumerable.Range(0, lines.Count).GroupBy(Root).Select(g =>
        {
            var group = g.Select(i => lines[i]).ToArray();
            double width = group.Max(l => Math.Max(l.X1, l.X2)) - group.Min(l => Math.Min(l.X1, l.X2));
            double height = group.Max(l => Math.Max(l.Y1, l.Y2)) - group.Min(l => Math.Min(l.Y1, l.Y2));
            return (Lines: group, Area: width * height);
        }).OrderByDescending(g => g.Area).ToArray();
        if (groups.Length > 1 && groups[1].Area > groups[0].Area * 0.05)
            throw new InvalidOperationException("Seçilen alanda birden fazla tablo veya bağlantısız büyük çerçeve var; tek tablo seçin.");
        return groups[0].Lines;
    }

    private static double[] Cluster(IEnumerable<double> values, double tolerance)
    {
        var list = new List<double>();
        foreach (double value in values.OrderBy(x => x))
            if (list.Count == 0 || value - list[^1] > tolerance) list.Add(value);
        return list.ToArray();
    }

    private static bool Covered(IEnumerable<(double Start, double End)> intervals, double start, double end, double tolerance)
    {
        double covered = start;
        var overlaps = intervals.Where(v => Math.Min(v.End, end) - Math.Max(v.Start, start) > tolerance)
            .OrderBy(v => v.Start).ToArray();
        foreach (var interval in overlaps)
        {
            if (interval.Start > covered + tolerance) break;
            covered = Math.Max(covered, interval.End);
            if (covered >= end - tolerance) return true;
        }
        if (overlaps.Length != 0)
            throw new InvalidOperationException("Tablo hücre sınırı kısmen çizilmiş; çizgiyi tamamlayın veya kaldırın.");
        return false;
    }
}
