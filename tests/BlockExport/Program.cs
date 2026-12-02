using BricsCadUnifiedMenu;
using System.IO.Compression;
using System.Xml.Linq;

var tableLines = new List<TableLine>
{
    new(0,0,30,0), new(0,10,30,10), new(0,20,30,20), new(0,30,30,30),
    new(0,0,0,30), new(30,0,30,30), new(10,0,10,20), new(20,0,20,20),
    new(1,1,4,1), new(1,4,4,4), new(1,1,1,4), new(4,1,4,4)
};
var tableGrid = TableGridBuilder.Build(tableLines, new[] { new TableText(2,25,"BAŞLIK"), new TableText(12,5,"=1+1") });
Check(tableGrid.Cells.Any(c => c.Row == 0 && c.ColumnSpan == 3 && c.Text == "BAŞLIK"), "Merged title missing.");
Check(tableGrid.X.Length == 4 && tableGrid.Y.Length == 4, "Decorative geometry affected grid.");
var incompleteGrid = tableLines.Where(l => !(l.Y1 == 0 && l.Y2 == 0)).ToList();
bool rejected = false;
try { TableGridBuilder.Build(incompleteGrid, Array.Empty<TableText>()); }
catch (InvalidOperationException) { rejected = true; }
Check(rejected, "Incomplete outer frame must be rejected even when the last row is empty.");
var partialGrid = tableLines.Where(l => !(l.X1 == 10 && l.X2 == 10)).ToList();
partialGrid.Add(new TableLine(10, 0, 10, 5));
rejected = false;
try { TableGridBuilder.Build(partialGrid, Array.Empty<TableText>()); }
catch (InvalidOperationException) { rejected = true; }
Check(rejected, "A partial cell boundary must be rejected.");
Check(TableTextDecoder.Decode("{\\H1.2x;GÖVDE\\PÇEVRESİ} %%C", true) == "GÖVDE\nÇEVRESİ Ø",
    "MText line or symbol decoding failed.");
string xlsxPath = Path.Combine(Path.GetTempPath(), "table-test-" + Guid.NewGuid().ToString("N") + ".xlsx");
try
{
    TableExcelWriter.Write(tableGrid, xlsxPath);
    using var archive = ZipFile.OpenRead(xlsxPath);
    var entry = archive.GetEntry("xl/worksheets/sheet1.xml") ?? throw new Exception("Worksheet missing.");
    using var input = entry.Open();
    var sheet = XDocument.Load(input);
    XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    Check(sheet.Descendants(ns + "mergeCell").Any(c => (string?)c.Attribute("ref") == "A1:C1"), "Excel merged range missing.");
    Check(sheet.Descendants(ns + "c").Any(c => (string?)c.Attribute("r") == "B3" &&
        (string?)c.Attribute("t") == "inlineStr" && c.Value == "=1+1"), "Excel text must not be a formula.");
}
finally { if (File.Exists(xlsxPath)) File.Delete(xlsxPath); }

string imagePath = Path.Combine(Path.GetTempPath(), "table-images-" + Guid.NewGuid().ToString("N") + ".xlsx");
try
{
    var cell = tableGrid.Cells.Single(c => c.Row == 2 && c.Column == 0);
    byte[] svg = System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1 1\"/>");
    var images = new[]
    {
        new TableImage(cell, 1, 1, 4, 4, "A", svg, new byte[] { 137, 80, 78, 71 }, 1),
        new TableImage(cell, 6, 1, 9, 4, "B", svg, new byte[] { 137, 80, 78, 71 }, 1)
    };
    TableExcelWriter.Write(tableGrid, imagePath);
    TableExcelImages.Add(imagePath, tableGrid, images);
    using var archive = ZipFile.OpenRead(imagePath);
    using var input = (archive.GetEntry("xl/drawings/drawing1.xml") ?? throw new Exception("Drawing missing.")).Open();
    var document = XDocument.Load(input);
    XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    var anchors = document.Descendants(xdr + "oneCellAnchor").ToArray();
    Check(anchors.Length == 2, "Both images must be embedded.");
    Check(anchors.All(a => (int?)a.Element(xdr + "from")?.Element(xdr + "row") == 2 &&
        (int?)a.Element(xdr + "from")?.Element(xdr + "col") == 0), "Images must remain in the correct cell.");
    Check(anchors.All(a => (long?)a.Element(xdr + "ext")?.Attribute("cx") ==
        (long?)a.Element(xdr + "ext")?.Attribute("cy")), "Square symbols must not be stretched.");
    Check(archive.GetEntry("xl/media/image1.svg") != null && archive.GetEntry("xl/media/image2.png") != null,
        "Embedded SVG and PNG previews must both be present.");
}
finally { if (File.Exists(imagePath)) File.Delete(imagePath); }

