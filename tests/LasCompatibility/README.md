# LAS classification interoperability checks

Run `dotnet run --project tests/LasCompatibility/LasCompatibility.csproj -c Release -- test-las`.
The console references the production HAG project; it does not require a running
BricsCAD installation. It checks the LAS 1.4 classification lookup layout,
ASCII class labels, raw double HAG units, point formats 0/2/3/7, flags, GPS time,
RGB and the existing random-free-code collision policy.
It also checks that class 7 is excluded from HAG ground modelling and counts,
is retained in LAS 1.2 and 1.4 output, and receives a NaN HAG no-data value.

To additionally exercise Noise and Building with an installed PDAL runtime,
first generate fixtures using the command above, then run:

```
dotnet run --project tests/LasCompatibility/LasCompatibility.csproj -c Release -- --test-pdal-noise test-las
```

These tests check both Noise methods, exclusion of pre-existing Noise from
neighborhood and building-cluster calculations, Noise followed by HAG, and
all-Noise files. The GitHub workflow runs the LAS/HAG suite without downloading
the separately distributed PDAL runtime.

Install `laspy==2.6.1 numpy==2.2.6` and run
`python tests/LasCompatibility/verify_laspy.py test-las` for independent reads.
Passing these tests does not establish that every 3Dsurvey version imports
user-defined classifications or names; that requires a test in that application.

HAGCLASSIFY offers two export formats: standard LAS 1.4 / PF6+ with custom
class codes 222+, and legacy LAS 1.2 / PF3 with custom class codes 20-31.
Choose the legacy profile for older readers such as the verified 3Dsurvey setup.
Legacy export is limited to 12 classes and rejects source records with extra
dimensions it cannot preserve.

The published console also supports:

```
dotnet LasCompatibility.dll --repair-v160 original_CLASSIFIED.las corrected_CLASSIFIED.las
dotnet LasCompatibility.dll --make-3dsurvey-compat original_CLASSIFIED.las 3DSURVEY_CLASSIFIED.las
```

This repairs the lookup and HAG descriptor in an existing v1.6.0 output without
recalculating HAG. It requires the HAGTOOLS JSON metadata, writes a new file
(refuses overwrite) and checks SHA-256 equality of the complete point data.
Source point coordinates, colours, class codes and HAG values remain identical.

The experimental 3Dsurvey export writes a separate LAS 1.2 Point Format 3 copy,
maps custom HAG codes 222+ into the legacy user-class range 20-31, and keeps HAG,
GPS time, RGB, coordinates, and representable classification flags. The original
LAS is never overwritten; the compatibility copy omits HAGTools-only JSON metadata.
The HAGCLASSIFY legacy profile now writes this format directly without an intermediate
LAS 1.4 file.
