using BcadApplication = Bricscad.ApplicationServices.Application;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BricsCadHag.Commands))]

namespace BricsCadHag;

public sealed class Commands
{
    [CommandMethod("HAGTOOLS")]
    public void ShowTools()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        doc?.Editor.WriteMessage("\nHAG Tools v0.5.9 Pure LAS açılıyor... Komut: HAGTOOLS");
        using var form = new HagForm044(doc?.Editor);
        form.ShowDialog();
    }

    [CommandMethod("HAGABOUT")]
    public void About()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        doc?.Editor.WriteMessage(
            "\nBricsCAD HAG Tools v0.5.9 Pure LAS | Assembly: BricsCadHagV0461PureLas.dll | " +
            "v0.4.3 Ground/HAG algoritması aynen korunur; çıktı klasör/dosyaları işadı_YYYYMMDD_HHMMSS kısa formatında adlandırılır. " +
            "LAS 1.2/1.3/1.4 otomatik okuma | kullanıcı seçmeli çıktı | PF0-10 | Noise için paketli PDAL runtime. " +
            "Yeni (v0.5.9): Build class 6, PDAL duzlemsellik/kume filtresi ve Low/High Vegetation class 3/5 eklendi. Ana komut: HAGTOOLS"
        );
    }
}
