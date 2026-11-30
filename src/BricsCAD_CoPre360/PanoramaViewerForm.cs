using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Teigha.Geometry;

namespace BricsCadCoPre360;

internal sealed class PanoramaViewerForm : Form
{
    private readonly PanoramaControl _viewer = new() { Dock = DockStyle.Fill };
    private readonly Label _info = new() { AutoSize = true, Padding = new Padding(8, 8, 8, 4) };
    private readonly Button _prev = new() { Text = "◀ Önceki", Width = 100 };
    private readonly Button _next = new() { Text = "Sonraki ▶", Width = 100 };
    private readonly Label _vectorInfo = new()
    {
        AutoSize = true,
        Padding = new Padding(8, 4, 8, 6),
        Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
    };
    private List<string> _images = new();
    private int _index;
    private readonly StationEntityData _station;
    private readonly PanoramaCandidate? _overlayCamera;
    private readonly SelectedCadEntitySnapshot? _overlayVector;

    public PanoramaViewerForm(StationEntityData station)
    {
        _station = station;
        ConfigureWindow();
        LoadSequence(station.ImagePath);
    }

    public PanoramaViewerForm(PanoramaCandidate camera, SelectedCadEntitySnapshot selectedVector)
    {
        _overlayCamera = camera;
        _overlayVector = selectedVector;
        _station = new StationEntityData(
            camera.AutoSolveFolder,
            camera.ImagePath,
            camera.StationId,
            camera.GpsTime,
            camera.Heading,
            camera.SourceEpsg,
            camera.TargetEpsg,
            camera.TargetCrsName);

        ConfigureWindow();
        _prev.Visible = false;
        _next.Visible = false;
        _images = new List<string> { camera.ImagePath };
        _index = 0;
        ShowCurrent();
    }

    private void ConfigureWindow()
    {
        Text = _overlayVector == null ? "CoPre360 Viewer" : "CoPre360 Viewer - Seçilen Vektör";
        Width = 1100;
        Height = 720;
        MinimumSize = new Size(700, 480);
        StartPosition = FormStartPosition.CenterScreen;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight };
        top.Controls.Add(_prev);
        top.Controls.Add(_next);
        top.Controls.Add(_info);

        Controls.Add(_viewer);
        if (_overlayVector != null)
        {
            var vectorBar = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.Honeydew };
            vectorBar.Controls.Add(_vectorInfo);
            Controls.Add(vectorBar);
        }
        Controls.Add(top);

        _prev.Click += (_, _) => MoveImage(-1);
        _next.Click += (_, _) => MoveImage(1);
        FormClosed += (_, _) => _viewer.DisposePanorama();
    }

    private void LoadSequence(string imagePath)
    {
        string folder = Path.GetDirectoryName(imagePath) ?? "";
        _images = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.jpg", SearchOption.TopDirectoryOnly)
                .OrderBy(p => ParseTime(Path.GetFileNameWithoutExtension(p)))
                .ToList()
            : new List<string>();
        _index = Math.Max(0, _images.FindIndex(p => string.Equals(p, imagePath, StringComparison.OrdinalIgnoreCase)));
        if (_images.Count == 0 && File.Exists(imagePath)) { _images.Add(imagePath); _index = 0; }
        ShowCurrent();
    }

    private void MoveImage(int delta)
    {
        if (_images.Count == 0 || _overlayVector != null) return;
        _index = (_index + delta + _images.Count) % _images.Count;
        ShowCurrent();
    }

    private void ShowCurrent()
    {
        if (_images.Count == 0) return;
        string path = _images[_index];
        _viewer.LoadPanorama(path);
        string target = _station.TargetEpsg > 0 ? $"EPSG:{_station.TargetEpsg}" : _station.TargetCrsName;

        if (_overlayCamera != null && _overlayVector != null)
        {
            _viewer.SetVectorOverlay(_overlayCamera, _overlayVector, autoLookAt: true);
            _info.Text = $"{Path.GetFileName(path)} | {_overlayCamera.ProjectName} | Mesafe {_overlayCamera.DistanceMeters:0.0} m | CAD: {target} | Heading {_overlayCamera.Heading:0.00}°";
            string geometryText = SelectedVectorManager.GeometryKindText(_overlayVector.GeometryKind);
            _vectorInfo.Text = $"SEÇİLİ VEKTÖR  |  {geometryText} / {_overlayVector.TypeName}  |  Layer: {_overlayVector.Layer}  |  Handle: {_overlayVector.Handle}" +
                (_overlayVector.ZLooksZero ? "  |  ⚠ Z≈0" : string.Empty);
        }
        else
        {
            _viewer.ClearVectorOverlay();
            _info.Text = $"{_index + 1:N0}/{_images.Count:N0} | {Path.GetFileName(path)} | CAD: {target} | pose EPSG:{_station.SourceEpsg} | Heading {_station.Heading:0.00}°";
        }
    }

    private static double ParseTime(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.MaxValue;
}

