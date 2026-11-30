using System.IO;
using System.Xml.Linq;
using BricsCadUnifiedMenu;
using BcadApplication = Bricscad.ApplicationServices.Application;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(WidePolylineTests))]

public sealed class WidePolylineTests
{
    [CommandMethod("BLOCKSVGWIDETEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            var db = BcadApplication.DocumentManager.MdiActiveDocument.Database;
            using var tr = db.TransactionManager.StartTransaction();
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            string[] names = { "Straight", "Taper", "Corner", "Unequal", "Arc", "ArcTaper",
                "Closed", "ArcJoin", "ReverseArc", "Sharp", "Mixed" };
            bool extra = Environment.GetEnvironmentVariable("BLOCK_WIDE_EXTRA") == "1";
            if (extra)
                names = new[] { "FatArc", "LargeArc", "HalfArc", "UTurn", "Short", "ClosedTaper",
                    "ArcJoinTaper", "CornerZero", "OffsetNormal", "ConstWidth", "TwoArcs", "Legacy" };
            foreach (var (name, index) in names.Select((name, index) => (name, index)))
            {
                var record = new BlockTableRecord { Name = "Wide" + name };
                var id = table.Add(record);
                tr.AddNewlyCreatedDBObject(record, true);
                var source = CreatePolyline(name);
                Entity polyline = source;
                if (name == "Legacy")
                {
                    polyline = source.ConvertTo(false);
                    source.Dispose();
                }
                polyline.Color = Teigha.Colors.Color.FromRgb(255, 40, 40);
                record.AppendEntity(polyline);
                tr.AddNewlyCreatedDBObject(polyline, true);
                string path = Path.Combine(folder, "wide-" + name + ".svg");
                var warnings = BlockSvgWriter.Write(db, tr, id, path);
                if (!warnings.Any(w => w.Contains("polyline", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException(name + ": approximate geometry warning missing.");
                XNamespace ns = "http://www.w3.org/2000/svg";
                var paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
                if (!paths.Any(p => (string?)p.Attribute("fill") == "rgb(255,40,40)"))
                    throw new InvalidOperationException(name + ": no filled polyline geometry.");
                if (name is "Straight" or "Legacy" &&
                    (string?)paths[0].Attribute("d") != "M 0 -2 L 10 -2 L 10 2 L 0 2 Z")
                    throw new InvalidOperationException(name + ": incorrect constant-width geometry.");
                if (name == "Taper" && (string?)paths[0].Attribute("d") != "M 0 -2 L 10 -0 L 10 -0 L 0 2 Z")
                    throw new InvalidOperationException("Incorrect tapered polyline geometry.");
                double spacing = extra ? 40 : 25;
                var reference = new BlockReference(new Point3d((index % 4) * spacing, -(index / 4) * spacing, 0), id);
                model.AppendEntity(reference);
                tr.AddNewlyCreatedDBObject(reference, true);
            }
            TestNestedTransformAndOrder(db, tr, table, folder);
            TestLegacyAndRepeatedVertices(db, tr, table, folder);
            tr.Commit();
            File.WriteAllText(Path.Combine(folder, "wide-result.txt"), "PASS: " + string.Join(", ", names));
        }
        catch (System.Exception ex) { File.WriteAllText(Path.Combine(folder, "wide-result.txt"), "FAIL: " + ex); }
    }

    private static void TestLegacyAndRepeatedVertices(Database db, Transaction tr, BlockTable table, string folder)
    {
        var legacyRecord = new BlockTableRecord { Name = "WideLegacyDefaults" };
        ObjectId legacyId = table.Add(legacyRecord);
        tr.AddNewlyCreatedDBObject(legacyRecord, true);
        var legacy = new Polyline2d(Poly2dType.SimplePoly,
            new Point3dCollection { new(0, 0, 0), new(10, 0, 0) }, 0, false, 6, 6, new DoubleCollection { 0, 0 });
        legacyRecord.AppendEntity(legacy);
        tr.AddNewlyCreatedDBObject(legacy, true);
        legacy.DefaultStartWidth = 6;
        legacy.DefaultEndWidth = 6;
        string legacyPath = Path.Combine(folder, "wide-legacy-defaults.svg");
        var warnings = BlockSvgWriter.Write(db, tr, legacyId, legacyPath);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var legacyPathElement = XDocument.Load(legacyPath).Root!.Element(ns + "path")!;
        if (warnings.Count != 0 || (string?)legacyPathElement.Attribute("fill") != "none")
            throw new InvalidOperationException("Legacy zero-width vertices must remain thin despite nonzero defaults.");
        if (legacy.IsErased || legacy.Cast<ObjectId>().Count() != 2)
            throw new InvalidOperationException("Legacy conversion modified the source.");

        var repeatedRecord = new BlockTableRecord { Name = "WideRepeatedVertices" };
        ObjectId repeatedId = table.Add(repeatedRecord);
        tr.AddNewlyCreatedDBObject(repeatedRecord, true);
        var repeated = new Polyline();
        repeated.AddVertexAt(0, new Point2d(0, 0), 0, 4, 4);
        repeated.AddVertexAt(1, new Point2d(10, 0), 0, 4, 4);
        repeated.AddVertexAt(2, new Point2d(10, 0), 0, 4, 4);
        repeated.AddVertexAt(3, new Point2d(10, 10), 0, 4, 4);
        repeatedRecord.AppendEntity(repeated);
        tr.AddNewlyCreatedDBObject(repeated, true);
        string repeatedPath = Path.Combine(folder, "wide-repeated.svg");
        BlockSvgWriter.Write(db, tr, repeatedId, repeatedPath);
        var paths = XDocument.Load(repeatedPath).Root!.Elements(ns + "path").ToArray();
        if (paths.Length != 2 || !((string)paths[0].Attribute("d")!).Contains("L 8 -2"))
            throw new InvalidOperationException("Repeated vertices broke the polyline corner.");

        var tiltedRecord = new BlockTableRecord { Name = "WideThickness" };
        ObjectId tiltedId = table.Add(tiltedRecord);
        tr.AddNewlyCreatedDBObject(tiltedRecord, true);
        var thick = CreatePolyline("Straight");
        thick.Thickness = 2;
        tiltedRecord.AppendEntity(thick);
        tr.AddNewlyCreatedDBObject(thick, true);
        bool rejected = false;
        try { BlockSvgWriter.Write(db, tr, tiltedId, Path.Combine(folder, "wide-thickness.svg")); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Üç boyutlu")) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("3D polyline thickness should be rejected.");

        var fittedRecord = new BlockTableRecord { Name = "WideFittedLegacy" };
        ObjectId fittedId = table.Add(fittedRecord);
        tr.AddNewlyCreatedDBObject(fittedRecord, true);
        using var source = CreatePolyline("Corner");
        var fitted = source.ConvertTo(false);
        fittedRecord.AppendEntity(fitted);
        tr.AddNewlyCreatedDBObject(fitted, true);
        fitted.CurveFit();
        rejected = false;
        try { BlockSvgWriter.Write(db, tr, fittedId, Path.Combine(folder, "wide-fitted.svg")); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("eski 2B polyline")) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("Wide fitted legacy polylines should be rejected.");
    }

    private static void TestNestedTransformAndOrder(Database db, Transaction tr, BlockTable table, string folder)
    {
        var inner = new BlockTableRecord { Name = "WideTransformInner" };
        ObjectId innerId = table.Add(inner);
        tr.AddNewlyCreatedDBObject(inner, true);
        var polyline = CreatePolyline("Straight");
        polyline.Color = Teigha.Colors.Color.FromRgb(255, 40, 40);
        inner.AppendEntity(polyline);
        tr.AddNewlyCreatedDBObject(polyline, true);
        var outer = new BlockTableRecord { Name = "WideTransformOuter" };
        ObjectId outerId = table.Add(outer);
        tr.AddNewlyCreatedDBObject(outer, true);
        var reference = new BlockReference(new Point3d(10, 20, 0), innerId)
        {
            Rotation = Math.PI / 2,
            ScaleFactors = new Scale3d(2, 3, 1)
        };
        outer.AppendEntity(reference);
        tr.AddNewlyCreatedDBObject(reference, true);
        var line = new Line(new Point3d(0, 0, 0), new Point3d(1, 0, 0))
        {
            Color = Teigha.Colors.Color.FromRgb(0, 0, 255)
        };
        outer.AppendEntity(line);
        tr.AddNewlyCreatedDBObject(line, true);
        string path = Path.Combine(folder, "wide-transform.svg");
        BlockSvgWriter.Write(db, tr, outerId, path);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        if (paths.Length != 2 || (string?)paths[0].Attribute("fill") != "rgb(255,40,40)" ||
            (string?)paths[1].Attribute("stroke") != "rgb(0,0,255)")
            throw new InvalidOperationException("Wide polyline draw order or color failed.");
        string[] tokens = ((string)paths[0].Attribute("d")!).Split(' ');
        double x = double.Parse(tokens[1], System.Globalization.CultureInfo.InvariantCulture);
        double y = double.Parse(tokens[2], System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(x - 4) > 1e-8 || Math.Abs(y + 20) > 1e-8)
            throw new InvalidOperationException("Wide polyline nested nonuniform transformation failed.");
        var order = (DrawOrderTable)tr.GetObject(outer.DrawOrderTableId, OpenMode.ForWrite);
        order.MoveToBottom(new ObjectIdCollection { line.ObjectId });
        BlockSvgWriter.Write(db, tr, outerId, path);
        paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        if ((string?)paths[0].Attribute("stroke") != "rgb(0,0,255)" ||
            (string?)paths[1].Attribute("fill") != "rgb(255,40,40)")
            throw new InvalidOperationException("Reversed wide polyline draw order failed.");
        reference.ScaleFactors = new Scale3d(-2, 3, 1);
        reference.Rotation = 0;
        BlockSvgWriter.Write(db, tr, outerId, path);
        paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        tokens = ((string)paths[1].Attribute("d")!).Split(' ');
        x = double.Parse(tokens[1], System.Globalization.CultureInfo.InvariantCulture);
        y = double.Parse(tokens[2], System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(x - 10) > 1e-8 || Math.Abs(y + 26) > 1e-8)
            throw new InvalidOperationException("Mirrored wide polyline transformation failed.");
        var hatch = new Hatch { Color = Teigha.Colors.Color.FromRgb(20, 200, 30) };
        outer.AppendEntity(hatch);
        tr.AddNewlyCreatedDBObject(hatch, true);
        hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
        hatch.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(10, 0), new(10, 10), new(0, 10) },
            new DoubleCollection { 0, 0, 0, 0 });
        hatch.EvaluateHatch(true);
        BlockSvgWriter.Write(db, tr, outerId, path);
        paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        if (paths.Length != 3 || (string?)paths[1].Attribute("fill") != "rgb(255,40,40)" ||
            (string?)paths[2].Attribute("fill") != "rgb(20,200,30)")
            throw new InvalidOperationException("Hatch should follow wide polyline in draw order.");
        order.MoveToBottom(new ObjectIdCollection { hatch.ObjectId });
        BlockSvgWriter.Write(db, tr, outerId, path);
        paths = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        if ((string?)paths[0].Attribute("fill") != "rgb(20,200,30)" ||
            (string?)paths[2].Attribute("fill") != "rgb(255,40,40)")
            throw new InvalidOperationException("Hatch should precede wide polyline in draw order.");
    }

    private static Polyline CreatePolyline(string name)
    {
        var p = new Polyline();
        double bulge = name switch
        {
            "Arc" or "ArcTaper" or "ArcJoin" or "FatArc" or "ArcJoinTaper" or "TwoArcs" => Math.Tan(Math.PI / 8),
            "LargeArc" => Math.Tan(3 * Math.PI / 8),
            "HalfArc" => 1,
            "ReverseArc" => -Math.Tan(Math.PI / 8),
            _ => 0
        };
        double width = name == "FatArc" ? 20 : 4;
        p.AddVertexAt(0, new Point2d(0, 0), bulge, width, name is "Taper" or "ArcTaper" or "CornerZero" ? 0 : width);
        p.AddVertexAt(1, new Point2d(name == "Short" ? 2 : 10, 0), name == "TwoArcs" ? -Math.Tan(Math.PI / 8) : 0,
            name == "Unequal" ? 2 : name == "Mixed" ? 0 : 4,
            name == "Mixed" ? 0 : 4);
        if (name is "Corner" or "Unequal" or "Closed" or "ArcJoin" or "Mixed" or "Short" or
            "ClosedTaper" or "ArcJoinTaper" or "CornerZero" or "TwoArcs")
            p.AddVertexAt(2, new Point2d(10, 10), 0, 4, 4);
        if (name == "Sharp") p.AddVertexAt(2, new Point2d(1, 2), 0, 4, 4);
        if (name == "UTurn") p.AddVertexAt(2, new Point2d(0, 0), 0, 4, 4);
        if (name is "Closed" or "ClosedTaper") p.Closed = true;
        if (name == "ClosedTaper") p.SetStartWidthAt(2, 1);
        if (name == "ArcJoinTaper") p.SetEndWidthAt(0, 1);
        if (name == "ConstWidth") p.ConstantWidth = 6;
        if (name == "OffsetNormal") { p.Normal = -Vector3d.ZAxis; p.Elevation = 3; }
        return p;
    }
}
