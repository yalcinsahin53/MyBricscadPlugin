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
            TestHatchStyles(folder);
            message += "\nPASS: solid hatch Normal, Outer and Ignore nested boundary output.";
            TestPatterns(folder);
            message += "\nPASS: ANSI31, ANSI32, ANSI33, ANSI34 and ANSI37 pattern geometry survives DWG roundtrip.";
            string? backgroundSample = Environment.GetEnvironmentVariable("BLOCK_SVG_BACKGROUND_SAMPLE");
            if (!string.IsNullOrWhiteSpace(backgroundSample))
            {
                TestPatternBackground(backgroundSample, folder);
                message += "\nPASS: patterned hatch with background fill preserves geometry, color and order.";
            }
            string? hatchSample = Environment.GetEnvironmentVariable("BLOCK_SVG_HATCH_SAMPLE");
            if (!string.IsNullOrWhiteSpace(hatchSample))
            {
                using var source = new Database(false, true);
                source.ReadDwgFile(hatchSample, FileOpenMode.OpenForReadAndAllShare, false, "");
                using var tr = source.TransactionManager.StartTransaction();
                var table = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForRead);
                foreach (string name in new[] { "HerDemYesilGenisYaprakli", "YaprakDokenGenisYaprakli" })
                {
                    Check(table.Has(name), "Sample block missing: " + name);
                    string dwg = Path.Combine(folder, name + ".dwg");
                    BlockDrawingWriter.Write(source, table[name], dwg);
                    using var saved = new Database(false, true);
                    saved.ReadDwgFile(dwg, FileOpenMode.OpenForReadAndAllShare, false, "");
                    using var savedTr = saved.TransactionManager.StartTransaction();
                    var savedTable = (BlockTable)savedTr.GetObject(saved.BlockTableId, OpenMode.ForRead);
                    string svg = Path.Combine(folder, name + ".svg");
                    BlockSvgWriter.Write(saved, savedTr, savedTable[name], svg);
                    XNamespace ns = "http://www.w3.org/2000/svg";
                    var fills = XDocument.Load(svg).Root!.Elements(ns + "path")
                        .Where(x => (string?)x.Attribute("fill-rule") == "evenodd").ToArray();
                    Check(fills.Length == 2, name + ": two hatch fills expected");
                    savedTr.Commit();
                    message += "\nPASS: Hatch block DWG and SVG generated: " + name;
                }
                tr.Commit();
            }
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

    private static void TestHatchStyles(string folder)
    {
        using var db = new Database(true, true);
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
        foreach (var style in new[] { HatchStyle.Normal, HatchStyle.Outer, HatchStyle.Ignore })
        {
            var record = new BlockTableRecord { Name = "Hatch" + style };
            ObjectId id = table.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
            var hatch = new Hatch { HatchStyle = style, Color = Teigha.Colors.Color.FromRgb(19, 76, 0) };
            record.AppendEntity(hatch);
            tr.AddNewlyCreatedDBObject(hatch, true);
            hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            foreach (double offset in new[] { 0.0, 2.0, 4.0 })
            {
                var vertices = new Point2dCollection
                {
                    new Point2d(offset, offset), new Point2d(10 - offset, offset),
                    new Point2d(10 - offset, 10 - offset), new Point2d(offset, 10 - offset)
                };
                hatch.AppendLoop(offset == 0 ? HatchLoopTypes.External : HatchLoopTypes.Default, vertices,
                    new DoubleCollection { 0, 0, 0, 0 });
            }
            hatch.EvaluateHatch(true);
            string svg = Path.Combine(folder, "style-" + style + ".svg");
            BlockSvgWriter.Write(db, tr, id, svg);
            XNamespace ns = "http://www.w3.org/2000/svg";
            var path = XDocument.Load(svg).Root!.Element(ns + "path")!;
            string d = (string)path.Attribute("d")!;
            int count = d.Count(c => c == 'M');
            Check(count == (style == HatchStyle.Normal ? 3 : style == HatchStyle.Outer ? 2 : 1),
                "Unexpected nested loop count for " + style);
        }
        tr.Commit();
    }

    private static void TestPatterns(string folder)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        foreach (string pattern in new[] { "ANSI31", "ANSI32", "ANSI33", "ANSI34", "ANSI37" })
        {
            string dwg = Path.Combine(folder, "pattern-" + pattern + ".dwg");
            using (var db = new Database(true, true))
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                    var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    var record = new BlockTableRecord { Name = "PatternBlock" };
                    ObjectId recordId = table.Add(record);
                    tr.AddNewlyCreatedDBObject(record, true);
                    var reference = new BlockReference(Point3d.Origin, recordId);
                    model.AppendEntity(reference);
                    tr.AddNewlyCreatedDBObject(reference, true);
                    var hatch = new Hatch { Color = Teigha.Colors.Color.FromRgb(19, 76, 0) };
                    record.AppendEntity(hatch);
                    tr.AddNewlyCreatedDBObject(hatch, true);
                    hatch.SetHatchPattern(HatchPatternType.PreDefined, pattern);
                    hatch.PatternAngle = Math.PI / 7;
                    hatch.PatternScale = 1.4;
                    hatch.SetHatchPattern(HatchPatternType.PreDefined, pattern);
                    hatch.AppendLoop(HatchLoopTypes.External,
                        new Point2dCollection { new(0, 0), new(10, 0), new(10, 10), new(0, 10) },
                        new DoubleCollection { 0, 0, 0, 0 });
                    hatch.AppendLoop(HatchLoopTypes.Default,
                        new Point2dCollection { new(4, 4), new(6, 4), new(6, 6), new(4, 6) },
                        new DoubleCollection { 0, 0, 0, 0 });
                    hatch.EvaluateHatch(true);
                    tr.Commit();
                }
                db.SaveAs(dwg, DwgVersion.Current);
            }
            using var saved = new Database(false, true);
            saved.ReadDwgFile(dwg, FileOpenMode.OpenForReadAndAllShare, false, "");
            using var savedTr = saved.TransactionManager.StartTransaction();
            var savedTable = (BlockTable)savedTr.GetObject(saved.BlockTableId, OpenMode.ForRead);
            var modelRecord = (BlockTableRecord)savedTr.GetObject(savedTable["PatternBlock"], OpenMode.ForRead);
            var savedHatch = (Hatch)savedTr.GetObject(modelRecord.Cast<ObjectId>().Single(), OpenMode.ForRead);
            var exploded = new DBObjectCollection();
            try
            {
                savedHatch.Explode(exploded);
                var lines = exploded.Cast<DBObject>().OfType<Line>().ToArray();
                Check(lines.Length == exploded.Count && lines.Length > 0, pattern + ": expected hatch lines");
                string path = Path.Combine(folder, "pattern-" + pattern + ".svg");
                BlockSvgWriter.Write(saved, savedTr, modelRecord.ObjectId, path);
                var svg = XDocument.Load(path);
                var paths = svg.Root!.Elements(ns + "path").ToArray();
                Check(paths.Length == lines.Length + 1, pattern + ": incorrect line count");
                Check((string?)paths[0].Attribute("fill") == "none", pattern + ": boundary should not be filled");
                Check(paths.Skip(1).All(p => (string?)p.Attribute("stroke") == "rgb(19,76,0)"), pattern + ": wrong stroke color");
                for (int i = 0; i < lines.Length; i++)
                {
                    string Num(double value) => value.ToString("G17", System.Globalization.CultureInfo.InvariantCulture);
                    string expected = $"M {Num(lines[i].StartPoint.X)} {Num(-lines[i].StartPoint.Y)} L {Num(lines[i].EndPoint.X)} {Num(-lines[i].EndPoint.Y)}";
                    Check((string?)paths[i + 1].Attribute("d") == expected, pattern + ": segment geometry changed");
                    double mx = (lines[i].StartPoint.X + lines[i].EndPoint.X) / 2;
                    double my = (lines[i].StartPoint.Y + lines[i].EndPoint.Y) / 2;
                    Check(!(mx > 4 + 1e-8 && mx < 6 - 1e-8 && my > 4 + 1e-8 && my < 6 - 1e-8),
                        pattern + ": hatch line inside hole");
                }
                savedTable.UpgradeOpen();
                var outer = new BlockTableRecord { Name = "NestedPattern" };
                ObjectId outerId = savedTable.Add(outer);
                savedTr.AddNewlyCreatedDBObject(outer, true);
                var nested = new BlockReference(new Point3d(3, 5, 0), modelRecord.ObjectId)
                {
                    Rotation = Math.PI / 3,
                    ScaleFactors = new Scale3d(2)
                };
                outer.AppendEntity(nested);
                savedTr.AddNewlyCreatedDBObject(nested, true);
                string nestedPath = Path.Combine(folder, "pattern-nested-" + pattern + ".svg");
                BlockSvgWriter.Write(saved, savedTr, outerId, nestedPath);
                var nestedPaths = XDocument.Load(nestedPath).Root!.Elements(ns + "path").Skip(1).ToArray();
                Check(nestedPaths.Length == lines.Length, pattern + ": nested segment count changed");
                for (int i = 0; i < lines.Length; i++)
                {
                    Point3d a = lines[i].StartPoint.TransformBy(nested.BlockTransform);
                    Point3d b = lines[i].EndPoint.TransformBy(nested.BlockTransform);
                    string Num(double value) => value.ToString("G17", System.Globalization.CultureInfo.InvariantCulture);
                    string expected = $"M {Num(a.X)} {Num(-a.Y)} L {Num(b.X)} {Num(-b.Y)}";
                    Check((string?)nestedPaths[i].Attribute("d") == expected, pattern + ": nested transform changed");
                }
            }
            finally
            {
                foreach (DBObject item in exploded) item.Dispose();
                exploded.Dispose();
            }
            savedTr.Commit();
        }
    }

    private static void TestPatternBackground(string input, string folder)
    {
        using var db = new Database(false, true);
        db.ReadDwgFile(input, FileOpenMode.OpenForReadAndAllShare, false, "");
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        Check(table.Has("Dacasa"), "Dacasa block missing");
        var block = (BlockTableRecord)tr.GetObject(table["Dacasa"], OpenMode.ForRead);
        var hatch = block.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<Hatch>().Single();
        var objects = new DBObjectCollection();
        try
        {
            hatch.Explode(objects);
            var solids = objects.Cast<DBObject>().OfType<Solid>().ToArray();
            Check(solids.Length > 0 && objects.Cast<DBObject>().Any(o => o is Line), "Background or pattern is missing");
            string output = Path.Combine(folder, "Dacasa.svg");
            BlockSvgWriter.Write(db, tr, block.ObjectId, output);
            XNamespace ns = "http://www.w3.org/2000/svg";
            var paths = XDocument.Load(output).Root!.Elements(ns + "path").ToArray();
            var firstColor = solids[0].Color.ColorValue;
            string firstFill = $"rgb({firstColor.R},{firstColor.G},{firstColor.B})";
            int position = Array.FindIndex(paths, p => p.Attribute("fill")?.Value == firstFill);
            Check(position > 0, "Pattern background path missing");
            foreach (DBObject entity in objects)
            {
                if (entity is Solid solid)
                {
                    var c = solid.Color.ColorValue;
                    string color = $"rgb({c.R},{c.G},{c.B})";
                    string Num(double n) => n.ToString("G17", System.Globalization.CultureInfo.InvariantCulture);
                    string d = string.Join(" ", new short[] { 0, 1, 3, 2 }.Select((i, j) =>
                    {
                        var p = solid.GetPointAt(i);
                        return $"{(j == 0 ? "M" : "L")} {Num(p.X)} {Num(-p.Y)}";
                    })) + " Z";
                    Check(paths[position].Attribute("fill")?.Value == color &&
                        paths[position].Attribute("d")?.Value == d, "Background color or geometry changed");
                }
                else if (entity is Line)
                    Check(paths[position].Attribute("fill")?.Value == "none", "Pattern line order changed");
                else throw new InvalidOperationException("Unexpected test pattern entity: " + entity.GetType().Name);
                position++;
            }
        }
        finally { foreach (DBObject obj in objects) obj.Dispose(); objects.Dispose(); }
        tr.Commit();
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
