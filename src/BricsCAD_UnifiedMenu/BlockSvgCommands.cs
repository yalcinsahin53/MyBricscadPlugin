using System.IO;
using Teigha.DatabaseServices;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.BlockSvgCommands))]

namespace BricsCadUnifiedMenu;

public sealed class BlockSvgCommands
{
    [CommandMethod("BLOKSVGOLUSTUR")]
    public void Export()
    {
        var document = BcadApplication.DocumentManager.MdiActiveDocument;
        if (document == null) return;
        using var sourceDialog = new WinForms.FolderBrowserDialog { Description = "DWG dosyalarının bulunduğu klasörü seçin." };
        if (sourceDialog.ShowDialog() != WinForms.DialogResult.OK) return;
        using var outputDialog = new WinForms.FolderBrowserDialog { Description = "SVG dosyalarının kaydedileceği klasörü seçin.", ShowNewFolderButton = true };
        if (outputDialog.ShowDialog() != WinForms.DialogResult.OK) return;

        var issues = new List<string>();
        var warningsList = new List<string>();
        int written = 0;
        try
        {
            string[] files = Directory.GetFiles(sourceDialog.SelectedPath, "*.dwg");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string input in files)
            {
                try
                {
                    using var database = new Database(false, true);
                    database.ReadDwgFile(input, FileOpenMode.OpenForReadAndAllShare, false, "");
                    using var transaction = database.TransactionManager.StartTransaction();
                    var table = (BlockTable)transaction.GetObject(database.BlockTableId, OpenMode.ForRead);
                    var blocks = new List<(ObjectId Id, string Name)>();
                    foreach (ObjectId id in table)
                    {
                        var block = (BlockTableRecord)transaction.GetObject(id, OpenMode.ForRead);
                        if (!block.IsLayout && !block.IsAnonymous && !block.IsFromExternalReference && !block.IsFromOverlayReference)
                            blocks.Add((id, block.Name));
                    }
                    if (blocks.Count == 0)
                        blocks.Add((table[BlockTableRecord.ModelSpace], Path.GetFileNameWithoutExtension(input)));
                    foreach (var block in blocks)
                    {
                        string label = $"{Path.GetFileName(input)} / {block.Name}";
                        string temporary = Path.Combine(outputDialog.SelectedPath, ".svg-" + Guid.NewGuid().ToString("N") + ".tmp");
                        try
                        {
                            if (!BlockExportFileNames.IsValidBlockName(block.Name))
                                throw new InvalidOperationException("Ad Windows dosya adı olarak kullanılamıyor.");
                            var inventory = BlockSvgTextInspector.Inspect(transaction, block.Id);
                            var options = BlockSvgTextOptions.None;
                            if (inventory.HasText || inventory.AttributeTags.Count > 0)
                            {
                                using var dialog = new BlockSvgTextDialog(label, inventory);
                                if (dialog.ShowDialog() != WinForms.DialogResult.OK)
                                {
                                    string cancelled = $"İşlem iptal edildi. Önceden kaydedilen {written} SVG dosyası korunmuştur.";
                                    if (warningsList.Count > 0) cancelled += "\n\nYaklaşık gösterimler:\n" + string.Join("\n", warningsList);
                                    if (issues.Count > 0) cancelled += "\n\nDönüştürülemeyenler:\n" + string.Join("\n", issues);
                                    document.Editor.WriteMessage("\n" + cancelled);
                                    WinForms.MessageBox.Show(cancelled, "SVG Oluştur", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                                    return;
                                }
                                options = dialog.GetOptions();
                            }
                            var warnings = BlockSvgWriter.Write(database, transaction, block.Id, temporary, options);
                            string destination = BlockSvgFileNames.MoveWithoutOverwrite(temporary, outputDialog.SelectedPath, block.Name);
                            foreach (string warning in warnings)
                                warningsList.Add($"{label} → {Path.GetFileName(destination)}: {warning}");
                            document.Editor.WriteMessage($"\nSVG kaydedildi: {destination}");
                            written++;
                        }
                        catch (System.Exception ex) { issues.Add($"{label}: {ex.Message}"); }
                        finally
                        {
                            try { if (File.Exists(temporary)) File.Delete(temporary); }
                            catch (System.Exception ex) { issues.Add($"{label}: geçici dosya silinemedi: {ex.Message}"); }
                        }
                    }
                    transaction.Commit();
                }
                catch (System.Exception ex) { issues.Add($"{Path.GetFileName(input)}: {ex.Message}"); }
            }
            string summary = $"{files.Length} DWG tarandı, {written} SVG kaydedildi.";
            if (written > 0) summary += "\nEğriler yaklaşık çizgilerle gösterilir; çizgi kalınlığı ve nokta simgeleri standartlaştırılır. Çizgi tipi ve saydamlık korunmaz.";
            if (warningsList.Count > 0)
                summary += "\n\nYaklaşık gösterimler (görsel olarak kontrol edin):\n" + string.Join("\n", warningsList);
            if (issues.Count > 0) summary += "\n\nDönüştürülemeyenler:\n" + string.Join("\n", issues);
            document.Editor.WriteMessage("\n" + summary);
            WinForms.MessageBox.Show(summary, "SVG Oluştur", WinForms.MessageBoxButtons.OK,
                issues.Count == 0 && warningsList.Count == 0 ? WinForms.MessageBoxIcon.Information : WinForms.MessageBoxIcon.Warning);
        }
        catch (System.Exception ex)
        {
            document.Editor.WriteMessage($"\nSVG oluşturma hatası: {ex.Message}");
            WinForms.MessageBox.Show(ex.Message, "SVG Oluştur", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Error);
        }
    }
}
