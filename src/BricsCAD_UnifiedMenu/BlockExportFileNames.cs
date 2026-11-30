using System.IO;

namespace BricsCadUnifiedMenu;

internal static class BlockExportFileNames
{
    public static bool IsValidBlockName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
            name.EndsWith(' ') || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        string firstPart = name.Split('.')[0].TrimEnd(' ');
        string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
            "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³" };
        return !reserved.Contains(firstPart, StringComparer.OrdinalIgnoreCase);
    }

    public static string Candidate(string folder, string name, int number) =>
        Path.Combine(folder, number == 0 ? name + ".dwg" : $"{name}_{number}.dwg");

    public static string MoveWithoutOverwrite(string temporaryPath, string folder, string name)
    {
        int number = 0;
        while (true)
        {
            string destination = Candidate(folder, name, number);
            try
            {
                File.Move(temporaryPath, destination);
                return destination;
            }
            catch (IOException) when (File.Exists(destination))
            {
                number = checked(number + 1);
            }
        }
    }
}
