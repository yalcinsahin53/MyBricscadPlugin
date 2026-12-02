using System.IO;
using Bricscad.EditorInput;
using Teigha.Geometry;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.TableExcelCommands))]

namespace BricsCadUnifiedMenu;

public sealed class TableExcelCommands
{
    [CommandMethod("TABLOYUEXCELKAYDET")]
    public void Export()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        using var dialog = new WinForms.FolderBrowserDialog { Description = "Excel tablolarının kaydedileceği klasörü seçin.", ShowNewFolderButton = true };
        if (dialog.ShowDialog() != WinForms.DialogResult.OK) return;
        var imageChoice = WinForms.MessageBox.Show("Tablodaki sembol ve görseller de Excel dosyasına eklensin mi?",
            "Tabloyu Excel Kaydet", WinForms.MessageBoxButtons.YesNoCancel, WinForms.MessageBoxIcon.Question);
        if (imageChoice == WinForms.DialogResult.Cancel) return;
        bool includeImages = imageChoice == WinForms.DialogResult.Yes;
        int written = 0;
        int imageCount = 0;
        var issues = new List<string>();
        var imageIssues = new List<string>();
        while (true)
        {
            var first = doc.Editor.GetPoint(new PromptPointOptions("\nTablonun ilk dış köşesini seçin (bitirmek için Enter): ")
            {
                AllowNone = true
            });
            if (first.Status != PromptStatus.OK) break;
            var options = new PromptCornerOptions("\nTablonun karşı dış köşesini seçin: ", first.Value);
            var second = doc.Editor.GetCorner(options);
            if (second.Status != PromptStatus.OK) break;
            string temp = Path.Combine(dialog.SelectedPath, ".tablo-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Matrix3d ucs = doc.Editor.CurrentUserCoordinateSystem;
                Point3d a = first.Value.TransformBy(ucs), b = second.Value.TransformBy(ucs);
                if (!ucs.CoordinateSystem3d.Xaxis.IsEqualTo(Vector3d.XAxis) ||
                    !ucs.CoordinateSystem3d.Yaxis.IsEqualTo(Vector3d.YAxis))
                    throw new InvalidOperationException("Döndürülmüş kullanıcı koordinat sistemi desteklenmiyor; WCS kullanın.");
                TableGrid grid;
                using (doc.LockDocument()) grid = TableCadReader.Read(doc.Database, a, b);
                IReadOnlyList<TableImage> images = Array.Empty<TableImage>();
                var tableWarnings = new List<string>();
                if (includeImages)
                {
                    TableGraphicsScan? scan = null;
                    try { using (doc.LockDocument()) scan = TableGraphics.Scan(doc.Database, grid); }
                    catch (System.Exception ex) { tableWarnings.Add($"Görseller taranamadı: {ex.Message}"); }
                    if (scan != null)
                    {
                        tableWarnings.AddRange(scan.Warnings);
                        var textOptions = BlockSvgTextOptions.None;
                        if (scan.Inventory.HasText || scan.Inventory.AttributeTags.Count > 0)
                        {
                            using var select = new BlockSvgTextDialog("Tablodaki bloklar", scan.Inventory, true);
                            if (select.ShowDialog() != WinForms.DialogResult.OK)
                            {
                                doc.Editor.WriteMessage("\nGörsel tercihi iptal edildi; bu tablo kaydedilmedi.");
                                continue;
                            }
                            textOptions = select.GetOptions();
                        }
                        using (doc.LockDocument()) images = TableGraphics.Convert(doc.Database, scan.Graphics, textOptions, tableWarnings);
                    }
                }
                string title = grid.Cells.OrderBy(c => c.Row).ThenBy(c => c.Column)
                    .Select(c => c.Text.Split('\n')[0].Trim()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "Tablo";
                foreach (char invalid in Path.GetInvalidFileNameChars()) title = title.Replace(invalid, '_');
                title = title.Trim().TrimEnd('.');
                if (title.Length > 100) title = title[..100].TrimEnd(' ', '.');
                if (!BlockExportFileNames.IsValidBlockName(title)) title = "Tablo";
                TableExcelWriter.Write(grid, temp);
                if (includeImages && images.Count > 0)
                {
                    try { TableExcelImages.Add(temp, grid, images); }
                    catch (System.Exception ex)
                    {
                        tableWarnings.Add($"Görseller Excel dosyasına eklenemedi; yalnızca metin kaydedildi: {ex.Message}");
                        File.Delete(temp);
                        TableExcelWriter.Write(grid, temp);
                        images = Array.Empty<TableImage>();
                    }
                }
                string destination = MoveWithoutOverwrite(temp, dialog.SelectedPath, title);
                doc.Editor.WriteMessage($"\nExcel tablosu kaydedildi: {destination}");
                written++;
                imageCount += images.Count;
                foreach (string warning in tableWarnings) imageIssues.Add($"{Path.GetFileName(destination)}: {warning}");
            }
            catch (System.Exception ex)
            {
                string issue = $"Tablo {written + issues.Count + 1}: {ex.Message}";
                issues.Add(issue);
                doc.Editor.WriteMessage("\n" + issue);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (System.Exception ex) { issues.Add($"Geçici dosya silinemedi: {ex.Message}"); }
            }
        }
        string summary = $"{written} tablo Excel dosyası olarak kaydedildi. " +
            (includeImages ? $"{imageCount} görsel eklendi." : "Semboller ve görseller aktarılmadı.");
        if (issues.Count > 0) summary += "\n\nAktarılamayan tablolar:\n" + string.Join("\n", issues);
        if (imageIssues.Count > 0) summary += "\n\nGörsel uyarıları:\n" + string.Join("\n", imageIssues);
        doc.Editor.WriteMessage("\n" + summary);
        WinForms.MessageBox.Show(summary, "Tabloyu Excel Kaydet", WinForms.MessageBoxButtons.OK,
            issues.Count == 0 && imageIssues.Count == 0 ? WinForms.MessageBoxIcon.Information : WinForms.MessageBoxIcon.Warning);
    }

    private static string MoveWithoutOverwrite(string temporary, string folder, string name)
    {
        for (int n = 0; ; n = checked(n + 1))
        {
            string path = Path.Combine(folder, n == 0 ? name + ".xlsx" : $"{name}_{n}.xlsx");
            try { File.Move(temporary, path); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
    }
}
