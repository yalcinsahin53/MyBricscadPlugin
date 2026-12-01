using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class TableCadReader
{
    public static TableGrid Read(Database database, Point3d first, Point3d second)
    {
        double minX = Math.Min(first.X, second.X), maxX = Math.Max(first.X, second.X);
        double minY = Math.Min(first.Y, second.Y), maxY = Math.Max(first.Y, second.Y);
        double span = Math.Max(maxX - minX, maxY - minY);
        if (!double.IsFinite(span) || span <= 1e-8 || Math.Abs(first.Z - second.Z) > span * 1e-6)
            throw new InvalidOperationException("Seçilen tablo alanı geçersiz veya XY düzlemine paralel değil.");
        double margin = span * 0.001;
        bool Inside(Point3d p) => p.X >= minX - margin && p.X <= maxX + margin &&
                                  p.Y >= minY - margin && p.Y <= maxY + margin;
        var lines = new List<TableLine>();
        var texts = new List<TableText>();
        using var tr = database.TransactionManager.StartTransaction();
        var space = (BlockTableRecord)tr.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
        foreach (ObjectId id in space)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity entity || !entity.Visible) continue;
            var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
            if (layer.IsOff || layer.IsFrozen) continue;
            if (entity is Table nativeTable)
            {
                var ext = nativeTable.GeometricExtents;
                if (ext.MaxPoint.X >= minX && ext.MinPoint.X <= maxX && ext.MaxPoint.Y >= minY && ext.MinPoint.Y <= maxY)
                    throw new InvalidOperationException("Gerçek CAD tablo nesnesi bu işlemde desteklenmiyor; çizgi ve metinlerden oluşan tabloları seçin.");
            }
            else if (entity is Line line)
            {
                if (Inside(line.StartPoint) && Inside(line.EndPoint)) AddLine(line.StartPoint, line.EndPoint);
            }
            else if (entity is Polyline polyline)
            {
                int count = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;
                for (int i = 0; i < count; i++)
                {
                    if (Math.Abs(polyline.GetBulgeAt(i)) > 1e-12) continue;
                    var a = polyline.GetPoint3dAt(i);
                    var b = polyline.GetPoint3dAt((i + 1) % polyline.NumberOfVertices);
                    if (Inside(a) && Inside(b)) AddLine(a, b);
                }
            }
            else if (entity is MText multi && Inside(multi.Location))
            {
                if (!multi.Normal.IsEqualTo(Vector3d.ZAxis) || Math.Abs(multi.Rotation) > 1e-7)
                    throw new InvalidOperationException($"Döndürülmüş veya eğik metin desteklenmiyor: {multi.Handle}.");
                string text = TableTextDecoder.Decode(multi.Contents, true);
                if (!string.IsNullOrWhiteSpace(text)) texts.Add(new TableText(multi.Location.X, multi.Location.Y, text));
            }
            else if (entity is DBText single && Inside(single.Position))
            {
                if (!single.Normal.IsEqualTo(Vector3d.ZAxis) || Math.Abs(single.Rotation) > 1e-7)
                    throw new InvalidOperationException($"Döndürülmüş veya eğik metin desteklenmiyor: {single.Handle}.");
                Point3d p = single.Justify == AttachmentPoint.BaseLeft ? single.Position : single.AlignmentPoint;
                string text = TableTextDecoder.Decode(single.TextString, false);
                if (!string.IsNullOrWhiteSpace(text)) texts.Add(new TableText(p.X, p.Y, text));
            }
        }
        tr.Commit();
        return TableGridBuilder.Build(lines, texts);

        void AddLine(Point3d a, Point3d b)
        {
            double tolerance = Math.Max(span * 1e-6, 1e-8);
            if (Math.Abs(a.Z - b.Z) > tolerance || Math.Abs(a.Z - first.Z) > tolerance)
                throw new InvalidOperationException("Tablo çizgileri aynı XY düzleminde değil.");
            if ((Math.Abs(a.X - b.X) <= tolerance || Math.Abs(a.Y - b.Y) <= tolerance) && a.DistanceTo(b) > tolerance)
                lines.Add(new TableLine(a.X, a.Y, b.X, b.Y));
        }
    }
}
