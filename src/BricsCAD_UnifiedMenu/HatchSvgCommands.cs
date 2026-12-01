using System.IO;
using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.HatchSvgCommands))]

namespace BricsCadUnifiedMenu;

public sealed class HatchSvgCommands
{
    [CommandMethod("HATCHSVGOLUSTUR")]
    public void Export()
    {
        var document = BcadApplication.DocumentManager.MdiActiveDocument;
        if (document == null) return;
        var options = new PromptSelectionOptions { MessageForAdding = "\nSVG karosu oluşturulacak hatch nesnelerini seçin: " };
        var selection = document.Editor.GetSelection(options,
            new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "HATCH") }));
        if (selection.Status != PromptStatus.OK || selection.Value == null) return;
        using var dialog = new WinForms.FolderBrowserDialog
        {
            Description = "Hatch SVG dosyalarının kaydedileceği klasörü seçin.",
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog() != WinForms.DialogResult.OK) return;
        var issues = new List<string>();
        var warnings = new List<string>();
        int written = 0;
        try
        {
            using (document.LockDocument())
            {
                var selected = new List<(ObjectId Id, string Layer, string Handle)>();
                using (var read = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject item in selection.Value)
                    {
                        if (item == null) continue;
                        var hatch = (Hatch)read.GetObject(item.ObjectId, OpenMode.ForRead);
                        selected.Add((item.ObjectId, hatch.Layer, hatch.Handle.ToString()));
                    }
                    read.Commit();
                }
                foreach (var item in selected)
                {
                    string label = $"{item.Layer} [{item.Handle}]";
                    string temporary = Path.Combine(dialog.SelectedPath, ".hatch-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        if (!BlockExportFileNames.IsValidBlockName(item.Layer))
                            throw new InvalidOperationException("Layer adı Windows dosya adı olarak kullanılamıyor.");
                        var tileWarnings = HatchSvgTileWriter.Write(document.Database, item.Id, temporary);
                        string destination = BlockSvgFileNames.MoveWithoutOverwrite(temporary, dialog.SelectedPath, item.Layer);
                        foreach (string warning in tileWarnings) warnings.Add($"{label} → {Path.GetFileName(destination)}: {warning}");
                        document.Editor.WriteMessage($"\nHatch SVG kaydedildi: {destination}");
                        written++;
                    }
                    catch (System.Exception ex) { issues.Add($"{label}: {ex.Message}"); }
                    finally
                    {
                        try { if (File.Exists(temporary)) File.Delete(temporary); }
                        catch (System.Exception ex) { issues.Add($"{label}: geçici dosya silinemedi: {ex.Message}"); }
                    }
                }
            }
            string summary = $"{written} hatch SVG karosu kaydedildi.";
            if (warnings.Count > 0) summary += "\n\nYaklaşık gösterimler:\n" + string.Join("\n", warnings);
            if (issues.Count > 0) summary += "\n\nDönüştürülemeyenler:\n" + string.Join("\n", issues);
            document.Editor.WriteMessage("\n" + summary);
            WinForms.MessageBox.Show(summary, "Hatch SVG Oluştur", WinForms.MessageBoxButtons.OK,
                warnings.Count == 0 && issues.Count == 0 ? WinForms.MessageBoxIcon.Information : WinForms.MessageBoxIcon.Warning);
        }
        catch (System.Exception ex)
        {
            document.Editor.WriteMessage("\nHatch SVG oluşturma hatası: " + ex.Message);
            WinForms.MessageBox.Show(ex.Message, "Hatch SVG Oluştur", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }
}
