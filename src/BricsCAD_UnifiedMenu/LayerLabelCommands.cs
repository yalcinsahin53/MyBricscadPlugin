using Bricscad.ApplicationServices;
using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.GraphicsInterface;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using CadPolyline = Teigha.DatabaseServices.Polyline;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.LayerLabelCommands))]

namespace BricsCadUnifiedMenu;

/// <summary>Selected CAD entities üzerine kaynak layer adını yazdırır.</summary>
public sealed class LayerLabelCommands
{
    private const double DefaultTextHeight = 2.5;
    // BricsCAD'de 0.25 zorunlu değildir; yalnızca pozitif bir yükseklik gerekir.
    private const double MinTextHeight = 0.001;

    [CommandMethod("ETIKETOLUSTUR")]
    public void CreateLayerLabels()
    {
        Document? doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;

        using LabelSettingsForm settingsForm = new(doc.Database);
        if (settingsForm.ShowDialog() != WinForms.DialogResult.OK) return;
        LabelSettings settings = settingsForm.Settings;

        PromptSelectionOptions options = new() { MessageForAdding = "Etiket oluşturulacak vektör verileri seçin: " };
        PromptSelectionResult selection = doc.Editor.GetSelection(options);
        if (selection.Status != PromptStatus.OK || selection.Value == null) return;

        int created = 0;
        int skipped = 0;
        try
        {
            using (doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                ObjectId styleId = EnsureTextStyle(doc.Database, tr, settings.FontName);
                string? newLabelLayer = settings.UseNewLayer ? EnsureLabelLayer(doc.Database, tr, settings) : null;
                BlockTable bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord modelSpace = (BlockTableRecord)tr.GetObject(
                    bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                List<LabelCandidate> candidates = new();
                foreach (SelectedObject selected in selection.Value)
                {
                    if (selected == null) { skipped++; continue; }
                    if (tr.GetObject(selected.ObjectId, OpenMode.ForRead, false) is not Entity entity)
                    { skipped++; continue; }

                    LabelPlan? plan = BuildPlan(entity, settings.Orientation, settings.TextHeight);
                    if (plan == null) { skipped++; continue; }

                    string labelLayer = newLabelLayer ?? entity.Layer;
                    plan = plan with { TextHeight = plan.IsArea ? Math.Min(plan.TextHeight, settings.TextHeight) : settings.TextHeight };
                    candidates.Add(new LabelCandidate(entity.Handle.ToString(), entity.Layer, labelLayer, plan));
                }
                ResolveOverlaps(candidates);
                foreach (LabelCandidate candidate in candidates)
                {
                    Entity label = candidate.Plan.IsArea
                        ? CreateAreaLabel(candidate.SourceLayer, candidate.LabelLayer, candidate.Plan, styleId)
                        : CreateSingleLineLabel(candidate.SourceLayer, candidate.LabelLayer, candidate.Plan, styleId);
                    modelSpace.AppendEntity(label); tr.AddNewlyCreatedDBObject(label, true); created++;
                }
                tr.Commit();
            }
            doc.Editor.WriteMessage($"\n{created} adet layer etiketi oluşturuldu.");
            if (skipped > 0) doc.Editor.WriteMessage($" {skipped} nesne için uygun geometri bulunamadı.");
        }
        catch (System.Exception ex)
        {
            doc.Editor.WriteMessage($"\nEtiket oluşturma hatası: {ex.Message}");
        }
    }

    private static ObjectId EnsureTextStyle(Database db, Transaction tr, string fontName)
    {
        string styleName = "HAG_LABEL_" + fontName.Replace(" ", "_", StringComparison.Ordinal);
        TextStyleTable table = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
        if (table.Has(styleName)) return table[styleName];
        table.UpgradeOpen();
        TextStyleTableRecord style = new() { Name = styleName };
        style.Font = new FontDescriptor(fontName, false, false, 0, 0);
        ObjectId id = table.Add(style);
        tr.AddNewlyCreatedDBObject(style, true);
        return id;
    }

    private static LabelPlan? BuildPlan(Entity entity, LabelOrientation orientation, double textHeight)
    {
        if (entity is DBPoint point)
            return new LabelPlan(point.Position + Vector3d.YAxis * (textHeight * 0.12),
                textHeight, 0, LabelKind.Point, 0, 0, Vector3d.YAxis);

        if (entity is Line line)
        {
            Point3d mid = line.StartPoint + (line.EndPoint - line.StartPoint) * 0.5;
            Vector3d direction = line.EndPoint - line.StartPoint;
            if (direction.Length < 1e-9)
                return new LabelPlan(mid + Vector3d.YAxis * (textHeight * 0.12), textHeight, 0, LabelKind.Point, 0, 0, Vector3d.YAxis);
            double angle = Math.Atan2(direction.Y, direction.X);
            if (orientation == LabelOrientation.Horizontal) angle = 0;
            double offset = Math.Max(textHeight * 0.04, line.Length * 0.0015);
            Point3d position = mid + Vector3d.ZAxis.CrossProduct(direction).GetNormal() * -offset;
            if (orientation == LabelOrientation.Horizontal) position = mid;
            return new LabelPlan(position, textHeight, angle, LabelKind.Line, 0, 0,
                orientation == LabelOrientation.Horizontal ? Vector3d.XAxis : direction.GetNormal());
        }

        if (entity is CadPolyline polyline)
        {
            Extents3d ext = polyline.GeometricExtents;
            Point3d center = Center(ext);
            Point3d polygonCenter = PolygonCenter(polyline, center);
            double width = Math.Max(ext.MaxPoint.X - ext.MinPoint.X, MinTextHeight * 4);
            double height = Math.Max(ext.MaxPoint.Y - ext.MinPoint.Y, MinTextHeight * 2);
            if (!polyline.Closed)
            {
                Point3d[] points = Enumerable.Range(0, polyline.NumberOfVertices)
                    .Select(i => { Point2d p = polyline.GetPoint2dAt(i); return new Point3d(p.X, p.Y, center.Z); }).ToArray();
                return BuildOpenPolylinePlan(points, orientation, textHeight, center);
            }
            double rotation = 0; Vector3d shift = Vector3d.YAxis; Point3d position = polygonCenter;
            if (orientation == LabelOrientation.Drawing && polyline.NumberOfVertices > 1)
            {
                int bestIndex = 0; double bestLength = -1;
                for (int i = 0; i < polyline.NumberOfVertices - (polyline.Closed ? 0 : 1); i++)
                {
                    int next = (i + 1) % polyline.NumberOfVertices;
                    Point2d p0 = polyline.GetPoint2dAt(i), p1 = polyline.GetPoint2dAt(next);
                    double length = p0.GetDistanceTo(p1);
                    if (length > bestLength) { bestLength = length; bestIndex = i; }
                }
                Point2d a = polyline.GetPoint2dAt(bestIndex), b = polyline.GetPoint2dAt((bestIndex + 1) % polyline.NumberOfVertices);
                Vector3d edge = new Vector3d(b.X - a.X, b.Y - a.Y, 0);
                if (edge.Length > 1e-9)
                {
                    shift = edge.GetNormal(); rotation = Math.Atan2(edge.Y, edge.X);
                    Point3d edgeMid = new Point3d((a.X + b.X) * .5, (a.Y + b.Y) * .5, polygonCenter.Z);
                    Vector3d outward = Vector3d.ZAxis.CrossProduct(edge).GetNormal();
                    Vector3d fromCenter = edgeMid - polygonCenter;
                    if (outward.DotProduct(fromCenter) < 0) outward = -outward;
                    position = edgeMid + outward * (textHeight * .04);
                }
            }
            return new LabelPlan(position, AreaTextHeight(width, height, polyline.Layer), rotation, LabelKind.Area, width * .82, height * .82, shift);
        }

        // Polyline2d/Polyline3d gibi farklı kapalı polyline sınıfları da aynı kenar mantığıyla işlenir.
        if (TryGetClosedCurveVertices(entity, out Point3d[] vertices) && vertices.Length >= 2)
        {
            Extents3d ext = entity.GeometricExtents;
            Point3d center = PolygonCenter(vertices, Center(ext));
            double width = Math.Max(ext.MaxPoint.X - ext.MinPoint.X, MinTextHeight * 4);
            double height = Math.Max(ext.MaxPoint.Y - ext.MinPoint.Y, MinTextHeight * 2);
            double rotation = 0; Vector3d shift = Vector3d.YAxis; Point3d position = center;
            if (orientation == LabelOrientation.Drawing)
            {
                int best = 0; double bestLength = -1;
                for (int i = 0; i < vertices.Length; i++)
                {
                    double length = vertices[i].DistanceTo(vertices[(i + 1) % vertices.Length]);
                    if (length > bestLength) { best = i; bestLength = length; }
                }
                Point3d a = vertices[best], b = vertices[(best + 1) % vertices.Length];
                Vector3d edge = b - a;
                if (edge.Length > 1e-9)
                {
                    shift = edge.GetNormal(); rotation = Math.Atan2(edge.Y, edge.X);
                    Point3d edgeMid = a + edge * .5;
                    Vector3d outward = Vector3d.ZAxis.CrossProduct(edge).GetNormal();
                    if (outward.DotProduct(edgeMid - center) < 0) outward = -outward;
                    position = edgeMid + outward * (textHeight * .04);
                }
            }
            return new LabelPlan(position, AreaTextHeight(width, height, entity.Layer), rotation,
                LabelKind.Area, width * .82, height * .82, shift);
        }

        if (TryGetCurveVertices(entity, out Point3d[] openVertices, out bool isClosed) && !isClosed && openVertices.Length >= 2)
            return BuildOpenPolylinePlan(openVertices, orientation, textHeight, Center(entity.GeometricExtents));

        if (entity is Circle circle)
        {
            double diameter = circle.Radius * 2;
            return new LabelPlan(circle.Center, AreaTextHeight(diameter, diameter, circle.Layer), 0, LabelKind.Area,
                diameter * .82, diameter * .82, Vector3d.YAxis);
        }

        // Diğer eğri türleri için güvenli bir merkez etiketi (kapalı alan bilgisi extents ile sınırlıdır).
        if (entity is Curve curve)
        {
            try
            {
                Extents3d ext = curve.GeometricExtents;
                return new LabelPlan(Center(ext), DefaultTextHeight, 0, LabelKind.Point, 0, 0, Vector3d.YAxis);
            }
            catch { return null; }
        }
        return null;
    }

    private static LabelPlan BuildOpenPolylinePlan(IReadOnlyList<Point3d> points, LabelOrientation orientation, double textHeight, Point3d center)
    {
        int best = 0; double bestLength = -1;
        for (int i = 0; i < points.Count - 1; i++)
        {
            double length = points[i].DistanceTo(points[i + 1]);
            if (length > bestLength) { best = i; bestLength = length; }
        }
        Point3d a = points[best], b = points[best + 1];
        Vector3d edge = b - a;
        if (edge.Length < 1e-9) return new LabelPlan(center, textHeight, 0, LabelKind.Point, 0, 0, Vector3d.YAxis);
        Point3d midpoint = a + edge * .5;
        double rotation = orientation == LabelOrientation.Drawing ? Math.Atan2(edge.Y, edge.X) : 0;
        Vector3d shift = orientation == LabelOrientation.Drawing ? edge.GetNormal() : Vector3d.XAxis;
        Point3d position = orientation == LabelOrientation.Drawing
            ? midpoint + Vector3d.ZAxis.CrossProduct(edge).GetNormal() * (textHeight * .04)
            : center;
        return new LabelPlan(position, textHeight, rotation, LabelKind.Line, 0, 0, shift);
    }

    private static string EnsureLabelLayer(Database db, Transaction tr, LabelSettings settings)
    {
        if (!settings.UseNewLayer) return settings.SourceLayer;
        LayerTable layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        string name = string.IsNullOrWhiteSpace(settings.LayerName) ? "ETIKETLER" : settings.LayerName.Trim();
        if (layers.Has(name)) return name;
        layers.UpgradeOpen();
        LayerTableRecord record = new() { Name = name };
        layers.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
        return name;
    }

    private static Entity CreateSingleLineLabel(string sourceLayer, string labelLayer, LabelPlan plan, ObjectId styleId)
    {
        DBText text = new()
        {
            TextString = sourceLayer,
            Position = plan.Position,
            Height = plan.TextHeight,
            Rotation = plan.Rotation,
            TextStyleId = styleId,
            Layer = labelLayer
        };
        text.HorizontalMode = TextHorizontalMode.TextCenter;
        text.VerticalMode = TextVerticalMode.TextVerticalMid;
        text.AlignmentPoint = plan.Position;
        return text;
    }

    private static Entity CreateAreaLabel(string sourceLayer, string labelLayer, LabelPlan plan, ObjectId styleId)
    {
        MText text = new()
        {
            Contents = sourceLayer,
            Location = plan.Position,
            Rotation = plan.Rotation,
            TextHeight = plan.TextHeight,
            Width = LabelWidth(sourceLayer, plan),
            Attachment = AttachmentPoint.MiddleCenter,
            TextStyleId = styleId,
            Layer = labelLayer
        };
        return text;
    }

    private static double AreaTextHeight(double width, double height, string layer)
    {
        double byWidth = width * .82 / Math.Max(layer.Length * .62, 1);
        double byHeight = height * .70;
        return Math.Max(MinTextHeight, Math.Min(DefaultTextHeight, Math.Min(byWidth, byHeight)));
    }

    private static double LabelWidth(string text, LabelPlan plan) =>
        Math.Max(plan.TextHeight * 4, Math.Min(plan.Width, text.Length * plan.TextHeight * .62));

    private static void ResolveOverlaps(List<LabelCandidate> candidates)
    {
        // Alanlar sabitlenir; çizgiler çizgi doğrultusunda, noktalar dikeyde kaydırılır.
        // Seçim sırasını kullanma: büyük/karmaşık alanlar önce sabitlenir ve
        // aynı çizim her seçim sırasından bağımsız aynı sonucu üretir.
        candidates.Sort((a, b) =>
        {
            int kind = a.Plan.Kind.CompareTo(b.Plan.Kind);
            if (kind != 0) return kind;
            int size = (b.Plan.Width * b.Plan.Height).CompareTo(a.Plan.Width * a.Plan.Height);
            if (size != 0) return size;
            int x = a.Plan.Position.X.CompareTo(b.Plan.Position.X);
            if (x != 0) return x;
            int y = a.Plan.Position.Y.CompareTo(b.Plan.Position.Y);
            return y != 0 ? y : StringComparer.OrdinalIgnoreCase.Compare(a.SourceKey, b.SourceKey);
        });
        List<Bounds> placed = new();
        foreach (LabelCandidate candidate in candidates)
        {
            bool registered = false;
            for (int attempt = 0; attempt < 32; attempt++)
            {
                Bounds current = EstimateBounds(candidate);
                bool collision = placed.Any(previous => current.Intersects(previous));
                if (!collision) { placed.Add(current); registered = true; break; }

                double distance = Math.Max(candidate.Plan.TextHeight * 1.35, 0.5);
                double sign = attempt % 2 == 0 ? 1 : -1;
                Vector3d shift;
                if (candidate.Plan.Kind == LabelKind.Line)
                    shift = candidate.Plan.ShiftDirection.GetNormal() * (distance * (attempt / 2 + 1) * sign);
                else if (candidate.Plan.Kind == LabelKind.Area)
                {
                    // Alan etiketi kenar hizasından koparılmaz; çakışma kenarın doğrultusunda çözülür.
                    shift = candidate.Plan.ShiftDirection.GetNormal() * (distance * (attempt / 2 + 1) * sign);
                }
                else
                    shift = Vector3d.YAxis * (distance * (attempt / 2 + 1) * sign);
                candidate.Plan = candidate.Plan with { Position = candidate.Plan.Position + shift };
            }
            if (!registered) placed.Add(EstimateBounds(candidate));
        }
    }

    private static Bounds EstimateBounds(LabelCandidate candidate)
    {
        double width = candidate.Plan.IsArea
            ? LabelWidth(candidate.SourceLayer, candidate.Plan)
            : Math.Max(candidate.SourceLayer.Length * candidate.Plan.TextHeight * .62, candidate.Plan.TextHeight * 2);
        double height = candidate.Plan.IsArea ? Math.Max(candidate.Plan.Height, candidate.Plan.TextHeight * 1.2) : candidate.Plan.TextHeight * 1.35;
        double c = Math.Cos(candidate.Plan.Rotation), s = Math.Sin(candidate.Plan.Rotation);
        double[,] corners = { { -.5, -.5 }, { -.5, .5 }, { .5, -.5 }, { .5, .5 } };
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i < 4; i++)
        {
            double x = corners[i, 0] * width, y = corners[i, 1] * height;
            double rx = candidate.Plan.Position.X + x * c - y * s;
            double ry = candidate.Plan.Position.Y + x * s + y * c;
            minX = Math.Min(minX, rx); maxX = Math.Max(maxX, rx);
            minY = Math.Min(minY, ry); maxY = Math.Max(maxY, ry);
        }
        return new Bounds(minX, minY, maxX, maxY);
    }

