using System.Globalization;
using System.Text;

namespace BricsCadHag;

/// <summary>
/// v0.4.5 keeps successful-cell Ground/HAG calculations unchanged, adds a reported MinZ fallback for stalled unresolved cells, and retains the shortened
/// the generated folder/file names after a successful, audited run.
/// </summary>
public static class HagEngine044
{
    public static HagResult Process(
        HagOptions options,
        IProgress<HagProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Run the proven v0.4.3 pipeline first. Renaming happens only after all
        // bucket/header/re-read validations have succeeded.
        HagResult old = HagEngine043.Process(options, progress, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        progress?.Report(new HagProgress(100, "Çıktı klasörü ve dosyaları kısa ad formatına dönüştürülüyor..."));

        string source = Path.GetFullPath(options.SourceFile);
        string sourceDir = Path.GetDirectoryName(source) ?? Environment.CurrentDirectory;
        string jobName = GetJobName(Path.GetFileNameWithoutExtension(source));
        string dateTime = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string stem = jobName + "_" + dateTime;
        string newDir = Path.Combine(sourceDir, stem);

        // Same-second rerun safety without returning to long GUID-based names.
        if (Directory.Exists(newDir))
        {
            int suffix = 2;
            string candidate;
            do
            {
                candidate = Path.Combine(sourceDir, stem + "_" + suffix.ToString(CultureInfo.InvariantCulture));
                suffix++;
            } while (Directory.Exists(candidate));
            newDir = candidate;
            stem = Path.GetFileName(newDir);
        }

        Directory.CreateDirectory(newDir);

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string newGround = MoveKnown(old.GroundGridFile, newDir, stem + "_GROUND.asc", map);
        string newCache = MoveKnown(old.HagCacheFile, newDir, stem + "_HAG.bin", map);
        string newNegative = MoveKnown(old.NegativeFile, newDir, stem + "_NEGATIVE.las", map);
        string new0030 = MoveKnown(old.Hag000030, newDir, stem + "_000_030.las", map);
        string new0310 = MoveKnown(old.Hag030100, newDir, stem + "_030_100.las", map);
        string new1020 = MoveKnown(old.Hag100200, newDir, stem + "_100_200.las", map);
        string new20p = MoveKnown(old.Hag200Plus, newDir, stem + "_200_PLUS.las", map);
        string newReport = MoveKnown(old.ReportFile, newDir, stem + "_RAPOR.txt", map);

        // Diagnostics CSV is not a HagResult property, so locate it in the successful old output folder.
        string? oldDiagnostics = Directory
            .EnumerateFiles(old.OutputFolder, "*GROUND_CELL_DIAGNOSTICS.csv", SearchOption.TopDirectoryOnly)
            .FirstOrDefault();
        if (oldDiagnostics is not null)
            MoveKnown(oldDiagnostics, newDir, stem + "_HUCRE.csv", map);

        // Preserve any future/unknown side product rather than deleting it.
        foreach (string remaining in Directory.EnumerateFiles(old.OutputFolder, "*", SearchOption.TopDirectoryOnly).ToArray())
        {
            string target = Path.Combine(newDir, ShortUnknownName(stem, remaining));
            target = EnsureUnique(target);
            map[remaining] = target;
            File.Move(remaining, target);
        }

        // Update absolute path references embedded in the report after renaming.
        if (File.Exists(newReport))
        {
            string text = File.ReadAllText(newReport, Encoding.UTF8);
            foreach (var pair in map.OrderByDescending(p => p.Key.Length))
                text = text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
            text = text.Replace(old.OutputFolder, newDir, StringComparison.OrdinalIgnoreCase);
            File.WriteAllText(newReport, text, new UTF8Encoding(false));
        }

        try
        {
            if (Directory.Exists(old.OutputFolder) && !Directory.EnumerateFileSystemEntries(old.OutputFolder).Any())
                Directory.Delete(old.OutputFolder);
        }
        catch
        {
            // Naming is cosmetic. Do not invalidate a successfully audited HAG run
            // only because an empty old directory is temporarily locked by another process.
        }

        progress?.Report(new HagProgress(100, $"v0.4.5 tamamlandı: {stem}"));

        return old with
        {
            OutputFolder = newDir,
            GroundGridFile = newGround,
            HagCacheFile = newCache,
            NegativeFile = newNegative,
            Hag000030 = new0030,
            Hag030100 = new0310,
            Hag100200 = new1020,
            Hag200Plus = new20p,
            ReportFile = newReport
        };
    }

    private static string GetJobName(string sourceBaseName)
    {
        string normalized = sourceBaseName.Trim();
        if (normalized.Length == 0) return "is";

        int cut = normalized.IndexOfAny(new[] { '_', ' ', '\t' });
        string first = cut > 0 ? normalized[..cut] : normalized;

        foreach (char invalid in Path.GetInvalidFileNameChars())
            first = first.Replace(invalid, '-');

        first = first.Trim(' ', '.', '-', '_');
        return first.Length == 0 ? "is" : first;
    }

    private static string MoveKnown(string source, string newDir, string newFileName, IDictionary<string, string> map)
    {
        string target = Path.Combine(newDir, newFileName);
        target = EnsureUnique(target);
        map[source] = target;
        File.Move(source, target);
        return target;
    }

    private static string EnsureUnique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        int i = 2;
        string candidate;
        do
        {
            candidate = Path.Combine(dir, name + "_" + i.ToString(CultureInfo.InvariantCulture) + ext);
            i++;
        } while (File.Exists(candidate));
        return candidate;
    }

    private static string ShortUnknownName(string stem, string sourcePath)
    {
        string ext = Path.GetExtension(sourcePath);
        string name = Path.GetFileNameWithoutExtension(sourcePath).ToUpperInvariant();
        string tag = name.Contains("DIAGNOSTIC") ? "HUCRE" :
                     name.Contains("REPORT") ? "RAPOR" :
                     name.Contains("GROUND") ? "GROUND" : "EK";
        return stem + "_" + tag + ext;
    }
}
