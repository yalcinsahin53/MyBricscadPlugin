using Bricscad.ApplicationServices;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.GraphicsInterface;
using BcadApplication = Bricscad.ApplicationServices.Application;

namespace BricsCadCoPre360;

internal static class TransientOverlayManager
{
    private sealed class LoadedProject
    {
        public required Guid Id { get; init; }
        public required CoPreProject Project { get; init; }
        public required ProjectCrsInfo Target { get; init; }
        public required IReadOnlyList<ProjectCameraStation> Stations { get; init; }
        public required int ColorIndex { get; init; }
        public bool Visible { get; set; } = true;
    }

    private static readonly List<Entity> Drawables = new();
    private static readonly List<LoadedProject> Projects = new();
    private static readonly HashSet<string> VisibleViewportKeys = new(StringComparer.OrdinalIgnoreCase);
    private static IntegerCollection? _activeTransientViewports;
    private static bool _globalVisible = true;
    private static int _subDrawingMode = 128;
    private static readonly int[] ProjectColors = { 3, 2, 4, 6, 1, 5, 30, 140, 200 };

    public static bool HasProject => Projects.Any(p => p.Stations.Count > 0);
    public static int ProjectCount => Projects.Count;
    public static int VisibleProjectCount => Projects.Count(p => p.Visible);
    public static int StationCount => Projects.Sum(p => p.Stations.Count);
    public static int VisibleStationCount => Projects.Where(p => p.Visible).Sum(p => p.Stations.Count);
    public static bool GlobalVisible => _globalVisible;
    public static bool CurrentViewportEnabled
    {
        get
        {
            try { return VisibleViewportKeys.Contains(CurrentViewportKey()); }
            catch { return false; }
        }
    }
    public static bool MapDisplayActive => _globalVisible && Projects.Any(p => p.Visible) && CurrentViewportEnabled;
    public static ProjectCrsInfo? WorkingTarget => Projects.FirstOrDefault()?.Target;
    public static string ActiveProjectFolder => Projects.FirstOrDefault()?.Project.AutoSolveFolder ?? "-";
    public static string CameraCrsDisplay => DistinctCameraCrsDisplay();
    public static string TargetCrsDisplay => WorkingTarget?.Display ?? "-";

    public static IReadOnlyList<ProjectOverlayInfo> GetProjects()
        => Projects.Select(ToInfo).ToArray();

