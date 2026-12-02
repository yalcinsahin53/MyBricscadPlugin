using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using SkiaSharp;
using Svg.Skia;

namespace BricsCadUnifiedMenu;

internal sealed record TableImage(TableCell Cell, double MinX, double MinY, double MaxX, double MaxY,
    string Handle, byte[] Svg, byte[] Png, double Aspect);

internal static class TableExcelImages
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Package = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace Art = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Svg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";

    public static (byte[] Png, double Aspect) Preview(string path)
    {
        using var svg = new SKSvg();
        var picture = svg.Load(path) ?? throw new InvalidOperationException("SVG önizlemesi oluşturulamadı.");
        var bounds = picture.CullRect;
        if (!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidOperationException("SVG boyutları geçersiz.");
        float scale = Math.Min(512 / bounds.Width, 512 / bounds.Height);
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate((width - bounds.Width * scale) / 2, (height - bounds.Height * scale) / 2);
        canvas.Scale(scale);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        canvas.Flush();
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("PNG önizlemesi kodlanamadı.");
        return (png.ToArray(), bounds.Width / bounds.Height);
    }

    public static void Add(string path, TableGrid grid, IReadOnlyList<TableImage> images)
    {
        if (images.Count == 0) return;
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var types = Read(archive, "[Content_Types].xml");
        types.Root!.Add(new XElement(Types + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")),
            new XElement(Types + "Default", new XAttribute("Extension", "svg"), new XAttribute("ContentType", "image/svg+xml")),
            new XElement(Types + "Override", new XAttribute("PartName", "/xl/drawings/drawing1.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.drawing+xml")));
        Replace(archive, "[Content_Types].xml", types);
        var sheet = Read(archive, "xl/worksheets/sheet1.xml");
        sheet.Root!.Add(new XElement(Main + "drawing", new XAttribute(Rel + "id", "rId1")));
        Replace(archive, "xl/worksheets/sheet1.xml", sheet);
        Replace(archive, "xl/worksheets/_rels/sheet1.xml.rels", new XDocument(
            new XElement(Package + "Relationships", Relationship("rId1", "drawing", "../drawings/drawing1.xml"))));
        var drawing = new XElement(Drawing + "wsDr");
        var relationships = new XElement(Package + "Relationships");
        double typical = grid.Y.Zip(grid.Y.Skip(1), (a, b) => a - b).OrderBy(v => v).ElementAt((grid.Y.Length - 1) / 2);
        double ColWidth(int c)
        {
            double width = Math.Round(Math.Clamp((grid.X[c + 1] - grid.X[c]) / typical * 5, 4, 80), 2);
            return Math.Floor(((256 * width + Math.Floor(128.0 / 7)) / 256) * 7) * 0.75;
        }
        double RowHeight(int r) => Math.Round(Math.Clamp((grid.Y[r] - grid.Y[r + 1]) / typical * 18, 15, 150), 2);
        for (int i = 0; i < images.Count; i++)
        {
            var image = images[i];
            var cell = image.Cell;
            double cellW = Enumerable.Range(cell.Column, cell.ColumnSpan).Sum(ColWidth);
            double cellH = Enumerable.Range(cell.Row, cell.RowSpan).Sum(RowHeight);
            double cadW = grid.X[cell.Column + cell.ColumnSpan] - grid.X[cell.Column];
            double cadH = grid.Y[cell.Row] - grid.Y[cell.Row + cell.RowSpan];
            double scale = Math.Min(cellW / cadW, cellH / cadH) * 0.96;
            double cx = (cellW - cadW * scale) / 2 + ((image.MinX + image.MaxX) / 2 - grid.X[cell.Column]) * scale;
            double cy = (cellH - cadH * scale) / 2 + (grid.Y[cell.Row] - (image.MinY + image.MaxY) / 2) * scale;
            double width = Math.Min((image.MaxX - image.MinX) * scale, (image.MaxY - image.MinY) * scale * image.Aspect);
            double height = width / image.Aspect;
            if (!double.IsFinite(width) || width <= 0 || !double.IsFinite(height) || height <= 0)
                throw new InvalidOperationException($"Görsel boyutu geçersiz: {image.Handle}.");
            string n = (i + 1).ToString(CultureInfo.InvariantCulture);
            string png = $"image{n}.png", svg = $"image{n}.svg";
            relationships.Add(Relationship($"rId{2 * i + 1}", "image", "../media/" + png),
                Relationship($"rId{2 * i + 2}", "image", "../media/" + svg));
            Bytes(archive, "xl/media/" + png, image.Png);
            Bytes(archive, "xl/media/" + svg, image.Svg);
            drawing.Add(new XElement(Drawing + "oneCellAnchor",
                new XElement(Drawing + "from", new XElement(Drawing + "col", cell.Column),
                    new XElement(Drawing + "colOff", Emu(cx - width / 2)),
                    new XElement(Drawing + "row", cell.Row), new XElement(Drawing + "rowOff", Emu(cy - height / 2))),
                new XElement(Drawing + "ext", new XAttribute("cx", Emu(width)), new XAttribute("cy", Emu(height))),
                new XElement(Drawing + "pic",
                    new XElement(Drawing + "nvPicPr", new XElement(Drawing + "cNvPr", new XAttribute("id", i + 2),
                        new XAttribute("name", "CAD_" + image.Handle)),
                        new XElement(Drawing + "cNvPicPr", new XElement(Art + "picLocks", new XAttribute("noChangeAspect", "1")))),
                    new XElement(Drawing + "blipFill", new XElement(Art + "blip",
                        new XAttribute(Rel + "embed", $"rId{2 * i + 1}"),
                        new XElement(Art + "extLst", new XElement(Art + "ext",
                            new XAttribute("uri", "{96DAC541-7B7A-43D3-8B79-37D633B846F1}"),
                            new XElement(Svg + "svgBlip", new XAttribute(Rel + "embed", $"rId{2 * i + 2}"))))),
                        new XElement(Art + "stretch", new XElement(Art + "fillRect"))),
                    new XElement(Drawing + "spPr", new XElement(Art + "xfrm",
                        new XElement(Art + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                        new XElement(Art + "ext", new XAttribute("cx", Emu(width)), new XAttribute("cy", Emu(height)))),
                        new XElement(Art + "prstGeom", new XAttribute("prst", "rect"), new XElement(Art + "avLst")))),
                new XElement(Drawing + "clientData")));
        }
        Replace(archive, "xl/drawings/drawing1.xml", new XDocument(drawing));
        Replace(archive, "xl/drawings/_rels/drawing1.xml.rels", new XDocument(relationships));
    }

    private static long Emu(double points) => checked((long)Math.Round(points * 12700));
    private static XElement Relationship(string id, string type, string target) =>
        new(Package + "Relationship", new XAttribute("Id", id), new XAttribute("Type", Rel.NamespaceName + "/" + type), new XAttribute("Target", target));
    private static XDocument Read(ZipArchive zip, string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidOperationException($"Excel bölümü eksik: {name}")).Open();
        return XDocument.Load(stream);
    }
    private static void Replace(ZipArchive zip, string name, XDocument document)
    {
        zip.GetEntry(name)?.Delete();
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        document.Save(writer, SaveOptions.DisableFormatting);
    }
    private static void Bytes(ZipArchive zip, string name, byte[] data)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(data);
    }
}
