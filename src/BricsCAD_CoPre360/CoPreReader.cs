using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace BricsCadCoPre360;

internal static class CoPreReader
{
    public static CoPreProject Read(string selectedFolder)
    {
        if (!Directory.Exists(selectedFolder))
            throw new DirectoryNotFoundException(selectedFolder);

        string autoSolveFolder = ResolveAutoSolveRoot(selectedFolder);
        var channels = DiscoverChannels(autoSolveFolder);
        if (channels.Count == 0)
        {
            throw new InvalidOperationException(
                "CoPre kamera klasörleri bulunamadı.\n\n" +
                $"Seçilen klasör: {selectedFolder}\n" +
                $"Çözümlenen kök: {autoSolveFolder}\n\n" +
                "Eklenti Camera0, Camera1, Camera2... biçimindeki klasörleri aradı. " +
                "AUTOSOLVE klasörünü, process sonrası oluşturulan proje klasörünü (ör. CHC_20260914102735) veya Camera*/Scanner* alt klasörlerinden birini seçebilirsiniz."
            );
        }

        var pano = channels
            .OrderByDescending(c => c.IsPanorama)
            .ThenByDescending(c => c.ImageWidth > 0 && c.ImageHeight > 0 ? (double)c.ImageWidth / c.ImageHeight : 0)
            .ThenByDescending(c => c.ImageCount)
            .First();

        if (!pano.IsPanorama)
            throw new InvalidOperationException("SynPanoCam veya 2:1 equirectangular panorama kanalı otomatik tespit edilemedi.");

        var db = Directory.GetFiles(pano.Folder, "*.db", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (db == null)
            throw new FileNotFoundException($"{pano.Name} klasöründe pose veritabanı (*.db) bulunamadı.");

        var rows = ReadViewNodes(db);
        if (rows.Count == 0)
            throw new InvalidOperationException("Camera veritabanındaki ViewNodes tablosunda kayıt bulunamadı.");

        var images = EnumerateImageTimes(pano.ImageFolder);
        if (images.Count == 0)
            throw new InvalidOperationException($"{pano.Name} için JPG panorama bulunamadı (aranan klasör: {pano.ImageFolder}).");

        var stations = MatchImages(rows, images);
        if (stations.Count == 0)
            throw new InvalidOperationException("Camera pose kayıtları ile JPG dosyaları timestamp üzerinden eşleştirilemedi.");

        // v0.2: kamera pose CRS'si ile proje CRS'si ayrı tespit edilir.
        var cameraCrs = CrsDetector.Detect(stations);
        var projectCrs = ProjCrsEngine.DetectProjectCrs(autoSolveFolder, stations);
        TransformationCheck? check = null;
        if (cameraCrs != null && projectCrs != null)
        {
            try { check = ProjCrsEngine.ValidateTransform(stations, cameraCrs, projectCrs); }
            catch { }
        }

        var summary =
            $"AUTOSOLVE: {autoSolveFolder}\n" +
            $"Panorama: {pano.Name} | type={pano.CameraType} | JPG={pano.ImageCount} | " +
            $"Pose={Path.GetFileName(db)} | ViewNodes={rows.Count:N0} | eşleşen panorama={stations.Count:N0}";

        return new CoPreProject(autoSolveFolder, pano, db, stations, cameraCrs, projectCrs, check, summary);
    }

    private static string ResolveAutoSolveRoot(string selectedFolder)
    {
        string selected = Path.GetFullPath(selectedFolder);
        if (HasCameraChildren(selected)) return selected;

        var parent = Directory.GetParent(selected);
        if (parent != null && HasCameraChildren(parent.FullName))
            return parent.FullName;

        var cursor = parent;
        for (int up = 0; cursor != null && up < 5; up++, cursor = cursor.Parent)
        {
            if (HasCameraChildren(cursor.FullName)) return cursor.FullName;
            var auto = SafeGetDirectories(cursor.FullName)
                .FirstOrDefault(d => string.Equals(Path.GetFileName(d), "AUTOSOLVE", StringComparison.OrdinalIgnoreCase));
            if (auto != null && HasCameraChildren(auto)) return auto;
        }

        var q = new Queue<(string Path, int Depth)>();
        q.Enqueue((selected, 0));
        const int maxDepth = 4;
        while (q.Count > 0)
        {
            var (path, depth) = q.Dequeue();
            if (HasCameraChildren(path)) return path;
            if (depth >= maxDepth) continue;

            foreach (var d in SafeGetDirectories(path))
            {
                string name = Path.GetFileName(d);
                if (string.Equals(name, "AUTOSOLVE", StringComparison.OrdinalIgnoreCase) && HasCameraChildren(d))
                    return d;
                q.Enqueue((d, depth + 1));
            }
        }
        return selected;
    }

    private static bool HasCameraChildren(string root) =>
        SafeGetDirectories(root).Any(d => IsCameraFolderName(Path.GetFileName(d)));

    private static IEnumerable<string> SafeGetDirectories(string root)
    {
        try { return Directory.GetDirectories(root); }
        catch { return Array.Empty<string>(); }
    }

    private static bool IsCameraFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return Regex.IsMatch(name, @"^Camera\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static List<CameraChannel> DiscoverChannels(string root)
    {
        string? imgRoot = ResolveRawImageRoot(root);
        var result = new List<CameraChannel>();
        foreach (var dir in SafeGetDirectories(root).Where(d => IsCameraFolderName(Path.GetFileName(d))))
        {
            var name = Path.GetFileName(dir);
            string poseFolder = ResolvePoseFolder(dir);
            string imageFolder = ResolveImageFolder(name, dir, imgRoot);
            var param = Directory.GetFiles(poseFolder, "*Param*.txt", SearchOption.TopDirectoryOnly).FirstOrDefault();
            string cameraType = ReadCameraType(param);
            var jpgs = Directory.GetFiles(imageFolder, "*.jpg", SearchOption.TopDirectoryOnly);
            int w = 0, h = 0;
            if (jpgs.Length > 0)
            {
                try
                {
                    using var img = System.Drawing.Image.FromFile(jpgs[0]);
                    w = img.Width;
                    h = img.Height;
                }
                catch { }
            }

            bool pano = cameraType.Contains("SynPanoCam", StringComparison.OrdinalIgnoreCase) ||
                        (w > 0 && h > 0 && Math.Abs((double)w / h - 2.0) < 0.08);
            result.Add(new CameraChannel(name, poseFolder, imageFolder, param, cameraType, jpgs.Length, w, h, pano));
        }
        return result;
    }

    // CoPre 2.x keeps the pose metadata (db/param/OrbitPos) inside Camera*/Picture while
    // the actual JPG panoramas stay in the raw workspace under TARAMA/IMG/Camera*/JpgFiles.
    private static string ResolvePoseFolder(string cameraDir)
    {
        var picture = Path.Combine(cameraDir, "Picture");
        return Directory.Exists(picture) ? picture : cameraDir;
    }

    private static string ResolveImageFolder(string cameraName, string cameraDir, string? imgRoot)
    {
        if (imgRoot != null)
        {
            var jpg = Path.Combine(imgRoot, cameraName, "JpgFiles");
            if (Directory.Exists(jpg) && Directory.GetFiles(jpg, "*.jpg", SearchOption.TopDirectoryOnly).Length > 0)
                return jpg;
        }
        // Older CoPre layout keeps the JPGs directly inside the Camera* folder.
        return cameraDir;
    }

    private static string? ResolveRawImageRoot(string autoSolveFolder)
    {
        string? cursor = Path.GetFullPath(autoSolveFolder);
        for (int up = 0; cursor != null && up <= 8; up++)
        {
            string? img = FindImgFolder(cursor);
            if (img != null) return img;
            cursor = Directory.GetParent(cursor)?.FullName;
        }
        return null;
    }

    private static string? FindImgFolder(string root)
    {
        var q = new Queue<(string Path, int Depth)>();
        q.Enqueue((root, 0));
        while (q.Count > 0)
        {
            var (path, depth) = q.Dequeue();
            foreach (var dir in SafeGetDirectories(path))
            {
                if (string.Equals(Path.GetFileName(dir), "IMG", StringComparison.OrdinalIgnoreCase))
                    return dir;
            }
            if (depth >= 2) continue;
            foreach (var d in SafeGetDirectories(path)) q.Enqueue((d, depth + 1));
        }
        return null;
    }

    private static string ReadCameraType(string? path)
    {
        if (path == null || !File.Exists(path)) return "Unknown";
        foreach (var line in File.ReadLines(path))
        {
            var m = Regex.Match(line, @"(?i)\btype\s*[=:]\s*([^\s,;]+)");
            if (m.Success) return m.Groups[1].Value.Trim();
            if (line.Contains("SynPanoCam", StringComparison.OrdinalIgnoreCase)) return "SynPanoCam";
        }
        return "Unknown";
    }

    private sealed record RawNode(
        string Id, double GpsTime, double East, double North, double Height,
        double Longitude, double Latitude, double EllipsoidHeight,
        double Heading, double Pitch, double Roll);

    private static List<RawNode> ReadViewNodes(string dbPath)
    {
        var rows = new List<RawNode>();
        var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly }.ToString();
        using var con = new SqliteConnection(cs);
        con.Open();

        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT * FROM ViewNodes ORDER BY GPSTime";
        using var r = cmd.ExecuteReader();

        var ord = Enumerable.Range(0, r.FieldCount)
            .ToDictionary(i => r.GetName(i), i => i, StringComparer.OrdinalIgnoreCase);

        int O(params string[] names)
        {
            foreach (var n in names) if (ord.TryGetValue(n, out var i)) return i;
            return -1;
        }

        int oId = O("ID", "Name");
        int oGps = O("GPSTime", "GpsTime", "Time");
        int oE = O("East", "Easting", "X");
        int oN = O("North", "Northing", "Y");
        int oH = O("Height", "Z");
        int oLon = O("Longitude", "Lon");
        int oLat = O("Latitude", "Lat");
        int oEll = O("H_Ellipsoid", "H_Ell", "EllipsoidHeight");
        int oHead = O("Heading", "Yaw", "Kappa");
        int oPitch = O("Pitch", "Omega");
        int oRoll = O("Roll", "Phi");

        if (oGps < 0 || oLon < 0 || oLat < 0 || oE < 0 || oN < 0)
            throw new InvalidOperationException("ViewNodes içinde GPSTime/Longitude/Latitude/East/North alanları bulunamadı.");

        while (r.Read())
        {
            double D(int i) => i < 0 || r.IsDBNull(i) ? 0 : Convert.ToDouble(r.GetValue(i), CultureInfo.InvariantCulture);
            string S(int i) => i < 0 || r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "";
            rows.Add(new RawNode(
                S(oId), D(oGps), D(oE), D(oN), D(oH), D(oLon), D(oLat), D(oEll),
                D(oHead), D(oPitch), D(oRoll)));
        }
        return rows;
    }

    private static List<(double Time, string Path)> EnumerateImageTimes(string folder)
    {
        var list = new List<(double, string)>();
        foreach (var path in Directory.GetFiles(folder, "*.jpg", SearchOption.TopDirectoryOnly))
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            if (double.TryParse(stem, NumberStyles.Float, CultureInfo.InvariantCulture, out var t))
                list.Add((t, path));
        }
        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return list;
    }

    private static List<CameraStation> MatchImages(List<RawNode> nodes, List<(double Time, string Path)> images)
    {
        var result = new List<CameraStation>(Math.Min(nodes.Count, images.Count));
        var times = images.Select(x => x.Time).ToArray();

        foreach (var n in nodes)
        {
            int idx = Array.BinarySearch(times, n.GpsTime);
            if (idx < 0) idx = ~idx;
            int best = -1;
            double bestDt = double.MaxValue;
            for (int j = Math.Max(0, idx - 2); j <= Math.Min(images.Count - 1, idx + 2); j++)
            {
                double dt = Math.Abs(images[j].Time - n.GpsTime);
                if (dt < bestDt) { bestDt = dt; best = j; }
            }
            if (best < 0 || bestDt > 0.25) continue;

            var img = images[best];
            string id = string.IsNullOrWhiteSpace(n.Id) ? Path.GetFileNameWithoutExtension(img.Path) : n.Id;
            result.Add(new CameraStation(
                id, n.GpsTime, n.East, n.North, n.Height,
                n.Longitude, n.Latitude, n.EllipsoidHeight,
                n.Heading, n.Pitch, n.Roll, img.Path));
        }
        return result;
    }
}