foreach (string name in new[] { "Kapı", "Blok 1", "CONVEYOR", "Rögar" })
    Check(BlockExportFileNames.IsValidBlockName(name), $"Valid name rejected: {name}");
foreach (string name in new[] { "", ".", "..", "Blok.", "Blok ", "CON", "con.txt", "LPT1", "AUX .test", "COM¹", "a\\b", "a/b", "a:b" })
    Check(!BlockExportFileNames.IsValidBlockName(name), $"Invalid name accepted: {name}");

Check(BlockCenterPolicy.ShouldMove(10, 10, 0, 20, 20, 0, true), "Outside origin should move");
Check(!BlockCenterPolicy.ShouldMove(-1, -1, 0, 9, 9, 0, true), "Inside origin must not move in outside-only mode");
Check(BlockCenterPolicy.ShouldMove(-1, -1, 0, 9, 9, 0, false), "Inside origin should move in all-block mode");
Check(!BlockCenterPolicy.ShouldMove(-1, -1, 0, 1, 1, 0, false), "Already centered blocks must not move");
Check(!BlockCenterPolicy.ShouldMove(0, -1, 0, 2, 1, 0, true), "Origin on bounds is inside");
Check(BlockCenterPolicy.ShouldMove(-1, -1, 2, 1, 1, 3, true), "Outside Z must be detected");
Check(!BlockCenterPolicy.ShouldMove(1e-10, -1, 0, 2, 1, 0, true), "Boundary tolerance must be honored");

string root = Path.Combine(Path.GetTempPath(), "block-export-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string first = Path.Combine(root, "Kapı.dwg");
    string second = Path.Combine(root, "Kapı_1.dwg");
    File.WriteAllText(first, "existing");
    File.WriteAllText(second, "also existing");
    string temporary = Path.Combine(root, "temp.dwg");
    File.WriteAllText(temporary, "new block");
    string result = BlockExportFileNames.MoveWithoutOverwrite(temporary, root, "Kapı");
    Check(result == Path.Combine(root, "Kapı_2.dwg"), "Existing names must be numbered");
    Check(File.ReadAllText(first) == "existing" && File.ReadAllText(second) == "also existing", "Existing drawings must remain untouched");
    Check(File.ReadAllText(result) == "new block" && !File.Exists(temporary), "New drawing must be moved");
    File.WriteAllText(temporary, "new unique block");
    result = BlockExportFileNames.MoveWithoutOverwrite(temporary, root, "Sandalye");
    Check(Path.GetFileName(result) == "Sandalye.dwg", "Unique block should keep its name");
    File.WriteAllText(Path.Combine(root, "Kapı.svg"), "existing SVG");
    File.WriteAllText(temporary, "new SVG");
    result = BlockSvgFileNames.MoveWithoutOverwrite(temporary, root, "Kapı");
    Check(Path.GetFileName(result) == "Kapı_1.svg", "Existing SVG must be numbered");
    Check(File.ReadAllText(Path.Combine(root, "Kapı.svg")) == "existing SVG", "Existing SVG must remain untouched");
    Check(File.ReadAllText(result) == "new SVG", "New SVG must be moved");
}
finally
{
    foreach (string file in Directory.GetFiles(root)) File.Delete(file);
    Directory.Delete(root);
}
Console.WriteLine("PASS: Table Excel, block export file naming and block-center selection policy.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
