using Bricscad.ApplicationServices;

namespace BricsCadCoPre360;

internal static class WaypointSettings
{
    private const int MinPercent = 20;
    private const int MaxPercent = 200;
    private static int _scalePercent = 100;

    public static int ScalePercent => _scalePercent;
    public static double ScaleFactor => _scalePercent / 100.0;

    public static void SetScalePercent(Document doc, int percent)
    {
        _scalePercent = Math.Clamp(percent, MinPercent, MaxPercent);
        TransientOverlayManager.Refresh(doc);
        PaletteManager.RefreshStatus();
    }
}
