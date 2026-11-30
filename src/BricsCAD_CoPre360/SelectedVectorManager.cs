using Bricscad.ApplicationServices;
using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using BcadApplication = Bricscad.ApplicationServices.Application;

namespace BricsCadCoPre360;

internal enum SelectedGeometryKind
{
    Point,
    Line,
    Polygon,
    MeshBoundary
}

internal sealed record SelectedGeometryPart(IReadOnlyList<Point3d> Points, bool Closed);

internal sealed record SelectedCadEntitySnapshot(
    ObjectId ObjectId,
    string Handle,
    string TypeName,
    string Layer,
    SelectedGeometryKind GeometryKind,
    IReadOnlyList<SelectedGeometryPart> Parts,
    Point3d Center,
    bool ZLooksZero,
    bool GeometryIsExact,
    string GeometryDescription,
    string DocumentName)
{
    public IReadOnlyList<Point3d> AllPoints => Parts.SelectMany(p => p.Points).ToArray();
    // v0.7'nin kamera sıralaması/panel koduyla geriye uyumluluk. Renderer artık Parts kullanır.
    public IReadOnlyList<Point3d> Points => AllPoints;
}

internal sealed record PanoramaCandidate(
    Guid ProjectId,
    string ProjectName,
    string AutoSolveFolder,
    bool ProjectVisible,
    string ImagePath,
    string StationId,
    double GpsTime,
    double X,
    double Y,
    double Z,
    double Heading,
    double Pitch,
    double Roll,
    double DistanceMeters,
    int SourceEpsg,
    int TargetEpsg,
    string TargetCrsName);

internal static class SelectedVectorManager
{
    private const double PointTolerance = 1e-7;

    private sealed record ExtractedGeometry(
        SelectedGeometryKind Kind,
        IReadOnlyList<SelectedGeometryPart> Parts,
        bool Exact,
        string Description);

    private readonly record struct EdgeKey(int A, int B)
    {
        public static EdgeKey Create(int a, int b) => a <= b ? new EdgeKey(a, b) : new EdgeKey(b, a);
    }

