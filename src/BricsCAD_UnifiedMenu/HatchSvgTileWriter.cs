using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class HatchSvgTileWriter
{
    public static IReadOnlyList<string> Write(Database source, ObjectId hatchId, string path)
    {
        Extents3d bounds;
        bool gradient, solid, approximate = false;
        Teigha.Colors.Color sourceColor, layerColor;
        BlockSvgWriter.GradientFill? originalGradient = null;
        using (var read = source.TransactionManager.StartTransaction())
        {
            var hatch = (Hatch)read.GetObject(hatchId, OpenMode.ForRead);
            if (!hatch.Normal.IsEqualTo(Vector3d.ZAxis))
                throw new InvalidOperationException("XY düzlemine paralel olmayan hatch desteklenmiyor.");
            gradient = hatch.IsGradient;
            solid = !gradient && string.Equals(hatch.PatternName, "SOLID", StringComparison.OrdinalIgnoreCase);
            if (gradient) originalGradient = BlockSvgWriter.ReadGradient(hatch, Matrix3d.Identity);
            var layer = (LayerTableRecord)read.GetObject(hatch.LayerId, OpenMode.ForRead);
            layerColor = layer.Color;
            sourceColor = hatch.Color.IsByLayer ? layerColor : hatch.Color;
            var ext = hatch.GeometricExtents;
            double width = ext.MaxPoint.X - ext.MinPoint.X, height = ext.MaxPoint.Y - ext.MinPoint.Y;
            if (!gradient && !solid)
            {
                var period = HatchTilePeriod.Find(hatch);
                width = period.Width;
                height = period.Height;
                approximate = period.Approximate;
            }
            if (solid) width = height = 1;
            if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 1e-12 || height <= 1e-12)
                throw new InvalidOperationException("Hatch karosu boyutları geçersiz.");
            bounds = new Extents3d(ext.MinPoint, new Point3d(ext.MinPoint.X + width, ext.MinPoint.Y + height, ext.MinPoint.Z));
            read.Commit();
        }

        using var scratch = new Database(true, true) { Insunits = source.Insunits };
        ObjectId modelId;
        using (var read = scratch.TransactionManager.StartTransaction())
        {
            var table = (BlockTable)read.GetObject(scratch.BlockTableId, OpenMode.ForRead);
            modelId = table[BlockTableRecord.ModelSpace];
            read.Commit();
        }
        var mapping = new IdMapping();
        source.WblockCloneObjects(new ObjectIdCollection { hatchId }, modelId, mapping, DuplicateRecordCloning.Ignore, false);
        var pair = mapping[hatchId];
        if (!pair.IsCloned || pair.Value.IsNull)
            throw new InvalidOperationException("Hatch geçici çizime kopyalanamadı.");
        using (var edit = scratch.TransactionManager.StartTransaction())
        {
            var tile = (Hatch)edit.GetObject(pair.Value, OpenMode.ForWrite);
            var layer = (LayerTableRecord)edit.GetObject(tile.LayerId, OpenMode.ForWrite);
            layer.Color = layerColor;
            tile.Color = sourceColor;
            for (int i = tile.NumberOfLoops - 1; i >= 0; i--) tile.RemoveLoopAt(i);
            var min = bounds.MinPoint;
            var max = bounds.MaxPoint;
            tile.AppendLoop(HatchLoopTypes.External,
                new Point2dCollection { new(min.X, min.Y), new(max.X, min.Y), new(max.X, max.Y), new(min.X, max.Y) },
                new DoubleCollection { 0, 0, 0, 0 });
            tile.EvaluateHatch(true);
            edit.Commit();
        }
        using var transaction = scratch.TransactionManager.StartTransaction();
        var warnings = BlockSvgWriter.Write(scratch, transaction, modelId, path, tileBounds: bounds,
            tileGradient: originalGradient, qgisStrokeWidth: !solid && !gradient).ToList();
        if (gradient)
            warnings.Add("Gradyan her SVG karosunda yeniden başlar; poligon boyunca kesintisiz tek geçiş oluşturmaz.");
        else if (!solid && approximate)
            warnings.Add("Desen dikdörtgen karoda yaklaşık tekrarlanır; karo sınırlarında kesinti veya kayma oluşabilir.");
        transaction.Commit();
        return warnings;
    }
}
