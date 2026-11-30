using Bricscad.EditorInput;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinForms = System.Windows.Forms;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.BlockCenterCommands))]

namespace BricsCadUnifiedMenu;

public sealed class BlockCenterCommands
{
    [CommandMethod("BLOKMERKEZDUZENLE")]
    public void AdjustCenters()
    {
        var document = BcadApplication.DocumentManager.MdiActiveDocument;
        if (document == null) return;
        var options = new PromptSelectionOptions
        {
            MessageForAdding = "\nMerkezi düzenlenecek blokları seçin, sağ tıklayın veya Enter'a basın: "
        };
        var selection = document.Editor.GetSelection(options,
            new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") }));
        if (selection.Status != PromptStatus.OK || selection.Value == null) return;

        var mode = WinForms.MessageBox.Show(
            "Hangi blokların merkezi düzenlensin?\n\n" +
            "Evet: Yalnız merkezi geometri sınır kutusunun dışında olanlar.\n" +
            "Hayır: Seçilen tüm uygun bloklar.\n" +
            "İptal: İşlemi sonlandır.\n\n" +
            "Seçilen blok tanımının çizimdeki tüm kullanımları güncellenir; geometrinin konumu korunur.",
            "Blok Merkezi Düzenle", WinForms.MessageBoxButtons.YesNoCancel, WinForms.MessageBoxIcon.Question);
        if (mode == WinForms.DialogResult.Cancel) return;

        var definitions = new Dictionary<ObjectId, string>();
        var errors = new List<string>();
        var changed = new List<string>();
        int unchanged = 0;
        try
        {
            using (document.LockDocument())
            {
                using (var tr = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (SelectedObject item in selection.Value)
                    {
                        if (item == null || tr.GetObject(item.ObjectId, OpenMode.ForRead) is not BlockReference block) continue;
                        ObjectId id = block.IsDynamicBlock ? block.DynamicBlockTableRecord : block.BlockTableRecord;
                        var definition = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                        definitions.TryAdd(id, definition.Name);
                    }
                    tr.Commit();
                }

                foreach (var item in definitions)
                {
                    try
                    {
                        int references = AdjustDefinition(document.Database, item.Key, mode == WinForms.DialogResult.Yes);
                        if (references == 0) unchanged++;
                        else changed.Add($"{item.Value}: merkez düzenlendi ({references} kullanım).");
                    }
                    catch (System.Exception ex)
                    {
                        errors.Add($"{item.Value}: {ex.Message}");
                    }
                }
                document.Editor.Regen();
            }
        }
        catch (System.Exception ex)
        {
            errors.Add("İşlem tamamlanamadı: " + ex.Message);
        }

        string summary = $"Düzenlenen blok tanımı: {changed.Count}\nDeğişiklik gerekmeyen: {unchanged}";
        if (changed.Count > 0) summary += "\n\nDüzenlenen bloklar:\n" + string.Join("\n", changed);
        if (errors.Count > 0) summary += "\n\nDüzenlenemeyen bloklar:\n" + string.Join("\n", errors);
        document.Editor.WriteMessage("\n" + summary);
        WinForms.MessageBox.Show(summary, "Blok Merkezi Düzenle", WinForms.MessageBoxButtons.OK,
            errors.Count == 0 ? WinForms.MessageBoxIcon.Information : WinForms.MessageBoxIcon.Warning);
    }

    private static int AdjustDefinition(Database database, ObjectId definitionId, bool outsideOnly)
    {
        using var tr = database.TransactionManager.StartTransaction();
        var definition = (BlockTableRecord)tr.GetObject(definitionId, OpenMode.ForRead);
        if (definition.IsDynamicBlock || definition.IsAnonymous || definition.IsFromExternalReference || definition.IsFromOverlayReference)
            throw new InvalidOperationException("Dinamik, anonim veya dış referans blokları desteklenmiyor.");
        if (definition.Origin.DistanceTo(Point3d.Origin) > BlockCenterPolicy.Tolerance)
            throw new InvalidOperationException("Sıfırdan farklı tanım başlangıcı olan bloklar güvenlik için atlanıyor.");

        var entityIds = new List<ObjectId>();
        Extents3d? bounds = null;
        foreach (ObjectId id in definition)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity) continue;
            if (entity is AttributeDefinition)
                throw new InvalidOperationException("Öznitelik tanımı içeren bloklar güvenlik için atlanıyor.");
            Extents3d ext = entity.GeometricExtents;
            if (bounds.HasValue)
            {
                var combined = bounds.Value;
                combined.AddExtents(ext);
                bounds = combined;
            }
            else bounds = ext;
            entityIds.Add(id);
        }
        if (!bounds.HasValue) throw new InvalidOperationException("Blokta sınırları hesaplanabilir geometri bulunamadı.");
        var min = bounds.Value.MinPoint;
        var max = bounds.Value.MaxPoint;
        if (!double.IsFinite(min.X) || !double.IsFinite(min.Y) || !double.IsFinite(min.Z) ||
            !double.IsFinite(max.X) || !double.IsFinite(max.Y) || !double.IsFinite(max.Z))
            throw new InvalidOperationException("Blok geometri sınırları geçerli değil.");
        if (!BlockCenterPolicy.ShouldMove(min.X, min.Y, min.Z, max.X, max.Y, max.Z, outsideOnly)) return 0;

        Point3d center = new(min.X + (max.X - min.X) / 2, min.Y + (max.Y - min.Y) / 2, min.Z + (max.Z - min.Z) / 2);
        if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(center.Z))
            throw new InvalidOperationException("Blok merkezi hesaplanamadı.");
        var references = new List<(BlockReference Reference, Point3d NewPosition)>();
        foreach (ObjectId id in definition.GetBlockReferenceIds(true, false))
        {
            var reference = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
            if (reference.IsDynamicBlock || reference is MInsertBlock || reference.AttributeCollection.Count > 0)
                throw new InvalidOperationException("Dinamik, dizi veya öznitelikli blok kullanımı bulundu; tanım değiştirilmedi.");
            references.Add((reference, center.TransformBy(reference.BlockTransform)));
        }
        if (references.Count == 0) throw new InvalidOperationException("Blok kullanımı bulunamadı.");

        Matrix3d translation = Matrix3d.Displacement(Point3d.Origin - center);
        foreach (ObjectId id in entityIds)
            ((Entity)tr.GetObject(id, OpenMode.ForWrite)).TransformBy(translation);
        foreach (var item in references) item.Reference.Position = item.NewPosition;
        tr.Commit();
        return references.Count;
    }
}
