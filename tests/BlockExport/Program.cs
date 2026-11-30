using BricsCadUnifiedMenu;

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
Console.WriteLine("PASS: Block export file naming and block-center selection policy.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
