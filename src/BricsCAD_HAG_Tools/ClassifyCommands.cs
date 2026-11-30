using BcadApplication = Bricscad.ApplicationServices.Application;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BricsCadHag.ClassifyCommands))]

namespace BricsCadHag;

/// <summary>
/// Nokta bulutu sınıflandırma aracı. Mevcut HAG motorunu (GroundGridBuilder + GroundRefiner
/// + HAG formülü) hiç değiştirmeden yeniden kullanır; noktaları parçalamak yerine sınıflandırır.
/// </summary>
public sealed class ClassifyCommands
{
    [CommandMethod("HAGCLASSIFY")]
    public void Classify()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        doc?.Editor.WriteMessage("\nNokta bulutu sınıflandırma aracı açılıyor... Komut: HAGCLASSIFY");
        using var form = new ClassificationForm(doc?.Editor);
        form.ShowDialog();
    }
}
