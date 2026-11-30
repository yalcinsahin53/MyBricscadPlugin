using System.IO;
using System.Xml.Linq;
using BricsCadUnifiedMenu;
using BcadApplication = Bricscad.ApplicationServices.Application;
using Teigha.DatabaseServices;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(DrawOrderTests))]

public sealed class DrawOrderTests
{
    [CommandMethod("BLOCKSVGORDERTEST")]
    public void Run()
    {
        string folder = Environment.GetEnvironmentVariable("BLOCK_CAD_TEST_OUTPUT")
            ?? throw new InvalidOperationException("BLOCK_CAD_TEST_OUTPUT is not set.");
        try
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            using var tr = doc.Database.TransactionManager.StartTransaction();
            var table = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForWrite);
            var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            string[] kinds = { "Solid", "Gradient", "Pattern", "Background" };
            int column = 0;
            foreach (var pair in from a in Enumerable.Range(0, kinds.Length)
                                 from b in Enumerable.Range(a + 1, kinds.Length - a - 1)
                                 select (a, b))
            {
                for (int reversed = 0; reversed < 2; reversed++)
                {
                    string first = kinds[pair.a], second = kinds[pair.b];
                    string name = $"Order{first}{second}{reversed}";
                    var record = new BlockTableRecord { Name = name };
                    ObjectId id = table.Add(record);
                    tr.AddNewlyCreatedDBObject(record, true);
                    Hatch firstHatch = AddHatch(record, tr, first);
                    Hatch secondHatch = AddHatch(record, tr, second);
                    var order = (DrawOrderTable)tr.GetObject(record.DrawOrderTableId, OpenMode.ForWrite);
                    order.MoveToBottom(new ObjectIdCollection { reversed == 0 ? firstHatch.ObjectId : secondHatch.ObjectId });
                    string path = Path.Combine(folder, name + ".svg");
                    BlockSvgWriter.Write(doc.Database, tr, id, path);
                    ValidateOrder(path, reversed == 0 ? first : second, reversed == 0 ? second : first);
                    var insert = new BlockReference(new Point3d(column * 125, (1 - reversed) * 125, 0), id);
                    model.AppendEntity(insert);
                    tr.AddNewlyCreatedDBObject(insert, true);
                }
                column++;
            }
            tr.Commit();
            File.WriteAllText(Path.Combine(folder, "order-result.txt"), "PASS: 12 pairwise draw order combinations.");
        }
        catch (System.Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "order-result.txt"), "FAIL: " + ex);
        }
    }

    private static Hatch AddHatch(BlockTableRecord record, Transaction tr, string kind)
    {
        var hatch = new Hatch();
        record.AppendEntity(hatch);
        tr.AddNewlyCreatedDBObject(hatch, true);
        if (kind == "Gradient")
        {
            hatch.HatchObjectType = HatchObjectType.GradientObject;
            hatch.SetGradient(GradientPatternType.PreDefinedGradient, "LINEAR");
            hatch.SetGradientColors(new[] {
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 0), 0),
                new GradientColor(Teigha.Colors.Color.FromRgb(255, 255, 255), 1)
            });
        }
        else if (kind == "Solid")
        {
            hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            hatch.Color = Teigha.Colors.Color.FromRgb(210, 30, 30);
        }
        else
        {
            hatch.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
            hatch.PatternScale = 80;
            hatch.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
            hatch.Color = kind == "Pattern" ? Teigha.Colors.Color.FromRgb(10, 160, 50)
                : Teigha.Colors.Color.FromRgb(200, 80, 200);
            if (kind == "Background")
                hatch.BackgroundColor = Teigha.Colors.Color.FromRgb(30, 60, 220);
        }
        hatch.AppendLoop(HatchLoopTypes.External,
            new Point2dCollection { new(0, 0), new(100, 0), new(100, 100), new(0, 100) },
            new DoubleCollection { 0, 0, 0, 0 });
        hatch.EvaluateHatch(true);
        return hatch;
    }

    private static void ValidateOrder(string path, string lower, string upper)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        var elements = XDocument.Load(path).Root!.Elements(ns + "path").ToArray();
        int[] Find(string kind) => Enumerable.Range(0, elements.Length).Where(i =>
        {
            string? fill = (string?)elements[i].Attribute("fill");
            string? stroke = (string?)elements[i].Attribute("stroke");
            return kind switch
            {
                "Solid" => fill == "rgb(210,30,30)",
                "Gradient" => fill != null && fill.StartsWith("url(#gradient"),
                "Pattern" => stroke == "rgb(10,160,50)",
                "Background" => fill == "rgb(30,60,220)" || stroke == "rgb(200,80,200)",
                _ => false
            };
        }).ToArray();
        int[] bottom = Find(lower), top = Find(upper);
        if (bottom.Length == 0 || top.Length == 0 || bottom.Max() >= top.Min())
            throw new InvalidOperationException($"Incorrect order {lower} below {upper}: {path}");
    }
}
