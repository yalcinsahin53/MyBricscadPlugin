# MyBricscadPlugin

Unified BricsCAD V26 plugin source for HAG Tools, CoPre360, and the HAG & CoPre360 ribbon menu.

For the Turkish developer and AI handoff guide, see
[GELISTIRICI_DEVIR_REHBERI.md](GELISTIRICI_DEVIR_REHBERI.md).

## Repository layout

- `src/BricsCAD_HAG_Tools/` — point-cloud HAG and classification tools.
- `src/BricsCAD_CoPre360/` — CoPre project import, CRS handling, camera overlays, and panorama viewer.
- `src/BricsCAD_UnifiedMenu/` — ribbon, command bridge, layer tools, and cursor-orbit navigation.
- `.github/workflows/build-release.yml` — validates builds and packages tagged releases.

The three projects are built from this repository. The build does not download the HAG plugin from another release.

## Build locally

Install the .NET 8 SDK and run from the repository root:

```powershell
dotnet restore src/BricsCAD_HAG_Tools/BricsCadHag.csproj -r win-x64
dotnet publish src/BricsCAD_HAG_Tools/BricsCadHag.csproj -c Release --no-restore -r win-x64 --self-contained false -o artifacts/hag

dotnet restore src/BricsCAD_CoPre360/BricsCadCoPre360.csproj -r win-x64
dotnet publish src/BricsCAD_CoPre360/BricsCadCoPre360.csproj -c Release --no-restore -r win-x64 --self-contained false -o artifacts/copre360

dotnet restore src/BricsCAD_UnifiedMenu/BricsCadUnifiedMenu.csproj -r win-x64
dotnet publish src/BricsCAD_UnifiedMenu/BricsCadUnifiedMenu.csproj -c Release --no-restore -r win-x64 --self-contained false -o artifacts/menu
```

BricsCAD's compile-time assemblies are not redistributed. The final bundle includes the runtime dependencies required by CoPre360 and the HAG/CoPre360/menu DLLs.

## Release a BricsCAD bundle

Push a version tag such as `bricscad-unified-menu-v1.6.21`. GitHub Actions builds all three projects, verifies the bundle contents, and publishes a ZIP GitHub Release. Pull requests and pushes to `main` run the same build and package validation without publishing a release.

Before each new test build or release, increment `Version` in
`src/BricsCAD_UnifiedMenu/BricsCadUnifiedMenu.csproj`. The menu file version,
bundle metadata and ZIP filename use this version. Release tags must match it.
Version increments are made in source control; rerunning the same commit does
not automatically increment the version.

## PDAL runtime