    public static ProjectOverlayInfo AddProject(Document doc, CoPreProject project)
    {
        if (project.CameraCrs == null || project.ProjectCrs == null)
            throw new InvalidOperationException("CRS bilgileri hazır değil.");

        string normalized = NormalizeFolder(project.AutoSolveFolder);
        if (Projects.Any(p => string.Equals(NormalizeFolder(p.Project.AutoSolveFolder), normalized, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Bu AUTOSOLVE projesi zaten CoPre360 oturumuna yüklenmiş.");

        if (!IsTargetCompatible(project.ProjectCrs))
        {
            string current = WorkingTarget?.Display ?? "-";
            throw new InvalidOperationException(
                $"Bu projenin seçilen hedef CRS'si mevcut CoPre360 çalışma CRS'si ile aynı değil.\n\n" +
                $"Mevcut ortak CAD CRS: {current}\n" +
                $"Yeni proje hedef CRS: {project.ProjectCrs.Display}\n\n" +
                "Birden fazla proje aynı CAD oturumunda kullanılacağı için yeni projede mevcut ortak CAD CRS'yi hedef olarak seçin.");
        }

        var transformed = ProjCrsEngine.TransformStations(project.Stations, project.CameraCrs, project.ProjectCrs);
        var state = new LoadedProject
        {
            Id = Guid.NewGuid(),
            Project = project,
            Target = project.ProjectCrs,
            Stations = transformed,
            ColorIndex = ProjectColors[Projects.Count % ProjectColors.Length],
            Visible = true
        };

        bool first = Projects.Count == 0;
        Projects.Add(state);
        if (first)
        {
            _globalVisible = true;
            VisibleViewportKeys.Clear();
            VisibleViewportKeys.Add(CurrentViewportKey());
        }

        Refresh(doc);
        return ToInfo(state);
    }

    public static int Load(Document doc, CoPreProject project)
        => AddProject(doc, project).StationCount;

    public static void Clear(Document? doc)
    {
        EraseCurrent(doc);
        Projects.Clear();
        VisibleViewportKeys.Clear();
        _globalVisible = true;
    }

    public static bool RemoveProject(Document doc, Guid id)
        => RemoveProjects(doc, new[] { id }) > 0;

    public static int RemoveProjects(Document doc, IEnumerable<Guid> ids)
    {
        var set = ids.Distinct().ToHashSet();
        if (set.Count == 0) return 0;
        int removed = Projects.RemoveAll(p => set.Contains(p.Id));
        if (Projects.Count == 0) VisibleViewportKeys.Clear();
        if (removed > 0) Refresh(doc);
        return removed;
    }

    public static bool SetProjectVisible(Document doc, Guid id, bool visible)
        => SetProjectsVisible(doc, new[] { id }, visible, false) > 0;

    public static int SetProjectsVisible(Document doc, IEnumerable<Guid> ids, bool visible, bool ensureMapVisible)
    {
        var set = ids.Distinct().ToHashSet();
        if (set.Count == 0) return 0;

        int affected = 0;
        foreach (var project in Projects.Where(p => set.Contains(p.Id)))
        {
            project.Visible = visible;
            affected++;
        }

        if (affected > 0)
        {
            if (visible && ensureMapVisible) EnsureMapVisible();
            Refresh(doc);
        }
        return affected;
    }

    public static int SetAllProjectsVisible(Document doc, bool visible, bool ensureMapVisible)
    {
        foreach (var project in Projects) project.Visible = visible;
        if (visible && ensureMapVisible && Projects.Count > 0) EnsureMapVisible();
        Refresh(doc);
        return Projects.Count;
    }

    public static bool ToggleProjectVisible(Document doc, Guid id)
    {
        var project = Projects.FirstOrDefault(p => p.Id == id);
        if (project == null) return false;
        project.Visible = !project.Visible;
        if (project.Visible) EnsureMapVisible();
        Refresh(doc);
        return project.Visible;
    }

    public static bool IsTargetCompatible(ProjectCrsInfo target)
    {
        var current = WorkingTarget;
        if (current == null) return true;
        if (current.Epsg.HasValue && target.Epsg.HasValue)
            return current.Epsg.Value == target.Epsg.Value;
        return string.Equals(NormalizeDefinition(current.Definition), NormalizeDefinition(target.Definition), StringComparison.OrdinalIgnoreCase);
    }

    public static void SetGlobalVisible(Document doc, bool visible)
    {
        _globalVisible = visible;
        Refresh(doc);
    }

    public static void SetCurrentViewportVisible(Document doc, bool visible)
    {
        string key = CurrentViewportKey();
        if (visible) VisibleViewportKeys.Add(key);
        else VisibleViewportKeys.Remove(key);
        Refresh(doc);
    }

    public static bool IsCurrentViewportVisible() => MapDisplayActive;

    public static string CurrentViewportDescription()
    {
        string layout = Convert.ToString(BcadApplication.GetSystemVariable("CTAB")) ?? "?";
        int cvport = Convert.ToInt32(BcadApplication.GetSystemVariable("CVPORT"));
        return $"{layout} / CVPORT {cvport}";
    }

    public static string ExtentsDescription()
        => ExtentsDescription(Projects.SelectMany(p => p.Stations));

    public static string ExtentsDescription(Guid projectId)
    {
        var project = Projects.FirstOrDefault(p => p.Id == projectId);
        return project == null ? "Proje bulunamadı" : ExtentsDescription(project.Stations);
    }

    public static bool ZoomToStations(Document doc, double margin = 1.18)
        => ZoomTo(doc, Projects.Where(p => p.Visible).SelectMany(p => p.Stations), margin);

    public static bool ZoomToProject(Document doc, Guid projectId, double margin = 1.18)
        => ZoomToProjects(doc, new[] { projectId }, margin);

    public static bool ZoomToProjects(Document doc, IEnumerable<Guid> ids, double margin = 1.18)
    {
        var set = ids.Distinct().ToHashSet();
        if (set.Count == 0) return false;
        return ZoomTo(doc, Projects.Where(p => set.Contains(p.Id)).SelectMany(p => p.Stations), margin);
    }

    private static bool ZoomTo(Document doc, IEnumerable<ProjectCameraStation> source, double margin)
    {
        var stations = source as IReadOnlyCollection<ProjectCameraStation> ?? source.ToArray();
        if (stations.Count == 0) return false;
        try
        {
            using var view = doc.Editor.GetCurrentView();
            Matrix3d wcsToDcs = WorldToDisplay(view);
            bool first = true;
            double minX = 0, maxX = 0, minY = 0, maxY = 0;

            foreach (var s in stations)
            {
                var p = new Point3d(s.X, s.Y, s.Z).TransformBy(wcsToDcs);
                if (!Finite(p.X) || !Finite(p.Y)) continue;
                if (first)
                {
                    minX = maxX = p.X;
                    minY = maxY = p.Y;
                    first = false;
                }
                else
                {
                    minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                    minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
                }
            }
            if (first) return false;

            double width = Math.Max(maxX - minX, 2.0);
            double height = Math.Max(maxY - minY, 2.0);
            double ratio = Math.Abs(view.Height) > 1e-9 ? Math.Abs(view.Width / view.Height) : 1.0;
            if (width / height > ratio) height = width / ratio;
            else width = height * ratio;

            view.CenterPoint = new Point2d((minX + maxX) * 0.5, (minY + maxY) * 0.5);
            view.Width = width * margin;
            view.Height = height * margin;
            doc.Editor.SetCurrentView(view);
            Refresh(doc);
            doc.Editor.UpdateScreen();
            return true;
        }
        catch { return false; }
    }

    public static void Refresh(Document doc)
    {
        EraseCurrent(doc);
        if (!_globalVisible || Projects.Count == 0 || !CurrentViewportEnabled) return;

        // BricsCAD V26: an empty viewport collection is the most reliable transient path.
        // It lets the graphics system route the drawable to the active views instead of
        // depending on explicit CVPORT indices, which can silently result in no drawing.
        var manager = TransientManager.CurrentTransientManager;
        var viewports = new IntegerCollection();
        _subDrawingMode = 128;

        double radius = WaypointRadius(doc);
        foreach (var project in Projects.Where(p => p.Visible))
        {
            foreach (var ps in project.Stations)
                DrawCameraWaypoint(manager, viewports, ps, project.ColorIndex, radius);
        }

        _activeTransientViewports = viewports;
        try
        {
            doc.Editor.UpdateScreen();
            doc.Editor.WriteMessage($"\n[CoPre360 WAYPOINT TEST R3] CAD transient drawable: {Drawables.Count:N0} | radius: {radius:0.###} m | mode: DirectShortTerm/all viewports");
        }
        catch { }
    }

    private static void DrawCameraWaypoint(
        TransientManager manager,
        IntegerCollection viewports,
        ProjectCameraStation station,
        int projectColor,
        double radius)
    {
        var center = new Point3d(station.X, station.Y, station.Z);
        short color = (short)projectColor;

        // Three orthogonal rings create a small wireframe sphere/waypoint.
        // They are transient graphics only: nothing is appended to the DWG database.
        AddTransient(manager, new Circle(center, Vector3d.ZAxis, radius) { ColorIndex = color }, viewports);
        AddTransient(manager, new Circle(center, Vector3d.XAxis, radius) { ColorIndex = color }, viewports);
        AddTransient(manager, new Circle(center, Vector3d.YAxis, radius) { ColorIndex = color }, viewports);

        // Small heading needle keeps camera orientation readable without creating a selectable object.
        CameraStation s = station.Source;
        double a = Math.PI / 2.0 - s.Heading * Math.PI / 180.0;
        var end = new Point3d(
            station.X + radius * 1.75 * Math.Cos(a),
            station.Y + radius * 1.75 * Math.Sin(a),
            station.Z);
        AddTransient(manager, new Line(center, end) { ColorIndex = color }, viewports);
    }

    private static double WaypointRadius(Document doc)
    {
        try
        {
            using var view = doc.Editor.GetCurrentView();
            double width = Math.Abs(view.Width);
            if (!Finite(width) || width < 1e-6) return 0.45;
            return Math.Clamp((width / 190.0) * WaypointSettings.ScaleFactor, 0.05, 40.0);
        }
        catch { return 0.45; }
    }

    public static StationEntityData? FindNearest(Point3d point, double maxDistanceMeters = 1.5)
    {
        if (!HasProject || !MapDisplayActive) return null;

        LoadedProject? bestProject = null;
        ProjectCameraStation? bestStation = null;
        double best2 = maxDistanceMeters * maxDistanceMeters;

        foreach (var project in Projects.Where(p => p.Visible))
        {
            if (project.Project.CameraCrs == null) continue;
            foreach (var s in project.Stations)
            {
                double dx = s.X - point.X;
                double dy = s.Y - point.Y;
                double d2 = dx * dx + dy * dy;
                if (d2 > best2) continue;
                best2 = d2;
                bestProject = project;
                bestStation = s;
            }
        }

        if (bestProject == null || bestStation == null || bestProject.Project.CameraCrs == null) return null;
        var src = bestStation.Source;
        return new StationEntityData(
            bestProject.Project.AutoSolveFolder, src.ImagePath, src.Id, src.GpsTime, src.Heading,
            bestProject.Project.CameraCrs.Epsg, bestProject.Target.Epsg ?? 0, bestProject.Target.Name);
    }

    public static IReadOnlyList<PanoramaCandidate> FindNearestPanoramas(
        SelectedCadEntitySnapshot selected,
        int maxCount = 6,
        bool visibleProjectsOnly = false)
    {
        if (selected.Points.Count == 0 || maxCount <= 0) return Array.Empty<PanoramaCandidate>();

        IEnumerable<LoadedProject> projects = visibleProjectsOnly ? Projects.Where(p => p.Visible) : Projects;
        var result = new List<PanoramaCandidate>();

        foreach (var project in projects)
        {
            int sourceEpsg = project.Project.CameraCrs?.Epsg ?? 0;
            foreach (var station in project.Stations)
            {
                double distance = Distance2DToGeometry(station.X, station.Y, selected.Points);
                var src = station.Source;
                result.Add(new PanoramaCandidate(
                    project.Id,
                    ProjectName(project.Project.AutoSolveFolder),
                    project.Project.AutoSolveFolder,
                    project.Visible,
                    src.ImagePath,
                    src.Id,
                    src.GpsTime,
                    station.X,
                    station.Y,
                    station.Z,
                    src.Heading,
                    src.Pitch,
                    src.Roll,
                    distance,
                    sourceEpsg,
                    project.Target.Epsg ?? 0,
                    project.Target.Name));
            }
        }

        return result
            .OrderBy(c => c.DistanceMeters)
            .ThenBy(c => c.GpsTime)
            .Take(maxCount)
            .ToArray();
    }

    private static double Distance2DToGeometry(double x, double y, IReadOnlyList<Point3d> points)
    {
        if (points.Count == 0) return double.PositiveInfinity;
        if (points.Count == 1)
        {
            double dx = x - points[0].X;
            double dy = y - points[0].Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        double best2 = double.PositiveInfinity;
        for (int i = 1; i < points.Count; i++)
        {
            Point3d a = points[i - 1];
            Point3d b = points[i];
            double vx = b.X - a.X;
            double vy = b.Y - a.Y;
            double len2 = vx * vx + vy * vy;
            double t = len2 > 1e-18 ? ((x - a.X) * vx + (y - a.Y) * vy) / len2 : 0.0;
            t = Math.Clamp(t, 0.0, 1.0);
            double px = a.X + t * vx;
            double py = a.Y + t * vy;
            double dx = x - px;
            double dy = y - py;
            double d2 = dx * dx + dy * dy;
            if (d2 < best2) best2 = d2;
        }
        return Math.Sqrt(best2);
    }

    private static void EnsureMapVisible()
    {
        _globalVisible = true;
        try { VisibleViewportKeys.Add(CurrentViewportKey()); } catch { }
    }

    private static ProjectOverlayInfo ToInfo(LoadedProject project)
        => new(
            project.Id,
            ProjectName(project.Project.AutoSolveFolder),
            project.Project.AutoSolveFolder,
            project.Stations.Count,
            project.Project.CameraCrs?.Display ?? "-",
            project.Target.Display,
            project.Visible,
            project.ColorIndex);

    private static string ProjectName(string folder)
    {
        try
        {
            string clean = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string leaf = Path.GetFileName(clean);
            if (leaf.Equals("AUTOSOLVE", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(clean);
                string parentName = parent == null ? "" : Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(parentName)) return parentName;
            }
            return string.IsNullOrWhiteSpace(leaf) ? folder : leaf;
        }
        catch { return folder; }
    }

    private static string DistinctCameraCrsDisplay()
    {
        var values = Projects.Select(p => p.Project.CameraCrs?.Display ?? "-").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return values.Length switch { 0 => "-", 1 => values[0], _ => "Birden fazla kaynak CRS" };
    }

    private static string ExtentsDescription(IEnumerable<ProjectCameraStation> source)
    {
        var stations = source as IReadOnlyCollection<ProjectCameraStation> ?? source.ToArray();
        if (stations.Count == 0) return "Kamera istasyonu yok";
        double minX = stations.Min(s => s.X), maxX = stations.Max(s => s.X);
        double minY = stations.Min(s => s.Y), maxY = stations.Max(s => s.Y);
        return $"E {minX:0.###} – {maxX:0.###} | N {minY:0.###} – {maxY:0.###}";
    }

    private static void AddTransient(TransientManager manager, Entity entity, IntegerCollection viewports)
    {
        bool added = false;
        try
        {
            added = manager.AddTransient(entity, TransientDrawingMode.DirectShortTerm, _subDrawingMode, viewports);
            if (added) Drawables.Add(entity);
        }
        finally { if (!added) entity.Dispose(); }
    }

    private static void EraseCurrent(Document? doc)
    {
        if (Drawables.Count == 0)
        {
            _activeTransientViewports = null;
            return;
        }

        var manager = TransientManager.CurrentTransientManager;
        var viewports = _activeTransientViewports ?? new IntegerCollection();
        foreach (var entity in Drawables)
        {
            try { manager.EraseTransient(entity, viewports); }
            catch { }
            finally { entity.Dispose(); }
        }
        Drawables.Clear();
        _activeTransientViewports = null;
        try { doc?.Editor.UpdateScreen(); } catch { }
    }

    private static Matrix3d WorldToDisplay(ViewTableRecord view)
    {
        var matrix = Matrix3d.PlaneToWorld(view.ViewDirection);
        matrix = Matrix3d.Displacement(view.Target - Point3d.Origin) * matrix;
        matrix = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) * matrix;
        return matrix.Inverse();
    }

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private static string NormalizeFolder(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
    }

    private static string NormalizeDefinition(string value)
        => new string((value ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static string CurrentViewportKey()
    {
        string layout = Convert.ToString(BcadApplication.GetSystemVariable("CTAB")) ?? "?";
        int cvport = Convert.ToInt32(BcadApplication.GetSystemVariable("CVPORT"));
        return $"{layout}|{cvport}";
    }

    private static int ParseViewportNumber(string key)
    {
        int p = key.LastIndexOf('|');
        return p >= 0 && int.TryParse(key[(p + 1)..], out int v) ? v : -1;
    }
}
