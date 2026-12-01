import argparse
import os

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")

from qgis.core import (QgsApplication, QgsFeature, QgsFillSymbol, QgsGeometry, QgsMapRendererSequentialJob,
                       QgsMapSettings, QgsRectangle, QgsSVGFillSymbolLayer, QgsSingleSymbolRenderer,
                       QgsVectorLayer, QgsUnitTypes)
from qgis.PyQt.QtCore import QSize
from qgis.PyQt.QtGui import QColor


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    args = parser.parse_args()
    app = QgsApplication([], False)
    app.initQgis()
    kinds = ["Solid", "ByLayer", "ANSI31", "ANSI33", "ANSI37", "DOTGRID", "Background",
             "Rotated", "Associative", "LINEAR", "CYLINDER", "SPHERICAL", "ShiftedTriangle"]
    for name in ["real-Cupe", "real-Dacasa"]:
        if os.path.exists(os.path.join(args.output_dir, f"hatch-tile-{name}.svg")):
            kinds.append(name)
    for kind in kinds:
        path = os.path.join(args.output_dir, f"hatch-tile-{kind}.svg")
        layer = QgsVectorLayer("Polygon?crs=EPSG:3857", "tile-test", "memory")
        if not layer.isValid():
            raise RuntimeError("Cannot create QGIS polygon layer")
        feature = QgsFeature()
        feature.setGeometry(QgsGeometry.fromWkt("POLYGON ((0 0, 100 0, 100 100, 0 100, 0 0))"))
        if not layer.dataProvider().addFeatures([feature])[0]:
            raise RuntimeError("Cannot insert polygon")
        symbol = QgsFillSymbol()
        svg_layer = QgsSVGFillSymbolLayer(path, 20, 0)
        svg_layer.setPatternWidthUnit(QgsUnitTypes.RenderUnit.RenderMapUnits)
        symbol.changeSymbolLayer(0, svg_layer)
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
            raise RuntimeError(f"QGIS render error: {kind}: {job.errors()}")
        image = job.renderedImage()
        if image.isNull():
            raise RuntimeError(f"QGIS produced no image: {kind}")
        colors = set()
        for y in range(10, 490, 3):
            for x in range(10, 490, 3):
                c = image.pixelColor(x, y)
                colors.add((c.red(), c.green(), c.blue()))
        if len(colors) < (1 if kind in ("Solid", "ByLayer") else 2) or colors == {(255, 255, 255)}:
            raise RuntimeError(f"QGIS SVG polygon fill is empty: {kind}")
        if kind == "Solid" and (200, 30, 40) not in colors:
            raise RuntimeError("Solid SVG color was not preserved.")
        if kind == "ByLayer" and (10, 100, 200) not in colors:
            raise RuntimeError("ByLayer SVG color was not preserved.")
        if kind == "Background" and (20, 50, 180) not in colors:
            raise RuntimeError("Pattern background color was not preserved.")
        differences = []
        for y in range(10, 490, 2):
            for x in range(10, 390, 2):
                a, b = image.pixelColor(x, y), image.pixelColor(x + 100, y)
                differences.append(max(abs(a.red() - b.red()), abs(a.green() - b.green()), abs(a.blue() - b.blue())))
        if sum(differences) / len(differences) > 3:
            raise RuntimeError(f"QGIS horizontal tile repetition differs: {kind}")
        image.save(os.path.join(args.output_dir, f"qgis-hatch-{kind}.png"))
        print(f"PASS QGIS polygon SVG fill: {kind}, {len(colors)} colors")


if __name__ == "__main__":
    main()
