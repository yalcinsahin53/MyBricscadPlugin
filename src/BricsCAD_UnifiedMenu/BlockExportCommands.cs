using System.IO;
using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.BlockExportCommands))]

namespace BricsCadUnifiedMenu;

public sealed class BlockExportCommands
{
    [CommandMethod("BLOKLARIDISAAKTAR")]
    public void ExportBlocks()
    {
        var document = BcadApplication.DocumentManager.MdiActiveDocument;
        if (document == null) return;

        var options = new PromptSelectionOptions
        {
            MessageForAdding = "\nDWG olarak kaydedilecek blokları seçin ve sağ tıklayın veya Enter'a basın: "
        };
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") });
        var selection = document.Editor.GetSelection(options, filter);
        if (selection.Status != PromptStatus.OK || selection.Value == null) return;

        using var folderDialog = new WinForms.FolderBrowserDialog
        {
            Description = "Blok DWG dosyalarının kaydedileceği klasörü seçin.",
            ShowNewFolderButton = true
        };
        if (folderDialog.ShowDialog() != WinForms.DialogResult.OK) return;

        var issues = new List<string>();
        var definitions = new Dictionary<ObjectId, string>();
        int duplicateCount = 0;
        try
        {
            using (document.LockDocument())
            {
                using (var transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject selected in selection.Value)
                    {
                        if (selected == null) continue;
                        if (transaction.GetObject(selected.ObjectId, OpenMode.ForRead) is not BlockReference block) continue;
                        ObjectId id = block.IsDynamicBlock ? block.DynamicBlockTableRecord : block.BlockTableRecord;
                        var definition = (BlockTableRecord)transaction.GetObject(id, OpenMode.ForRead);
                        string name = definition.Name;
                        if (definition.IsFromExternalReference || definition.IsFromOverlayReference)
                        {
                            issues.Add($"{name}: dış referans blok olarak aktarılamaz.");
                            continue;
                        }
                        if (definition.IsAnonymous || !BlockExportFileNames.IsValidBlockName(name))
                        {
                            issues.Add($"{name}: blok adı Windows dosya adı olarak kullanılamıyor.");
                            continue;
                        }
                        if (!definitions.TryAdd(id, name)) duplicateCount++;
                    }
                    transaction.Commit();
                }

                int exported = 0;
                foreach (var definition in definitions)
                {
                    string temporaryPath = Path.Combine(folderDialog.SelectedPath, ".blok-" + Guid.NewGuid().ToString("N") + ".dwg");
                    try
                    {
                        using (var output = document.Database.Wblock(definition.Key))
                            output.SaveAs(temporaryPath, DwgVersion.Current);

                        string destination = BlockExportFileNames.MoveWithoutOverwrite(
                            temporaryPath, folderDialog.SelectedPath, definition.Value);
                        document.Editor.WriteMessage($"\nBlok kaydedildi: {destination}");
                        exported++;
                    }
                    catch (System.Exception ex)
                    {
                        issues.Add($"{definition.Value}: {ex.Message}");
                    }
                    finally
                    {
                        try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                        catch (System.Exception ex) { issues.Add($"Geçici dosya silinemedi: {temporaryPath}: {ex.Message}"); }
                    }
                }

                string summary = $"{exported} blok tanımı DWG olarak kaydedildi.";
                if (duplicateCount > 0) summary += $"\n{duplicateCount} tekrar eden blok seçimi bir kez işlendi.";
                if (issues.Count > 0) summary += "\n\nAktarılamayan veya kontrol gerektiren işlemler:\n" + string.Join("\n", issues);
                document.Editor.WriteMessage("\n" + summary);
                WinForms.MessageBox.Show(summary, "Blok İşlemleri", WinForms.MessageBoxButtons.OK,
                    issues.Count == 0 ? WinForms.MessageBoxIcon.Information : WinForms.MessageBoxIcon.Warning);
            }
        }
        catch (System.Exception ex)
        {
            document.Editor.WriteMessage($"\nBlok dışa aktarma hatası: {ex.Message}");
            WinForms.MessageBox.Show(ex.Message, "Blok İşlemleri", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }
}
