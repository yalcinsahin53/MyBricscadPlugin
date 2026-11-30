using System.IO;

namespace BricsCadUnifiedMenu;

internal static class BlockSvgFileNames
{
    public static string MoveWithoutOverwrite(string temporaryPath, string folder, string name)
    {
        for (int number = 0; ; number = checked(number + 1))
        {
            string path = Path.Combine(folder, number == 0 ? name + ".svg" : $"{name}_{number}.svg");
            try { File.Move(temporaryPath, path); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
    }
}
