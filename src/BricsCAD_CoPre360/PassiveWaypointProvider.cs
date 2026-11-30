namespace BricsCadCoPre360;

internal sealed record PanoramaWaypoint(
    string ImagePath,
    string StationId,
    double X,
    double Y,
    double Z,
    double DistanceMeters);

internal sealed record PanoramaWaypointContext(
    PanoramaCandidate Camera,
    IReadOnlyList<PanoramaWaypoint> Waypoints);

/// <summary>
/// Builds a read-only waypoint context for the normal 360 viewer.
/// The provider deliberately does not mutate the loaded CoPre360 projects and
/// does not navigate between panoramas. It only reuses the already-confirmed
/// working CAD CRS to project nearby stations into the current panorama.
/// </summary>
internal static class PassiveWaypointProvider
{
    private sealed record CachedProject(
        string TargetKey,
        IReadOnlyList<ProjectCameraStation> Stations,
        int SourceEpsg,
        int TargetEpsg,
        string TargetCrsName,
        string ProjectName);

    private static readonly Dictionary<string, CachedProject> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Sync = new();

    public static PanoramaWaypointContext? TryBuild(
        StationEntityData station,
        string currentImagePath,
        int maxCount = 8,
        double maxDistanceMeters = 20.0)
    {
        try
        {
            if (maxCount <= 0 || maxDistanceMeters <= 0) return null;
            ProjectCrsInfo? target = TransientOverlayManager.WorkingTarget;
            if (target == null) return null;

            CachedProject cached = GetOrBuild(station.AutoSolveFolder, target);
            ProjectCameraStation? current = FindCurrent(cached.Stations, currentImagePath);
            if (current == null) return null;

            CameraStation src = current.Source;
            var camera = new PanoramaCandidate(
                Guid.Empty,
                cached.ProjectName,
                station.AutoSolveFolder,
                true,
                src.ImagePath,
                src.Id,
                src.GpsTime,
                current.X,
                current.Y,
                current.Z,
                src.Heading,
                src.Pitch,
                src.Roll,
                0.0,
                cached.SourceEpsg,
                cached.TargetEpsg,
                cached.TargetCrsName);

            var waypoints = cached.Stations
                .Where(s => !SameImage(s.Source.ImagePath, src.ImagePath))
                .Select(s => new
                {
                    Station = s,
                    Distance = Distance2D(current.X, current.Y, s.X, s.Y)
                })
                .Where(x => x.Distance > 0.05 && x.Distance <= maxDistanceMeters)
                .OrderBy(x => x.Distance)
                .ThenBy(x => Math.Abs(x.Station.Source.GpsTime - src.GpsTime))
                .Take(maxCount)
                .Select(x => new PanoramaWaypoint(
                    x.Station.Source.ImagePath,
                    x.Station.Source.Id,
                    x.Station.X,
                    x.Station.Y,
                    x.Station.Z,
                    x.Distance))
                .ToArray();

            return new PanoramaWaypointContext(camera, waypoints);
        }
        catch
        {
            // Passive test layer must never break the existing v0.7.2 viewer.
            return null;
        }
    }

    public static void ClearCache()
    {
        lock (Sync) Cache.Clear();
    }

    private static CachedProject GetOrBuild(string autoSolveFolder, ProjectCrsInfo target)
    {
        string folderKey = NormalizeFolder(autoSolveFolder);
        string targetKey = TargetKey(target);
        string key = folderKey + "|" + targetKey;

        lock (Sync)
        {
            if (Cache.TryGetValue(key, out CachedProject? cached)) return cached;
        }

        CoPreProject project = CoPreReader.Read(autoSolveFolder);
        if (project.CameraCrs == null)
            throw new InvalidOperationException("Waypoint için kamera CRS bulunamadı.");

        IReadOnlyList<ProjectCameraStation> transformed =
            ProjCrsEngine.TransformStations(project.Stations, project.CameraCrs, target);

        var built = new CachedProject(
            targetKey,
            transformed,
            project.CameraCrs.Epsg,
            target.Epsg ?? 0,
            target.Name,
            ProjectName(autoSolveFolder));

        lock (Sync)
        {
            Cache[key] = built;
            return built;
        }
    }

    private static ProjectCameraStation? FindCurrent(
        IReadOnlyList<ProjectCameraStation> stations,
        string imagePath)
    {
        ProjectCameraStation? exact = stations.FirstOrDefault(s => SameImage(s.Source.ImagePath, imagePath));
        if (exact != null) return exact;

        string file = Path.GetFileName(imagePath);
        return stations.FirstOrDefault(s =>
            string.Equals(Path.GetFileName(s.Source.ImagePath), file, StringComparison.OrdinalIgnoreCase));
    }

    private static bool SameImage(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static double Distance2D(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static string TargetKey(ProjectCrsInfo target)
        => target.Epsg.HasValue
            ? "EPSG:" + target.Epsg.Value
            : new string((target.Definition ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static string NormalizeFolder(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
    }

    private static string ProjectName(string folder)
    {
        try
        {
            string clean = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string leaf = Path.GetFileName(clean);
            if (leaf.Equals("AUTOSOLVE", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(clean);
                string parentName = parent == null
                    ? string.Empty
                    : Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(parentName)) return parentName;
            }
            return string.IsNullOrWhiteSpace(leaf) ? folder : leaf;
        }
        catch { return folder; }
    }
}
