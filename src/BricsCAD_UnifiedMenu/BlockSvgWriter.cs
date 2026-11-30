using System.Globalization;
using System.Xml;
using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class BlockSvgWriter
{
    private sealed record Stroke(List<Point3d> Points, string Color, bool Filled = false);

    public static void Write(Database database, Transaction transaction, ObjectId recordId, string path)
    {
        var strokes = new List<Stroke>();
        var stack = new HashSet<ObjectId>();
        var layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        Collect(transaction, recordId, Matrix3d.Identity, layerTable["0"], "rgb(0,0,0)", stack, strokes);
        if (strokes.Count == 0) throw new InvalidOperationException("Görünür ve desteklenen geometri bulunamadı.");

        var points = strokes.SelectMany(s => s.Points).ToArray();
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
        foreach (var stroke in strokes)
        {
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
        string inheritedColor, HashSet<ObjectId> stack, List<Stroke> strokes)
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
                    Collect(tr, reference.BlockTableRecord, transform * reference.BlockTransform, layerId, rgb, stack, strokes);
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
