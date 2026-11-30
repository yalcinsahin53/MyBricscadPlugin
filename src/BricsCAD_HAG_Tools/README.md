# BricsCAD HAG Point Cloud Tools v0.2

Bu branch BricsCAD V26 için doğrudan `NETLOAD` ile kullanılabilen HAG eklentisinin build branch'idir.

## v0.2 algoritması

1. Kaynak LAS/LAZ gerçek metre koordinatlarıyla okunur.
2. XY düzleminde sabit koordinat sistemine oturan grid oluşturulur (`floor(X/cell)`, `floor(Y/cell)`).
3. Varsayılan hücre 1.00 × 1.00 m'dir.
4. Her hücre kendi içinde bağımsız değerlendirilir; komşu hücre smoothing yapılmaz.
5. Mutlak tek MinZ yerine, MinZ'den yukarı doğru ilk güvenilir düşük-Z kümesi bulunur.
6. Bu kümeden hücrenin `GroundZ` değeri seçilir.
7. GroundGrid ASCII raster olarak yazılır.
8. Portable PDAL kaynak LAS/LAZ'ı yeniden okur ve her nokta için `HeightAboveGround = Z - GroundZ(cell)` üretir.
9. `MASTER_HAG.laz` oluşturulur.
10. Master dosya çakışmayan sınıflara ayrılır:
   - HAG Negative
   - 0.00–0.30 m
   - 0.30–1.00 m
   - 1.00–2.00 m
   - 2.00 m+
11. Sınıf toplamının kaynak nokta sayısına eşit olması zorunlu doğrulama kuralıdır.

## Veri koruma

Output writer PDAL `writers.las` kullanır:

- `forward=all`
- `extra_dims=all`
- LAZ compression

Böylece PDAL tarafından desteklenen kaynak LAS header alanları, scale/offset, uygun VLR'ler, standart point dimensions ve Extra Bytes boyutları korunarak yeniden yazılır. Kaynağın point formatı waveform içeren 4/5/9/10 ise PDAL waveform point formatlarını desteklemediği için eklenti veri kaybı riski almadan işlemi durdurur.

## Varsayılan güvenilir yüzey parametreleri

- XY cell: 1.00 m
- Z histogram bin: 0.02 m
- Stable low-surface window: 0.08 m
- Search depth above absolute MinZ: 0.30 m
- Minimum stable point count: 5

Bu parametreler çizim testleriyle birlikte revize edilebilir.

## Kurulum

1. RAR paketini tek klasöre çıkarın; `Runtime` klasör yapısını bozmayın.
2. BricsCAD V26 açın.
3. `NETLOAD` → `BricsCadHag.dll`.
4. `HAGABOUT` ile sürümü doğrulayın.
5. `HAGTOOLS` ile paneli açın.

Kullanıcı bilgisayarında Visual Studio, PDAL, GDAL veya Conda kurulumu gerekmez. Portable runtime paket içindedir.
