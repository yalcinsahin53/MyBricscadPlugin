using System.Text;
using System.Text.RegularExpressions;
using System.Net;

namespace BricsCadCoPre360;

internal static class E57MetadataReader
{
    public static string LastDiagnostic { get; private set; } = "";

    public static (string File, string Wkt)? FindProjectCrsWkt(params string[] roots)
    {
        var files = DiscoverE57Files(roots);
        var diag = new List<string> { $"E57 aday sayısı: {files.Count}" };

        foreach (var file in files)
        {
            try
            {
                var wkt = ReadCoordinateMetadata(file);
                if (!string.IsNullOrWhiteSpace(wkt))
                {
                    diag.Add($"OK: {file}");
                    LastDiagnostic = string.Join("\n", diag);
                    return (file, wkt);
                }
                diag.Add($"CRS metadata yok: {file}");
            }
            catch (Exception ex)
            {
                diag.Add($"Okunamadı: {file} | {ex.GetType().Name}: {ex.Message}");
            }
        }

        LastDiagnostic = string.Join("\n", diag.Take(12));
        return null;
    }

    private static List<string> DiscoverE57Files(IEnumerable<string> roots)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var searchRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in roots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            string? cur;
            try { cur = Path.GetFullPath(raw); }
            catch { continue; }

            for (int up = 0; cur != null && up <= 4; up++)
            {
                if (Directory.Exists(cur)) searchRoots.Add(cur);
                cur = Directory.GetParent(cur)?.FullName;
            }
        }

        foreach (var root in searchRoots.OrderByDescending(p => p.Length))
        {
            foreach (var f in SafeFiles(root, "*.e57")) result.Add(f);

            // CoPre exports commonly keep Scanner* beside or one level above Camera*.
            foreach (var d in SafeDirectories(root))
            {
                string name = Path.GetFileName(d);
                if (name.StartsWith("Scanner", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("AUTOSOLVE", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var f in SafeFilesRecursive(d, "*.e57", 3)) result.Add(f);
                }
            }
        }

        return result.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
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

    public static string? ReadCoordinateMetadata(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length < 48) return null;

        Span<byte> header = stackalloc byte[48];
        if (fs.Read(header) != 48) return null;
        if (Encoding.ASCII.GetString(header[..8]) != "ASTM-E57") return null;

        ulong xmlPhysicalOffset = BitConverter.ToUInt64(header.Slice(24, 8));
        ulong xmlLogicalLength = BitConverter.ToUInt64(header.Slice(32, 8));
        ulong pageSize = BitConverter.ToUInt64(header.Slice(40, 8));
        if (xmlLogicalLength == 0 || pageSize < 16 || xmlPhysicalOffset >= (ulong)fs.Length) return null;
        if (xmlLogicalLength > 128UL * 1024 * 1024) return null;

        byte[] logical = ReadLogicalBytes(fs, xmlPhysicalOffset, xmlLogicalLength, pageSize);
        string xml = Encoding.UTF8.GetString(logical).TrimEnd('\0', '\u001a');

        // Normal E57 path.
        var m = Regex.Match(xml,
            @"<(?:(?:[A-Za-z_][\w.-]*):)?coordinateMetadata(?:\s[^>]*)?>(.*?)</(?:(?:[A-Za-z_][\w.-]*):)?coordinateMetadata>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (m.Success)
        {
            string value = StripXmlCData(WebUtility.HtmlDecode(m.Groups[1].Value)).Trim();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }

        // Some exporters put WKT elsewhere in the XML. Extract a balanced WKT block.
        string decoded = WebUtility.HtmlDecode(xml);
        foreach (var token in new[] { "PROJCRS[", "PROJCS[", "GEOGCRS[", "GEOGCS[", "COMPOUNDCRS[" })
        {
            int start = decoded.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var block = ExtractBalancedWkt(decoded, start);
            if (!string.IsNullOrWhiteSpace(block)) return block;
        }
        return null;
    }

    private static string StripXmlCData(string s)
    {
        s = s.Trim();
        if (s.StartsWith("<![CDATA[", StringComparison.OrdinalIgnoreCase) && s.EndsWith("]]>", StringComparison.Ordinal))
            return s.Substring(9, s.Length - 12);
        return Regex.Replace(s, "<[^>]+>", "").Trim();
    }

    private static string? ExtractBalancedWkt(string text, int start)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (c == '[') depth++;
            else if (c == ']')
            {
                depth--;
                if (depth == 0) return text.Substring(start, i - start + 1).Trim();
            }
        }
        return null;
    }

    private static byte[] ReadLogicalBytes(FileStream fs, ulong physicalOffset, ulong logicalLength, ulong pageSize)
    {
        const int checksumBytes = 4;
        if (pageSize > int.MaxValue) throw new InvalidDataException("E57 page size is unsupported.");
        int ps = (int)pageSize;
        int dataPerPage = ps - checksumBytes;
        if (dataPerPage <= 0) throw new InvalidDataException("Invalid E57 page size.");

        byte[] result = new byte[(int)logicalLength];
        int written = 0;
        ulong pos = physicalOffset;

        while (written < result.Length)
        {
            int pageOffset = (int)(pos % pageSize);
            if (pageOffset >= dataPerPage)
            {
                pos += (ulong)(ps - pageOffset);
                continue;
            }

            int canRead = Math.Min(dataPerPage - pageOffset, result.Length - written);
            fs.Position = (long)pos;
            int n = fs.Read(result, written, canRead);
            if (n <= 0) throw new EndOfStreamException("E57 XML section ended unexpectedly.");
            written += n;
            pos += (ulong)n;

            if ((int)(pos % pageSize) == dataPerPage)
                pos += checksumBytes;
        }
        return result;
    }
}
