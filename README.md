# MyBricscadPlugin

Unified BricsCAD V26 plugin source for HAG Tools, CoPre360, and the HAG & CoPre360 ribbon menu.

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

When selected together, classification runs Noise first, then HAG, Building,
Low Vegetation and High Vegetation. Existing and newly detected LAS class 7
points are excluded from the other classifiers and their ground/neighborhood
calculations. HAG exports retain those points as class 7 with a NaN HAG no-data
value; Noise-only keeps the source LAS profile. Building and Noise use the
separately installed PDAL runtime.