    private static Point3d Center(Extents3d ext) => new(
        (ext.MinPoint.X + ext.MaxPoint.X) * .5,
        (ext.MinPoint.Y + ext.MaxPoint.Y) * .5,
        (ext.MinPoint.Z + ext.MaxPoint.Z) * .5);

    private static Point3d PolygonCenter(CadPolyline polyline, Point3d fallback)
    {
        double areaTwice = 0, cx = 0, cy = 0;
        int count = polyline.NumberOfVertices;
        for (int i = 0; i < count; i++)
        {
            Point2d a = polyline.GetPoint2dAt(i);
            Point2d b = polyline.GetPoint2dAt((i + 1) % count);
            double cross = a.X * b.Y - b.X * a.Y;
            areaTwice += cross;
            cx += (a.X + b.X) * cross;
            cy += (a.Y + b.Y) * cross;
        }
        if (Math.Abs(areaTwice) < 1e-9) return fallback;
        return new Point3d(cx / (3 * areaTwice), cy / (3 * areaTwice), fallback.Z);
    }

    private static Point3d PolygonCenter(IReadOnlyList<Point3d> points, Point3d fallback)
    {
        double areaTwice = 0, cx = 0, cy = 0;
        for (int i = 0; i < points.Count; i++)
        {
            Point3d a = points[i], b = points[(i + 1) % points.Count];
            double cross = a.X * b.Y - b.X * a.Y;
            areaTwice += cross; cx += (a.X + b.X) * cross; cy += (a.Y + b.Y) * cross;
        }
        return Math.Abs(areaTwice) < 1e-9 ? fallback : new Point3d(cx / (3 * areaTwice), cy / (3 * areaTwice), fallback.Z);
    }

