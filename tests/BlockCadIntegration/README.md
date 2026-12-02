# Block DWG integration test

`TABLEEXCELTEST` checks synthetic grid reconstruction, merged cells, literal
text, disconnected decorative geometry and incomplete boundaries. Set
`TABLE_EXCEL_SAMPLE` to the 2013 sample drawing to test the bamboo, shrub and
groundcover tables; inspect `table-excel-result.txt` for `PASS`. Run
`verify_table_excel.py --output-dir <folder>` with Python and `openpyxl` to
independently check the resulting spreadsheets. The tests do not automate the
interactive corner or folder selection. The real bamboo fixture also checks 20
image conversions and two correctly mapped symbols per data row, producing
`table-real-bamboo-images.xlsx`. For a CAD-hosted debug build, place the
win-x64 native SVG renderer DLLs alongside the test assembly, as in the
published plugin bundle.

This test requires an installed BricsCAD V26 and runs in a separate BricsCAD
process. It does not automate the selection or folder dialogs.

1. Build `BlockCadIntegration.csproj` in Release.
2. Set `BLOCK_CAD_TEST_OUTPUT` to an existing empty test-output folder.
3. Optionally set `BLOCK_CAD_TEST_SAMPLE` to an existing DWG to test up to five
   named block definitions. The source DWG is only read.
4. Start a separate BricsCAD process with a script containing `NETLOAD`, the
   absolute path to the built `BlockCadIntegration.dll`, `BLOCKCADTEST`, and
   `QUIT`. Check `result.txt` in the output folder; a `FAIL` result is a failure
   even if the BricsCAD process exits successfully.

The test checks a newly created DWG for a named model-space block reference,
nested block, block origin, drawing units and default attribute value. This
does not validate dynamic block behavior or selected-instance attribute values.

The `BLOCKSVGTEST` command tests SVG RGB, nested transforms, solid fill, units,
viewBox and rejection of 3D geometry. Set `BLOCK_SVG_SAMPLES` to an optional
DWG folder to report sample conversion successes and failures; generated files
and `svg-result.txt` go into `BLOCK_CAD_TEST_OUTPUT`. The sample test exercises
the writer directly, not the ribbon or interactive folder dialogs. QGIS
rendering is a separate manual integration check.

The `BLOCKSVGTEXTTEST` command exercises per-block ordinary-text and per-tag
attribute inclusion/exclusion, XML escaping, MText, nested reference values,
default attribute values and text-only blocks. It writes `text-result.txt` and
SVGs to `BLOCK_CAD_TEST_OUTPUT`. Optionally set `BLOCK_SVG_TEXT_SAMPLES` to the
folder containing the seven named Amla, Ciau, Cili, Cisi, Fran, Frexj and Lain
test drawings. This exercises the writer rather than the interactive dialog;
check both the result file and QGIS rendering separately.

The `HATCHSVGTILETEST` command covers solid, layer colors, line and dashed
patterns, background color, rotated crosshatch, associated boundaries, gradient
fallback, source preservation and rectangular tile generation. Set
`HATCH_TILE_SAMPLE_DIR` to the directory containing the Cupe and Dacasa DWGs
to additionally test real hatches. Inspect `hatch-tile-result.txt` for `PASS`.
Run `compare_hatch_tiles.py --output-dir <folder>` in the QGIS Python
environment to render generated SVGs as actual repeated polygon SVG fills and
check repetition, colors and nonempty output. These tests do not automate the
interactive selection/folder dialogs or the ribbon.

Run `compare_hatch_sources.py --output-dir <folder>` in the same environment
to compare repeated tiles to the original hatch SVGs for ANSI31, ANSI33,
ANSI37 and the colored-background fixture. Both renderings normalize stroke
width before comparing their line masks; their intersection-over-union must be
at least 0.90. The rotated approximate fixture is reported without a minimum
score. This checks these fixtures, not every possible CAD pattern or QGIS
scale.

