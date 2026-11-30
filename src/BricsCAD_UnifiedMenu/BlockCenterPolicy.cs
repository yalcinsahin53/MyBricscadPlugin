namespace BricsCadUnifiedMenu;

internal static class BlockCenterPolicy
{
    public const double Tolerance = 1e-8;

    public static bool ShouldMove(
        double minX, double minY, double minZ,
        double maxX, double maxY, double maxZ, bool outsideOnly)
    {
        double centerX = minX + (maxX - minX) / 2;
        double centerY = minY + (maxY - minY) / 2;
        double centerZ = minZ + (maxZ - minZ) / 2;
        bool alreadyCentered = Math.Abs(centerX) <= Tolerance &&
            Math.Abs(centerY) <= Tolerance && Math.Abs(centerZ) <= Tolerance;
        if (alreadyCentered) return false;
        return !outsideOnly || minX > Tolerance || maxX < -Tolerance ||
            minY > Tolerance || maxY < -Tolerance ||
            minZ > Tolerance || maxZ < -Tolerance;
    }
}