    private static bool TryGetClosedCurveVertices(Entity entity, out Point3d[] vertices)
    {
        return TryGetCurveVertices(entity, out vertices, out bool closed) && closed;
    }

    private static bool TryGetCurveVertices(Entity entity, out Point3d[] vertices, out bool closed)
    {
        vertices = Array.Empty<Point3d>(); closed = false;
        if (entity is not Curve curve) return false;
        var closedProperty = entity.GetType().GetProperty("Closed");
        if (closedProperty?.GetValue(entity) is not bool closedValue) return false;
        closed = closedValue;
        var countProperty = entity.GetType().GetProperty("NumberOfVertices");
        if (countProperty?.GetValue(entity) is not int count || count < 2) return false;
        List<Point3d> points = new();
        for (int i = 0; i < count; i++)
        {
            Point3d point;
            try { point = curve.GetPointAtParameter(i); }
            catch { return false; }
            points.Add(point);
        }
        vertices = points.ToArray();
        return true;
    }

    private enum LabelKind { Area, Line, Point }
    private enum LabelOrientation { Drawing, Horizontal }

    private sealed record LabelPlan(Point3d Position, double TextHeight, double Rotation,
        LabelKind Kind, double Width, double Height, Vector3d ShiftDirection)
    {
        public bool IsArea => Kind == LabelKind.Area;
    }