Run `compare_hatch_stroke_width.py --output-dir <folder>` in QGIS Python to
check the SVG fill widget's stroke-width control and measurable width changes
for lines, dots, background and a real hatch. It also checks that changing the
pattern width changes the repeated tile scale. The stroke parameter is
QGIS-specific and is not guaranteed to render in generic SVG viewers.

Run `BLOCKSVGWIDETEST` in a new disposable drawing. It verifies wide polyline
fills, legacy 2D entities, taper, arcs, corners, repeated vertices, unsupported
3D thickness, nested nonuniform transformation, color and draw order. It also
creates 11 reference block instances and SVGs for visual comparison. Set
`BLOCK_WIDE_EXTRA=1` for the additional 12-fixture set, including wide arcs
and legacy polylines. Inspect `wide-result.txt` for `PASS`.

For visual validation, capture the BricsCAD graphics viewport after `ZOOM E`
and run `compare_wide_polyline.py` in the QGIS Python environment with
`--output-dir`, `--snapshot`, `--origin-x`, `--origin-y`, `--scale` and
optionally `--extra`. The origin is the pixel position of the first fixture's
local (0,0), and scale is pixels per drawing unit. Calibrate for each viewport;
the test requires CAD/SVG mask overlap of at least 0.90 for each fixture and
compares QGIS cache colors to Qt's SVG renderer.

The test also constructs nested SOLID hatch boundaries for Normal, Outer and
Ignore styles. Set `BLOCK_SVG_HATCH_SAMPLE` to the source legend DWG to export
the two named foliage blocks into test DWGs, then convert and validate their
two hatch paths. These example-specific tests do not alter the source DWG.

The same test creates, saves and reloads patterned block DWGs (ANSI31, ANSI32,
ANSI33, ANSI34, ANSI37) and compares SVG segments against BricsCAD's exploded
segments, including angle, scale, island clipping and nested block transforms.
Set `BLOCK_SVG_BACKGROUND_SAMPLE` to the Dacasa DWG to verify patterned hatch
background geometry, color and drawing order against BricsCAD's exploded data.

The test also checks centered LINEAR, CYLINDER and INVCYLINDER gradients with
two endpoint colors, one-color mode, even-odd holes, a
pattern explicitly ordered above the gradient, nested transforms, and warning
and SVG marking for approximate fallbacks. Shifted LINEAR gradients on
rectangles are tested at 0° and 90°, including unsupported-angle and
unsupported-boundary fallback. Visual comparison against BricsCAD and QGIS
rendering remains a separate integration check.

The test covers the restricted INVSPHERICAL approximation on 2:1 to 3.5:1
horizontal rectangles, color stops, 0°/90° angles, nested transforms, and
checks the warned linear approximation for unverified angles, shifts and holes. Set
`BLOCK_SVG_GRADIENT_SAMPLE` to the Cupe DWG for an additional real-block SVG
export. Visual fidelity in BricsCAD and QGIS must be tested separately.

Run `BLOCKSVGORDERTEST` in a new, disposable drawing to exercise every pair
and both drawing orders of SOLID, LINEAR gradient, transparent ANSI31 and
ANSI31 with an opaque colored background. It creates 12 block references in
the current drawing, checks their SVG element ordering and writes
`order-result.txt` and 12 SVGs to `BLOCK_CAD_TEST_OUTPUT`. Do not run this
command in a user's drawing. Inspect the result file for `FAIL`; rendering
comparisons are separate. A gradient behind a pattern is a separate hatch,
not a gradient-valued background property on the patterned hatch.

`compare_draw_order.py` compares the SVG output to a calibrated BricsCAD
viewport snapshot, verifies visible pattern strokes, and checks QGIS's SVG
cache against Qt's renderer. Run it with the QGIS Python environment and
provide `--output-dir`, `--snapshot`, `--left`, `--top`, `--step` and `--size`.
The current sampling is calibrated for 202-pixel fixture squares. For example,
the original 1920×1000 test snapshot used `--left 15 --top 369 --step 252
--size 202`. Recalibrate or recapture before using a different viewport.
