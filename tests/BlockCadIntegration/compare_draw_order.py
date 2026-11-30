import argparse
import os

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

from qgis.core import QgsApplication
from qgis.PyQt.QtCore import QRectF
from qgis.PyQt.QtGui import QColor, QImage, QPainter
from qgis.PyQt.QtSvg import QSvgRenderer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--snapshot", required=True)
    parser.add_argument("--left", type=int, required=True)
    parser.add_argument("--top", type=int, required=True)
    parser.add_argument("--step", type=int, required=True)
    parser.add_argument("--size", type=int, required=True)
    args = parser.parse_args()
    if args.size != 202:
        raise ValueError("This comparison is calibrated for 202-pixel squares.")

    app = QgsApplication([], False)
    app.initQgis()
    cad = QImage(args.snapshot)
    if cad.isNull():
        raise RuntimeError("Cannot load BricsCAD snapshot: " + args.snapshot)
    if args.left < 0 or args.top < 0 or args.left + 5 * args.step + args.size > cad.width() \
            or args.top + args.step + args.size > cad.height():
        raise ValueError("Fixture grid is outside the supplied snapshot.")
    names = [("Solid", "Gradient"), ("Solid", "Pattern"), ("Solid", "Background"),
             ("Gradient", "Pattern"), ("Gradient", "Background"), ("Pattern", "Background")]
    for column, (first, second) in enumerate(names):
        for row in range(2):
            name = f"Order{first}{second}{row}.svg"
            path = os.path.join(args.output_dir, name)
            svg = QSvgRenderer(path)
            if not svg.isValid():
                raise RuntimeError("Invalid SVG: " + path)
            svg.setViewBox(QRectF(0, -100, 100, 100))
            image = QImage(args.size, args.size, QImage.Format.Format_ARGB32)
            image.fill(QColor("transparent"))
            painter = QPainter(image)
            svg.render(painter)
            painter.end()
            x0, y0 = args.left + column * args.step, args.top + row * args.step
            errors = []
            for y in range(6, 196, 4):
                for x in range(6, 196, 4):
                    if abs(x + y - 201) < 6:
                        continue
                    actual, expected = image.pixelColor(x, y), cad.pixelColor(x0 + x, y0 + y)
                    if actual.alpha() == 255:
                        errors.append(max(abs(actual.red() - expected.red()), abs(actual.green() - expected.green()),
                                          abs(actual.blue() - expected.blue())))
            errors.sort()
            if len(errors) < 1500:
                raise RuntimeError("Insufficient comparison samples: " + name)
            mean, p95 = sum(errors) / len(errors), errors[int(.95 * len(errors))]
            print(name, "samples", len(errors), "mean", round(mean, 2), "p95", p95)
            if mean > 5 or p95 > 10:
                raise RuntimeError("BricsCAD draw-order mismatch: " + name)

            cached, fits = QgsApplication.svgCache().svgAsImage(path, 202, QColor("red"), QColor("blue"),
                                                                1, 1, 0, True, {})
            if not fits or cached.isNull():
                raise RuntimeError("QGIS failed to render " + name)
            normal = QSvgRenderer(path)
            qt_image = QImage(cached.width(), cached.height(), QImage.Format.Format_ARGB32)
            qt_image.fill(QColor("transparent"))
            painter = QPainter(qt_image)
            normal.render(painter)
            painter.end()
            differences = []
            for y in range(2, cached.height() - 2, 2):
                for x in range(2, cached.width() - 2, 2):
                    actual, expected = cached.pixelColor(x, y), qt_image.pixelColor(x, y)
                    if actual.alpha() == 255 and expected.alpha() == 255:
                        differences.append(max(abs(actual.red() - expected.red()),
                                               abs(actual.green() - expected.green()),
                                               abs(actual.blue() - expected.blue())))
            if len(differences) < 100 or sum(differences) / len(differences) > 2:
                raise RuntimeError("QGIS cache mismatch: " + name)
            visible = second if row == 0 else first
            if visible in ("Pattern", "Background"):
                for label, src, ox, oy in [("CAD", cad, x0, y0), ("SVG", image, 0, 0)]:
                    count = 0
                    for y in range(20, 180):
                        for x in range(max(10, 198 - y), min(185, 205 - y)):
                            color, background = src.pixelColor(ox + x, oy + y), src.pixelColor(ox + x + 8, oy + y)
                            if visible == "Pattern":
                                matches = color.red() + 15 < background.red() or color.green() > background.green() + 15
                            else:
                                matches = color.red() > background.red() + 20 or color.blue() > background.blue() + 20
                            count += int(matches)
                    if count < 60:
                        raise RuntimeError(f"Visible {visible} lines missing in {label}: {name} ({count})")
    print("PASS: 12 CAD/SVG comparisons and QGIS cache checks")


if __name__ == "__main__":
    main()
