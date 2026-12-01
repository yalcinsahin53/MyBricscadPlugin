using System.IO;
using BricsCadUnifiedMenu;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(TableExcelTests))]
public sealed class TableExcelTests
{
    [CommandMethod("TABLEEXCELTEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            if (TableTextDecoder.Decode("{\\H1.2x;GÖVDE\\PÇEVRESİ} %%C 0.5", true) != "GÖVDE\nÇEVRESİ Ø 0.5")
                throw new InvalidOperationException("MText line or special character conversion failed.");
            var lines = new List<TableLine>
            {
                new(0,0,30,0), new(0,10,30,10), new(0,20,30,20), new(0,30,30,30),
                new(0,0,0,30), new(30,0,30,30), new(10,0,10,20), new(20,0,20,20)
            };
            var texts = new List<TableText> { new(2,25,"BAŞLIK"), new(2,15,"İsim"), new(12,15,"Değer"),
                new(2,5,"Çalı & ağaç"), new(12,5,"=1+1"), new(22,5,"0.3") };
            TableGrid grid = TableGridBuilder.Build(lines, texts);
            if (grid.X.Length != 4 || grid.Y.Length != 4 || !grid.Cells.Any(c => c.Row == 0 && c.ColumnSpan == 3 && c.Text == "BAŞLIK") ||
                grid.Cells.Single(c => c.Row == 2 && c.Column == 1).Text != "=1+1")
                throw new InvalidOperationException("Synthetic table parsing failed.");
            var decorated = lines.Concat(new[] { new TableLine(1, 1, 4, 1), new TableLine(1, 1, 1, 4),
                new TableLine(4, 1, 4, 4), new TableLine(1, 4, 4, 4) }).ToArray();
            if (TableGridBuilder.Build(decorated, texts).Cells.Count != grid.Cells.Count)
                throw new InvalidOperationException("Disconnected decorative box was mistaken for a table cell.");
            bool rejectedOpenBoundary = false;
            try { TableGridBuilder.Build(lines.Where(l => !(l.X1 == 0 && l.X2 == 30 && l.Y1 == 0)).ToArray(), texts); }
            catch (InvalidOperationException) { rejectedOpenBoundary = true; }
            if (!rejectedOpenBoundary) throw new InvalidOperationException("Open table boundary was accepted.");
            TableExcelWriter.Write(grid, Path.Combine(folder, "table-synthetic.xlsx"));
            string? sample = Environment.GetEnvironmentVariable("TABLE_EXCEL_SAMPLE");
            if (!string.IsNullOrWhiteSpace(sample))
            {
                using var database = new Database(false, true);
                database.ReadDwgFile(sample, FileOpenMode.OpenForReadAndAllShare, false, "");
                var real = TableCadReader.Read(database, new Point3d(145400, 136200, 0), new Point3d(178500, 126200, 0));
                if (!real.Cells.Any(c => c.Text.Contains("BAMBULAR")) || !real.Cells.Any(c => c.Text.Contains("Bambusa nana")) ||
                    !real.Cells.Any(c => c.ColumnSpan > 1))
                    throw new InvalidOperationException("Real bamboo table contents or merged heading missing.");
                TableExcelWriter.Write(real, Path.Combine(folder, "table-real-bamboo.xlsx"));
                File.WriteAllText(Path.Combine(folder, "table-real-details.txt"),
                    $"rows={real.Y.Length - 1} columns={real.X.Length - 1} cells={real.Cells.Count}\n" +
                    string.Join("\n", real.Cells.Where(c => c.Text.Length > 0).Select(c => $"{c.Row},{c.Column}: {c.Text}")));
                foreach (var (name, x1, y1, x2, y2, title) in new[]
                {
                    ("shrubs", 188500d, 136200d, 220100d, 22600d, "ÇALILAR"),
                    ("groundcover", 263200d, 136200d, 291400d, 61800d, "YER ÖRTÜCÜLER")
                })
                {
                    var other = TableCadReader.Read(database, new Point3d(x1, y1, 0), new Point3d(x2, y2, 0));
                    if (!other.Cells.Any(c => c.Text.Contains(title)) || !other.Cells.Any(c => c.ColumnSpan > 1))
                        throw new InvalidOperationException(name + ": heading or merge missing.");
                    TableExcelWriter.Write(other, Path.Combine(folder, $"table-real-{name}.xlsx"));
                }
            }
            File.WriteAllText(Path.Combine(folder, "table-excel-result.txt"), "PASS: synthetic grid, text encoding and available real tables.");
        }
        catch (System.Exception ex) { File.WriteAllText(Path.Combine(folder, "table-excel-result.txt"), "FAIL: " + ex); }
    }
}
