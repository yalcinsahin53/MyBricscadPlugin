using System.IO;
using System.Xml.Linq;
using BricsCadUnifiedMenu;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(HatchSvgTileTests))]

public sealed class HatchSvgTileTests
{
    [CommandMethod("HATCHSVGTILETEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            using var db = new Database(true, true);
            var ids = new Dictionary<string, ObjectId>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                var zero = (LayerTableRecord)tr.GetObject(layers["0"], OpenMode.ForWrite);
                zero.Color = Teigha.Colors.Color.FromRgb(10, 100, 200);
                foreach (string kind in new[] { "Solid", "ByLayer", "ANSI31", "ANSI33", "ANSI37", "DOTGRID", "Background", "Rotated", "LINEAR", "CYLINDER", "SPHERICAL", "ShiftedTriangle" })
                {
                    var hatch = new Hatch { Color = Teigha.Colors.Color.FromRgb(200, 30, 40) };
                    if (kind == "ByLayer") hatch.Color = Teigha.Colors.Color.FromColorIndex(Teigha.Colors.ColorMethod.ByLayer, 256);
                    model.AppendEntity(hatch);
                    tr.AddNewlyCreatedDBObject(hatch, true);
                    if (kind is "LINEAR" or "CYLINDER" or "SPHERICAL" or "ShiftedTriangle")
                    {
                        hatch.HatchObjectType = HatchObjectType.GradientObject;
                        hatch.SetGradient(GradientPatternType.PreDefinedGradient, kind == "ShiftedTriangle" ? "LINEAR" : kind);
                        if (kind == "ShiftedTriangle") hatch.GradientShift = 0.5f;
                        hatch.SetGradientColors(new[] {
                            new GradientColor(Teigha.Colors.Color.FromRgb(255,255,0), 0),
                            new GradientColor(Teigha.Colors.Color.FromRgb(0,0,255), 1)
                        });
                    }
                    else
                    {
                        hatch.SetHatchPattern(HatchPatternType.PreDefined,
                            kind is "Solid" or "ByLayer" ? "SOLID" : kind == "Background" ? "ANSI31" : kind == "Rotated" ? "ANSI37" : kind);
                        if (kind == "Rotated") { hatch.PatternAngle = Math.PI / 7; hatch.SetHatchPattern(HatchPatternType.PreDefined, "ANSI37"); }
                        if (kind == "Background") hatch.BackgroundColor = Teigha.Colors.Color.FromRgb(20, 50, 180);
                    }
                    if (kind == "ShiftedTriangle")
                        hatch.AppendLoop(HatchLoopTypes.External,
                            new Point2dCollection { new(0, 0), new(10, 0), new(0, 4) },
                            new DoubleCollection { 0, 0, 0 });
                    else
                        hatch.AppendLoop(HatchLoopTypes.External,
                            new Point2dCollection { new(0, 0), new(10, 0), new(10, 4), new(0, 4) },
                            new DoubleCollection { 0, 0, 0, 0 });
                    hatch.EvaluateHatch(true);
                    ids.Add(kind, hatch.ObjectId);
                }
                var boundary = new Polyline();
                boundary.AddVertexAt(0, new Point2d(0, 0), 0, 0, 0);
                boundary.AddVertexAt(1, new Point2d(10, 0), 0, 0, 0);
                boundary.AddVertexAt(2, new Point2d(10, 4), 0, 0, 0);
                boundary.AddVertexAt(3, new Point2d(0, 4), 0, 0, 0);
                boundary.Closed = true;
                model.AppendEntity(boundary);
                tr.AddNewlyCreatedDBObject(boundary, true);
                var associative = new Hatch { Color = Teigha.Colors.Color.FromRgb(200, 30, 40) };
                model.AppendEntity(associative);
                tr.AddNewlyCreatedDBObject(associative, true);
                associative.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
                associative.Associative = true;
                associative.AppendLoop(HatchLoopTypes.External, new ObjectIdCollection { boundary.ObjectId });
                associative.EvaluateHatch(true);
                ids.Add("Associative", associative.ObjectId);
                tr.Commit();
            }
            foreach (var (kind, id) in ids)
            {
                string path = Path.Combine(folder, "hatch-tile-" + kind + ".svg");
                var warnings = HatchSvgTileWriter.Write(db, id, path);
                if (kind is "ANSI31" or "ANSI33" or "ANSI37" or "Rotated" or "Background")
                    WriteSourceReference(db, id, Path.Combine(folder, "hatch-source-" + kind + ".svg"));
                XNamespace ns = "http://www.w3.org/2000/svg";
                var root = XDocument.Load(path).Root!;
                var bounds = ((string)root.Attribute("viewBox")!).Split(' ')
                    .Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (bounds.Length != 4 || bounds[2] <= 0 || bounds[3] <= 0)
                    throw new InvalidOperationException(kind + ": invalid viewBox.");
                if (kind is "ANSI31" or "ANSI33" or "ANSI37" or "DOTGRID" or "Background" or "Rotated" or "Associative")
                {
                    var lines = root.Elements(ns + "path").Where(x => (string?)x.Attribute("stroke") != "none").ToArray();
                    if (lines.Length == 0 || lines.Any(x => !((string?)x.Attribute("style") ?? "").StartsWith("stroke-width:param(outline-width) ")))
                        throw new InvalidOperationException(kind + ": QGIS stroke width parameter missing.");
                }
                if (kind == "Solid")
                {
                    if (bounds[2] != 1 || bounds[3] != 1 ||
                        (string?)root.Element(ns + "path")?.Attribute("fill") != "rgb(200,30,40)")
                        throw new InvalidOperationException("Solid tile color or bounds incorrect.");
                    if (warnings.Count != 0) throw new InvalidOperationException("Solid should not warn.");
                }
                if (kind == "ByLayer" && (string?)root.Element(ns + "path")?.Attribute("fill") != "rgb(10,100,200)")
                    throw new InvalidOperationException("Layer 0 color was not preserved.");
                if (kind == "ShiftedTriangle" && !warnings.Any(x => x.Contains("doğrulanmamış")))
                    throw new InvalidOperationException("Original nonrectangular gradient fallback warning missing.");
                if (kind == "Rotated" && !warnings.Any(x => x.Contains("karoda yaklaşık")))
                    throw new InvalidOperationException("Incommensurate rotated pattern must warn.");
                else if (kind is "LINEAR" or "CYLINDER" or "SPHERICAL" && warnings.Count == 0)
                    throw new InvalidOperationException(kind + ": missing repeat warning.");
                if (kind == "Background" &&
                    !root.Elements(ns + "path").Any(x => (string?)x.Attribute("fill") == "rgb(20,50,180)"))
                    throw new InvalidOperationException("Pattern background missing.");
                if (kind is "LINEAR" or "CYLINDER" or "SPHERICAL")
                {
                    if (root.Element(ns + "defs") == null || bounds[2] != 10 || bounds[3] != 4)
                        throw new InvalidOperationException(kind + ": gradient or bounds missing.");
                }
                using var read = db.TransactionManager.StartTransaction();
                var original = (Hatch)read.GetObject(id, OpenMode.ForRead);
                if (original.NumberOfLoops != 1 || Math.Abs(original.GeometricExtents.MaxPoint.X - 10) > 1e-8)
                    throw new InvalidOperationException(kind + ": source hatch was changed.");
                if (kind == "Associative" && !original.Associative)
                    throw new InvalidOperationException("Source hatch associativity was changed.");
                read.Commit();
            }
            string? samples = Environment.GetEnvironmentVariable("HATCH_TILE_SAMPLE_DIR");
            if (!string.IsNullOrWhiteSpace(samples))
            {
                foreach (string name in new[] { "Cupe", "Dacasa" })
                {
                    using var sample = new Database(false, true);
                    sample.ReadDwgFile(Path.Combine(samples, name + ".dwg"), FileOpenMode.OpenForReadAndAllShare, false, "");
                    ObjectId hatchId;
                    using (var tr = sample.TransactionManager.StartTransaction())
                    {
                        var table = (BlockTable)tr.GetObject(sample.BlockTableId, OpenMode.ForRead);
                        var block = (BlockTableRecord)tr.GetObject(table[name], OpenMode.ForRead);
                        hatchId = block.Cast<ObjectId>().First(id => tr.GetObject(id, OpenMode.ForRead) is Hatch);
                        tr.Commit();
                    }
                    var warnings = HatchSvgTileWriter.Write(sample, hatchId, Path.Combine(folder, "hatch-tile-real-" + name + ".svg"));
                    if (name == "Cupe" && warnings.Count == 0)
                        throw new InvalidOperationException("Cupe gradient repeat warning missing.");
                }

            }
            File.WriteAllText(Path.Combine(folder, "hatch-tile-result.txt"), "PASS: " + string.Join(", ", ids.Keys));
        }
        catch (System.Exception ex) { File.WriteAllText(Path.Combine(folder, "hatch-tile-result.txt"), "FAIL: " + ex); }
    }

    private static void WriteSourceReference(Database source, ObjectId id, string path)
    {
        using var scratch = new Database(true, true) { Insunits = source.Insunits };
        ObjectId modelId;
        using (var tr = scratch.TransactionManager.StartTransaction())
        {
            var table = (BlockTable)tr.GetObject(scratch.BlockTableId, OpenMode.ForRead);
            modelId = table[BlockTableRecord.ModelSpace];
            tr.Commit();
        }
        var mapping = new IdMapping();
        source.WblockCloneObjects(new ObjectIdCollection { id }, modelId, mapping, DuplicateRecordCloning.Ignore, false);
        using var read = scratch.TransactionManager.StartTransaction();
        var hatch = (Hatch)read.GetObject(mapping[id].Value, OpenMode.ForRead);
        BlockSvgWriter.Write(scratch, read, modelId, path, tileBounds: hatch.GeometricExtents);
        read.Commit();
    }
}
