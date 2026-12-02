import argparse
import os
from collections import Counter
from zipfile import ZipFile
from xml.etree import ElementTree as ET
import openpyxl


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    args = parser.parse_args()
    root = args.output_dir
    expected = [
        ("synthetic", "BAŞLIK", 3, 3),
        ("real-bamboo", "BAMBULAR", 12, 9),
        ("real-shrubs", "ÇALILAR", 160, 8),
        ("real-groundcover", "YER ÖRTÜCÜLER", 104, 7),
    ]
    for kind, title, rows, columns in expected:
        path = os.path.join(root, f"table-{kind}.xlsx")
        workbook = openpyxl.load_workbook(path, data_only=False)
        sheet = workbook.active
        assert sheet["A1"].value == title and sheet.max_row == rows and sheet.max_column == columns, kind
        assert len(sheet.merged_cells.ranges) == 1, kind
        assert sheet.cell(3, 1).value is None if kind != "synthetic" else sheet["A3"].value == "Çalı & ağaç"
        if kind == "synthetic":
            assert sheet["B3"].value == "=1+1" and sheet["B3"].data_type == "s"
            assert sheet["C3"].value == "0.3" and sheet["C3"].data_type == "s"
        if kind == "real-bamboo":
            assert sheet["C3"].value == "Bana"
            assert sheet["D3"].value == "Bambusa nana 'Variegata'"
            assert sheet["H2"].value == "GÖVDE\nÇEVRESİ (CM)"
            assert sheet["H3"].value == "Ø 0.5 (5 - 6 Gövdeli)"
        if kind == "real-groundcover":
            assert sheet["C3"].value == "Acmo"
            assert sheet["G3"].value == "4 Adet/m²"
        print(f"PASS {kind}: {rows} rows, {columns} columns, title and merge")

    path = os.path.join(root, "table-real-bamboo-images.xlsx")
    if os.path.isfile(path):
        xdr = {"x": "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"}
        with ZipFile(path) as book:
            names = book.namelist()
            assert len([n for n in names if n.startswith("xl/media/") and n.endswith(".svg")]) == 20
            assert len([n for n in names if n.startswith("xl/media/") and n.endswith(".png")]) == 20
            drawing = ET.fromstring(book.read("xl/drawings/drawing1.xml"))
            anchors = drawing.findall("x:oneCellAnchor", xdr)
            cells = Counter((int(a.findtext("x:from/x:row", namespaces=xdr)),
                             int(a.findtext("x:from/x:col", namespaces=xdr))) for a in anchors)
            assert cells == Counter({(row, 0): 2 for row in range(2, 12)})
            assert all(int(a.find("x:ext", xdr).attrib["cx"]) > 0 and
                       int(a.find("x:ext", xdr).attrib["cy"]) > 0 for a in anchors)
        print("PASS image export: 20 SVG/PNG pairs and two anchors per source cell")


if __name__ == "__main__":
    main()
