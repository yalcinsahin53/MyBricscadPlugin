using System.Globalization;
using System.Xml;
using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class BlockSvgWriter
{
    private sealed record Stroke(List<Point3d> Points, string Color, bool Filled = false);
    private sealed record HatchFill(List<List<Point3d>> Loops, string Color);

    public static void Write(Database database, Transaction transaction, ObjectId recordId, string path)
    {
        var strokes = new List<Stroke>();
        var hatches = new Dictionary<int, HatchFill>();
        var stack = new HashSet<ObjectId>();
        var layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        Collect(transaction, recordId, Matrix3d.Identity, layerTable["0"], "rgb(0,0,0)", stack, strokes, hatches);
        if (strokes.Count == 0) throw new InvalidOperationException("Görünür ve desteklenen geometri bulunamadı.");

        var points = strokes.SelectMany(s => s.Points).Concat(hatches.Values.SelectMany(h => h.Loops.SelectMany(l => l))).ToArray();
        double z = points[0].Z;
        if (points.Any(p => Math.Abs(p.Z - z) > 1e-7))
            throw new InvalidOperationException("3B veya XY düzlemine paralel olmayan geometri desteklenmiyor.");
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double size = Math.Max(maxX - minX, maxY - minY);
        if (!double.IsFinite(size) || size <= 1e-12)
            throw new InvalidOperationException("Geometri boyutları geçersiz veya sıfır.");
        double width = size * 0.004;
        double margin = width;
        double viewWidth = maxX - minX + margin * 2;
        double viewHeight = maxY - minY + margin * 2;

        using var writer = XmlWriter.Create(path, new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) });
        const string ns = "http://www.w3.org/2000/svg";
        writer.WriteStartElement("svg", ns);
        writer.WriteAttributeString("version", "1.1");
        writer.WriteAttributeString("viewBox", $"{Num(minX - margin)} {Num(-maxY - margin)} {Num(viewWidth)} {Num(viewHeight)}");
        writer.WriteAttributeString("width", Num(viewWidth));
        writer.WriteAttributeString("height", Num(viewHeight));
        writer.WriteAttributeString("data-dwg-units", database.Insunits.ToString());
        for (int index = 0; index < strokes.Count; index++)
        {
            var stroke = strokes[index];
            if (hatches.TryGetValue(index, out var hatch))
            {
                writer.WriteStartElement("path", ns);
                writer.WriteAttributeString("d", string.Join(" ", hatch.Loops.Select(loop =>
                    string.Join(" ", loop.Select((p, i) => $"{(i == 0 ? "M" : "L")} {Num(p.X)} {Num(-p.Y)}")) + " Z")));
                writer.WriteAttributeString("fill", hatch.Color);
                writer.WriteAttributeString("fill-rule", "evenodd");
                writer.WriteAttributeString("stroke", "none");
                writer.WriteEndElement();
                continue;
            }
            if (stroke.Points.Count == 1)
            {
                writer.WriteStartElement("circle", ns);
                writer.WriteAttributeString("cx", Num(stroke.Points[0].X));
                writer.WriteAttributeString("cy", Num(-stroke.Points[0].Y));
                writer.WriteAttributeString("r", Num(width / 2));
                writer.WriteAttributeString("fill", stroke.Color);
                writer.WriteEndElement();
                continue;
            }
            writer.WriteStartElement("path", ns);
            string data = string.Join(" ", stroke.Points.Select((p, i) => $"{(i == 0 ? "M" : "L")} {Num(p.X)} {Num(-p.Y)}"));
            writer.WriteAttributeString("d", stroke.Filled ? data + " Z" : data);
            writer.WriteAttributeString("fill", stroke.Filled ? stroke.Color : "none");
            writer.WriteAttributeString("stroke", stroke.Filled ? "none" : stroke.Color);
            if (!stroke.Filled) writer.WriteAttributeString("stroke-width", Num(width));
            writer.WriteAttributeString("stroke-linecap", "round");
            writer.WriteAttributeString("stroke-linejoin", "round");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static void Collect(Transaction tr, ObjectId recordId, Matrix3d transform, ObjectId inheritedLayer,
        string inheritedColor, HashSet<ObjectId> stack, List<Stroke> strokes, Dictionary<int, HatchFill> hatches)
    {
        if (!stack.Add(recordId)) throw new InvalidOperationException("İç içe bloklarda döngü bulundu.");
        try
        {
            var record = (BlockTableRecord)tr.GetObject(recordId, OpenMode.ForRead);
            if (record.IsFromExternalReference || record.IsFromOverlayReference)
                throw new InvalidOperationException("Dış referans içeren blok desteklenmiyor.");
            foreach (ObjectId id in record)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity || !entity.Visible) continue;
                var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
                ObjectId layerId = layer.Name == "0" ? inheritedLayer : entity.LayerId;
                layer = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                if (layer.IsOff || layer.IsFrozen) continue;
                var color = entity.Color;
                if (color.IsByBlock)
                    color = null;
                else if (color.IsByLayer)
                    color = layer.Color;
                string rgb = color == null ? inheritedColor : Rgb(color);
                if (entity is BlockReference reference)
                {
                    if (reference.AttributeCollection.Count > 0)
                        throw new InvalidOperationException("Öznitelikli bloklar SVG'ye henüz dönüştürülemiyor.");
                    Collect(tr, reference.BlockTableRecord, transform * reference.BlockTransform, layerId, rgb, stack, strokes, hatches);
                }
                else if (entity is Hatch hatch)
                {
                    var loops = ReadHatch(hatch, transform);
                    if (hatch.IsGradient)
                        throw new InvalidOperationException("Gradyanlı hatch henüz desteklenmiyor.");
                    if (string.Equals(hatch.PatternName, "SOLID", StringComparison.OrdinalIgnoreCase))
                    {
                        hatches.Add(strokes.Count, new HatchFill(loops, rgb));
                        strokes.Add(new Stroke(new List<Point3d>(), rgb));
                    }
                    else
                    {
                        hatches.Add(strokes.Count, new HatchFill(loops, "none"));
                        strokes.Add(new Stroke(new List<Point3d>(), "none"));
                        CollectPattern(hatch, transform, rgb, layer.Color, strokes);
                    }
                }
                else if (entity is Solid solid)
                {
                    var points = new short[] { 0, 1, 3, 2 }.Select(i => solid.GetPointAt(i).TransformBy(transform)).ToList();
                    strokes.Add(new Stroke(points, rgb, true));
                }

                else if (entity is DBPoint point)
                    strokes.Add(new Stroke(new List<Point3d> { point.Position.TransformBy(transform) }, rgb));
                else if (entity is Line line && line.StartPoint.DistanceTo(line.EndPoint) <= 1e-12)
                    strokes.Add(new Stroke(new List<Point3d> { line.StartPoint.TransformBy(transform) }, rgb));
                else if (entity is Curve curve)
                {
                    if (curve is Polyline polyline &&
                        Enumerable.Range(0, polyline.NumberOfVertices).Any(i => polyline.GetStartWidthAt(i) != 0 || polyline.GetEndWidthAt(i) != 0))
                        throw new InvalidOperationException("Genişlik atanmış polyline desteklenmiyor.");
                    var points = Sample(curve, transform);
                    strokes.Add(new Stroke(points, rgb));
                }
                else
                    throw new InvalidOperationException($"Desteklenmeyen nesne: {entity.GetType().Name}.");
            }
        }
        finally { stack.Remove(recordId); }
    }

    private static List<List<Point3d>> ReadHatch(Hatch hatch, Matrix3d transform)
    {
        if (!hatch.Normal.IsEqualTo(Vector3d.ZAxis))
            throw new InvalidOperationException("XY düzlemine paralel olmayan hatch desteklenmiyor.");
        var loops = new List<List<Point3d>>();
        for (int i = 0; i < hatch.NumberOfLoops; i++)
        {
            HatchLoop loop = hatch.GetLoopAt(i);
            var boundary = new List<Point3d>();
            if (loop.IsPolyline)
            {
                using var polyline = new Polyline();
                for (int j = 0; j < loop.Polyline.Count; j++)
                {
                    var vertex = loop.Polyline[j];
                    polyline.AddVertexAt(j, vertex.Vertex, vertex.Bulge, 0, 0);
                }
                polyline.Closed = true;
                boundary.AddRange(Sample(polyline, transform * Matrix3d.Displacement(new Vector3d(0, 0, hatch.Elevation))));
            }
            else
            {
                foreach (Curve2d edge in loop.Curves)
                {
                    if (edge is not LineSegment2d && edge is not CircularArc2d && edge is not EllipticalArc2d && edge is not NurbCurve2d)
                        throw new InvalidOperationException($"Desteklenmeyen hatch sınırı: {edge.GetType().Name}.");
                    var segment = edge.GetSamplePoints(edge is LineSegment2d ? 2 : 65)
                        .Select(p => new Point3d(p.X, p.Y, hatch.Elevation).TransformBy(transform)).ToList();
                    if (segment.Count < 2) throw new InvalidOperationException("Hatch sınır eğrisi okunamadı.");
                    if (edge.IsClosed()) segment.Add(segment[0]);
                    if (boundary.Count > 0)
                    {
                        double forward = boundary[^1].DistanceTo(segment[0]);
                        double reverse = boundary[^1].DistanceTo(segment[^1]);
                        if (reverse < forward) { segment.Reverse(); forward = reverse; }
                        double tolerance = Math.Max(1e-7, boundary[^1].DistanceTo(segment[^1]) * 1e-7);
                        if (forward > tolerance) throw new InvalidOperationException("Hatch sınırındaki eğriler birleşmiyor.");
                    }
                    boundary.AddRange(segment);
                }
            }
            if (boundary.Count < 3 || boundary.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z)))
                throw new InvalidOperationException("Hatch sınırı geçersiz.");
            double size = Math.Max(boundary.Max(p => p.X) - boundary.Min(p => p.X), boundary.Max(p => p.Y) - boundary.Min(p => p.Y));
            if (boundary[0].DistanceTo(boundary[^1]) > Math.Max(1e-7, size * 1e-7))
                throw new InvalidOperationException($"Hatch sınırı kapalı değil (döngü {i}, mesafe {boundary[0].DistanceTo(boundary[^1]):G6}, boyut {size:G6}).");
            loops.Add(boundary);
        }
        if (loops.Count == 0) throw new InvalidOperationException("Hatch sınırı bulunamadı.");
        var depths = loops.Select((loop, i) => loops.Where((other, j) => i != j && Contains(other, loop[0])).Count()).ToArray();
        return loops.Where((loop, i) => hatch.HatchStyle switch
        {
            HatchStyle.Normal => true,
            HatchStyle.Outer => depths[i] <= 1,
            HatchStyle.Ignore => depths[i] == 0,
            _ => throw new InvalidOperationException("Desteklenmeyen hatch stili.")
        }).ToList();
    }

    private static void CollectPattern(Hatch hatch, Matrix3d transform, string color, Teigha.Colors.Color layerColor, List<Stroke> strokes)
    {
        const int maxSegments = 100000;
        int count = hatch.NumberOfHatchLines;
        if (count <= 0)
            throw new InvalidOperationException("Hatch desen çizgileri hesaplanamadı veya boş.");
        if (count > maxSegments)
            throw new InvalidOperationException($"Hatch deseni çok yoğun ({count} çizgi; sınır {maxSegments}).");
        var entities = new DBObjectCollection();
        try
        {
            hatch.Explode(entities);
            if (entities.Count == 0 || entities.Count > maxSegments)
                throw new InvalidOperationException("Hatch desen geometrisi boş veya güvenli sınırı aşıyor.");
            foreach (DBObject item in entities)
            {
                if (item is Line line)
                    strokes.Add(new Stroke(new List<Point3d>
                    {
                        line.StartPoint.TransformBy(transform), line.EndPoint.TransformBy(transform)
                    }, color));
                else if (item is DBPoint point)
                    strokes.Add(new Stroke(new List<Point3d> { point.Position.TransformBy(transform) }, color));
                else if (item is Solid solid)
                {
                    var solidColor = solid.Color;
                    string fill = solidColor.IsByBlock ? color : Rgb(solidColor.IsByLayer ? layerColor : solidColor);
                    var points = new short[] { 0, 1, 3, 2 }.Select(i => solid.GetPointAt(i).TransformBy(transform)).ToList();
                    strokes.Add(new Stroke(points, fill, true));
                }
                else
                    throw new InvalidOperationException($"Desteklenmeyen hatch desen nesnesi: {item.GetType().Name}.");
            }
        }
        finally
        {
            foreach (DBObject item in entities) item.Dispose();
            entities.Dispose();
        }
    }

    private static bool Contains(List<Point3d> polygon, Point3d point)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static string Rgb(Teigha.Colors.Color color)
    {
        if (color.ColorIndex == 7) return "rgb(0,0,0)";
        var c = color.ColorValue;
        return $"rgb({c.R},{c.G},{c.B})";
    }

    private static List<Point3d> Sample(Curve curve, Matrix3d transform)
    {
        double start = curve.StartParam, end = curve.EndParam;
        if (!double.IsFinite(start) || !double.IsFinite(end) || end <= start)
            throw new InvalidOperationException($"Eğri parametreleri geçersiz: {curve.GetType().Name}.");
        int segments = curve is Line ? 1 : Math.Clamp((int)Math.Ceiling((end - start) * 32), 32, 8192);
        var result = new List<Point3d>(segments + 1);
        for (int i = 0; i <= segments; i++)
        {
            Point3d p = curve.GetPointAtParameter(start + (end - start) * i / segments).TransformBy(transform);
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z))
                throw new InvalidOperationException("Geometride geçersiz koordinat bulundu.");
            result.Add(p);
        }
        return result;
    }

    private static string Num(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
