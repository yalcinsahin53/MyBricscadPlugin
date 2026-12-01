import argparse
import math
import os
import xml.etree.ElementTree as ET

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

from qgis.core import QgsApplication
from qgis.PyQt.QtCore import QByteArray, QRectF
from qgis.PyQt.QtGui import QImage, QPainter
from qgis.PyQt.QtSvg import QSvgRenderer


def load_svg(path):
    root = ET.parse(path).getroot()
    bounds = [float(value) for value in root.attrib["viewBox"].split()]
    for element in root.iter():
        if "stroke-width" in element.attrib:
            element.set("stroke-width", "0.02")
            element.attrib.pop("style", None)
    renderer = QSvgRenderer(QByteArray(ET.tostring(root)))
    if not renderer.isValid():
        raise RuntimeError(f"Invalid SVG: {path}")
    return bounds, renderer


def image(width, height):
    result = QImage(width, height, QImage.Format.Format_ARGB32)
    result.fill(0)
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    args = parser.parse_args()
    app = QgsApplication([], False)
    app.initQgis()
    for kind in ("ANSI31", "ANSI33", "ANSI37", "Background", "Rotated"):
        source, source_renderer = load_svg(os.path.join(args.output_dir, f"hatch-source-{kind}.svg"))
        tile, tile_renderer = load_svg(os.path.join(args.output_dir, f"hatch-tile-{kind}.svg"))
        width, height = 1000, 400
        scale_x, scale_y = width / source[2], height / source[3]
        original, repeated = image(width, height), image(width, height)
        painter = QPainter(original)
        source_renderer.render(painter, QRectF(0, 0, width, height))
        painter.end()
        painter = QPainter(repeated)
        tile_w, tile_h = tile[2] * scale_x, tile[3] * scale_y
        origin_x, origin_y = (tile[0] - source[0]) * scale_x, (tile[1] - source[1]) * scale_y
        start_x = math.floor(-origin_x / tile_w)
        end_x = math.ceil((width - origin_x) / tile_w)
        start_y = math.floor(-origin_y / tile_h)
        end_y = math.ceil((height - origin_y) / tile_h)
        for y in range(start_y, end_y):
            for x in range(start_x, end_x):
                tile_renderer.render(painter, QRectF(origin_x + x * tile_w, origin_y + y * tile_h, tile_w, tile_h))
        painter.end()
        intersection = union = 0
        for y in range(2, height - 2):
            for x in range(2, width - 2):
                a, b = original.pixelColor(x, y), repeated.pixelColor(x, y)
                if kind == "Background":
                    a_on, b_on = a.red() > a.blue(), b.red() > b.blue()
                else:
                    a_on, b_on = a.alpha() >= 128, b.alpha() >= 128
                intersection += a_on and b_on
                union += a_on or b_on
        if not union:
            raise RuntimeError(f"No pattern lines detected: {kind}")
        score = intersection / union
        print(f"{kind}: source/tile line mask IoU = {score:.3f}")
        original.save(os.path.join(args.output_dir, f"source-compare-{kind}.png"))
        repeated.save(os.path.join(args.output_dir, f"tile-compare-{kind}.png"))
        if kind != "Rotated" and score < 0.90:
            raise RuntimeError(f"Source/tile pattern mismatch: {kind} ({score:.3f})")


if __name__ == "__main__":
    main()
