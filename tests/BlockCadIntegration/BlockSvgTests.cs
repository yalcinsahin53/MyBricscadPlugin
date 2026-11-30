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
            TestLinearGradient(folder);
            message += "\nPASS: linear, shifted linear and cylindrical gradients, holes, transforms, draw order and approximate fallback.";
            TestInverseSpherical(folder);
            message += "\nPASS: restricted INVSPHERICAL gradients, nested transform and approximate fallback.";
            string? gradientSample = Environment.GetEnvironmentVariable("BLOCK_SVG_GRADIENT_SAMPLE");
            if (!string.IsNullOrWhiteSpace(gradientSample))
            {
                using var source = new Database(false, true);
                source.ReadDwgFile(gradientSample, FileOpenMode.OpenForReadAndAllShare, false, "");
                using var tr = source.TransactionManager.StartTransaction();
                var table = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForRead);
                Check(table.Has("Cupe"), "Cupe block missing");
                var warnings = BlockSvgWriter.Write(source, tr, table["Cupe"], Path.Combine(folder, "gradient-Cupe.svg"));
                Check(warnings.Count == 0, "Validated Cupe unexpectedly used fallback");
                tr.Commit();
                message += "\nPASS: actual Cupe gradient exported to SVG.";
            }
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

    private static void TestLinearGradient(string folder)
    {
        using var db = new Database(true, true);
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
        var record = new BlockTableRecord { Name = "LinearGradient" };
        ObjectId id = table.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
        var pattern = new Hatch { Color = Teigha.Colors.Color.FromRgb(19, 76, 0) };
        record.AppendEntity(pattern);
        tr.AddNewlyCreatedDBObject(pattern, true);
        pattern.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
        pattern.PatternScale = 20;
        pattern.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
        pattern.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(100, 0), new(100, 100), new(0, 100) },
            new DoubleCollection { 0, 0, 0, 0 });
        pattern.EvaluateHatch(true);
        var gradient = new Hatch { HatchObjectType = HatchObjectType.GradientObject };
        record.AppendEntity(gradient);
        tr.AddNewlyCreatedDBObject(gradient, true);
        gradient.SetGradient(GradientPatternType.PreDefinedGradient, "LINEAR");
        gradient.SetGradientColors(new[] {
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
        });
        gradient.GradientOneColorMode = false;
        gradient.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(100, 0), new(100, 100), new(0, 100) },
            new DoubleCollection { 0, 0, 0, 0 });
        gradient.AppendLoop(HatchLoopTypes.Default,
            new Point2dCollection { new(40, 40), new(60, 40), new(60, 60), new(40, 60) },
            new DoubleCollection { 0, 0, 0, 0 });
        gradient.EvaluateHatch(true);
        var order = (DrawOrderTable)tr.GetObject(record.DrawOrderTableId, OpenMode.ForWrite);
        order.MoveToBottom(new ObjectIdCollection { gradient.ObjectId });
        XNamespace ns = "http://www.w3.org/2000/svg";
        string path = Path.Combine(folder, "gradient-linear.svg");
        Check(BlockSvgWriter.Write(db, tr, id, path).Count == 0, "Validated linear gradient unexpectedly used fallback");
        var doc = XDocument.Load(path);
        var definition = doc.Root!.Element(ns + "defs")!.Element(ns + "linearGradient")!;
        var stops = definition.Elements(ns + "stop").ToArray();
        Check(stops.Length == 129, "Gradient stops missing");
        Check((string?)stops[0].Attribute("stop-color") == "rgb(255,255,0)" &&
              (string?)stops[^1].Attribute("stop-color") == "rgb(255,255,255)", "Gradient colors changed");
        var paths = doc.Root.Elements(ns + "path").ToArray();
        Check(((string?)paths[0].Attribute("fill"))!.StartsWith("url(#gradient"), "Gradient draw order not preserved");
        Check(((string?)paths[0].Attribute("d"))!.Count(c => c == 'M') == 2, "Gradient hole missing");
        Check(paths.Skip(1).Any(p => (string?)p.Attribute("stroke") == "rgb(19,76,0)"), "Pattern missing over gradient");
        var outer = new BlockTableRecord { Name = "NestedGradient" };
        ObjectId outerId = table.Add(outer);
        tr.AddNewlyCreatedDBObject(outer, true);
        var nested = new BlockReference(new Point3d(20, 10, 0), id) { Rotation = Math.PI / 2, ScaleFactors = new Scale3d(2) };
        outer.AppendEntity(nested);
        tr.AddNewlyCreatedDBObject(nested, true);
        string nestedPath = Path.Combine(folder, "gradient-nested.svg");
        BlockSvgWriter.Write(db, tr, outerId, nestedPath);
        var nestedGradient = XDocument.Load(nestedPath).Root!.Element(ns + "defs")!.Element(ns + "linearGradient")!;
        Check((string?)nestedGradient.Attribute("gradientTransform") != (string?)definition.Attribute("gradientTransform"),
            "Nested gradient transform missing");
        gradient.GradientAngle = Math.PI / 4;
        string angledPath = Path.Combine(folder, "gradient-angle45.svg");
        BlockSvgWriter.Write(db, tr, id, angledPath);
        gradient.GradientShift = 1;
        CheckFallback(db, tr, id, Path.Combine(folder, "gradient-shift-fallback.svg"));
        foreach (double angle in new[] { 0.0, Math.PI / 2 })
        {
            gradient.GradientAngle = angle;
            foreach (float shift in new[] { 0.5f, 1f })
            {
                gradient.GradientShift = shift;
                string angleName = angle == 0 ? "0" : "90";
                string shiftName = shift == 1 ? "1" : "05";
                string shiftedPath = Path.Combine(folder, "gradient-shift-" + angleName + "-" + shiftName + ".svg");
                BlockSvgWriter.Write(db, tr, id, shiftedPath);
                var shifted = XDocument.Load(shiftedPath).Root!.Element(ns + "defs")!.Element(ns + "linearGradient")!;
                var shiftedStops = shifted.Elements(ns + "stop").ToArray();
                var expected = gradient.EvaluateGradientColorAt(shift / 4).ColorValue;
                Check((string?)shiftedStops[0].Attribute("stop-color") == $"rgb({expected.R},{expected.G},{expected.B})",
                    "Shifted gradient start color changed");
                Check((string?)shiftedStops[^1].Attribute("stop-color") == "rgb(255,255,255)",
                    "Shifted gradient end color changed");
            }
        }
        gradient.GradientShift = 0;
        gradient.GradientAngle = 0;
        gradient.SetGradientColors(new[] {
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
            new GradientColor(Teigha.Colors.Color.FromRgb(0, 0, 255), 1)
        });
        gradient.GradientOneColorMode = true;
        string singlePath = Path.Combine(folder, "gradient-single.svg");
        BlockSvgWriter.Write(db, tr, id, singlePath);
        gradient.GradientOneColorMode = false;
        gradient.SetGradientColors(new[] {
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
        });
        gradient.GradientAngle = 0;
        foreach (string type in new[] { "CYLINDER", "INVCYLINDER" })
        {
            gradient.SetGradient(GradientPatternType.PreDefinedGradient, type);
            string cylinderPath = Path.Combine(folder, "gradient-" + type + ".svg");
            BlockSvgWriter.Write(db, tr, id, cylinderPath);
            var cylinder = XDocument.Load(cylinderPath).Root!.Element(ns + "defs")!.Element(ns + "linearGradient")!;
            var colors = cylinder.Elements(ns + "stop").ToArray();
            Check((string?)colors[64].Attribute("stop-color") ==
                (type == "CYLINDER" ? "rgb(255,255,255)" : "rgb(255,255,0)"), type + ": incorrect center color");
            gradient.GradientAngle = Math.PI / 4;
            BlockSvgWriter.Write(db, tr, id, Path.Combine(folder, "gradient-" + type + "-angle45.svg"));
            gradient.GradientAngle = 0;
        }
        gradient.SetGradient(GradientPatternType.PreDefinedGradient, "INVSPHERICAL");
        CheckFallback(db, tr, id, Path.Combine(folder, "gradient-spherical-fallback.svg"));
        string nestedFallback = Path.Combine(folder, "gradient-nested-fallback.svg");
        CheckFallback(db, tr, outerId, nestedFallback);
        var fallbackElements = XDocument.Load(nestedFallback).Root!.Elements().ToArray();
        int fallbackIndex = Array.FindIndex(fallbackElements, e => e.Attribute("data-gradient-approximation") != null);
        int patternIndex = Array.FindIndex(fallbackElements, e => (string?)e.Attribute("stroke") == "rgb(19,76,0)");
        Check(fallbackIndex >= 0 && patternIndex > fallbackIndex, "Pattern must remain above nested fallback gradient");
        foreach (string type in new[] { "SPHERICAL", "HEMISPHERICAL", "INVHEMISPHERICAL", "CURVED", "INVCURVED" })
        {
            gradient.SetGradient(GradientPatternType.PreDefinedGradient, type);
            CheckFallback(db, tr, id, Path.Combine(folder, "gradient-fallback-" + type + ".svg"));
        }
        var wide = new BlockTableRecord { Name = "WideGradients" };
        ObjectId wideId = table.Add(wide);
        tr.AddNewlyCreatedDBObject(wide, true);
        var wideHatch = new Hatch { HatchObjectType = HatchObjectType.GradientObject, GradientOneColorMode = false };
        wide.AppendEntity(wideHatch);
        tr.AddNewlyCreatedDBObject(wideHatch, true);
        wideHatch.SetGradient(GradientPatternType.PreDefinedGradient, "LINEAR");
        wideHatch.SetGradientColors(new[] {
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
        });
        wideHatch.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(200, 0), new(200, 100), new(0, 100) },
            new DoubleCollection { 0, 0, 0, 0 });
        wideHatch.EvaluateHatch(true);
        foreach (string type in new[] { "LINEAR", "CYLINDER", "INVCYLINDER" })
        {
            wideHatch.SetGradient(GradientPatternType.PreDefinedGradient, type);
            foreach (double angle in new[] { 0.0, Math.PI / 4 })
            {
                wideHatch.GradientAngle = angle;
                string angleName = angle == 0 ? "0" : "45";
                BlockSvgWriter.Write(db, tr, wideId, Path.Combine(folder, "gradient-wide-" + type + "-" + angleName + ".svg"));
            }
        }
        wideHatch.SetGradient(GradientPatternType.PreDefinedGradient, "LINEAR");
        wideHatch.GradientAngle = 0;
        wideHatch.GradientShift = 1;
        BlockSvgWriter.Write(db, tr, wideId, Path.Combine(folder, "gradient-wide-shift.svg"));
        var triangle = new BlockTableRecord { Name = "ShiftedTriangle" };
        ObjectId triangleId = table.Add(triangle);
        tr.AddNewlyCreatedDBObject(triangle, true);
        var triangleHatch = new Hatch { HatchObjectType = HatchObjectType.GradientObject, GradientOneColorMode = false };
        triangle.AppendEntity(triangleHatch);
        tr.AddNewlyCreatedDBObject(triangleHatch, true);
        triangleHatch.SetGradient(GradientPatternType.PreDefinedGradient, "LINEAR");
        triangleHatch.SetGradientColors(new[] {
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
            new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
        });
        triangleHatch.GradientShift = 1;
        triangleHatch.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(100, 0), new(50, 100) },
            new DoubleCollection { 0, 0, 0 });
        triangleHatch.EvaluateHatch(true);
        CheckFallback(db, tr, triangleId, Path.Combine(folder, "gradient-shift-triangle-fallback.svg"));
        tr.Commit();
    }

    private static void TestInverseSpherical(string folder)
    {
        using var db = new Database(true, true);
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
        XNamespace ns = "http://www.w3.org/2000/svg";
        foreach (int width in new[] { 200, 250, 300, 350 })
        {
            var record = new BlockTableRecord { Name = "InverseSpherical" + width };
            ObjectId id = table.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
            var hatch = new Hatch { HatchObjectType = HatchObjectType.GradientObject };
            record.AppendEntity(hatch);
            tr.AddNewlyCreatedDBObject(hatch, true);
            hatch.SetGradient(GradientPatternType.PreDefinedGradient, "INVSPHERICAL");
            hatch.SetGradientColors(new[] {
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
            });
            hatch.GradientOneColorMode = false;
            hatch.AppendLoop(HatchLoopTypes.External,
                new Point2dCollection { new(0, 0), new(width, 0), new(width, 100), new(0, 100) },
                new DoubleCollection { 0, 0, 0, 0 });
            hatch.EvaluateHatch(true);
            foreach (double angle in new[] { 0.0, Math.PI / 2 })
            {
                hatch.GradientAngle = angle;
                string path = Path.Combine(folder, $"gradient-invspherical-{width}-{(angle == 0 ? 0 : 90)}.svg");
                Check(BlockSvgWriter.Write(db, tr, id, path).Count == 0, "Validated inverse-spherical gradient unexpectedly used fallback");
                var radial = XDocument.Load(path).Root!.Element(ns + "defs")!.Element(ns + "radialGradient")!;
                Check((string?)radial.Attribute("r") == (width / 2).ToString(), "Unexpected radial gradient radius");
                var colors = radial.Elements(ns + "stop").ToArray();
                Check((string?)colors[0].Attribute("stop-color") == "rgb(255,255,0)" &&
                      (string?)colors[^1].Attribute("stop-color") == "rgb(255,255,255)", "Radial gradient colors changed");
            }
            hatch.GradientAngle = Math.PI / 4;
            CheckFallback(db, tr, id, Path.Combine(folder, "gradient-radial-angle-fallback.svg"));
            hatch.GradientAngle = 0;
            hatch.GradientShift = 1;
            CheckFallback(db, tr, id, Path.Combine(folder, "gradient-radial-shift-fallback.svg"));
            hatch.GradientShift = 0;
            if (width == 300)
            {
                hatch.AppendLoop(HatchLoopTypes.Default,
                    new Point2dCollection { new(100, 25), new(200, 25), new(200, 75), new(100, 75) },
                    new DoubleCollection { 0, 0, 0, 0 });
                hatch.EvaluateHatch(true);
                CheckFallback(db, tr, id, Path.Combine(folder, "gradient-radial-hole-fallback.svg"));
                hatch.RemoveLoopAt(1);
                hatch.EvaluateHatch(true);
                hatch.SetGradientColors(new[] {
                    new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
                    new GradientColor(Teigha.Colors.Color.FromRgb(0, 0, 255), 1)
                });
                BlockSvgWriter.Write(db, tr, id, Path.Combine(folder, "gradient-invspherical-contrast.svg"));
                var outer = new BlockTableRecord { Name = "NestedInverseSpherical" };
                ObjectId outerId = table.Add(outer);
                tr.AddNewlyCreatedDBObject(outer, true);
                var reference = new BlockReference(new Point3d(20, 10, 0), id)
                {
                    Rotation = Math.PI / 2,
                    ScaleFactors = new Scale3d(2)
                };
                outer.AppendEntity(reference);
                tr.AddNewlyCreatedDBObject(reference, true);
                string nestedPath = Path.Combine(folder, "gradient-invspherical-nested.svg");
                BlockSvgWriter.Write(db, tr, outerId, nestedPath);
                var nested = XDocument.Load(nestedPath).Root!.Element(ns + "defs")!.Element(ns + "radialGradient")!;
                string matrix = (string)nested.Attribute("gradientTransform")!;
                Check(matrix.StartsWith("matrix(") && matrix.EndsWith(")"), "Nested radial gradient matrix missing");
                double[] actual = matrix.Substring(7, matrix.Length - 8).Split(' ')
                    .Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                double[] expected = { 0, -2, -2, 0, 20, -10 };
                Check(actual.Length == expected.Length && actual.Zip(expected, (a, b) => Math.Abs(a - b) < 1e-10).All(x => x),
                    "Nested radial gradient transform changed");
            }
        }
        foreach (var example in new[] {
            (Name: "Narrow", Points: new Point2dCollection { new(0, 0), new(150, 0), new(150, 100), new(0, 100) }),
            (Name: "Wide", Points: new Point2dCollection { new(0, 0), new(400, 0), new(400, 100), new(0, 100) }),
            (Name: "Triangle", Points: new Point2dCollection { new(0, 0), new(300, 0), new(150, 100) })
        })
        {
            var record = new BlockTableRecord { Name = "InverseSpherical" + example.Name };
            ObjectId id = table.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
            var hatch = new Hatch { HatchObjectType = HatchObjectType.GradientObject };
            record.AppendEntity(hatch);
            tr.AddNewlyCreatedDBObject(hatch, true);
            hatch.SetGradient(GradientPatternType.PreDefinedGradient, "INVSPHERICAL");
            hatch.SetGradientColors(new[] {
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
            });
            var bulges = new DoubleCollection();
            foreach (Point2d point in example.Points) bulges.Add(0);
            hatch.AppendLoop(HatchLoopTypes.External, example.Points, bulges);
            hatch.EvaluateHatch(true);
            CheckFallback(db, tr, id, Path.Combine(folder, "gradient-radial-" + example.Name + "-fallback.svg"));
        }
        tr.Commit();
    }

    private static void CheckFallback(Database db, Transaction tr, ObjectId id, string path)
    {
        var warnings = BlockSvgWriter.Write(db, tr, id, path);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var root = XDocument.Load(path).Root!;
        Check(warnings.Count == 1 && warnings[0].Contains("doğrusal yaklaşık"), "Fallback warning missing");
        Check(root.Element(ns + "defs")!.Elements(ns + "linearGradient").Any() &&
              root.Elements(ns + "path").Any(p => (string?)p.Attribute("data-gradient-approximation") == warnings[0]),
            "Fallback SVG or persistent warning missing");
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
