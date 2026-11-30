import argparse
import os
import xml.etree.ElementTree as ET

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

from qgis.core import QgsApplication
from qgis.PyQt.QtCore import QRectF
from qgis.PyQt.QtGui import QColor, QImage, QPainter
from qgis.PyQt.QtSvg import QSvgRenderer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--snapshot", required=True)
    parser.add_argument("--origin-x", type=float, required=True)
    parser.add_argument("--origin-y", type=float, required=True)
    parser.add_argument("--scale", type=float, required=True)
    parser.add_argument("--extra", action="store_true")
    args = parser.parse_args()
    names = (["FatArc", "LargeArc", "HalfArc", "UTurn", "Short", "ClosedTaper",
              "ArcJoinTaper", "CornerZero", "OffsetNormal", "ConstWidth", "TwoArcs", "Legacy"]
             if args.extra else
             ["Straight", "Taper", "Corner", "Unequal", "Arc", "ArcTaper",
              "Closed", "ArcJoin", "ReverseArc", "Sharp", "Mixed"])
    spacing = 40 if args.extra else 25
    app = QgsApplication([], False)
    app.initQgis()
    cad = QImage(args.snapshot)
    if cad.isNull() or args.scale <= 0:
        raise ValueError("Invalid snapshot or scale.")
    for i, name in enumerate(names):
        path = os.path.join(args.output_dir, f"wide-{name}.svg")
        x, y, width, height = map(float, ET.parse(path).getroot().attrib["viewBox"].split())
        renderer = QSvgRenderer(path)
        if not renderer.isValid():
            raise RuntimeError(f"Invalid SVG: {name}")
        image = QImage(cad.size(), QImage.Format.Format_ARGB32)
        image.fill(QColor("transparent"))
        origin_x = args.origin_x + i % 4 * spacing * args.scale
        origin_y = args.origin_y + i // 4 * spacing * args.scale
        painter = QPainter(image)
        renderer.render(painter, QRectF(origin_x + x * args.scale, origin_y + y * args.scale,
                                        width * args.scale, height * args.scale))
        painter.end()
        common = union = 0
        for py in range(max(0, int(origin_y - 15 * args.scale)),
                        min(cad.height(), int(origin_y + 10 * args.scale))):
            for px in range(max(0, int(origin_x - 12 * args.scale)),
                            min(cad.width(), int(origin_x + 20 * args.scale))):
                c = cad.pixelColor(px, py)
                actual = c.red() > 200 and c.green() < 90 and c.blue() < 90
                expected = image.pixelColor(px, py).alpha() > 127
                common += actual and expected
                union += actual or expected
        if union < 100:
            raise RuntimeError(f"Insufficient visible fixture pixels: {name}")
        overlap = common / union
        print(f"{name}: CAD/SVG IoU {overlap:.4f}")
        if overlap < 0.90:
            raise RuntimeError(f"CAD/SVG overlap below 0.90: {name}")

        cached, fits = QgsApplication.svgCache().svgAsImage(path, 256, QColor("red"), QColor("blue"),
                                                            1, 1, 0, True, {})
        if not fits or cached.isNull():
            raise RuntimeError(f"QGIS SVG cache failed: {name}")
        qt_image = QImage(cached.size(), QImage.Format.Format_ARGB32)
        qt_image.fill(QColor("transparent"))
        painter = QPainter(qt_image)
        renderer.render(painter)
        painter.end()
        samples = []
        for py in range(0, cached.height(), 2):
            for px in range(0, cached.width(), 2):
                qgis, qt = cached.pixelColor(px, py), qt_image.pixelColor(px, py)
                if qgis.alpha() == 255 and qt.alpha() == 255:
                    samples.append(max(abs(qgis.red() - qt.red()), abs(qgis.green() - qt.green()),
                                       abs(qgis.blue() - qt.blue())))
        if len(samples) < 20 or sum(samples) / len(samples) > 2:
            raise RuntimeError(f"QGIS/Qt color mismatch or empty result: {name}")
    print(f"PASS: {len(names)} CAD/SVG comparisons and QGIS cache checks")


if __name__ == "__main__":
    main()