The large `PDAL-runtime-2.10.2.zip` is intentionally not stored in this repository or included in the plugin ZIP. It is distributed separately and installed once under `%LOCALAPPDATA%\ZumiMuhendislik\BricsCADHAG`; HAG Noise classification reuses it across plugin updates. See the [runtime release](https://github.com/yalcinsahin53/VeriTabaniYonetimi/releases/tag/pdal-runtime-v2.10.2).

## Install

1. Extract `BricsCAD-HAG-CoPre360.bundle` from the release ZIP.
2. Copy the complete `.bundle` folder to `%APPDATA%\Bricsys\ApplicationPlugins`.
3. Start BricsCAD V26.

For manual loading, run `NETLOAD` and select `Contents\Win64\BricsCadUnifiedMenu.dll`. Keep all files in `Contents\Win64` together; the unified menu loads the HAG and CoPre360 companion assemblies from that folder.

The main ribbon commands include HAG classification, CoPre360, layer maintenance, layer labels, and cursor-centered 3D orbit. Noise classification is available in the classification window.

The **Blok İşlemleri** ribbon button (`BLOKLARIDISAAKTAR`) exports selected
block definitions as separate DWG files in a chosen folder. Each DWG contains
the named definition and a block reference in model space, not exploded
geometry. Nested definitions and drawing units are carried into the output;
attribute references use their definition's default values. Repeated
references to the same definition produce one file; existing files are never
overwritten and receive numbered alternatives such as `_1`. Dynamic blocks
use their original definition, not the selected reference's dynamic state or
attribute values. External references and names invalid as Windows file names
are reported rather than exported.

**Blok Merkezi Düzenle** (`BLOKMERKEZDUZENLE`) adjusts selected block
definitions either only when the insertion point is outside the block's local
geometry bounding box, or for all selected definitions. The target is the
center of that axis-aligned 3D box. Other instances of the same definition are
updated too, while their geometry is intended to remain in place. Dynamic,
anonymous, external reference, array, attributed and non-zero definition-origin
cases are skipped with an explanation. Test on a backup in BricsCAD before
using on production drawings.

**Düzenleme Araçları → Tabloyu Excel Kaydet** (`TABLOYUEXCELKAYDET`) exports
one or more tables as separate `.xlsx` files without requiring Excel to be
installed. Choose the output folder, then select opposite outer corners of
each table; press Enter when finished. Filenames use the first table text and
receive numbered suffixes when necessary; existing files are never overwritten.
Cells and rectangular merged regions are reconstructed from connected,
horizontal/vertical lines and straight polylines. Visible top-level TEXT and
MTEXT are exported as text, including numeric-looking values. When asked,
choose whether to include graphics. Supported graphics strictly inside a cell
are converted using the block SVG exporter and embedded as SVG with a PNG
preview; their source colors are not adjusted. Multiple images retain their
relative positions and aspect ratios. The source drawing is not changed.
If block text or attributes are detected, choose which types to include for
the current table. Unsupported or ambiguous graphics are reported and skipped;
the remaining table is still saved. Raster images are not supported by the SVG
converter. Table-border lines are not treated as graphics. Excel installation
is not required to create the workbook.

The table must have a closed outer frame, be parallel to the WCS XY axes, and
contain text positioned inside its cells. Use WCS and select exactly one whole
table per pair of corners. Native CAD TABLE entities, nested table geometry,
rotated text and non-rectangular merges are not supported. Graphics crossing
cell boundaries may not be exported, and images are drawing objects anchored
to cells, not Excel cell values. An unsupported or
ambiguous table is reported and skipped; inspect the resulting spreadsheet
before relying on it. Text styling is not reproduced.

**Hatch İşlemleri → SVG Oluştur** (`HATCHSVGOLUSTUR`) exports each selected
top-level hatch entity as a separate SVG tile, named after its layer. Duplicate
names receive numbered suffixes; existing files are not overwritten. The
source drawing is not changed. The hatch boundary and islands do not become
the polygon boundary: QGIS clips and repeats the tile inside the target polygon.
Use QGIS's polygon **SVG fill** symbol layer: **Pattern width** controls the
tile size and repetition spacing, while **Stroke width** controls the thickness
of line and dot patterns independently. Select millimeters for a consistent
size on screen/print, or map units for a consistent real-world size as the map
scale changes. Newly selected SVG patterns default to a stroke width of 0.2 in
the selected stroke-width unit; adjust it as needed. The QGIS-specific stroke-width parameter may not render in
other SVG viewers; use QGIS to view these pattern tiles. Solid and gradient
tiles have no line strokes to adjust. Regenerate SVGs exported before version
1.6.36 to enable the stroke-width control. Colors are fixed RGB; CAD line weight
and transparency are not preserved. Pattern tiles use the hatch's CAD-evaluated line and
background geometry, with a rectangular period calculated from line spacing
and dashes. If no sufficiently accurate period is found within the bounded
search, an approximate tile is created and reported; seams may be visible.
Gradient tiles use the block export's gradient approximations and warnings,
and an additional warning explains that the gradient repeats per tile rather
than spanning the polygon once. Dense patterns, invalid data and unsupported
gradient geometry are reported rather than silently omitted. Nested hatch
entities inside blocks are not directly selectable by this command.

**SVG Oluştur** (`BLOKSVGOLUSTUR`) converts named block definitions in DWGs
from one folder to individual SVG files in another; if a DWG has no named
blocks, its model space is used instead. Existing SVG files are not overwritten.
For each block containing text or attributes, a selection dialog offers ordinary
text and each detected attribute tag separately; unchecked entries are omitted.
Top-level attribute definitions use their default values. Nested block references
use their stored attribute values, while constant definitions remain constant.
Text is exported as SVG text with an approximation warning; font availability,
SHX fonts and text alignment may change its appearance on another system. CAD
fields, oblique/fitted or vertical text and unsupported rich-text fragments
are reported as errors when selected, not silently omitted. If all visible
content is excluded, no empty SVG is written. Cancel stops further processing;
already written files remain in place.
Source RGB colors and XY geometry proportions are retained. The SVG viewBox
uses drawing coordinates and `data-dwg-units` records DWG units; QGIS controls
the physical symbol size. Colors are fixed RGB values, not QGIS `param(...)`
color controls. Lines, circles, arcs, ellipses, splines, planar polylines,
filled solids, points, nested blocks and planar SOLID and patterned hatches are supported.
Hatch islands follow Normal, Outer and Ignore styles. Curves are approximated
with line segments. Stroke width and point size are standardized; CAD line
weights, entity dash patterns, transparency and PDMODE point symbols are not preserved.
Polyline segment widths are exported as filled geometry, including tapered
and curved segments, closed shapes and nested transforms. Arc boundaries and
segment joins are approximate; affected blocks are reported for visual review.
Zero-width segments retain the standard SVG stroke. Older simple 2D
polylines are supported; width-bearing fitted/spline legacy 2D polylines and
polylines with 3D thickness remain unsupported and are reported as errors.
Patterned hatches are expanded using BricsCAD's calculated, clipped line segments
and background solid geometry with its own color;
the exporter rejects empty, unsupported or over-100,000-segment patterns. Hatch
line widths are standardized with other SVG strokes. Centered LINEAR, CYLINDER
and INVCYLINDER gradient hatches with two endpoint stops are exported as SVG
gradients editable in an SVG editor (not exposed as QGIS `param(...)` controls),
including holes and nested block transformations. Cylindrical gradients
approximate BricsCAD's appearance. Draw order is respected, so
a separately drawn pattern can appear above a gradient; an opaque patterned
background will still cover anything below it. LINEAR gradients shifted by 0 to
1 are additionally supported at 0° and 90° for axis-aligned rectangular outer
boundaries. Centered INVSPHERICAL is approximated by a radial SVG gradient
only for a single axis-aligned horizontal rectangular boundary of aspect ratio
2:1 through 3.5:1 and angles 0° or 90°; this includes Cupe.
Other gradient types, INVSPHERICAL with holes or other shapes and angles,
and shifted gradients with other shapes, angles or types use a generic linear SVG approximation along the
stored gradient angle. The stored colors are sampled; the original nonlinear
shape and shift are not reproduced and the result can look substantially
different. Each affected block is listed in the completion warning, and its
SVG path contains a `data-gradient-approximation` attribute. Gradients without
exactly two endpoint stops, invalid shift values and unsupported geometry remain errors.
3D geometry and external references
are not supported: affected SVGs are skipped and reported, not partially
written. Other unsupported entity types are likewise reported.

When selected together, classification runs Noise first, then HAG, Building,
Low Vegetation and High Vegetation. Existing and newly detected LAS class 7
points are excluded from the other classifiers and their ground/neighborhood
calculations. HAG exports retain those points as class 7 with a NaN HAG no-data
value; Noise-only keeps the source LAS profile. Building and Noise use the
separately installed PDAL runtime.
