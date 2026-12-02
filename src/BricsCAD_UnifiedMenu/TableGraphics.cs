using System.IO;
using System.Reflection;
using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal sealed record TableGraphic(ObjectId Id, string Handle, TableCell Cell,
    double MinX, double MinY, double MaxX, double MaxY);
internal sealed record TableGraphicsScan(IReadOnlyList<TableGraphic> Graphics, BlockSvgTextInventory Inventory,
    IReadOnlyList<string> Warnings);

internal static class TableGraphics
{
    public static TableGraphicsScan Scan(Database db, TableGrid grid)
    {
        var result = new List<TableGraphic>();
        var warnings = new List<string>();
        var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        bool text = false;
        double tol = Math.Max(Math.Max(grid.X[^1] - grid.X[0], grid.Y[0] - grid.Y[^1]) * 1e-6, 1e-8);
        using var tr = db.TransactionManager.StartTransaction();
        var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
        foreach (ObjectId id in space)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || !e.Visible || e is DBText || e is MText || e is Table) continue;
            var layer = (LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead);
            if (layer.IsOff || layer.IsFrozen) continue;
            Extents3d ext;
            try { ext = e.GeometricExtents; }
            catch (Teigha.Runtime.Exception ex)
            {
                if (e is BlockReference b && b.Position.X > grid.X[0] && b.Position.X < grid.X[^1] &&
                    b.Position.Y < grid.Y[0] && b.Position.Y > grid.Y[^1])
                    warnings.Add($"{e.Handle}: görsel sınırları okunamadı: {ex.Message}");
                continue;
            }
            double minX = ext.MinPoint.X, maxX = ext.MaxPoint.X, minY = ext.MinPoint.Y, maxY = ext.MaxPoint.Y;
            double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
            if (cx <= grid.X[0] || cx >= grid.X[^1] || cy >= grid.Y[0] || cy <= grid.Y[^1]) continue;
            var cell = grid.Cells.FirstOrDefault(c => cx > grid.X[c.Column] + tol && cx < grid.X[c.Column + c.ColumnSpan] - tol &&
                cy < grid.Y[c.Row] - tol && cy > grid.Y[c.Row + c.RowSpan] + tol);
            if (cell == null) continue;
            bool inside = minX > grid.X[cell.Column] + tol && maxX < grid.X[cell.Column + cell.ColumnSpan] - tol &&
                minY > grid.Y[cell.Row + cell.RowSpan] + tol && maxY < grid.Y[cell.Row] - tol;
            if (!inside)
            {
                if (e is not Line && e is not Polyline)
                    warnings.Add($"{e.Handle}: görsel hücre sınırına temas ediyor veya sınırı aşıyor.");
                continue;
            }
            if (maxX - minX <= tol || maxY - minY <= tol)
            {
                warnings.Add($"{e.Handle}: sıfır genişlikli veya yükseklikli görsel aktarılamadı.");
                continue;
            }
            if (e is BlockReference block)
            {
                try
                {
                    var inventory = BlockSvgTextInspector.Inspect(tr, block.BlockTableRecord);
                    text |= inventory.HasText;
                    foreach (string tag in inventory.AttributeTags) tags.Add(tag);
                    foreach (ObjectId attr in block.AttributeCollection)
                        if (tr.GetObject(attr, OpenMode.ForRead) is AttributeReference a && a.Visible && !a.Invisible) tags.Add(a.Tag);
                }
                catch (System.Exception ex) { warnings.Add($"{e.Handle}: blok metinleri incelenemedi: {ex.Message}"); }
            }
            result.Add(new TableGraphic(id, e.Handle.ToString(), cell, minX, minY, maxX, maxY));
        }
        tr.Commit();
        return new TableGraphicsScan(result, new BlockSvgTextInventory(text, tags.ToArray()), warnings);
    }

    public static IReadOnlyList<TableImage> Convert(Database source, IReadOnlyList<TableGraphic> graphics,
        BlockSvgTextOptions options, List<string> warnings)
    {
        TableImageDependencies.Install();
        var images = new List<TableImage>();
        foreach (var graphic in graphics)
        {
            string path = Path.Combine(Path.GetTempPath(), "cad-table-svg-" + Guid.NewGuid().ToString("N") + ".svg");
            try
            {
                using var scratch = new Database(true, true) { Insunits = source.Insunits };
                ObjectId modelId;
                using (var tr = scratch.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)tr.GetObject(scratch.BlockTableId, OpenMode.ForRead);
                    modelId = table[BlockTableRecord.ModelSpace];
                    tr.Commit();
                }

                var mapping = new IdMapping();
                source.WblockCloneObjects(new ObjectIdCollection { graphic.Id }, modelId, mapping, DuplicateRecordCloning.Ignore, false);
                if (!mapping[graphic.Id].IsCloned || mapping[graphic.Id].Value.IsNull)
                    throw new InvalidOperationException("Görsel geçici çizime kopyalanamadı.");
                using var read = scratch.TransactionManager.StartTransaction();
                var notes = BlockSvgWriter.Write(scratch, read, modelId, path, options);
                read.Commit();
                var (png, aspect) = TableExcelImages.Preview(path);
                images.Add(new TableImage(graphic.Cell, graphic.MinX, graphic.MinY, graphic.MaxX, graphic.MaxY,
                    graphic.Handle, File.ReadAllBytes(path), png, aspect));
                foreach (string note in notes) warnings.Add($"{graphic.Handle}: {note}");
            }
            catch (System.Exception ex) { warnings.Add($"{graphic.Handle}: görsel aktarılamadı: {ex.Message}"); }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch (IOException ex) { warnings.Add($"{graphic.Handle}: geçici SVG silinemedi: {ex.Message}"); }
                catch (UnauthorizedAccessException ex) { warnings.Add($"{graphic.Handle}: geçici SVG silinemedi: {ex.Message}"); }
            }
        }
        return images;
    }
}

internal static class TableImageDependencies
{
    private static readonly object Gate = new();
    private static bool installed;
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "Svg.Skia", "Svg.Custom", "Svg.Model", "Svg.Animation", "Svg.SceneGraph",
        "SkiaSharp", "ShimSkiaSharp", "HarfBuzzSharp", "ExCSS"
    };

    public static void Install()
    {
        lock (Gate)
        {
            if (installed) return;
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            installed = true;
        }
    }

    private static Assembly? Resolve(object? sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name);
        if (name.Name == null || !Names.Contains(name.Name)) return null;
        string folder = Path.GetDirectoryName(typeof(TableImageDependencies).Assembly.Location)
            ?? throw new InvalidOperationException("Görsel bileşen klasörü belirlenemedi.");
        string path = Path.Combine(folder, name.Name + ".dll");
        if (!File.Exists(path)) return null;
        return Assembly.LoadFrom(path);
    }
}
