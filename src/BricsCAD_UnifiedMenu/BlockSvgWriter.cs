using System.Globalization;
using System.Xml;
using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class BlockSvgWriter
{
    private sealed record Stroke(List<Point3d> Points, string Color, bool Filled = false, bool ApproximateWidePolyline = false);
    internal sealed record GradientFill(Point3d Start, Point3d End, Point3d Origin, Point3d XAxis, Point3d YAxis,
        List<string> Colors, bool Radial = false, double Radius = 0, string? Approximation = null);
    private sealed record HatchFill(List<List<Point3d>> Loops, string Color, GradientFill? Gradient = null);
    private sealed record SvgText(string Value, string Color, string Font, double Height, string Anchor,
        string Baseline, Point3d Origin, Point3d XAxis, Point3d YAxis, List<Point3d> Bounds);
    private sealed record WideSegment(List<Point3d> Left, List<Point3d> Right, bool HasWidth);

    public static IReadOnlyList<string> Write(Database database, Transaction transaction, ObjectId recordId, string path,
        BlockSvgTextOptions? textOptions = null, Extents3d? tileBounds = null, GradientFill? tileGradient = null,
        bool qgisStrokeWidth = false)
    {
        var strokes = new List<Stroke>();
        var hatches = new Dictionary<int, HatchFill>();
        var texts = new Dictionary<int, SvgText>();
        var stack = new HashSet<ObjectId>();
        var layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        Collect(transaction, recordId, Matrix3d.Identity, layerTable["0"], "rgb(0,0,0)", stack, strokes, hatches,
            texts, textOptions ?? BlockSvgTextOptions.None, null, tileGradient);
        if (strokes.Count == 0) throw new InvalidOperationException("Görünür ve desteklenen geometri bulunamadı.");

        var points = strokes.SelectMany(s => s.Points).Concat(hatches.Values.SelectMany(h => h.Loops.SelectMany(l => l)))
            .Concat(texts.Values.SelectMany(t => t.Bounds)).ToArray();
        if (points.Length == 0) throw new InvalidOperationException("Görünür ve desteklenen geometri bulunamadı.");
        double z = points[0].Z;
        if (points.Any(p => Math.Abs(p.Z - z) > 1e-7))
            throw new InvalidOperationException("3B veya XY düzlemine paralel olmayan geometri desteklenmiyor.");
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        if (tileBounds is Extents3d bounds)
        {
            minX = bounds.MinPoint.X; maxX = bounds.MaxPoint.X;
            minY = bounds.MinPoint.Y; maxY = bounds.MaxPoint.Y;
            if (!double.IsFinite(minX) || !double.IsFinite(maxX) || !double.IsFinite(minY) ||
                !double.IsFinite(maxY) || maxX <= minX || maxY <= minY)
                throw new InvalidOperationException("SVG karo sınırları geçersiz.");
        }
        double size = Math.Max(maxX - minX, maxY - minY);
        if (!double.IsFinite(size) || size <= 1e-12)
            throw new InvalidOperationException("Geometri boyutları geçersiz veya sıfır.");
        double width = size * 0.004;
        double margin = tileBounds.HasValue ? 0 : width;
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
        if (hatches.Values.Any(h => h.Gradient != null))
        {
            writer.WriteStartElement("defs", ns);
            foreach (var entry in hatches.Where(h => h.Value.Gradient != null))
            {
                var gradient = entry.Value.Gradient!;
                writer.WriteStartElement(gradient.Radial ? "radialGradient" : "linearGradient", ns);
                writer.WriteAttributeString("id", "gradient" + entry.Key);
                writer.WriteAttributeString("gradientUnits", "userSpaceOnUse");
                if (gradient.Radial)
                {
                    writer.WriteAttributeString("cx", Num(gradient.Start.X));
                    writer.WriteAttributeString("cy", Num(gradient.Start.Y));
                    writer.WriteAttributeString("r", Num(gradient.Radius));
                }
                else
                {
                    writer.WriteAttributeString("x1", Num(gradient.Start.X));
                    writer.WriteAttributeString("y1", Num(gradient.Start.Y));
                    writer.WriteAttributeString("x2", Num(gradient.End.X));
                    writer.WriteAttributeString("y2", Num(gradient.End.Y));
                }
                var o = gradient.Origin;
                var x = gradient.XAxis - o;
                var y = gradient.YAxis - o;
                writer.WriteAttributeString("gradientTransform",
                    $"matrix({Num(x.X)} {Num(-x.Y)} {Num(y.X)} {Num(-y.Y)} {Num(o.X)} {Num(-o.Y)})");
                for (int i = 0; i < gradient.Colors.Count; i++)
                {
                    writer.WriteStartElement("stop", ns);
                    writer.WriteAttributeString("offset", Num((double)i / (gradient.Colors.Count - 1)));
                    writer.WriteAttributeString("stop-color", gradient.Colors[i]);
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        for (int index = 0; index < strokes.Count; index++)
        {
            var stroke = strokes[index];
            if (texts.TryGetValue(index, out var text))
            {
                var o = text.Origin;
                var x = text.XAxis - o;
                var y = text.YAxis - o;
                writer.WriteStartElement("text", ns);
                writer.WriteAttributeString("transform",
                    $"matrix({Num(x.X)} {Num(-x.Y)} {Num(y.X)} {Num(-y.Y)} {Num(o.X)} {Num(-o.Y)})");
                writer.WriteAttributeString("font-family", text.Font);
                writer.WriteAttributeString("font-size", Num(text.Height));
                writer.WriteAttributeString("text-anchor", text.Anchor);
                writer.WriteAttributeString("dominant-baseline", text.Baseline);
                writer.WriteAttributeString("fill", text.Color);
                writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                writer.WriteString(text.Value);
                writer.WriteEndElement();
                continue;
            }
            if (hatches.TryGetValue(index, out var hatch))
            {
                writer.WriteStartElement("path", ns);
                writer.WriteAttributeString("d", string.Join(" ", hatch.Loops.Select(loop =>
                    string.Join(" ", loop.Select((p, i) => $"{(i == 0 ? "M" : "L")} {Num(p.X)} {Num(-p.Y)}")) + " Z")));
                writer.WriteAttributeString("fill", hatch.Gradient == null ? hatch.Color : $"url(#gradient{index})");
                if (hatch.Gradient?.Approximation is string approximation)
                    writer.WriteAttributeString("data-gradient-approximation", approximation);
                writer.WriteAttributeString("fill-rule", "evenodd");
                writer.WriteAttributeString("stroke", "none");
                writer.WriteEndElement();
                continue;
            }
            if (stroke.Points.Count == 1 || (qgisStrokeWidth && stroke.Points.Count == 2 &&
                stroke.Points[0].DistanceTo(stroke.Points[1]) <= size * 1e-12))
            {
                if (qgisStrokeWidth)
                {
                    var point = stroke.Points[0];
                    double endX = point.X + width / 100;
                    double endY = point.Y;
                    if (endX == point.X)
                    {
                        endY = point.Y + width / 100;
                        if (endY == point.Y)
                            throw new InvalidOperationException("Hatch noktası koordinatları SVG karo boyutuna göre çok büyük.");
                    }
                    // Qt does not render a zero-length round-capped path.
                    writer.WriteStartElement("path", ns);
                    writer.WriteAttributeString("d", $"M {Num(point.X)} {Num(-point.Y)} L {Num(endX)} {Num(-endY)}");
                    writer.WriteAttributeString("fill", "none");
                    writer.WriteAttributeString("stroke", stroke.Color);
                    writer.WriteAttributeString("stroke-width", Num(width));
                    writer.WriteAttributeString("style", "stroke-width:param(outline-width) 0.2");
                    writer.WriteAttributeString("stroke-linecap", "round");
                }
                else
                {
                    writer.WriteStartElement("circle", ns);
                    writer.WriteAttributeString("cx", Num(stroke.Points[0].X));
                    writer.WriteAttributeString("cy", Num(-stroke.Points[0].Y));
                    writer.WriteAttributeString("r", Num(width / 2));
                    writer.WriteAttributeString("fill", stroke.Color);
                }
                writer.WriteEndElement();
                continue;
            }
            writer.WriteStartElement("path", ns);
            string data = string.Join(" ", stroke.Points.Select((p, i) => $"{(i == 0 ? "M" : "L")} {Num(p.X)} {Num(-p.Y)}"));
            writer.WriteAttributeString("d", stroke.Filled ? data + " Z" : data);
            writer.WriteAttributeString("fill", stroke.Filled ? stroke.Color : "none");
            writer.WriteAttributeString("stroke", stroke.Filled ? "none" : stroke.Color);
            if (!stroke.Filled)
            {
                writer.WriteAttributeString("stroke-width", Num(width));
                if (qgisStrokeWidth)
                    writer.WriteAttributeString("style", "stroke-width:param(outline-width) 0.2");
            }
            writer.WriteAttributeString("stroke-linecap", "round");
            writer.WriteAttributeString("stroke-linejoin", "round");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        var warnings = hatches.Values.Where(h => h.Gradient?.Approximation != null)
            .Select(h => h.Gradient!.Approximation!).ToList();
        if (texts.Count != 0)
            warnings.Add("Metinler SVG metni olarak yaklaşık aktarılmıştır; yazı tipi ve hizalama farklı görünebilir.");
        if (strokes.Any(s => s.ApproximateWidePolyline))
            warnings.Add("Genişlikli polyline eğrileri ve birleşimleri yaklaşık aktarılmıştır; görünümü kontrol edin.");
        return warnings;
    }

    private static void Collect(Transaction tr, ObjectId recordId, Matrix3d transform, ObjectId inheritedLayer,
        string inheritedColor, HashSet<ObjectId> stack, List<Stroke> strokes, Dictionary<int, HatchFill> hatches,
        Dictionary<int, SvgText> texts, BlockSvgTextOptions options, HashSet<string>? overriddenTags,
        GradientFill? tileGradient = null)
    {
        if (!stack.Add(recordId)) throw new InvalidOperationException("İç içe bloklarda döngü bulundu.");
        try
        {
            var record = (BlockTableRecord)tr.GetObject(recordId, OpenMode.ForRead);
            if (record.IsFromExternalReference || record.IsFromOverlayReference)
                throw new InvalidOperationException("Dış referans içeren blok desteklenmiyor.");
            var drawOrder = (DrawOrderTable)tr.GetObject(record.DrawOrderTableId, OpenMode.ForRead);
            foreach (ObjectId id in drawOrder.GetFullDrawOrder(0))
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
                    var attributes = reference.AttributeCollection.Cast<ObjectId>()
                        .Select(id => (AttributeReference)tr.GetObject(id, OpenMode.ForRead)).ToArray();
                    var overrides = new HashSet<string>(attributes.Select(a => a.Tag), StringComparer.OrdinalIgnoreCase);
                    Collect(tr, reference.BlockTableRecord, transform * reference.BlockTransform, layerId, rgb, stack, strokes,
                        hatches, texts, options, overrides);
                    foreach (var attribute in attributes)
                    {
                        if (!attribute.Visible || attribute.Invisible || !options.AttributeTags.Contains(attribute.Tag)) continue;
                        var attrLayer = (LayerTableRecord)tr.GetObject(attribute.LayerId, OpenMode.ForRead);
                        if (attrLayer.Name == "0") attrLayer = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForRead);
                        if (attrLayer.IsOff || attrLayer.IsFrozen) continue;
                        var attrColor = attribute.Color;
                        string attrRgb = attrColor.IsByBlock ? rgb : Rgb(attrColor.IsByLayer ? attrLayer.Color : attrColor);
                        if (attribute.IsMTextAttribute)
                        {
                            using var multiAttribute = attribute.MTextAttribute;
                            AddMText(tr, multiAttribute, transform, attrRgb, strokes, texts);
                        }
                        else AddText(tr, attribute, transform, attrRgb, strokes, texts);
                    }
                }
                else if (entity is AttributeDefinition definition)
                {
                    if (definition.Invisible || !options.AttributeTags.Contains(definition.Tag) ||
                        (!definition.Constant && overriddenTags != null && overriddenTags.Contains(definition.Tag))) continue;
                    if (definition.IsMTextAttributeDefinition)
                    {
                        using var multiDefinition = definition.MTextAttributeDefinition;
                        AddMText(tr, multiDefinition, transform, rgb, strokes, texts);
                    }
                    else AddText(tr, definition, transform, rgb, strokes, texts);
                }
                else if (entity is AttributeReference attribute)
                {
                    if (attribute.Invisible || !options.AttributeTags.Contains(attribute.Tag)) continue;
                    if (attribute.IsMTextAttribute)
                    {
                        using var multiAttribute = attribute.MTextAttribute;
                        AddMText(tr, multiAttribute, transform, rgb, strokes, texts);
                    }
                    else AddText(tr, attribute, transform, rgb, strokes, texts);
                }
                else if (entity is DBText single)
                {
                    if (options.IncludeText) AddText(tr, single, transform, rgb, strokes, texts);
                }
                else if (entity is MText multi)
                {
                    if (options.IncludeText) AddMText(tr, multi, transform, rgb, strokes, texts);
                }
                else if (entity is Hatch hatch)
                {
                    var loops = ReadHatch(hatch, transform);
                    if (hatch.IsGradient)
                    {
                        var gradient = tileGradient ?? ReadGradient(hatch, transform);
                        hatches.Add(strokes.Count, new HatchFill(loops, rgb, gradient));
                        strokes.Add(new Stroke(new List<Point3d>(), rgb));
                    }

                    else if (string.Equals(hatch.PatternName, "SOLID", StringComparison.OrdinalIgnoreCase))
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
                else if (entity is Polyline2d legacy)
                {
                    bool hasWidth = legacy.Cast<ObjectId>()
                        .Select(id => (Vertex2d)tr.GetObject(id, OpenMode.ForRead))
                        .Any(vertex => vertex.StartWidth != 0 || vertex.EndWidth != 0);
                    if (hasWidth)
                    {
                        if (legacy.PolyType != Poly2dType.SimplePoly)
                            throw new InvalidOperationException("Genişlikli eğri veya spline uyumlu eski 2B polyline desteklenmiyor.");
                        using var converted = new Polyline();
                        converted.ConvertFrom(legacy, false);
                        AddWidePolyline(converted, transform, rgb, strokes);
                    }
                    else
                        strokes.Add(new Stroke(Sample(legacy, transform), rgb));
                }
                else if (entity is Curve curve)
                {
                    if (curve is Polyline polyline &&
                        Enumerable.Range(0, polyline.NumberOfVertices).Any(i => polyline.GetStartWidthAt(i) != 0 || polyline.GetEndWidthAt(i) != 0))
                        AddWidePolyline(polyline, transform, rgb, strokes);
                    else
                        strokes.Add(new Stroke(Sample(curve, transform), rgb));
                }
                else
                    throw new InvalidOperationException($"Desteklenmeyen nesne: {entity.GetType().Name}.");
            }
        }
        finally { stack.Remove(recordId); }
    }

    private static void AddWidePolyline(Polyline polyline, Matrix3d transform, string color, List<Stroke> strokes)
    {
        if (!double.IsFinite(polyline.Thickness) || Math.Abs(polyline.Thickness) > 1e-12)
            throw new InvalidOperationException("Üç boyutlu kalınlığı olan polyline desteklenmiyor.");
        int count = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
        if (count < 1) throw new InvalidOperationException("Polyline segmenti bulunamadı.");
        if (count > 100000) throw new InvalidOperationException("Polyline çok fazla segment içeriyor.");
        var segments = new List<WideSegment>(count);
        int totalSamples = 0;
        for (int i = 0; i < count; i++)
        {
            double startWidth = polyline.GetStartWidthAt(i), endWidth = polyline.GetEndWidthAt(i);
            double bulge = polyline.GetBulgeAt(i);
            if (!double.IsFinite(startWidth) || !double.IsFinite(endWidth) ||
                startWidth < 0 || endWidth < 0 || !double.IsFinite(bulge))
                throw new InvalidOperationException("Polyline genişliği veya yay parametresi geçersiz.");
            if (polyline.GetPoint3dAt(i).DistanceTo(polyline.GetPoint3dAt((i + 1) % polyline.NumberOfVertices)) <= 1e-12)
                continue;
            int steps = bulge == 0 ? 1 : Math.Max(8, (int)Math.Ceiling(Math.Abs(4 * Math.Atan(bulge)) * 32 / Math.PI));
            totalSamples += steps;
            if (totalSamples > 100000) throw new InvalidOperationException("Polyline çok fazla yay segmenti içeriyor.");
            double radius = double.PositiveInfinity;
            if (bulge != 0)
            {
                using var arc = polyline.GetArcSegmentAt(i);
                radius = arc.Radius;
            }
            if ((bulge != 0 && !double.IsFinite(radius)) || radius <= 0)
                throw new InvalidOperationException("Polyline yay yarıçapı geçersiz.");
            var left = new List<Point3d>(steps + 1);
            var right = new List<Point3d>(steps + 1);
            bool hasWidth = startWidth > 0 || endWidth > 0;
            for (int j = 0; j <= steps; j++)
            {
                double fraction = (double)j / steps;
                var point = polyline.GetPointAtParameter(i + fraction);
                var tangent = polyline.GetFirstDerivative(i + Math.Clamp(fraction, 1e-8, 1 - 1e-8));
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z) ||
                    !double.IsFinite(tangent.Length) || tangent.Length <= 1e-12)
                    throw new InvalidOperationException("Polyline sıfır uzunluklu segment içeriyor.");
                var normal = polyline.Normal.CrossProduct(tangent).GetNormal();
                double halfWidth = Math.Min(radius, (startWidth + (endWidth - startWidth) * fraction) / 2);
                left.Add(point + normal * halfWidth);
                right.Add(point - normal * halfWidth);
            }
            segments.Add(new WideSegment(left, right, hasWidth));
        }

        count = segments.Count;
        if (count == 0) throw new InvalidOperationException("Polyline sıfır uzunluklu segmentler içeriyor.");
        int joins = polyline.Closed ? count : count - 1;
        var bridges = new List<List<Point3d>?>(new List<Point3d>?[count]);
        for (int i = 0; i < joins; i++)
        {
            var previous = segments[i];
            var next = segments[(i + 1) % count];
            if (!previous.HasWidth || !next.HasWidth) continue;
            int end = previous.Left.Count - 1;
            Point3d leftEnd = previous.Left[end], rightEnd = previous.Right[end];
            Point3d leftStart = next.Left[0], rightStart = next.Right[0];
            // Avoid extending a miter beyond either segment at very sharp turns.
            double joinLimit = Math.Min((previous.Left[0] - leftEnd).Length, (next.Left[^1] - leftStart).Length);
            if (TryJoin(previous.Left[end - 1], leftEnd, leftStart, next.Left[1], polyline.Normal, joinLimit, out var leftJoin) &&
                TryJoin(previous.Right[end - 1], rightEnd, rightStart, next.Right[1], polyline.Normal, joinLimit, out var rightJoin))
            {
                previous.Left[end] = next.Left[0] = leftJoin;
                previous.Right[end] = next.Right[0] = rightJoin;
            }
            else
                bridges[i] = new List<Point3d> { leftEnd, leftStart, rightStart, rightEnd };
        }

        for (int i = 0; i < count; i++)
        {
            var segment = segments[i];
            if (segment.HasWidth)
                strokes.Add(new Stroke(segment.Left.Concat(segment.Right.AsEnumerable().Reverse())
                    .Select(p => p.TransformBy(transform)).ToList(), color, true, true));
            else
                strokes.Add(new Stroke(segment.Left.Select(p => p.TransformBy(transform)).ToList(), color));
            if (bridges[i] is { } bridge)
                strokes.Add(new Stroke(bridge.Select(p => p.TransformBy(transform)).ToList(), color, true, true));
        }
    }

    private static bool TryJoin(Point3d a, Point3d b, Point3d c, Point3d d, Vector3d normal, double joinLimit, out Point3d join)
    {
        var u = b - a;
        var v = d - c;
        double determinant = u.CrossProduct(v).DotProduct(normal);
        join = b;
        if (u.Length <= 1e-12 || v.Length <= 1e-12 ||
            Math.Abs(determinant) <= u.Length * v.Length * 1e-10) return false;
        double t = (c - b).CrossProduct(v).DotProduct(normal) / determinant;
        join = b + u * t;
        return double.IsFinite(join.X) && double.IsFinite(join.Y) && double.IsFinite(join.Z) &&
            (join - b).Length <= joinLimit && (join - c).Length <= joinLimit;
    }

    private static void AddMText(Transaction tr, MText text, Matrix3d transform, string color,
        List<Stroke> strokes, Dictionary<int, SvgText> texts)
    {
        if (text.HasFields) throw new InvalidOperationException("Alan içeren çok satırlı metin henüz desteklenmiyor.");
        var parts = new DBObjectCollection();
        try
        {
            text.Explode(parts);
            if (parts.Count == 0 && !string.IsNullOrEmpty(text.Text))
                throw new InvalidOperationException("Çok satırlı metin parçalarına ayrılamadı.");
            foreach (DBObject part in parts)
            {
                if (part is not DBText fragment)
                    throw new InvalidOperationException($"Desteklenmeyen çok satırlı metin parçası: {part.GetType().Name}.");
                string fragmentColor = fragment.Color.IsByBlock || fragment.Color.IsByLayer ? color : Rgb(fragment.Color);
                AddText(tr, fragment, transform, fragmentColor, strokes, texts);
            }
        }
        finally { foreach (DBObject part in parts) part.Dispose(); parts.Dispose(); }
    }

    private static void AddText(Transaction tr, DBText text, Matrix3d transform, string color,
        List<Stroke> strokes, Dictionary<int, SvgText> texts)
    {
        if (text.HasFields) throw new InvalidOperationException("Alan içeren metin henüz desteklenmiyor.");
        if (string.IsNullOrEmpty(text.TextString)) return;
        if (!text.Normal.IsEqualTo(Vector3d.ZAxis)) throw new InvalidOperationException("XY düzleminde olmayan metin desteklenmiyor.");
        if (!double.IsFinite(text.Height) || text.Height <= 0 || !double.IsFinite(text.WidthFactor) || text.WidthFactor <= 0)
            throw new InvalidOperationException("Metin boyutu geçersiz.");
        if (Math.Abs(text.Oblique) > 1e-10 || text.HorizontalMode == TextHorizontalMode.TextAlign ||
            text.HorizontalMode == TextHorizontalMode.TextFit)
            throw new InvalidOperationException("Eğik veya hizaya sığdırılmış metin henüz desteklenmiyor.");
        string value = text.TextString.Replace("%%d", "°", StringComparison.OrdinalIgnoreCase)
            .Replace("%%p", "±", StringComparison.OrdinalIgnoreCase)
            .Replace("%%c", "⌀", StringComparison.OrdinalIgnoreCase);
        if (value.Contains("%%", StringComparison.Ordinal))
            throw new InvalidOperationException("Bu metindeki özel CAD biçim kodu henüz desteklenmiyor.");
        XmlConvert.VerifyXmlChars(value);
        var style = (TextStyleTableRecord)tr.GetObject(text.TextStyleId, OpenMode.ForRead);
        if (style.IsVertical) throw new InvalidOperationException("Dikey yazı stili henüz desteklenmiyor.");
        string font = style.Font.TypeFace;
        if (string.IsNullOrWhiteSpace(font)) font = "sans-serif";
        string anchor = text.HorizontalMode switch
        {
            TextHorizontalMode.TextCenter or TextHorizontalMode.TextMid => "middle",
            TextHorizontalMode.TextRight => "end",
            _ => "start"
        };
        string baseline = text.VerticalMode switch
        {
            TextVerticalMode.TextTop => "text-before-edge",
            TextVerticalMode.TextVerticalMid => "middle",
            TextVerticalMode.TextBottom => "text-after-edge",
            _ => "alphabetic"
        };
        Point3d pos = text.IsDefaultAlignment ? text.Position : text.AlignmentPoint;
        double cos = Math.Cos(text.Rotation), sin = Math.Sin(text.Rotation);
        double sx = text.WidthFactor * (text.IsMirroredInX ? -1 : 1);
        double sy = text.IsMirroredInY ? -1 : 1;
        Point3d o = pos.TransformBy(transform);
        Point3d x = (pos + new Vector3d(cos * sx, sin * sx, 0)).TransformBy(transform);
        Point3d y = (pos + new Vector3d(sin * sy, -cos * sy, 0)).TransformBy(transform);
        Extents3d ext;
        if (text is AttributeDefinition || text is AttributeReference)
        {
            using var copy = new DBText();
            copy.SetDatabaseDefaults(text.Database);
            copy.TextStyleId = text.TextStyleId;
            copy.TextString = text.TextString;
            copy.Height = text.Height;
            copy.WidthFactor = text.WidthFactor;
            copy.Position = text.Position;
            copy.Rotation = text.Rotation;
            copy.IsMirroredInX = text.IsMirroredInX;
            copy.IsMirroredInY = text.IsMirroredInY;
            copy.HorizontalMode = text.HorizontalMode;
            copy.VerticalMode = text.VerticalMode;
            if (!text.IsDefaultAlignment) copy.AlignmentPoint = text.AlignmentPoint;
            ext = copy.GeometricExtents;
        }
        else ext = text.GeometricExtents;
        double padding = text.Height * 0.3;
        var bounds = new[] {
            new Point3d(ext.MinPoint.X - padding, ext.MinPoint.Y - padding, ext.MinPoint.Z),
            new Point3d(ext.MaxPoint.X + padding, ext.MaxPoint.Y + padding, ext.MaxPoint.Z),
            new Point3d(ext.MinPoint.X - padding, ext.MaxPoint.Y + padding, ext.MinPoint.Z),
            new Point3d(ext.MaxPoint.X + padding, ext.MinPoint.Y - padding, ext.MaxPoint.Z)
        }.Select(p => p.TransformBy(transform)).ToList();
        texts.Add(strokes.Count, new SvgText(value, color, font, text.Height, anchor, baseline, o, x, y, bounds));
        strokes.Add(new Stroke(new List<Point3d>(), color));
    }

    internal static GradientFill ReadGradient(Hatch hatch, Matrix3d transform)
    {
        string name = hatch.GradientName.ToUpperInvariant();
        if (!double.IsFinite(hatch.GradientAngle) || !float.IsFinite(hatch.GradientShift))
            throw new InvalidOperationException("Gradyan açısı veya kaydırma değeri geçersiz.");
        double dx = Math.Cos(hatch.GradientAngle), dy = Math.Sin(hatch.GradientAngle);
        float shift = hatch.GradientShift;
        if (shift < 0 || shift > 1)
            throw new InvalidOperationException("Gradyan kaydırma değeri 0 ile 1 arasında olmalıdır.");
        var stops = hatch.GetGradientColors();
        if (stops.Length != 2 || stops[0].get_Value() != 0 || stops[1].get_Value() != 1)
            throw new InvalidOperationException("İki uç rengi dışındaki gradyan durakları henüz desteklenmiyor.");
        var localLoops = ReadHatch(hatch, Matrix3d.Identity);
        bool axisAngle = Math.Abs(dx - 1) < 1e-10 && Math.Abs(dy) < 1e-10 ||
                         Math.Abs(dy - 1) < 1e-10 && Math.Abs(dx) < 1e-10;
        bool rectangular = true;
        if (shift != 0 || name == "INVSPHERICAL")
        {
            var outer = localLoops[0];
            double left = outer.Min(p => p.X), right = outer.Max(p => p.X);
            double bottom = outer.Min(p => p.Y), top = outer.Max(p => p.Y);
            double tolerance = Math.Max(right - left, top - bottom) * 1e-7;
            rectangular = IsRectangle(outer) && !(name == "INVSPHERICAL" && hatch.NumberOfLoops != 1) &&
                !localLoops.Skip(1).SelectMany(loop => loop).Any(p =>
                    p.X < left - tolerance || p.X > right + tolerance ||
                    p.Y < bottom - tolerance || p.Y > top + tolerance);
        }
        var points = localLoops.SelectMany(loop => loop).ToArray();
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double ratio = (maxX - minX) / (maxY - minY);
        bool validated = (
            shift == 0 && (name == "LINEAR" || name == "CYLINDER" || name == "INVCYLINDER") ||
            name == "LINEAR" && shift != 0 && axisAngle && rectangular ||
            name == "INVSPHERICAL" && shift == 0 && axisAngle && rectangular &&
                double.IsFinite(ratio) && ratio >= 2 - 1e-8 && ratio <= 3.5 + 1e-8);
        string? approximation = validated ? null :
            $"{hatch.GradientName}: doğrulanmamış gradyan doğrusal yaklaşık gösterildi; şekil, açı, kaydırma veya renk geçişi farklı görünebilir.";
        double extent = (Math.Abs(dx) * (maxX - minX) + Math.Abs(dy) * (maxY - minY)) / 2;
        if (!double.IsFinite(extent) || extent <= 1e-12)
            throw new InvalidOperationException("Gradyan boyutları geçersiz.");
        double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
        var colors = new List<string>();
        const int steps = 128;
        for (int i = 0; i <= steps; i++)
        {
            double position = (double)i / steps;
            double value = !validated ? position : name == "LINEAR"
                ? shift / 4.0 + position * (1 - shift / 4.0)
                : name == "INVSPHERICAL" ? 1 - Math.Cos(Math.PI * position / 2)
                : Math.Sin(Math.PI * position);
            if (name == "INVCYLINDER") value = 1 - value;
            var color = hatch.EvaluateGradientColorAt((float)value).ColorValue;
            colors.Add($"rgb({color.R},{color.G},{color.B})");
        }
        return new GradientFill(
            new Point3d(validated && name == "INVSPHERICAL" ? cx : cx - dx * extent,
                validated && name == "INVSPHERICAL" ? cy : cy - dy * extent, hatch.Elevation),
            new Point3d(cx + dx * extent, cy + dy * extent, hatch.Elevation),
            new Point3d(0, 0, hatch.Elevation).TransformBy(transform),
            new Point3d(1, 0, hatch.Elevation).TransformBy(transform),
            new Point3d(0, 1, hatch.Elevation).TransformBy(transform), colors,
            validated && name == "INVSPHERICAL", (maxX - minX) / 2, approximation);
    }

    private static bool IsRectangle(List<Point3d> loop)
    {
        double minX = loop.Min(p => p.X), maxX = loop.Max(p => p.X);
        double minY = loop.Min(p => p.Y), maxY = loop.Max(p => p.Y);
        double width = maxX - minX, height = maxY - minY;
        if (width <= 1e-12 || height <= 1e-12) return false;
        double tolerance = Math.Max(width, height) * 1e-7;
        if (loop.Any(p => Math.Abs(p.X - minX) > tolerance && Math.Abs(p.X - maxX) > tolerance &&
                          Math.Abs(p.Y - minY) > tolerance && Math.Abs(p.Y - maxY) > tolerance))
            return false;
        double area = 0;
        for (int i = 0; i < loop.Count; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Count];
            area += (a.X - minX) * (b.Y - minY) - (b.X - minX) * (a.Y - minY);
        }
        return Math.Abs(Math.Abs(area) / 2 - width * height) <= width * height * 1e-6;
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