    private sealed class LabelCandidate
    {
        public string SourceKey { get; }
        public string SourceLayer { get; }
        public string LabelLayer { get; }
        public LabelPlan Plan { get; set; }
        public LabelCandidate(string sourceKey, string sourceLayer, string labelLayer, LabelPlan plan)
        { SourceKey = sourceKey; SourceLayer = sourceLayer; LabelLayer = labelLayer; Plan = plan; }
    }

    private readonly record struct Bounds(double MinX, double MinY, double MaxX, double MaxY)
    {
        public bool Intersects(Bounds other) => MinX < other.MaxX && MaxX > other.MinX && MinY < other.MaxY && MaxY > other.MinY;
    }

    private sealed record LabelSettings(bool UseNewLayer, string LayerName, string SourceLayer,
        string FontName, double TextHeight, LabelOrientation Orientation);

    private sealed class LabelSettingsForm : WinForms.Form
    {
        private readonly WinForms.RadioButton _sourceLayer = new() { Text = "Seçilen nesnenin layer'ı", Checked = true, AutoSize = true };
        private readonly WinForms.RadioButton _newLayer = new() { Text = "Yeni layer kullan", AutoSize = true };
        private readonly WinForms.RadioButton _drawingDirection = new() { Text = "Çizim yönünde", Checked = true, AutoSize = true };
        private readonly WinForms.RadioButton _horizontalDirection = new() { Text = "Yatay yönünde", AutoSize = true };
        private readonly WinForms.TextBox _layerName = new() { Text = "ETIKETLER", Width = 180, Enabled = false };
        private readonly WinForms.ComboBox _font = new() { DropDownStyle = WinForms.ComboBoxStyle.DropDownList, Width = 180 };
        private readonly WinForms.NumericUpDown _height = new() { Minimum = (decimal)MinTextHeight, Maximum = 1000, DecimalPlaces = 3, Increment = .05m, Value = 2.5m, Width = 100 };
        public LabelSettings Settings { get; private set; } = new(false, "", "", "Arial", DefaultTextHeight, LabelOrientation.Drawing);

