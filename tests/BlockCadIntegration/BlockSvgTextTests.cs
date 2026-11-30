using System.IO;
using System.Xml.Linq;
using BricsCadUnifiedMenu;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BlockSvgTextTests))]

public sealed class BlockSvgTextTests
{
    [CommandMethod("BLOCKSVGTEXTTEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            using var db = new Database(true, true);
            using var tr = db.TransactionManager.StartTransaction();
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var inner = new BlockTableRecord { Name = "TextInner" };
            ObjectId innerId = table.Add(inner);
            tr.AddNewlyCreatedDBObject(inner, true);
            var innerDef = AddAttribute(inner, tr, "NESTED", "DEFAULT_NESTED", 0);
            var outer = new BlockTableRecord { Name = "TextOuter" };
            ObjectId outerId = table.Add(outer);
            tr.AddNewlyCreatedDBObject(outer, true);
            Append(outer, tr, new Line(new Point3d(0, 0, 0), new Point3d(30, 0, 0)));
            Append(outer, tr, new DBText { TextString = "METİN & <123>", Position = new Point3d(1, 2, 0), Height = 2 });
            Append(outer, tr, new MText { Contents = "Line 1\\PLine 2", Location = new Point3d(1, 12, 0), TextHeight = 1, Width = 25 });
            AddAttribute(outer, tr, "CODE", "CODE_DEFAULT", 4);
            AddAttribute(outer, tr, "NAME", "NAME_DEFAULT", 7);
            var notes = AddAttribute(outer, tr, "NOTES", "NOTE_DEFAULT", 20);
            notes.IsMTextAttributeDefinition = true;
            using (var notesText = notes.MTextAttributeDefinition)
            {
                notesText.Contents = "NOTE FIRST\\PNOTE SECOND";
                notes.MTextAttributeDefinition = notesText;
            }
            var reference = new BlockReference(new Point3d(20, 15, 0), innerId) { Rotation = Math.PI / 2 };
            Append(outer, tr, reference);
            var nested = new AttributeReference();
            nested.SetAttributeFromBlock(innerDef, reference.BlockTransform);
            nested.TextString = "NESTED_INSTANCE";
            reference.AttributeCollection.AppendAttribute(nested);
            tr.AddNewlyCreatedDBObject(nested, true);
            var inventory = BlockSvgTextInspector.Inspect(tr, outerId);
            Check(inventory.HasText && inventory.AttributeTags.SequenceEqual(new[] { "CODE", "NAME", "NESTED", "NOTES" }),
                "Inventory missing expected categories");
            using (var dialog = new BlockSvgTextDialog("Sample", inventory))
            {
                var list = dialog.Controls.OfType<System.Windows.Forms.CheckedListBox>().Single();
                Check(list.Items.Count == 5 && list.CheckedItems.Count == 0, "Text selection dialog has incorrect choices");
                list.SetItemChecked(0, true);
                list.SetItemChecked(2, true);
                var chosen = dialog.GetOptions();
                Check(chosen.IncludeText && chosen.AttributeTags.SetEquals(new[] { "NAME" }), "Text selection dialog returned incorrect choices");
            }

            Verify("text-none.svg", false, Array.Empty<string>(), Array.Empty<string>(), new[] { "METİN", "CODE_DEFAULT", "NAME_DEFAULT", "NESTED_INSTANCE" });
            Verify("text-only.svg", true, Array.Empty<string>(), new[] { "METİN & <123>", "Line 1", "Line 2" }, new[] { "CODE_DEFAULT", "NAME_DEFAULT", "NESTED_INSTANCE" });
            Verify("text-code.svg", false, new[] { "CODE" }, new[] { "CODE_DEFAULT" }, new[] { "METİN", "NAME_DEFAULT", "NESTED_INSTANCE" });
            Verify("text-name-nested.svg", false, new[] { "NAME", "NESTED" }, new[] { "NAME_DEFAULT", "NESTED_INSTANCE" }, new[] { "METİN", "CODE_DEFAULT", "DEFAULT_NESTED" });
            Verify("text-multiline-attribute.svg", false, new[] { "NOTES" }, new[] { "NOTE FIRST", "NOTE SECOND" }, new[] { "METİN", "CODE_DEFAULT" });
            Verify("text-all.svg", true, new[] { "CODE", "NAME", "NESTED" },
                new[] { "METİN & <123>", "Line 1", "Line 2", "CODE_DEFAULT", "NAME_DEFAULT", "NESTED_INSTANCE" }, new[] { "DEFAULT_NESTED" });
            var only = new BlockTableRecord { Name = "OnlyText" };
            ObjectId onlyId = table.Add(only);
            tr.AddNewlyCreatedDBObject(only, true);
            Append(only, tr, new DBText { TextString = "ONLY", Height = 2 });
            var onlyOptions = new BlockSvgTextOptions(true, new HashSet<string>());
            Check(BlockSvgWriter.Write(db, tr, onlyId, Path.Combine(folder, "only-text.svg"), onlyOptions).Count == 1,
                "Text-only SVG should be exported and warned");
            bool emptyRejected = false;
            try { BlockSvgWriter.Write(db, tr, onlyId, Path.Combine(folder, "only-text-excluded.svg"), BlockSvgTextOptions.None); }
            catch (InvalidOperationException) { emptyRejected = true; }
            Check(emptyRejected && !File.Exists(Path.Combine(folder, "only-text-excluded.svg")),
                "Empty block must be explicitly rejected without creating an SVG");
            tr.Commit();
            string message = "PASS: text, per-tag options, MText, nested attributes, XML and exclusions.";
            string? sampleDir = Environment.GetEnvironmentVariable("BLOCK_SVG_TEXT_SAMPLES");
            if (!string.IsNullOrWhiteSpace(sampleDir))
            {
                foreach (string name in new[] { "Amla", "Ciau", "Cili", "Cisi", "Fran", "Frexj", "Lain" })
                {
                    using var sample = new Database(false, true);
                    sample.ReadDwgFile(Path.Combine(sampleDir, name + ".dwg"), FileOpenMode.OpenForReadAndAllShare, false, "");
                    using var sampleTr = sample.TransactionManager.StartTransaction();
                    var sampleTable = (BlockTable)sampleTr.GetObject(sample.BlockTableId, OpenMode.ForRead);
                    var sampleId = sampleTable[name];
                    Check(BlockSvgTextInspector.Inspect(sampleTr, sampleId).HasText, name + ": text inventory missing");
                    XNamespace ns = "http://www.w3.org/2000/svg";
                    string noPath = Path.Combine(folder, "real-" + name + "-no.svg");
                    string yesPath = Path.Combine(folder, "real-" + name + "-yes.svg");
                    BlockSvgWriter.Write(sample, sampleTr, sampleId, noPath, BlockSvgTextOptions.None);
                    BlockSvgWriter.Write(sample, sampleTr, sampleId, yesPath,
                        new BlockSvgTextOptions(true, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
                    Check(!XDocument.Load(noPath).Root!.Elements(ns + "text").Any(), name + ": text not excluded");
                    Check(XDocument.Load(yesPath).Root!.Elements(ns + "text").Any(), name + ": text missing");
                    sampleTr.Commit();
                    message += "\nPASS: real text block " + name;
                }
            }
            File.WriteAllText(Path.Combine(folder, "text-result.txt"), message);

            void Verify(string name, bool includeText, string[] tags, string[] included, string[] excluded)
            {
                string path = Path.Combine(folder, name);
                var options = new BlockSvgTextOptions(includeText, new HashSet<string>(tags, StringComparer.OrdinalIgnoreCase));
                var warnings = BlockSvgWriter.Write(db, tr, outerId, path, options);
                XNamespace ns = "http://www.w3.org/2000/svg";
                var doc = XDocument.Load(path);
                string[] values = doc.Root!.Elements(ns + "text").Select(e => e.Value).ToArray();
                foreach (string value in included) Check(values.Contains(value), name + " missing " + value);
                foreach (string value in excluded) Check(!values.Any(v => v.Contains(value, StringComparison.Ordinal)), name + " included " + value);
                Check((values.Length == 0) == (warnings.Count == 0), name + " warning mismatch");
            }
        }
        catch (System.Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "text-result.txt"), "FAIL: " + ex);
        }
    }

    private static void Append(BlockTableRecord record, Transaction tr, Entity entity)
    {
        record.AppendEntity(entity);
        tr.AddNewlyCreatedDBObject(entity, true);
    }

    private static AttributeDefinition AddAttribute(BlockTableRecord record, Transaction tr, string tag, string value, double y)
    {
        var attr = new AttributeDefinition { Tag = tag, TextString = value, Position = new Point3d(0, y, 0), Height = 1 };
        Append(record, tr, attr);
        return attr;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