    public static bool TryCaptureCurrent(Document doc, out SelectedCadEntitySnapshot? snapshot, out string message)
    {
        snapshot = null;
        message = string.Empty;
        try
        {
            string cmd = Convert.ToString(BcadApplication.GetSystemVariable("CMDNAMES")) ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(cmd))
            {
                message = "Aktif CAD komutu tamamlandığında seçim okunacaktır.";
                return false;
            }

            PromptSelectionResult result = doc.Editor.SelectImplied();
            if (result.Status != PromptStatus.OK || result.Value == null)
            {
                message = "CAD ekranında tek bir vektör nesnesi seçin.";
                return false;
            }

            ObjectId[] ids = result.Value.GetObjectIds();
            if (ids.Length == 0)
            {
                message = "CAD ekranında tek bir vektör nesnesi seçin.";
                return false;
            }
            if (ids.Length != 1)
            {
                message = $"Şimdilik tek nesne destekleniyor. Seçili nesne: {ids.Length:N0}";
                return false;
            }

            using Transaction tr = doc.Database.TransactionManager.StartTransaction();
            if (tr.GetObject(ids[0], OpenMode.ForRead, false) is not Entity entity)
            {
                message = "Seçili öğe bir CAD entity'si değil.";
                return false;
            }

            ExtractedGeometry? geometry = ExtractEntityGeometry(entity, tr);
            if (geometry == null || geometry.Parts.Count == 0 || geometry.Parts.All(p => p.Points.Count == 0))
            {
                message = $"{entity.GetType().Name} tipi 360 vektör önizlemesinde henüz güvenilir geometri olarak desteklenmiyor.";
                return false;
            }

            Point3d[] allPoints = geometry.Parts.SelectMany(p => p.Points).Where(Finite).ToArray();
            if (allPoints.Length == 0)
            {
                message = "Seçili nesneden geçerli XYZ koordinatı alınamadı.";
                return false;
            }

            Point3d center = Average(allPoints);
            double minZ = allPoints.Min(p => p.Z);
            double maxZ = allPoints.Max(p => p.Z);
            bool zLooksZero = Math.Abs(maxZ - minZ) < 0.001 && Math.Abs((minZ + maxZ) * 0.5) < 0.01;

            snapshot = new SelectedCadEntitySnapshot(
                ids[0], entity.Handle.ToString(), entity.GetType().Name, entity.Layer,
                geometry.Kind, geometry.Parts, center, zLooksZero, geometry.Exact,
                geometry.Description, doc.Name ?? string.Empty);

            message = $"{snapshot.TypeName} | {GeometryKindText(snapshot.GeometryKind)} | {snapshot.GeometryDescription} | Layer: {snapshot.Layer} | Handle: {snapshot.Handle}";
            return true;
        }
        catch (System.Exception ex)
        {
            message = "Seçim okunamadı: " + ex.Message;
            return false;
        }
    }

    public static void RestoreSelection(Document doc, SelectedCadEntitySnapshot snapshot)
    {
        try
        {
            if (snapshot.ObjectId.IsNull || snapshot.ObjectId.IsErased) return;
            doc.Editor.SetImpliedSelection(new[] { snapshot.ObjectId });
        }
        catch { }
    }

    public static string GeometryKindText(SelectedGeometryKind kind) => kind switch
    {
        SelectedGeometryKind.Point => "Nokta",
        SelectedGeometryKind.Line => "Çizgi",
        SelectedGeometryKind.Polygon => "Poligon",
        SelectedGeometryKind.MeshBoundary => "Mesh dış sınırı",
        _ => kind.ToString()
    };

    private static ExtractedGeometry? ExtractEntityGeometry(Entity entity, Transaction tr)
    {
        if (entity is DBPoint point)
            return PointGeometry(point.Position, "DBPoint gerçek konumu");

        if (entity is BlockReference block)
            return PointGeometry(block.Position, "BlockReference insertion point");

        // DGN importlarında gerçek bir nokta bazen BricsCAD'e sıfır uzunluklu LINE olarak gelir.
        // LINE'ı generic Curve'den önce ele alarak bu durumu kayıpsız biçimde nokta olarak sınıflandırıyoruz.
        if (entity is Line line)
        {
            Point3d a = line.StartPoint;
            Point3d b = line.EndPoint;
            if (!Finite(a) || !Finite(b)) return null;

            double length = a.DistanceTo(b);
            if (length <= PointTolerance)
                return PointGeometry(a, "Zero-length LINE → POINT (DGN/çeviri uyumlu)");

            return new ExtractedGeometry(
                SelectedGeometryKind.Line,
                new[] { new SelectedGeometryPart(new[] { a, b }, false) },
                true,
                $"LINE gerçek başlangıç/bitiş geometrisi; uzunluk {length:0.###}");
        }

        if (entity is Polyline3d polyline3d)
        {
            ExtractedGeometry? p3 = ExtractPolyline3d(polyline3d, tr);
            if (p3 != null) return p3;
        }

        if (entity is PolyFaceMesh polyFaceMesh)
            return ExtractPolyFaceMesh(polyFaceMesh, tr);

        // Polyline, Arc, Circle, Spline ve diğer Curve tabanlı entity'ler gerçek eğri geometrisiyle örneklenir.
        if (entity is Curve curve)
            return ExtractCurve(curve, entity);

        ExtractedGeometry? reflectedFace = TryExtractFaceByReflection(entity);
        if (reflectedFace != null) return reflectedFace;

        // Region ve Hatch gibi doğrudan Curve olmayan ama sınır eğrilerine explode edilebilen entity'ler.
        ExtractedGeometry? exploded = TryExtractExplodedBoundary(entity);
        if (exploded != null) return exploded;

        // GeometricExtents fallback'i özellikle kullanılmıyor: extents gerçek vektör geometrisi değildir.
        return null;
    }

    private static ExtractedGeometry PointGeometry(Point3d p, string description) =>
        new(SelectedGeometryKind.Point,
            new[] { new SelectedGeometryPart(new[] { p }, false) },
            true, description);

    private static ExtractedGeometry? ExtractPolyline3d(Polyline3d polyline, Transaction tr)
    {
        var points = new List<Point3d>();
        foreach (ObjectId vertexId in polyline)
        {
            try
            {
                if (tr.GetObject(vertexId, OpenMode.ForRead, false) is PolylineVertex3d vertex && Finite(vertex.Position))
                    points.Add(vertex.Position);
            }
            catch { }
        }

        points = RemoveConsecutiveDuplicates(points, PointTolerance);
        if (points.Count == 0) return null;

        bool closed = IsCurveClosed(polyline, points);
        if (closed && points.Count > 2 && !Near(points[0], points[^1], PointTolerance))
            points.Add(points[0]);

        if (points.Count == 1)
            return PointGeometry(points[0], "3DPolyline tek gerçek vertex → POINT");

        return new ExtractedGeometry(
            closed ? SelectedGeometryKind.Polygon : SelectedGeometryKind.Line,
            new[] { new SelectedGeometryPart(points, closed) },
            true,
            closed ? "3DPolyline gerçek XYZ vertex geometrisi (kapalı)" : "3DPolyline gerçek XYZ vertex geometrisi");
    }

    private static ExtractedGeometry? ExtractCurve(Curve curve, Entity entity)
    {
        List<Point3d> points = SampleCurveAdaptive(curve);
        if (points.Count == 0) return null;

        // Degenerate eğriler (özellikle veri dönüşümlerinden gelenler) nokta olarak korunur.
        if (points.Count == 1 || points.All(p => Near(p, points[0], PointTolerance)))
            return PointGeometry(points[0], $"{entity.GetType().Name} dejenere geometri → POINT");

        bool closed = IsCurveClosed(entity, points);
        if (closed && points.Count > 2 && !Near(points[0], points[^1], PointTolerance)) points.Add(points[0]);
        return new ExtractedGeometry(
            closed ? SelectedGeometryKind.Polygon : SelectedGeometryKind.Line,
            new[] { new SelectedGeometryPart(points, closed) }, true,
            closed ? $"{entity.GetType().Name} gerçek kapalı Curve geometrisi" : $"{entity.GetType().Name} gerçek Curve geometrisi");
    }

    private static List<Point3d> SampleCurveAdaptive(Curve curve)
    {
        var result = new List<Point3d>();
        try
        {
            double start = curve.StartParam;
            double end = curve.EndParam;
            if (!Finite(start) || !Finite(end)) return result;
            Point3d p0 = curve.GetPointAtParameter(start);
            Point3d p1 = curve.GetPointAtParameter(end);
            if (!Finite(p0) || !Finite(p1)) return result;
            result.Add(p0);
            SubdivideCurve(curve, start, p0, end, p1, result, 0);
            return RemoveConsecutiveDuplicates(result, PointTolerance);
        }
        catch { return result; }
    }

    private static void SubdivideCurve(Curve curve, double t0, Point3d p0, double t1, Point3d p1, List<Point3d> output, int depth)
    {
        const int maxDepth = 13;
        const double chordTolerance = 0.01;
        const double maxChord = 1.0;
        if (depth >= maxDepth || output.Count >= 4096) { output.Add(p1); return; }

        double tm = (t0 + t1) * 0.5;
        if (Math.Abs(tm - t0) < 1e-12 || Math.Abs(t1 - tm) < 1e-12) { output.Add(p1); return; }

        Point3d pm;
        try { pm = curve.GetPointAtParameter(tm); }
        catch { output.Add(p1); return; }
        if (!Finite(pm)) { output.Add(p1); return; }

        double chord = p0.DistanceTo(p1);
        double deviation = DistancePointToSegment3D(pm, p0, p1);
        bool needsSplit = deviation > chordTolerance || (chord > maxChord && deviation > 0.001);
        if (!needsSplit && depth < 5 && chord > 5.0) needsSplit = true;
        if (!needsSplit) { output.Add(p1); return; }

        SubdivideCurve(curve, t0, p0, tm, pm, output, depth + 1);
        SubdivideCurve(curve, tm, pm, t1, p1, output, depth + 1);
    }

    private static ExtractedGeometry? ExtractPolyFaceMesh(PolyFaceMesh mesh, Transaction tr)
    {
        var vertices = new List<Point3d>();
        var faces = new List<int[]>();

        foreach (ObjectId childId in mesh)
        {
            DBObject child;
            try { child = tr.GetObject(childId, OpenMode.ForRead, false); }
            catch { continue; }

            if (child is PolyFaceMeshVertex vertex)
            {
                vertices.Add(vertex.Position);
                continue;
            }
            if (child is FaceRecord face)
            {
                var indices = new List<int>(4);
                for (short i = 0; i < 4; i++)
                {
                    short raw;
                    try { raw = face.GetVertexAt(i); }
                    catch { break; }
                    if (raw == 0) break;
                    int index = Math.Abs((int)raw) - 1;
                    if (index >= 0) indices.Add(index);
                }
                if (indices.Count >= 3) faces.Add(indices.Distinct().ToArray());
            }
        }

        if (vertices.Count == 0 || faces.Count == 0) return null;
        var edgeCount = new Dictionary<EdgeKey, int>();
        foreach (int[] face in faces)
        {
            for (int i = 0; i < face.Length; i++)
            {
                int a = face[i], b = face[(i + 1) % face.Length];
                if (a < 0 || b < 0 || a >= vertices.Count || b >= vertices.Count || a == b) continue;
                EdgeKey key = EdgeKey.Create(a, b);
                edgeCount[key] = edgeCount.TryGetValue(key, out int count) ? count + 1 : 1;
            }
        }

        // Açık mesh'te gerçek dış sınırlar; kapalı mesh'te dış sınır olmadığı için benzersiz yüz kenarları.
        EdgeKey[] chosenEdges = edgeCount.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToArray();
        bool boundaryOnly = chosenEdges.Length > 0;
        if (!boundaryOnly) chosenEdges = edgeCount.Keys.ToArray();

        IReadOnlyList<SelectedGeometryPart> parts = boundaryOnly
            ? BuildBoundaryParts(vertices, chosenEdges)
            : chosenEdges.Select(e => new SelectedGeometryPart(new[] { vertices[e.A], vertices[e.B] }, false)).ToArray();

        if (parts.Count == 0) return null;

        return new ExtractedGeometry(SelectedGeometryKind.MeshBoundary, parts, true,
            boundaryOnly
                ? $"PolyFaceMesh topolojisinden {parts.Count:N0} gerçek dış sınır; {vertices.Count:N0} vertex / {faces.Count:N0} face"
                : $"Kapalı PolyFaceMesh: {parts.Count:N0} gerçek mesh kenarı; {vertices.Count:N0} vertex / {faces.Count:N0} face");
    }

    private static IReadOnlyList<SelectedGeometryPart> BuildBoundaryParts(IReadOnlyList<Point3d> vertices, IReadOnlyList<EdgeKey> boundaryEdges)
    {
        var adjacency = new Dictionary<int, List<int>>();
        foreach (EdgeKey e in boundaryEdges)
        {
            if (!adjacency.TryGetValue(e.A, out var aList)) adjacency[e.A] = aList = new List<int>();
            if (!adjacency.TryGetValue(e.B, out var bList)) adjacency[e.B] = bList = new List<int>();
            aList.Add(e.B); bList.Add(e.A);
        }

        var unused = boundaryEdges.ToHashSet();
        var parts = new List<SelectedGeometryPart>();
        while (unused.Count > 0)
        {
            EdgeKey seed = unused.First();
            int start = seed.A;
            if (adjacency.TryGetValue(seed.A, out var aa) && aa.Count != 1 &&
                adjacency.TryGetValue(seed.B, out var bb) && bb.Count == 1) start = seed.B;

            var indices = new List<int> { start };
            int previous = -1, current = start;
            bool closed = false;
            for (int guard = 0; guard < boundaryEdges.Count + 4; guard++)
            {
                if (!adjacency.TryGetValue(current, out var neighbours)) break;
                int next = -1;
                foreach (int n in neighbours)
                {
                    EdgeKey e = EdgeKey.Create(current, n);
                    if (!unused.Contains(e)) continue;
                    if (n == previous && neighbours.Count > 1) continue;
                    next = n; break;
                }
                if (next < 0)
                    foreach (int n in neighbours) if (unused.Contains(EdgeKey.Create(current, n))) { next = n; break; }
                if (next < 0) break;

                unused.Remove(EdgeKey.Create(current, next));
                previous = current; current = next; indices.Add(current);
                if (current == start) { closed = true; break; }
            }

            List<Point3d> pts = indices.Where(i => i >= 0 && i < vertices.Count).Select(i => vertices[i]).ToList();
            pts = RemoveConsecutiveDuplicates(pts, PointTolerance);
            if (closed && pts.Count > 2 && !Near(pts[0], pts[^1], PointTolerance)) pts.Add(pts[0]);
            if (pts.Count >= (closed ? 4 : 2)) parts.Add(new SelectedGeometryPart(pts, closed));
        }
        return parts;
    }

    private static ExtractedGeometry? TryExtractFaceByReflection(Entity entity)
    {
        string typeName = entity.GetType().Name;
        if (!typeName.Equals("Face", StringComparison.OrdinalIgnoreCase) &&
            !typeName.Equals("Solid", StringComparison.OrdinalIgnoreCase) &&
            !typeName.Contains("3DFace", StringComparison.OrdinalIgnoreCase)) return null;

        var method = entity.GetType().GetMethod("GetVertexAt", new[] { typeof(short) });
        if (method == null) return null;
        var pts = new List<Point3d>();
        for (short i = 0; i < 4; i++)
        {
            try { if (method.Invoke(entity, new object[] { i }) is Point3d p && Finite(p)) pts.Add(p); }
            catch { break; }
        }
        pts = RemoveConsecutiveDuplicates(pts, PointTolerance);
        if (pts.Count < 3) return null;
        if (!Near(pts[0], pts[^1], PointTolerance)) pts.Add(pts[0]);
        return new ExtractedGeometry(SelectedGeometryKind.Polygon,
            new[] { new SelectedGeometryPart(pts, true) }, true, $"{typeName} gerçek yüz köşeleri");
    }

    private static ExtractedGeometry? TryExtractExplodedBoundary(Entity entity)
    {
        string typeName = entity.GetType().Name;
        bool supported =
            typeName.Equals("Region", StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("Hatch", StringComparison.OrdinalIgnoreCase);
        if (!supported) return null;

        var exploded = new DBObjectCollection();
        try
        {
            entity.Explode(exploded);
            var parts = new List<SelectedGeometryPart>();

            foreach (DBObject obj in exploded)
            {
                if (obj is not Entity child) continue;

                if (child is Line line)
                {
                    Point3d a = line.StartPoint;
                    Point3d b = line.EndPoint;
                    if (Finite(a) && Finite(b) && a.DistanceTo(b) > PointTolerance)
                        parts.Add(new SelectedGeometryPart(new[] { a, b }, false));
                    continue;
                }

                if (child is Curve curve)
                {
                    List<Point3d> pts = SampleCurveAdaptive(curve);
                    if (pts.Count < 2) continue;
                    bool closed = IsCurveClosed(child, pts);
                    if (closed && !Near(pts[0], pts[^1], PointTolerance)) pts.Add(pts[0]);
                    parts.Add(new SelectedGeometryPart(pts, closed));
                }
            }

            if (parts.Count == 0) return null;
            bool allClosed = parts.All(p => p.Closed);
            return new ExtractedGeometry(
                allClosed ? SelectedGeometryKind.Polygon : SelectedGeometryKind.Line,
                parts, true,
                $"{typeName} explode edilerek {parts.Count:N0} gerçek sınır/eğri parçası");
        }
        catch
        {
            return null;
        }
        finally
        {
            foreach (DBObject obj in exploded)
            {
                try { obj.Dispose(); } catch { }
            }
        }
    }

    private static bool IsCurveClosed(Entity entity, IReadOnlyList<Point3d> points)
    {
        try
        {
            var property = entity.GetType().GetProperty("Closed");
            if (property?.GetValue(entity) is bool closed) return closed;
        }
        catch { }
        return points.Count > 2 && Near(points[0], points[^1], PointTolerance);
    }

    private static List<Point3d> RemoveConsecutiveDuplicates(IEnumerable<Point3d> source, double tolerance)
    {
        var result = new List<Point3d>();
        foreach (Point3d p in source)
        {
            if (!Finite(p)) continue;
            if (result.Count == 0 || !Near(result[^1], p, tolerance)) result.Add(p);
        }
        return result;
    }

    private static double DistancePointToSegment3D(Point3d p, Point3d a, Point3d b)
    {
        Vector3d ab = b - a;
        double len2 = ab.DotProduct(ab);
        if (len2 <= 1e-18) return p.DistanceTo(a);
        double t = (p - a).DotProduct(ab) / len2;
        t = Math.Clamp(t, 0.0, 1.0);
        return p.DistanceTo(a + ab * t);
    }

    private static Point3d Average(IReadOnlyList<Point3d> points)
    {
        if (points.Count == 0) return Point3d.Origin;
        double x = 0, y = 0, z = 0;
        foreach (Point3d p in points) { x += p.X; y += p.Y; z += p.Z; }
        return new Point3d(x / points.Count, y / points.Count, z / points.Count);
    }

    private static bool Near(Point3d a, Point3d b, double tolerance) => a.DistanceTo(b) <= tolerance;
    private static bool Finite(Point3d p) => Finite(p.X) && Finite(p.Y) && Finite(p.Z);
    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