        public LabelSettingsForm(Database db)
        {
            Text = "Etiket Oluştur"; Width = 520; Height = 330; FormBorderStyle = WinForms.FormBorderStyle.FixedDialog;
            StartPosition = WinForms.FormStartPosition.CenterScreen; MaximizeBox = false; MinimizeBox = false;
            _font.Items.AddRange(new object[] { "Arial", "Arial Narrow", "Calibri", "Tahoma" }); _font.SelectedIndex = 0;
            _sourceLayer.CheckedChanged += (_, _) => _layerName.Enabled = _newLayer.Checked;
            WinForms.TableLayoutPanel grid = new() { Dock = WinForms.DockStyle.Fill, Padding = new WinForms.Padding(14), ColumnCount = 2, RowCount = 7 };
            grid.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Absolute, 175)); grid.ColumnStyles.Add(new WinForms.ColumnStyle(WinForms.SizeType.Percent, 100));
            grid.Controls.Add(new WinForms.Label { Text = "Etiket layer'ı:", AutoSize = true }, 0, 0);
            WinForms.FlowLayoutPanel layers = new() { AutoSize = true }; layers.Controls.Add(_sourceLayer); layers.Controls.Add(_newLayer); grid.Controls.Add(layers, 1, 0);
            grid.Controls.Add(new WinForms.Label { Text = "Yeni layer adı:", AutoSize = true }, 0, 1); grid.Controls.Add(_layerName, 1, 1);
            grid.Controls.Add(new WinForms.Label { Text = "Font stili:", AutoSize = true }, 0, 2); grid.Controls.Add(_font, 1, 2);
            grid.Controls.Add(new WinForms.Label { Text = "Yazı boyutu:", AutoSize = true }, 0, 3); grid.Controls.Add(_height, 1, 3);
            grid.Controls.Add(new WinForms.Label { Text = "Etiket yönü:", AutoSize = true }, 0, 4);
            WinForms.FlowLayoutPanel directions = new() { AutoSize = true }; directions.Controls.Add(_drawingDirection); directions.Controls.Add(_horizontalDirection); grid.Controls.Add(directions, 1, 4);
            WinForms.Button select = new() { Text = "Seç", Width = 100, DialogResult = WinForms.DialogResult.OK };
            WinForms.Button cancel = new() { Text = "İptal", Width = 100, DialogResult = WinForms.DialogResult.Cancel };
            select.Click += (_, _) => Settings = new(_newLayer.Checked, _layerName.Text, GetCurrentLayer(db), Convert.ToString(_font.SelectedItem) ?? "Arial", (double)_height.Value,
                _drawingDirection.Checked ? LabelOrientation.Drawing : LabelOrientation.Horizontal);
            WinForms.FlowLayoutPanel buttons = new() { FlowDirection = WinForms.FlowDirection.RightToLeft, Dock = WinForms.DockStyle.Fill, AutoSize = true }; buttons.Controls.Add(cancel); buttons.Controls.Add(select); grid.Controls.Add(buttons, 1, 6);
            Controls.Add(grid); AcceptButton = select; CancelButton = cancel;
        }

        private static string GetCurrentLayer(Database db) => Convert.ToString(db.Clayer) ?? "0";
    }
}
