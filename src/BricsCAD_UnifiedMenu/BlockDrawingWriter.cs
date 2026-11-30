using Teigha.DatabaseServices;
using Teigha.Geometry;

namespace BricsCadUnifiedMenu;

internal static class BlockDrawingWriter
{
    public static void Write(Database source, ObjectId definitionId, string outputPath)
    {
        using var output = new Database(true, true);
        output.Insunits = source.Insunits;

        var ids = new ObjectIdCollection { definitionId };
        var mapping = new IdMapping();
        source.WblockCloneObjects(ids, output.BlockTableId, mapping, DuplicateRecordCloning.Ignore, false);
        IdPair pair = mapping[definitionId];
        if (!pair.IsCloned || pair.Value.IsNull)
            throw new InvalidOperationException("Blok tanımı çıktı çizimine kopyalanamadı.");

        using (var tr = output.TransactionManager.StartTransaction())
        {
            var definition = (BlockTableRecord)tr.GetObject(pair.Value, OpenMode.ForRead);
            var table = (BlockTable)tr.GetObject(output.BlockTableId, OpenMode.ForRead);
            var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            using var reference = new BlockReference(Point3d.Origin, pair.Value);
            model.AppendEntity(reference);
            tr.AddNewlyCreatedDBObject(reference, true);

            foreach (ObjectId entityId in definition)
            {
                if (tr.GetObject(entityId, OpenMode.ForRead) is not AttributeDefinition attribute || attribute.Constant)
                    continue;
                var instance = new AttributeReference();
                instance.SetAttributeFromBlock(attribute, reference.BlockTransform);
                instance.TextString = attribute.TextString;
                reference.AttributeCollection.AppendAttribute(instance);
                tr.AddNewlyCreatedDBObject(instance, true);
            }
            tr.Commit();
        }

        output.SaveAs(outputPath, DwgVersion.Current);
    }
}
