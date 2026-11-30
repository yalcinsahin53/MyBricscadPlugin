using System.IO;
using System.Xml.Linq;
using BricsCadUnifiedMenu;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BlockSvgTests))]

public sealed class BlockSvgTests
{
    [CommandMethod("BLOCKSVGTEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            using (var db = new Database(true, true))
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                var inner = new BlockTableRecord { Name = "SvgInner" };
                ObjectId innerId = table.Add(inner);
                tr.AddNewlyCreatedDBObject(inner, true);
                var line = new Line(Point3d.Origin, new Point3d(10, 0, 0))
                {
                    Color = Teigha.Colors.Color.FromRgb(19, 76, 0)
                };
                inner.AppendEntity(line);
                tr.AddNewlyCreatedDBObject(line, true);
                var outer = new BlockTableRecord { Name = "SvgOuter" };
                ObjectId outerId = table.Add(outer);
                tr.AddNewlyCreatedDBObject(outer, true);
                var reference = new BlockReference(new Point3d(5, 2, 0), innerId);
                outer.AppendEntity(reference);
                tr.AddNewlyCreatedDBObject(reference, true);
                var circle = new Circle(new Point3d(5, 2, 0), Vector3d.ZAxis, 2);
                outer.AppendEntity(circle);
                tr.AddNewlyCreatedDBObject(circle, true);
                var solid = new Solid(new Point3d(20, 0, 0), new Point3d(21, 0, 0),
                    new Point3d(20, 1, 0), new Point3d(21, 1, 0))
                {
                    Color = Teigha.Colors.Color.FromRgb(200, 30, 40)
                };
                outer.AppendEntity(solid);
                tr.AddNewlyCreatedDBObject(solid, true);
                string svg = Path.Combine(folder, "synthetic.svg");
                BlockSvgWriter.Write(db, tr, outerId, svg);
                XDocument result = XDocument.Load(svg);
                XNamespace ns = "http://www.w3.org/2000/svg";
                var paths = result.Root!.Elements(ns + "path").ToArray();
                Check(paths.Length == 3, "Three shapes expected");
                Check((string?)paths[0].Attribute("stroke") == "rgb(19,76,0)", "RGB color changed");
                Check(((string?)paths[0].Attribute("d")) == "M 5 -2 L 15 -2", "Nested block transform or Y flip failed");
                Check((string?)paths[2].Attribute("fill") == "rgb(200,30,40)" && ((string?)paths[2].Attribute("d"))!.EndsWith(" Z"),
                    "Solid fill not preserved");
                Check(((string?)result.Root.Attribute("viewBox")) != null, "viewBox missing");
                Check((string?)result.Root.Attribute("data-dwg-units") == db.Insunits.ToString(), "Drawing unit missing");
                var tilted = new Line(Point3d.Origin, new Point3d(1, 0, 1));
                outer.AppendEntity(tilted);
                tr.AddNewlyCreatedDBObject(tilted, true);
                bool rejected = false;
                try { BlockSvgWriter.Write(db, tr, outerId, Path.Combine(folder, "invalid.svg")); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "3D geometry should be rejected");
                tr.Commit();
            }
            string message = "PASS: nested transform, RGB, solid fill, viewBox, units and 3D rejection.";
            string? directory = Environment.GetEnvironmentVariable("BLOCK_SVG_SAMPLES");
            if (!string.IsNullOrWhiteSpace(directory))
            {
                int ok = 0;
                var failures = new List<string>();
                foreach (string input in Directory.GetFiles(directory, "*.dwg").OrderBy(p => p))
                {
                    try
                    {
                        using var db = new Database(false, true);
                        db.ReadDwgFile(input, FileOpenMode.OpenForReadAndAllShare, false, "");
                        using var tr = db.TransactionManager.StartTransaction();
                        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        var records = table.Cast<ObjectId>().Select(id => (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead))
                            .Where(b => !b.IsLayout && !b.IsAnonymous && !b.IsFromExternalReference && !b.IsFromOverlayReference).ToArray();
                        var record = records.Length == 0 ? (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead) : records[0];
                        BlockSvgWriter.Write(db, tr, record.ObjectId, Path.Combine(folder, "real-" + ok + ".svg"));
                        ok++;
                        tr.Commit();
                    }
                    catch (System.Exception ex) { failures.Add(Path.GetFileName(input) + ": " + ex.Message); }
                }
                message += $"\nSamples converted: {ok}; failed: {failures.Count}\n" + string.Join("\n", failures);
            }
            File.WriteAllText(Path.Combine(folder, "svg-result.txt"), message);
        }
        catch (System.Exception ex) { File.WriteAllText(Path.Combine(folder, "svg-result.txt"), "FAIL: " + ex); }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
