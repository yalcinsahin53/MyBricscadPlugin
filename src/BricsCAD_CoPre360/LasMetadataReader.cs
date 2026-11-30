using System.Text;

namespace BricsCadCoPre360;

/// <summary>
/// Reads the project CRS from the LAS files that CoPre exports under Scanner*/Las.
/// CoPre writes the projection WKT directly into the LASF_Projection VLR (LAStools style),
/// so the plugin does not need an E57 file to resolve the project coordinate system.
/// </summary>
internal static class LasMetadataReader
{
    public static (string File, string Wkt)? FindProjectCrsWkt(params string[] roots)
    {
        var files = DiscoverLasFiles(roots);
        foreach (var file in files)
        {
            try
            {
                var wkt = ReadProjectionWkt(file);
                if (!string.IsNullOrWhiteSpace(wkt))
                    return (file, wkt);
            }
            catch
            {
                // try the next LAS file
            }
        }
        return null;
    }

    private static List<string> DiscoverLasFiles(IEnumerable<string> roots)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var searchRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in roots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            string? cur;
            try { cur = Path.GetFullPath(raw); }
            catch { continue; }

            for (int up = 0; cur != null && up <= 5; up++)
            {
                if (Directory.Exists(cur)) searchRoots.Add(cur);
                cur = Directory.GetParent(cur)?.FullName;
            }
        }

        foreach (var root in searchRoots.OrderByDescending(p => p.Length))
        {
            foreach (var f in SafeFiles(root, "*.las")) result.Add(f);

            foreach (var d in SafeDirectories(root))
            {
                string name = Path.GetFileName(d);
                if (name.StartsWith("Scanner", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("AUTOSOLVE", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var f in SafeFilesRecursive(d, "*.las", 3)) result.Add(f);
                }
            }
        }

        return result.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? ReadProjectionWkt(string lasPath)
    {
        using var fs = new FileStream(lasPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);

        if (fs.Length < 227) return null;
        fs.Position = 0;
        var hdr = br.ReadBytes(227);
        if (Encoding.ASCII.GetString(hdr, 0, 4) != "LASF") return null;

        ushort headerSize = BitConverter.ToUInt16(hdr, 94);
        uint offsetToPoints = BitConverter.ToUInt32(hdr, 96);
        uint numVlrs = BitConverter.ToUInt32(hdr, 100);

        long pos = headerSize;
        for (uint i = 0; i < numVlrs; i++)
        {
            if (pos + 54 > fs.Length) break;
            fs.Position = pos;
            var vh = br.ReadBytes(54);
            string userId = Encoding.ASCII.GetString(vh, 2, 16).TrimEnd('\0').Trim();
            ushort recordId = BitConverter.ToUInt16(vh, 18);
            ushort recordLen = BitConverter.ToUInt16(vh, 20);

            if (string.Equals(userId, "LASF_Projection", StringComparison.OrdinalIgnoreCase) ||
                recordId == 2112)
            {
                fs.Position = pos + 54;
                var data = br.ReadBytes(recordLen);
                string text = Encoding.UTF8.GetString(data).TrimEnd('\0', '\u001a').Trim();
                if (LooksLikeWkt(text)) return text;
            }

            pos = pos + 54 + recordLen;
        }

        return null;
    }

    private static bool LooksLikeWkt(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        foreach (var token in new[] { "PROJCS[", "PROJCRS[", "GEOGCS[", "GEOGCRS[", "COMPOUNDCRS[", "LOCAL_CS[" })
            if (s.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static IEnumerable<string> SafeFiles(string root, string pattern)
    {
        try { return Directory.GetFiles(root, pattern, SearchOption.TopDirectoryOnly); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeDirectories(string root)
    {
        try { return Directory.GetDirectories(root); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFilesRecursive(string root, string pattern, int maxDepth)
    {
        var found = new List<string>();
        var q = new Queue<(string Path, int Depth)>();
        q.Enqueue((root, 0));
        while (q.Count > 0)
        {
            var (p, depth) = q.Dequeue();
            found.AddRange(SafeFiles(p, pattern));
            if (depth >= maxDepth) continue;
            foreach (var d in SafeDirectories(p)) q.Enqueue((d, depth + 1));
        }
        return found;
    }
}
