using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BricsCadUnifiedMenu;

internal static class TableExcelWriter
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static void Write(TableGrid grid, string path)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        Entry(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            </Types>
            """);
        Entry(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        Entry(zip, "xl/workbook.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Tablo" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        Entry(zip, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);
        Entry(zip, "xl/styles.xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts>
              <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
              <borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style="thin"/><right style="thin"/><top style="thin"/><bottom style="thin"/><diagonal/></border></borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf></cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """);
        double typicalHeight = grid.Y.Zip(grid.Y.Skip(1), (a, b) => a - b).OrderBy(v => v).ElementAt((grid.Y.Length - 1) / 2);
        var cols = new XElement(Main + "cols",
            Enumerable.Range(0, grid.X.Length - 1).Select(c => new XElement(Main + "col",
                new XAttribute("min", c + 1), new XAttribute("max", c + 1),
                new XAttribute("width", Number(Math.Clamp((grid.X[c + 1] - grid.X[c]) / typicalHeight * 5, 4, 80))),
                new XAttribute("customWidth", 1))));
        var lookup = grid.Cells.ToDictionary(c => (c.Row, c.Column));
        var data = new XElement(Main + "sheetData");
        for (int r = 0; r < grid.Y.Length - 1; r++)
        {
            var row = new XElement(Main + "row", new XAttribute("r", r + 1),
                new XAttribute("ht", Number(Math.Clamp((grid.Y[r] - grid.Y[r + 1]) / typicalHeight * 18, 15, 150))),
                new XAttribute("customHeight", 1));
            for (int c = 0; c < grid.X.Length - 1; c++)
            {
                var cell = new XElement(Main + "c", new XAttribute("r", Address(r, c)), new XAttribute("s", 1));
                if (lookup.TryGetValue((r, c), out var value) && value.Text.Length > 0)
                {
                    if (value.Text.Length > 32767) throw new InvalidOperationException("Excel hücre metni 32767 karakteri aşıyor.");
                    XmlConvert.VerifyXmlChars(value.Text);
                    cell.Add(new XAttribute("t", "inlineStr"), new XElement(Main + "is",
                        new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value.Text)));
                }
                row.Add(cell);
            }
            data.Add(row);
        }
        var merged = grid.Cells.Where(c => c.RowSpan > 1 || c.ColumnSpan > 1).ToArray();
        var sheet = new XElement(Main + "worksheet", cols, data);
        if (merged.Length > 0)
            sheet.Add(new XElement(Main + "mergeCells", new XAttribute("count", merged.Length),
                merged.Select(c => new XElement(Main + "mergeCell", new XAttribute("ref",
                    $"{Address(c.Row, c.Column)}:{Address(c.Row + c.RowSpan - 1, c.Column + c.ColumnSpan - 1)}")))));
        Entry(zip, "xl/worksheets/sheet1.xml", new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), sheet).ToString(SaveOptions.DisableFormatting));
    }

    private static string Address(int row, int column)
    {
        string letters = "";
        for (int n = column + 1; n > 0; n = (n - 1) / 26) letters = (char)('A' + (n - 1) % 26) + letters;
        return letters + (row + 1).ToString(CultureInfo.InvariantCulture);
    }
    private static string Number(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
    private static void Entry(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