internal sealed class PanoramaControl : Control
{
    private readonly record struct ViewPoint3(double X, double Y, double Z);

    private int[]? _src;
    private int _srcW, _srcH;
    private Bitmap? _frame;
    private double _yaw, _pitch;
    private double _fov = 75.0;
    private bool _dragging;
    private Point _last;
    private long _lastRenderTick;
    private PanoramaCandidate? _overlayCamera;
    private SelectedCadEntitySnapshot? _overlayVector;

    public PanoramaControl()
    {
        DoubleBuffered = true;
        BackColor = Color.Black;
        SetStyle(ControlStyles.ResizeRedraw, true);
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _last = e.Location; Cursor = Cursors.SizeAll; } };
        MouseUp += (_, _) => { _dragging = false; Cursor = Cursors.Default; Render(); };
        MouseMove += OnMouseMovePan;
        MouseWheel += (_, e) => { _fov = Math.Clamp(_fov - e.Delta / 120.0 * 5.0, 30, 105); Render(); };
        Resize += (_, _) => Render();
    }

    public void LoadPanorama(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Panorama JPG bulunamadı.", path);
        using var original = Image.FromFile(path);
        int w = original.Width;
        int h = original.Height;
        if (w > 4096)
        {
            w = 4096;
            h = Math.Max(1, (int)Math.Round(original.Height * (4096.0 / original.Width)));
        }
        using var scaled = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(original, 0, 0, w, h);
        }
        _srcW = w; _srcH = h;
        _src = ReadPixels(scaled);
        _yaw = 0; _pitch = 0; _fov = 75;
        Render();
    }

    public void SetVectorOverlay(PanoramaCandidate camera, SelectedCadEntitySnapshot vector, bool autoLookAt)
    {
        _overlayCamera = camera;
        _overlayVector = vector;
        if (autoLookAt) LookAtBestGeometryPoint(camera, vector);
        Render();
    }

    public void ClearVectorOverlay()
    {
        _overlayCamera = null;
        _overlayVector = null;
        Invalidate();
    }

    public void DisposePanorama()
    {
        _frame?.Dispose();
        _frame = null;
        _src = null;
        _overlayCamera = null;
        _overlayVector = null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_frame != null)
        {
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            e.Graphics.DrawImage(_frame, ClientRectangle);
            DrawVectorOverlay(e.Graphics);
        }
        else
        {
            using var b = new SolidBrush(Color.White);
            e.Graphics.DrawString("360 panorama yüklenmedi", Font, b, new PointF(20, 20));
        }
    }

    private void OnMouseMovePan(object? sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        int dx = e.X - _last.X;
        int dy = e.Y - _last.Y;
        _last = e.Location;
        _yaw -= dx * 0.006;
        _pitch = Math.Clamp(_pitch + dy * 0.006, -Math.PI * 0.48, Math.PI * 0.48);
        long now = Environment.TickCount64;
        if (now - _lastRenderTick > 55) { _lastRenderTick = now; Render(); }
    }

    private void LookAtBestGeometryPoint(PanoramaCandidate camera, SelectedCadEntitySnapshot vector)
    {
        Point3d[] points = vector.AllPoints.ToArray();
        if (points.Length == 0) return;

        // Uzun çizgi/poligonda geometrinin merkezine değil kameraya en yakın gerçek sınır noktasına bak.
        Point3d target = points
            .OrderBy(p => (p.X - camera.X) * (p.X - camera.X) + (p.Y - camera.Y) * (p.Y - camera.Y))
            .First();
        LookAt(target, camera);
    }

    private void LookAt(Point3d worldPoint, PanoramaCandidate camera)
    {
        var v = WorldToCamera(worldPoint, camera);
        double horizontal = Math.Sqrt(v.X * v.X + v.Z * v.Z);
        if (horizontal < 1e-9 && Math.Abs(v.Y) < 1e-9) return;
        _yaw = Math.Atan2(v.X, v.Z);
        _pitch = Math.Clamp(Math.Atan2(v.Y, horizontal), -Math.PI * 0.47, Math.PI * 0.47);
        _fov = 75.0;
    }

    private void DrawVectorOverlay(Graphics g)
    {
        if (_overlayCamera == null || _overlayVector == null || _overlayVector.Parts.Count == 0) return;

        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var halo = new Pen(Color.Black, 7.0f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round, StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        using var pen = new Pen(Color.Lime, 3.0f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round, StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        using var vertexBrush = new SolidBrush(Color.Lime);
        using var vertexHalo = new Pen(Color.Black, 3.0f);

        PointF? labelAnchor = null;

        if (_overlayVector.GeometryKind == SelectedGeometryKind.Point)
        {
            foreach (var part in _overlayVector.Parts)
            {
                foreach (Point3d world in part.Points)
                {
                    PointF? p = ProjectWorldPoint(world, _overlayCamera);
                    if (!p.HasValue) continue;
                    DrawPointMarker(g, p.Value);
                    labelAnchor ??= p;
                }
            }
        }
        else
        {
            foreach (SelectedGeometryPart part in _overlayVector.Parts)
            {
                if (part.Points.Count < 2) continue;

                if (part.Closed && (_overlayVector.GeometryKind == SelectedGeometryKind.Polygon || _overlayVector.GeometryKind == SelectedGeometryKind.MeshBoundary))
                    TryFillClosedPart(g, part, _overlayCamera);

                for (int i = 1; i < part.Points.Count; i++)
                {
                    if (!TryProjectSegment(part.Points[i - 1], part.Points[i], _overlayCamera, out PointF a, out PointF b)) continue;
                    labelAnchor ??= a;
                    g.DrawLine(halo, a, b);
                    g.DrawLine(pen, a, b);
                }

                // Kapalı ring verisi son noktayı ilk nokta olarak tekrar etmiyorsa kapanışı yine çiz.
                if (part.Closed && part.Points.Count > 2 && part.Points[0].DistanceTo(part.Points[^1]) > 1e-7)
                {
                    if (TryProjectSegment(part.Points[^1], part.Points[0], _overlayCamera, out PointF a, out PointF b))
                    {
                        labelAnchor ??= a;
                        g.DrawLine(halo, a, b);
                        g.DrawLine(pen, a, b);
                    }
                }

                // Gerçek vertexleri çok sık değilse küçük işaretle göster; eğri örnekleme noktalarını kalabalıklaştırma.
                if (part.Points.Count <= 64)
                {
                    foreach (Point3d world in part.Points)
                    {
                        PointF? p = ProjectWorldPoint(world, _overlayCamera);
                        if (!p.HasValue) continue;
                        const float r = 2.5f;
                        g.DrawEllipse(vertexHalo, p.Value.X - r, p.Value.Y - r, r * 2, r * 2);
                        g.FillEllipse(vertexBrush, p.Value.X - r, p.Value.Y - r, r * 2, r * 2);
                    }
                }
            }
        }

        if (labelAnchor.HasValue) DrawVectorLabel(g, labelAnchor.Value);
    }

    private void DrawPointMarker(Graphics g, PointF p)
    {
        const float r = 9f;
        using var halo = new Pen(Color.Black, 6f);
        using var pen = new Pen(Color.Lime, 3f);
        g.DrawEllipse(halo, p.X - r, p.Y - r, 2 * r, 2 * r);
        g.DrawEllipse(pen, p.X - r, p.Y - r, 2 * r, 2 * r);
        g.DrawLine(halo, p.X - 14, p.Y, p.X + 14, p.Y);
        g.DrawLine(halo, p.X, p.Y - 14, p.X, p.Y + 14);
        g.DrawLine(pen, p.X - 14, p.Y, p.X + 14, p.Y);
        g.DrawLine(pen, p.X, p.Y - 14, p.X, p.Y + 14);
    }

    private void TryFillClosedPart(Graphics g, SelectedGeometryPart part, PanoramaCandidate camera)
    {
        // Dolgu yalnız ring tamamen kamera önündeyse yapılır; kısmi yakın-düzlem clipping'de yanlış alan boyamıyoruz.
        var projected = new List<PointF>();
        foreach (Point3d p in part.Points)
        {
            ViewPoint3 view = WorldToView(p, camera);
            if (view.Z <= 0.05) return;
            PointF? screen = ProjectViewPoint(view);
            if (!screen.HasValue) return;
            projected.Add(screen.Value);
        }
        if (projected.Count < 3) return;
        using var fill = new SolidBrush(Color.FromArgb(30, Color.Lime));
        try { g.FillPolygon(fill, projected.ToArray()); } catch { }
    }

    private void DrawVectorLabel(Graphics g, PointF anchor)
    {
        if (_overlayVector == null) return;
        string kind = SelectedVectorManager.GeometryKindText(_overlayVector.GeometryKind);
        string text = $"{_overlayVector.Layer} | {kind} | {_overlayVector.TypeName}";
        using var font = new Font(SystemFonts.DefaultFont, FontStyle.Bold);
        SizeF size = g.MeasureString(text, font);
        var p = new PointF(Math.Clamp(anchor.X + 10, 4, Math.Max(4, ClientSize.Width - size.Width - 8)),
                           Math.Clamp(anchor.Y + 10, 4, Math.Max(4, ClientSize.Height - size.Height - 8)));
        using var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
        using var fg = new SolidBrush(Color.Lime);
        g.FillRectangle(bg, p.X - 3, p.Y - 2, size.Width + 6, size.Height + 4);
        g.DrawString(text, font, fg, p);
    }

    private bool TryProjectSegment(Point3d worldA, Point3d worldB, PanoramaCandidate camera, out PointF a, out PointF b)
    {
        const double near = 0.05;
        ViewPoint3 va = WorldToView(worldA, camera);
        ViewPoint3 vb = WorldToView(worldB, camera);

        if (va.Z <= near && vb.Z <= near)
        {
            a = b = default;
            return false;
        }

        if (va.Z <= near)
            va = IntersectNearPlane(va, vb, near);
        else if (vb.Z <= near)
            vb = IntersectNearPlane(vb, va, near);

        PointF? pa = ProjectViewPoint(va);
        PointF? pb = ProjectViewPoint(vb);
        if (!pa.HasValue || !pb.HasValue)
        {
            a = b = default;
            return false;
        }

        a = pa.Value;
        b = pb.Value;
        return ClipScreenSegment(ref a, ref b);
    }

    private PointF? ProjectWorldPoint(Point3d worldPoint, PanoramaCandidate camera)
    {
        ViewPoint3 view = WorldToView(worldPoint, camera);
        if (view.Z <= 0.05) return null;
        return ProjectViewPoint(view);
    }

    private ViewPoint3 WorldToView(Point3d worldPoint, PanoramaCandidate camera)
    {
        var c = WorldToCamera(worldPoint, camera);
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw);
        double cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);

        double xp = c.X * cy - c.Z * sy;
        double zp = c.X * sy + c.Z * cy;
        double yv = c.Y * cp - zp * sp;
        double zv = c.Y * sp + zp * cp;
        return new ViewPoint3(xp, yv, zv);
    }

    private PointF? ProjectViewPoint(ViewPoint3 view)
    {
        if (view.Z <= 1e-9 || ClientSize.Width < 10 || ClientSize.Height < 10) return null;

        int rw = Math.Clamp(ClientSize.Width, 320, 960);
        int rh = Math.Clamp(ClientSize.Height, 180, 540);
        double aspect = (double)rw / rh;
        double scale = Math.Tan(_fov * Math.PI / 360.0);
        if (scale <= 1e-12) return null;

        double nx = view.X / view.Z;
        double ny = view.Y / view.Z;
        double frameX = (nx / (aspect * scale) + 1.0) * 0.5 * rw;
        double frameY = (1.0 - ny / scale) * 0.5 * rh;
        double sx = frameX * ClientSize.Width / rw;
        double syScreen = frameY * ClientSize.Height / rh;

        if (double.IsNaN(sx) || double.IsInfinity(sx) || double.IsNaN(syScreen) || double.IsInfinity(syScreen)) return null;
        if (Math.Abs(sx) > 1_000_000 || Math.Abs(syScreen) > 1_000_000) return null;
        return new PointF((float)sx, (float)syScreen);
    }

    private static ViewPoint3 IntersectNearPlane(ViewPoint3 behind, ViewPoint3 front, double near)
    {
        double dz = front.Z - behind.Z;
        double t = Math.Abs(dz) > 1e-12 ? (near - behind.Z) / dz : 0.0;
        t = Math.Clamp(t, 0.0, 1.0);
        return new ViewPoint3(
            behind.X + (front.X - behind.X) * t,
            behind.Y + (front.Y - behind.Y) * t,
            near);
    }

    private bool ClipScreenSegment(ref PointF a, ref PointF b)
    {
        // Liang-Barsky; GDI'ye aşırı büyük koordinat göndermeden görünür viewport parçasını koru.
        float xmin = -40, ymin = -40, xmax = ClientSize.Width + 40, ymax = ClientSize.Height + 40;
        double x0 = a.X, y0 = a.Y, x1 = b.X, y1 = b.Y;
        double dx = x1 - x0, dy = y1 - y0;
        double t0 = 0.0, t1 = 1.0;

        if (!ClipTest(-dx, x0 - xmin, ref t0, ref t1) ||
            !ClipTest(dx, xmax - x0, ref t0, ref t1) ||
            !ClipTest(-dy, y0 - ymin, ref t0, ref t1) ||
            !ClipTest(dy, ymax - y0, ref t0, ref t1))
            return false;

        a = new PointF((float)(x0 + t0 * dx), (float)(y0 + t0 * dy));
        b = new PointF((float)(x0 + t1 * dx), (float)(y0 + t1 * dy));
        return true;
    }

    private static bool ClipTest(double p, double q, ref double t0, ref double t1)
    {
        if (Math.Abs(p) < 1e-12) return q >= 0;
        double r = q / p;
        if (p < 0)
        {
            if (r > t1) return false;
            if (r > t0) t0 = r;
        }
        else
        {
            if (r < t0) return false;
            if (r < t1) t1 = r;
        }
        return true;
    }

    private static (double X, double Y, double Z) WorldToCamera(Point3d worldPoint, PanoramaCandidate camera)
    {
        double dx = worldPoint.X - camera.X;
        double dy = worldPoint.Y - camera.Y;
        double dz = worldPoint.Z - camera.Z;

        double h = camera.Heading * Math.PI / 180.0;
        double ch = Math.Cos(h), sh = Math.Sin(h);

        // Heading: project/grid north'tan saat yönünde. Kamera eksenleri Right / Up / Forward.
        double xh = dx * ch - dy * sh;
        double yh = dz;
        double zh = dx * sh + dy * ch;

        // DB pose açılarının tersini uygulayarak dünya vektörünü kamera frame'ine taşı.
        double p = camera.Pitch * Math.PI / 180.0;
        double cp = Math.Cos(p), sp = Math.Sin(p);
        double x1 = xh;
        double y1 = yh * cp - zh * sp;
        double z1 = yh * sp + zh * cp;

        double r = camera.Roll * Math.PI / 180.0;
        double cr = Math.Cos(r), sr = Math.Sin(r);
        double x2 = x1 * cr + y1 * sr;
        double y2 = -x1 * sr + y1 * cr;
        return (x2, y2, z1);
    }

    private void Render()
    {
        if (_src == null || _srcW == 0 || _srcH == 0 || ClientSize.Width < 10 || ClientSize.Height < 10) { Invalidate(); return; }
        int rw = Math.Clamp(ClientSize.Width, 320, 960);
        int rh = Math.Clamp(ClientSize.Height, 180, 540);
        var dst = new int[rw * rh];
        double aspect = (double)rw / rh;
        double scale = Math.Tan(_fov * Math.PI / 360.0);
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw);
        double cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
        var src = _src;
        int sw = _srcW, sh = _srcH;

        Parallel.For(0, rh, y =>
        {
            double ny = (1.0 - 2.0 * (y + 0.5) / rh) * scale;
            int row = y * rw;
            for (int x = 0; x < rw; x++)
            {
                double nx = (2.0 * (x + 0.5) / rw - 1.0) * aspect * scale;
                double z = 1.0;
                double yp = ny * cp + z * sp;
                double zp = -ny * sp + z * cp;
                double xp = nx;
                double xw = xp * cy + zp * sy;
                double zw = -xp * sy + zp * cy;
                double lon = Math.Atan2(xw, zw);
                double lat = Math.Atan2(yp, Math.Sqrt(xw * xw + zw * zw));
                int u = (int)Math.Floor((lon / (2 * Math.PI) + 0.5) * sw);
                u %= sw; if (u < 0) u += sw;
                int v = Math.Clamp((int)Math.Floor((0.5 - lat / Math.PI) * sh), 0, sh - 1);
                dst[row + x] = src[v * sw + u];
            }
        });

        var bmp = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
        WritePixels(bmp, dst);
        var old = _frame;
        _frame = bmp;
        old?.Dispose();
        Invalidate();
    }

    private static int[] ReadPixels(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var a = new int[bmp.Width * bmp.Height];
            Marshal.Copy(data.Scan0, a, 0, a.Length);
            return a;
        }
        finally { bmp.UnlockBits(data); }
    }

    private static void WritePixels(Bitmap bmp, int[] pixels)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
        finally { bmp.UnlockBits(data); }
    }
}
