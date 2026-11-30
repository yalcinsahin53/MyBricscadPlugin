using System.IO;
using BricsCadUnifiedMenu;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BlockCadTests))]

public sealed class BlockCadTests
{
    [CommandMethod("BLOCKCADTEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        string report = Path.Combine(folder, "result.txt");
        try
        {
            string path = Path.Combine(folder, "export.dwg");
            using (var source = new Database(true, true))
            {
                source.Insunits = UnitsValue.Meters;
                ObjectId definitionId;
                using (var tr = source.TransactionManager.StartTransaction())
                {
                    var table = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForWrite);
                    var nested = new BlockTableRecord { Name = "Nested" };
                    ObjectId nestedId = table.Add(nested);
                    tr.AddNewlyCreatedDBObject(nested, true);
                    var nestedLine = new Line(new Point3d(0, 0, 0), new Point3d(2, 0, 0));
                    nested.AppendEntity(nestedLine);
                    tr.AddNewlyCreatedDBObject(nestedLine, true);

                    var block = new BlockTableRecord { Name = "ExportTest", Origin = new Point3d(3, 4, 0) };
                    definitionId = table.Add(block);
                    tr.AddNewlyCreatedDBObject(block, true);
                    var line = new Line(new Point3d(3, 4, 0), new Point3d(8, 4, 0));
                    block.AppendEntity(line);
                    tr.AddNewlyCreatedDBObject(line, true);
                    var nestedReference = new BlockReference(new Point3d(4, 5, 0), nestedId);
                    block.AppendEntity(nestedReference);
                    tr.AddNewlyCreatedDBObject(nestedReference, true);
                    var attribute = new AttributeDefinition
                    {
                        Tag = "CODE", TextString = "VALUE", Position = new Point3d(3, 4, 0), Height = 1
                    };
                    block.AppendEntity(attribute);
                    tr.AddNewlyCreatedDBObject(attribute, true);
                    tr.Commit();
                }
                BlockDrawingWriter.Write(source, definitionId, path);
            }

            using (var saved = new Database(false, true))
            {
                saved.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, "");
                using var tr = saved.TransactionManager.StartTransaction();
                var table = (BlockTable)tr.GetObject(saved.BlockTableId, OpenMode.ForRead);
                Check(saved.Insunits == UnitsValue.Meters, "Units were not preserved");
                Check(table.Has("ExportTest") && table.Has("Nested"), "Block definitions are missing");
                var definition = (BlockTableRecord)tr.GetObject(table["ExportTest"], OpenMode.ForRead);
                Check(definition.Origin.DistanceTo(new Point3d(3, 4, 0)) < 1e-8, "Block origin changed");
                var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                var objects = model.Cast<ObjectId>().ToArray();
                Check(objects.Length == 1, "Model space must contain exactly one entity");
                var reference = tr.GetObject(objects[0], OpenMode.ForRead) as BlockReference;
                Check(reference != null && reference.BlockTableRecord == definition.ObjectId, "Model entity is not the expected block reference");
                Check(reference!.AttributeCollection.Count == 1, "Block attribute reference missing");
                var attribute = (AttributeReference)tr.GetObject(reference.AttributeCollection.Cast<ObjectId>().Single(), OpenMode.ForRead);
                Check(attribute.Tag == "CODE" && attribute.TextString == "VALUE", "Block attribute value changed");
                var members = definition.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).ToArray();
                Check(members.Any(e => e is Line) && members.Any(e => e is BlockReference) && members.Any(e => e is AttributeDefinition),
                    "Block geometry, nested reference or attribute definition missing");
                tr.Commit();
            }
            string message = "PASS: Saved DWG contains named block reference, nested block, origin, units and attribute.";
            string? sample = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_SAMPLE");
            if (!string.IsNullOrWhiteSpace(sample))
                message += Environment.NewLine + TestSample(sample, folder);
            File.WriteAllText(report, message);
        }
        catch (System.Exception ex)
        {
            File.WriteAllText(report, "FAIL: " + ex);
        }
    }

    private static string TestSample(string path, string folder)
    {
        using var source = new Database(false, true);
        source.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, "");
        var candidates = new List<(ObjectId Id, string Name)>();
        using (var tr = source.TransactionManager.StartTransaction())
        {
            var table = (BlockTable)tr.GetObject(source.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId id in table)
            {
                var block = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!block.IsLayout && !block.IsAnonymous && !block.IsDynamicBlock &&
                    !block.IsFromExternalReference && !block.IsFromOverlayReference &&
                    block.GetBlockReferenceIds(true, false).Count > 0)
                    candidates.Add((id, block.Name));
                if (candidates.Count >= 5) break;
            }
            tr.Commit();
        }
        Check(candidates.Count > 0, "Sample drawing has no suitable block definitions");
        for (int i = 0; i < candidates.Count; i++)
        {
            string output = Path.Combine(folder, $"sample-{i}.dwg");
            BlockDrawingWriter.Write(source, candidates[i].Id, output);
            using var saved = new Database(false, true);
            saved.ReadDwgFile(output, FileOpenMode.OpenForReadAndAllShare, false, "");
            using var tr = saved.TransactionManager.StartTransaction();
            var table = (BlockTable)tr.GetObject(saved.BlockTableId, OpenMode.ForRead);
            Check(table.Has(candidates[i].Name), "Sample block definition missing: " + candidates[i].Name);
            var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            var members = model.Cast<ObjectId>().ToArray();
            Check(members.Length == 1 && tr.GetObject(members[0], OpenMode.ForRead) is BlockReference reference &&
                reference.BlockTableRecord == table[candidates[i].Name], "Sample block reference missing: " + candidates[i].Name);
            tr.Commit();
        }
        return "PASS: " + candidates.Count + " block definitions exported from a real DWG: " +
            string.Join(", ", candidates.Select(item => item.Name));
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
