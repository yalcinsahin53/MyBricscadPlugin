import argparse
import os

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

from qgis.core import (QgsApplication, QgsFeature, QgsFillSymbol, QgsGeometry, QgsMapRendererSequentialJob,
                       QgsMapSettings, QgsRectangle, QgsSVGFillSymbolLayer, QgsSingleSymbolRenderer,
                       QgsVectorLayer, QgsUnitTypes)
from qgis.gui import QgsSVGFillSymbolLayerWidget
from qgis.PyQt.QtCore import QSize
from qgis.PyQt.QtGui import QColor
from qgis.PyQt.QtWidgets import QDoubleSpinBox


def render(path, width, pattern_width=20):
    layer = QgsVectorLayer("Polygon?crs=EPSG:3857", "width-test", "memory")
    feature = QgsFeature()
    feature.setGeometry(QgsGeometry.fromWkt("POLYGON ((0 0, 100 0, 100 100, 0 100, 0 0))"))
    if not layer.isValid() or not layer.dataProvider().addFeatures([feature])[0]:
        raise RuntimeError("Cannot create QGIS polygon")
    fill = QgsSVGFillSymbolLayer(path, pattern_width, 0)
    fill.setPatternWidthUnit(QgsUnitTypes.RenderUnit.RenderMapUnits)
    fill.setSvgStrokeWidthUnit(QgsUnitTypes.RenderUnit.RenderMapUnits)
    fill.setSvgStrokeWidth(width)
    symbol = QgsFillSymbol()
    symbol.changeSymbolLayer(0, fill)
    layer.setRenderer(QgsSingleSymbolRenderer(symbol))
    settings = QgsMapSettings()
    settings.setLayers([layer])
    settings.setExtent(QgsRectangle(0, 0, 100, 100))
    settings.setOutputSize(QSize(500, 500))
    settings.setBackgroundColor(QColor(255, 255, 255))
    job = QgsMapRendererSequentialJob(settings)
    job.start()
    job.waitForFinished()
    if job.errors():
        raise RuntimeError(str(job.errors()))
    return job.renderedImage()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    args = parser.parse_args()
    app = QgsApplication([], True)
    app.initQgis()
    for kind in ("ANSI31", "ANSI33", "ANSI37", "DOTGRID", "Background", "Rotated", "real-Dacasa"):
        path = os.path.join(args.output_dir, f"hatch-tile-{kind}.svg")
        layer = QgsVectorLayer("Polygon", "widget-test", "memory")
        svg = QgsSVGFillSymbolLayer(path, 20, 0)
        widget = QgsSVGFillSymbolLayerWidget(layer)
        widget.setSymbolLayer(svg)
        widget.setFile(path)
        control = widget.findChild(QDoubleSpinBox, "mStrokeWidthSpinBox")
        if control is None or not control.isEnabled():
            raise RuntimeError(f"QGIS stroke width control is disabled: {kind}")
        if abs(control.value() - 0.2) > 1e-9:
            raise RuntimeError(f"Unexpected QGIS default stroke width: {kind}: {control.value()}")
        control.setValue(0.7)
        if abs(svg.svgStrokeWidth() - 0.7) > 1e-9:
            raise RuntimeError(f"QGIS stroke width control did not update the symbol: {kind}")
        counts = []
        for width in (0.03, 0.3, 0.9):
            image = render(path, width)
            if image.isNull():
                raise RuntimeError(f"QGIS image is empty: {kind}")
            count = 0
            for y in range(10, 490, 2):
                for x in range(10, 490, 2):
                    c = image.pixelColor(x, y)
                    if ((c.red() < 100 and c.green() < 100 and c.blue() < 100) if kind == "real-Dacasa"
                            else (c.red() > c.green() * 1.4 and c.red() > c.blue() * 1.4)):
                        count += 1
            counts.append(count)
            image.save(os.path.join(args.output_dir, f"qgis-width-{kind}-{width}.png"))
        if not (counts[0] < counts[1] < counts[2]):
            raise RuntimeError(f"Stroke width does not visibly increase: {kind}: {counts}")
        print(f"PASS QGIS stroke width enabled and scalable: {kind}: {counts}")
    path = os.path.join(args.output_dir, "hatch-tile-Rotated.svg")
    small, large = render(path, 0.3, 20), render(path, 0.3, 40)
    def mean_difference(a, b, offset):
        samples = []
        for y in range(10, 490, 3):
            for x in range(10, 280, 3):
                p, q = a.pixelColor(x, y), b.pixelColor(x + offset, y)
                samples.append(max(abs(p.red() - q.red()), abs(p.green() - q.green()), abs(p.blue() - q.blue())))
        return sum(samples) / len(samples)
    diff = mean_difference(small, large, 0)
    small_repeat = mean_difference(small, small, 100)
    large_repeat = mean_difference(large, large, 200)
    if diff < 5 or small_repeat > 3 or large_repeat > 3:
        raise RuntimeError(f"Pattern width scaling/repetition failed: {diff}, {small_repeat}, {large_repeat}")
    print(f"PASS QGIS pattern width 20/40: difference {diff:.2f}, repetition {small_repeat:.2f}/{large_repeat:.2f}")


if __name__ == "__main__":
    main()
