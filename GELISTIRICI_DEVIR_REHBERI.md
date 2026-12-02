# BricsCAD HAG & CoPre360 birleşik eklentisi

## Geliştirici ve yapay zekâ için devir rehberi

**Son doğrulama:** 30 Kasım 2026

**Yerel ürün sürümü:** 1.6.38 (test sürümü)

**Tabloyu Excel Kaydet:** `TABLOYUEXCELKAYDET` iki karşı köşeyle seçilen
bağlı yatay/düşey çizgilerden hücre ve dikdörtgen birleşimleri çıkarır.
Üst seviye TEXT/MTEXT hücrelere metin olarak kaydedilir; sayı gibi görünenler
de metindir. Görsel aktarımı isteğe bağlıdır: desteklenen hücre içi nesneler
mevcut SVG dönüştürücüsünden geçirilip PNG önizlemeleriyle Excel'e gömülür;
renk değiştirilmez. Desteklenmeyenler bildirilir. Raster görüntüler desteklenmez.
Blok içi metin/attribute türleri kullanıcı seçimine bağlıdır. Ayrı `.xlsx`
dosyaları üzerine yazılmadan kaydedilir. Döndürülmüş çizim, yerel CAD TABLE
nesneleri, blok içi tablo ve dönük metinler desteklenmez.

**Hatch SVG karosu:** Hatch İşlemleri panelindeki SVG Oluştur, seçilen her
hatch'i kaynak çizimi değiştirmeden layer adıyla ayrı SVG karosuna dönüştürür.
QGIS poligon SVG dolgusunda karolar tekrarlanır; kaynak hatch sınırı hedef
poligonun sınırı olarak kullanılmaz. Desen periyodu çizgi/açıklık verilerinden
hesaplanır; sınırlı aramada yaklaşık bulunanlar uyarılır. Gradyan her karoda
yeniden başlar ve ayrıca uyarılır. Geçersiz veya çok yoğun desenler açıkça
bildirilir. Komut blok içindeki hatch'i doğrudan seçmez.
1.6.36'dan itibaren desen çizgileri ve noktaları QGIS SVG dolgu katmanında
`Darbe genişliği` ile ayarlanabilir; `Desen genişliği` karo ölçeğini ayrı
ayarlar. Parametre QGIS'e özgüdür; başka SVG görüntüleyicilerinde çizgiler
görünmeyebilir. Solid ve gradyan karolarda ayarlanacak desen çizgisi yoktur.
Eski SVG'lerin yeni seçenek için tekrar üretilmesi gerekir.

**Polyline genişliği:** Düz ve değişken genişlikli 2B polyline segmentleri,
yayları ve basit eski 2B polyline'lar SVG'ye dolu vektör geometri olarak
aktarılır. Yay sınırları ve segment birleşimleri yaklaşık olduğundan etkilenen
bloklar sonuçta görsel kontrol için belirtilir. 3B kalınlık ve genişlikli
fit/spline tipindeki eski 2B polyline'lar desteklenmez, hata olarak bildirilir.

**Metin ve öznitelik:** SVG işleminde, her blok için bulunan düz metin ve
her Attribute etiketi ayrı seçilir; işaretlenmeyenler aktarılmaz. Üst seviye
tanımlar varsayılan değerini, iç blok referansları kendi öznitelik değerini
kullanır. Metin SVG text olarak aktarılır; font, konum ve görünüm yaklaşık
olabilir ve uyarı verilir. CAD alanları, eğik/sığdırılmış veya dikey metin
ve desteklenmeyen zengin metin parçaları seçildiğinde açıkça raporlanır.

**Devam eden çalışma:** Merkezli, iki uç renkli LINEAR, CYLINDER ve
INVCYLINDER hatch için vektörel SVG desteği ve çizim sırası yerel kaynakta
geliştirilmektedir. Tek renk modunda da kayıtlı iki uç renk kullanılır.
Merkezli INVSPHERICAL, yalnız adasız, 2:1–3,5:1 yatay dikdörtgen sınırda
ve 0°/90° açılarda yaklaşık radial SVG olarak aktarılır. Cupe için
gerçek BricsCAD ve QGIS görüntüleriyle karşılaştırıldı; yaklaşım birebir değildir.
Merkez dışı LINEAR gradyanlar yalnız eksene paralel dikdörtgen sınırda, 0°
ve 90° açılarda ve 0–1 kaydırma aralığında desteklenir. Diğer gradyan
türleri ve diğer merkez dışı seçenekler uyarıyla
doğrusal yaklaşık SVG olarak aktarılır. Orijinal şekil ve kaydırma korunmaz;
çıktı ciddi biçimde farklı görünebilir. Hangi bloklarda bu yöntemin
kullanıldığı sonuç penceresinde ve SVG üzerinde belirtilir. Geçersiz veri
desteklenmeyen geometri ve iki uç dışındaki renk durakları hata vermeye devam eder.
Bu çalışma için GitHub Actions test paketi kullanılır; son GitHub Release
sürümü 1.6.28'dir.

**Gradyan araştırma notu:** Kare INVSPHERICAL örneğinde sarı-beyaz renkler
için kare eşdeğer renk eğrileri iyi sonuç verirken sarı-mavi örnekte aynı
yaklaşım belirgin biçimde farklı çıkmıştır (ortalama maksimum kanal farkı
27,4/255). Tek renk çifti ile elde edilen bir eğri tüm gradyanlara
genellenmemeli; kare ve doğrulanmamış diğer durumlarda yalnız kullanıcıya
bildirilen doğrusal yedek gösterim kullanılmalıdır. Vektörel SVG ve QGIS
uyumluluğu korunmalıdır.

**Temel kaynak commit'i:** `21ac88062c7f042d2993bebb9ceb738d8607d6eb`;
blok işlemleri ve bu rehber hazırlanma tarihinde bu temel commit'ten sonra eklenmiştir.

**Ana depo:** <https://github.com/yalcinsahin53/MyBricscadPlugin>

**Ana geliştirme dalı:** `main`

**Bu makinedeki depo:** `C:\BricsCAD_Plugins\MyBricscadPlugin`

Bu belge, yeni bir geliştiricinin veya yapay zekâ sohbetinin projeyi yeniden
anlatmaya gerek kalmadan devralmasına yardımcı olan teknik durum kaydıdır.
**Kaynak kodu ve güncel Git geçmişi son durumun kaynağıdır:** Bu belge belirli
bir tarihin anlık görüntüsüdür. Her yeni çalışmada önce `git status`, sürüm,
son commit'ler ve ilgili kaynak kodu kontrol edilmeli, bu belgedeki tarihsel
bilgiler güncel gerçeklikle karıştırılmamalıdır.

## 1. Ürün ve değişmeyen proje yaklaşımı

- Ürün, **BricsCAD V26 / Windows x64** için tek bir **HAG & CoPre360 birleşik
  eklentisidir**. Kullanıcı tek ribbon menüsü ve tek kurulum paketi kullanır.
- HAG ve CoPre360 eskiden ayrı geliştirilmiş olsa da aktif geliştirme bu
  depodaki birleşik ürün üzerinden yürütülür. Kaynakların üç projeye ayrılması,
  kullanıcıya üç ayrı ürün sunulduğu anlamına gelmez.
- Teknik olarak üç DLL vardır: birleşik menü, HAG ve CoPre360. `NETLOAD`
  başlangıç dosyası **`BricsCadUnifiedMenu.dll`**'dir; diğer DLL'ler ve
  bağımlılıkları aynı klasörde bulunmalıdır.
- Büyük PDAL runtime ayrı indirilir ve tekrar kullanılır; normal eklenti ZIP'ine
  veya kaynak deposuna dahil edilmez.
- Kullanıcı Türkçe iletişim kuruyor. Kullanıcıya görünen mevcut Türkçe metinleri
  ve önceki işlevleri gerekçesiz değiştirmeyin.
- Kullanıcı, **her yeni geliştirme/test derlemesinde ürün sürümünün artırılmasını**
  istemiştir. Bu artış şu an kaynak dosyasında elle yapılır; CI otomatik
  sürüm artırmaz. Ayrıntılar bölüm 8'de.

## 2. Devralırken ilk kontrol

PowerShell'de:

```powershell
Set-Location C:\BricsCAD_Plugins\MyBricscadPlugin
git status -sb
git remote -v
git --no-pager log -5 --oneline
git --no-pager diff --stat
git --no-pager diff --check
```

1. Kullanıcının veya başka bir oturumun kaydedilmemiş değişikliklerini koruyun;
   habersiz silmeyin, geri almayın veya üzerine yazmayın.
2. Kullanıcının yeni isteği için ilgili kodu ve testleri okuyun; eski konuşma
   özetlerini mevcut kaynak yerine koymayın.
3. Güncel ürün sürümünü
   [`BricsCadUnifiedMenu.csproj`](src/BricsCAD_UnifiedMenu/BricsCadUnifiedMenu.csproj)
   içindeki `Version` değerinden kontrol edin.
4. Github'a gönderme, etiketleme, Release yayımlama ve kurulum paketini
   değiştirme gibi işlemleri kullanıcının mevcut isteğiyle uyumlu yapın.
5. Test sonuçları ile BricsCAD içindeki gerçek kullanıcı/veri testini ayrı
   raporlayın. Başarılı derleme, uygulama içi testin yapıldığı anlamına gelmez.

## 3. Kaynak ağacı ve sorumluluklar

```text
MyBricscadPlugin/
├── .github/workflows/build-release.yml    CI, bundle, artifact ve etiketli Release
├── README.md                              kısa proje/kurulum bilgisi
├── GELISTIRICI_DEVIR_REHBERI.md           bu belge
├── src/
│   ├── BricsCAD_UnifiedMenu/              menü, köprü komutları ve CAD araçları
│   ├── BricsCAD_HAG_Tools/                HAG, LAS ve sınıflandırma
│   └── BricsCAD_CoPre360/                 CoPre proje/panorama araçları
└── tests/LasCompatibility/                LAS/HAG ve isteğe bağlı PDAL testleri
```

[`src/BricsCAD_HAG_Tools/README.md`](src/BricsCAD_HAG_Tools/README.md) eski
bağımsız HAG v0.2 döneminden kalmıştır. LAZ, runtime'ın paket içinde olması ve
doğrudan eski DLL'i NETLOAD etme gibi ifadeleri güncel birleşik ürün için
otorite kabul etmeyin. Bu rehber, güncel kaynak ve ana README kullanılmalıdır.

### 3.1 Birleşik menü ve komut köprüsü

| Dosya | Sorumluluk |
|---|---|
| [`UnifiedMenuExtension.cs`](src/BricsCAD_UnifiedMenu/UnifiedMenuExtension.cs) | BricsCAD eklenti başlangıcı; HAG & CoPre360 ribbon'ı; menüyü yeniden oluşturma; periyodik kontrol. |
| [`ToolBridgeCommands.cs`](src/BricsCAD_UnifiedMenu/ToolBridgeCommands.cs) | Ana DLL'e kayıtlı komutları reflection ile yan DLL'lerdeki komut sınıflarına yönlendirir; yan DLL/bağımlılık çözümlemesi. |
| [`LayerMaintenanceCommands.cs`](src/BricsCAD_UnifiedMenu/LayerMaintenanceCommands.cs) | Kullanılmayan katman araçları: seçilebilir AUDIT/PURGE işlemleri. |
| [`LayerLabelCommands.cs`](src/BricsCAD_UnifiedMenu/LayerLabelCommands.cs) | Seçilen CAD vektörlerine katman adı etiketi. |
| [`BlockExportCommands.cs`](src/BricsCAD_UnifiedMenu/BlockExportCommands.cs), [`BlockDrawingWriter.cs`](src/BricsCAD_UnifiedMenu/BlockDrawingWriter.cs), [`BlockExportFileNames.cs`](src/BricsCAD_UnifiedMenu/BlockExportFileNames.cs) | Seçili blok tanımını ve blok referansını ayrı DWG dosyasına aktarma ve güvenli dosya adı belirleme. |
| [`BlockCenterCommands.cs`](src/BricsCAD_UnifiedMenu/BlockCenterCommands.cs), [`BlockCenterPolicy.cs`](src/BricsCAD_UnifiedMenu/BlockCenterPolicy.cs) | Blok tanımlarının merkezini düzenleme, ortak kullanımları yerinde koruma ve seçim politikası. |
| [`BlockSvgCommands.cs`](src/BricsCAD_UnifiedMenu/BlockSvgCommands.cs), [`BlockSvgWriter.cs`](src/BricsCAD_UnifiedMenu/BlockSvgWriter.cs), [`BlockSvgFileNames.cs`](src/BricsCAD_UnifiedMenu/BlockSvgFileNames.cs) | DWG klasöründen blok tanımı veya model alanını SVG'ye dönüştürme ve dosya çakışmalarını önleme. |
| [`CursorOrbitController.cs`](src/BricsCAD_UnifiedMenu/CursorOrbitController.cs) | İmleç altındaki noktayı merkez alan 3B orbit kontrolü. |

Komut köprüsü önemlidir: Ana menü DLL'i `NETLOAD` edildiğinde kullanıcı
komutlarının o DLL'de kayıtlı olması amaçlanır; köprü ilgili HAG/CoPre metodunu
çağırır. Yeni bir komut eklerken BricsCAD komut kaydı, köprü, ribbon düğmesi ve
yan DLL'in paketlenmesi birlikte değerlendirilmelidir. UnifiedMenu eski bağımsız
CoPre ribbon sekmesini kaldırıp kendi sekmesini oluşturur.

### 3.2 HAG ve sınıflandırma

| Dosya | Sorumluluk |
|---|---|
| [`ClassifyCommands.cs`](src/BricsCAD_HAG_Tools/ClassifyCommands.cs), [`ClassificationForm.cs`](src/BricsCAD_HAG_Tools/ClassificationForm.cs) | `HAGCLASSIFY`, kullanıcı ayarları, seçilen aşamaların sıralanması ve ara dosyalar. |
| [`ClassificationEngine.cs`](src/BricsCAD_HAG_Tools/ClassificationEngine.cs) | HAG sınıflandırma, Noise dışlama, bant sayımları ve yazıcı seçimi. |
| [`GroundGrid.cs`](src/BricsCAD_HAG_Tools/GroundGrid.cs), [`GroundRefiner.cs`](src/BricsCAD_HAG_Tools/GroundRefiner.cs) | XY hücreleri, düşük-Z yüzeyi/zemin modeli ve düzeltme. |
| [`PdalService.cs`](src/BricsCAD_HAG_Tools/PdalService.cs) | Ayrı PDAL runtime, Noise ve Building pipeline'ları, filtrelenmiş sonuçların kaynağa aktarılması. |
| [`VegetationClassificationWriter.cs`](src/BricsCAD_HAG_Tools/VegetationClassificationWriter.cs) | HAG değerine göre Low/High Vegetation sınıfları; mevcut Building/Noise koruması. |
| [`LasRawReader.cs`](src/BricsCAD_HAG_Tools/LasRawReader.cs), [`LasPointRecord.cs`](src/BricsCAD_HAG_Tools/LasPointRecord.cs) | LAS başlığı/nokta kayıtları ve sınıf alanları. |
| [`LasClassifiedWriter.cs`](src/BricsCAD_HAG_Tools/LasClassifiedWriter.cs), [`Las12ClassifiedWriter.cs`](src/BricsCAD_HAG_Tools/Las12ClassifiedWriter.cs), [`VlrBuilder.cs`](src/BricsCAD_HAG_Tools/VlrBuilder.cs) | LAS 1.4 ve legacy 1.2 çıktı, HAG Extra Bytes ve sınıf metadata'sı. |
| [`ClassCodeManager.cs`](src/BricsCAD_HAG_Tools/ClassCodeManager.cs), [`CustomHagBands.cs`](src/BricsCAD_HAG_Tools/CustomHagBands.cs) | Özel HAG kodları, çakışma politikası ve bant tanımları. |
| [`Commands.cs`](src/BricsCAD_HAG_Tools/Commands.cs), `HagForm*.cs`, `HagEngine*.cs` | Eski/genel HAG Tools paneli ve HAG işleme motorları; sınıflandırma penceresiyle aynı işlev değildir. |

HAG Tools ribbon düğmesi kaldırılmıştır; **`HAGTOOLS` klavye komutu hâlâ
vardır**. Genel HAG Tools paneli ile `HAGCLASSIFY` aynı pencere veya birebir
aynı iş akışı değildir. HAG, CoPre veya eski paneli bağımsız, yeni bir ürün
olarak yeniden yapılandırmayın.

### 3.3 CoPre360

| Dosya | Sorumluluk |
|---|---|
| [`CoPreReader.cs`](src/BricsCAD_CoPre360/CoPreReader.cs), [`Models.cs`](src/BricsCAD_CoPre360/Models.cs) | CoPre/AUTOSOLVE kamera kanalları, SQLite pose verileri (`ViewNodes`), JPG panorama ve zaman eşleştirmesi. |
| [`CrsDetector.cs`](src/BricsCAD_CoPre360/CrsDetector.cs), [`ProjCrsEngine.cs`](src/BricsCAD_CoPre360/ProjCrsEngine.cs), `E57MetadataReader.cs`, `LasMetadataReader.cs` | Kamera/proje CRS tespiti, E57/LAS metadata ve PROJ dönüşümleri. |
| [`CrsSelectionDialog.cs`](src/BricsCAD_CoPre360/CrsSelectionDialog.cs) | Hedef CRS seçimi ve dönüşüm kontrolü. |
| [`PaletteManager.cs`](src/BricsCAD_CoPre360/PaletteManager.cs), [`TransientOverlayManager.cs`](src/BricsCAD_CoPre360/TransientOverlayManager.cs) | Çoklu proje paleti, istasyonların gösterilmesi/gizlenmesi/zoom ve CAD overlay yönetimi. |
| [`PanoramaViewerForm.cs`](src/BricsCAD_CoPre360/PanoramaViewerForm.cs), `SelectedVectorManager.cs`, `PassiveWaypointProvider.cs` | Panorama görünümü ve ilgili etkileşim/vektör/waypoint işlevleri. |
| [`Commands.cs`](src/BricsCAD_CoPre360/Commands.cs), `WaypointCommands.cs`, `RibbonManager.cs` | CoPre komutları, başlatma ve ayrı ribbon desteği. |

CoPre işleminde bir proje/AUTOSOLVE klasörü seçilir; panorama kanalı,
veritabanı ve JPG'ler bulunur. Kamera ve proje koordinat sistemi belirlenemiyorsa
içe aktarma kullanıcıya bildirilerek durdurulur. Projeler tek oturumda
birlikte yönetilebilir. Gerçek proje/CRS davranışı örnek veriler ve BricsCAD
üzerinde ayrıca test edilmelidir.

## 4. Kullanıcı arayüzü ve komutlar

Birleşik **HAG & CoPre360** sekmesi:

| Düğme | Komut | İşlev |
|---|---|---|
| HAG Hakkında | `HAGABOUT` | HAG bileşeninin sürüm/bilgi penceresi; ürün sürümüyle aynı olması zorunlu değildir. |
| Sınıflandır | `HAGCLASSIFY` | Nokta Bulutu Sınıflandırma penceresi. |
| CoPre360 | `COPRE360PALETTE` | CoPre paletini açar. |
| Kullanılmayan Layer Düzenleme | `UNUSEDLAYERTOOLS` | AUDIT/PURGE işlemleri. |
| Etiket Oluştur | `ETIKETOLUSTUR` | Seçili vektörlerin katman adı etiketi. |
| Blok İşlemleri | `BLOKLARIDISAAKTAR` | Seçili blok tanımlarını seçilen klasöre ayrı DWG dosyaları olarak aktarır. |
| Blok Merkezi Düzenle | `BLOKMERKEZDUZENLE` | Seçili blok tanımlarını geometri sınır kutusunun merkezine göre düzenler. |
| 3D Döndürme | `CURSORORBITTOGGLE` | Shift + orta tuşla imleç merkezli orbit aç/kapat. |

Ek komutlar: `HAGTOOLS`, `HAGCOPREMENU`/`UNIFIEDTOOLSMENU`,
`CURSORORBITON`, `CURSORORBITOFF`, `COPRE360`, `COPRE360OPEN`,
`COPRE360ZOOM`, `COPRE360CLEAR`, `COPRE360VPON`, `COPRE360VPOFF`,
`COPRE360SHOW`, `COPRE360HIDE`, `COPRE360REFRESH`, `COPRE360RIBBON`,
`COPRE360PALETTECLOSE`, `COPRE360ABOUT`. `COPRE360WPSIZE` ayrıca CoPre
kaynaklarında tanımlıdır; köprü dosyasında aynı adda kayıt görülmediğinden
yalnız ana DLL NETLOAD senaryosunda kullanılabilirliğini varsaymayın.

Blok aktarımında seçim sağ tıklama/Enter ile tamamlanır, ardından klasör
seçilir. Aynı tanım birden çok kez seçilse bile bir DWG üretilir; mevcut dosya
korunur ve yeni ad `_1`, `_2` şeklinde numaralandırılır. Dinamik bloklarda
seçili örneğin görünümü, konumu veya attribute değerleri değil, orijinal
blok tanımı aktarılır. Çıktı model alanında patlatılmış çizim yerine aynı
isimli tanımı kullanan bir blok referansı bulunur; öznitelik değerleri kaynak
örnekten değil tanımın varsayılan değerlerinden oluşturulur. Dış referanslar ve Windows dosya adı olarak geçersiz
blok isimleri raporlanır. Gerçek DWG/BricsCAD testi ayrıca gereklidir.

Blok merkezi düzenleme, seçimden sonra kullanıcıya merkez sınır kutusu
dışındaysa düzenleme veya seçili tüm uygun blokları merkezleme seçeneklerini
sunar. Hedef, blok tanımının yerel eksenlerine hizalı 3B geometri sınır
kutusunun merkezidir; alan ağırlıklı geometrik ağırlık merkezi değildir.
Her seçili tanım bir kez işlenir; aynı tanımın seçilmemiş kullanımları dahil
tüm kullanımlarda ekleme noktası güncellenirken çizimdeki geometri konumunun
korunması amaçlanır. Dinamik, anonim, XREF, MINSERT/dizi, öznitelikli veya
tanım başlangıcı sıfırdan farklı bloklar güvenlik nedeniyle atlanır ve
raporlanır. Her tanım ayrı transaction içinde işlenir; hata o tanımın
değişikliklerini geri alır. Gerçek çizimde denemeden önce yedek alın.

## 5. Nokta bulutu sınıflandırması: mevcut sözleşme

### Seçenekler ve sıra

Pencerede üstten alta **Yansıma Noktaları (Noise)**, **HAG Sınıflandırma**,
**Build**, **Low Vegetation**, **High Vegetation** vardır. İlk açılışta HAG
seçili, diğerleri seçili değildir. Her yöntem tek başına veya diğerleriyle
seçilebilir. Birlikte seçilen aşamaların işleme sırası:

```text
Noise → HAG → Build → Low Vegetation → High Vegetation
```

HAG seçili değilken Build veya vegetation seçilirse HAG zemini/değerleri yine
**geçici hesaplama aşaması** olarak üretilir; bu, tek başına HAG sınıflarının
nihai çıktı olarak seçildiği anlamına gelmez.

| Yöntem | Çıktı / karar |
|---|---|
| Noise | PDAL Statistical Outlier Removal veya Radius; LAS class **7**. |
| HAG | Noktanın Z değeri eksi kendi XY hücresindeki hesaplanan `GroundZ`; kullanıcı sınırlarına göre özel HAG sınıfı ve metre cinsinden HAG Extra Bytes. |
| Build | HAG yüksekliği, PDAL kümeleme ve planarity koşullarına uyan adaylar class **6**. |
| Low Vegetation | HAG aralığına göre class **3**. |
| High Vegetation | HAG alt eşiğine göre class **5**. |

Build ve vegetation kodu vardır; kullanıcı gerçek verilerle bu fonksiyonların
ayrı algoritmik geliştirilmesine devam edeceğini belirtmiştir. Mevcut kodu
nihai doğruluk veya tüm sahalarda doğrulanmış çözüm gibi sunmayın.

### Class 7 önceliği

- Girdide önceden bulunan **veya** yeni Noise aşamasında üretilen class 7
  noktaları, Noise hariç diğer sınıflandırmalara girmez ve class 7 olarak kalır.
- Mevcut class 7 noktaları Noise'un komşuluk hesabından da filtrelenir.
- HAG zemin grid ve refinement taramalarında bu noktalar dışlanır; HAG bant
  sayımına katılmaz, çıktıda orijinal sırada tutulur ve HAG değeri **NaN /
  no-data** yazılır. Tümü Noise ise HAG istatistikleri hesaplanmaz.
- Building pipeline'ında `Classification != 7` filtrelemesi cluster ve
  covariance hesaplarından **önce** yapılır. Sonuçta filtrelenmiş kayıtlar
  kaynak nokta sırasına geri eşlenir; sayı ve koordinat kontrolleri vardır.
- Vegetation yazıcısı class 7 ve mevcut class 6'yı korur. HAG seçilmemişse
  mevcut diğer ilgili sınıfların korunması da dikkate alınır.
- Bu kuralları değiştirirken yalnızca nihai sınıf kodunu kontrol etmek yeterli
  değildir: Noise noktalarının zemin, komşuluk ve geometri hesaplarına
  girmemesi de test edilmelidir.

### Girdi, çıktı ve sınırlamalar

- Sınıflandırma akışı sıkıştırılmamış `.las` bekler. PDAL Noise/Building,
  waveform point format 4, 5, 9, 10 girdilerini reddeder. LAZ desteğini mevcut
  kabul etmeyin.
- HAG çıktısı iki profil sunar: **LAS 1.4**, PF6+ ve varsayılan olarak 222+
  özel kodlar; **LAS 1.2 / PF3**, özel kodlar 20–31, en fazla 12 HAG sınıfı.
  LAS 1.2 yazıcısı kayıpsız koruyamayacağı ek nokta boyutlarını reddeder.
- HAG 1.4 yazıcısı kendi header ve VLR'lerini oluşturur; tüm kaynak VLR/EVLR
  ve metadata alanlarının korunduğunu varsaymayın. LAS 1.2 dönüşümü de format
  sınırlarına tabidir. Değişikliklerde gerçek veri ve hedef yazılımla doğrulayın.
- Noise/Building ve vegetation sonuçlarının kaynak LAS yapısını koruma
  kontrolleri vardır; bunları HAG format dönüşümüyle karıştırmayın.
- Önceden bulunan özel HAG kodlarıyla çakışmada `ClassCodeManager`, boş bir
  222–255 kodu seçebilir ve uyarı üretir; sabit bant/kod eşleşmesi varsaymayın.
- Çıktı adı kaynak klasöründe üretilir. Mevcut aynı adlı çıktıların üzerine
  yazılabildiği akışlar vardır; gerçek testte kaynak veriyi yedekleyin ve çıktı
  klasörünü kontrol edin. Büyük dosyalarda ara LAS'lar için boş alan bırakın.

Varsayılan değerler ve tüm doğrulamalar için
[`ClassificationForm.cs`](src/BricsCAD_HAG_Tools/ClassificationForm.cs)
esas alınır. 1.6.21 anlık görüntüsünde örnek değerler: HAG sınırları
`0.30, 1.00, 2.00 m`; hücre `1 m`; SOR `K=8`, çarpan `2`; Building
minimum yükseklik `2 m`; Low Vegetation `[0.05, 0.50) m`; High Vegetation
`>= 2 m`. Bunlar kullanıcı tarafından değiştirilebilir ve doğruluk garantisi
değildir.

## 6. Geliştirme ve derleme ortamı

- Windows x64, BricsCAD V26; C# / .NET `net8.0-windows`, WinForms ve menüde
  WPF/ribbon API'leri.
- Projeler NuGet'ten `BricsCAD.26.NET` **26.2.3** derleme referansı kullanır;
  BricsCAD'e ait managed DLL'ler dağıtım paketine dahil edilmez.
- CoPre bağımlılıkları arasında `Microsoft.Data.Sqlite` **9.0.9** ve
  `SharpProj` **9.5001.295** bulunur. Paket ayrıca native SQLite/PROJ
  varlıklarını içerir. Güncel sürümler için `.csproj` dosyalarını esas alın.
- GitHub Actions `windows-latest` ve .NET 8 SDK kullanır. Yerel SDK/runtime
  sürümleri makineye göre farklı olabilir; yerel başarılı build, GitHub ve
  BricsCAD testi yerine geçmez.
- HAG ve CoPre DLL'lerinin kendi iç bileşen sürümleri vardır (`0.5.9`,
  `0.8.0`); bunları ürün sürümü 1.6.21 ile karıştırmayın.
  UnifiedMenu `AssemblyVersion` değeri de ürün `Version` değerinden ayrıdır.

### Yerel derleme

Depo kökünden üç projenin Release çıktısını doğrulamak için:

```powershell
dotnet build .\src\BricsCAD_HAG_Tools\BricsCadHag.csproj -c Release
dotnet build .\src\BricsCAD_CoPre360\BricsCadCoPre360.csproj -c Release
dotnet build .\src\BricsCAD_UnifiedMenu\BricsCadUnifiedMenu.csproj -c Release
```

Dağıtım için `dotnet publish -r win-x64 --self-contained false` ile üç proje
ayrı yayınlanır ve bundle birleştirilir. Tam komutlar
[`README.md`](README.md) ve otomatik paketlemenin gerçek kaynağı olan
[`build-release.yml`](.github/workflows/build-release.yml) içindedir.
Tek bir DLL'in üretilmiş olması eksiksiz kurulum ZIP'i anlamına gelmez.

## 7. PDAL runtime: ayrı ve tekrar kullanılabilir

Runtime sürümü **PDAL 2.10.2**, arşiv adı `PDAL-runtime-2.10.2.zip`.
Dağıtım kaynağı:
<https://github.com/yalcinsahin53/VeriTabaniYonetimi/releases/tag/pdal-runtime-v2.10.2>.
Kod bu URL'den otomatik indirmeye güvenmez; arşivin sağlanması gerekir.

Hazır kurulum yolu:

```text
%LOCALAPPDATA%\ZumiMuhendislik\BricsCADHAG\PDAL-2.10.2\Library\bin\pdal.exe
```

İlk hazırlıkta kod arşivi `HAGTOOLS_PDAL_RUNTIME_ARCHIVE` ortam değişkeninde,
`%LOCALAPPDATA%\ZumiMuhendislik\BricsCADHAG`, kullanıcının `Downloads`
klasöründe veya eklentinin `Runtime` klasöründe arar. Çıkarma sonrası
`conda-unpack` çalıştırılır ve hazır işareti oluşturulur.
`HAGTOOLS_PDAL_EXE` mevcut bir `pdal.exe` için açık yol sağlayabilir.
Kesin arama ve hata davranışı için
[`PdalService.cs`](src/BricsCAD_HAG_Tools/PdalService.cs) kontrol edilmelidir.
Runtime'ı geliştirme RAR/normal eklenti ZIP'ine taşımayın; gizli anahtar veya
kişisel verileri de depoya eklemeyin.

## 8. Sürüm, GitHub Actions ve dağıtım

### Sürüm kuralları

1. Yeni bir geliştirme/test paketi hazırlamadan önce
   [`BricsCadUnifiedMenu.csproj`](src/BricsCAD_UnifiedMenu/BricsCadUnifiedMenu.csproj)
   içindeki `Version` değerini artırın. Yerel 1.6.28'den sonraki örnek
   `1.6.29`'dur; önce gerçek güncel sürümü kontrol edin.
2. `FileVersion` bu değerden `$(Version).0` olarak türetilir. CI ZIP adı ve
   `PackageContents.xml` `AppVersion` değerini de proje sürümünden alır.
3. **Otomatik artış yoktur:** aynı commit'i yeniden çalıştırmak aynı ürün
   sürümünü üretir. Bu sınırlamayı kullanıcıya yanlışlıkla otomatik diye
   anlatmayın.
4. Bir Release etiketi `bricscad-unified-menu-vX.Y.Z` biçimindedir ve proje
   sürümüyle aynı olmalıdır; CI uyuşmazlığı hata olarak durdurur.
5. Yalnız dokümantasyon değişikliğinde yeni paket gerekip gerekmediğini
   kullanıcının isteğine ve duruma göre değerlendirin; yeni test paketi
   verilecekse sürümü artırma kuralını uygulayın.

### CI davranışı

[`build-release.yml`](.github/workflows/build-release.yml):

1. `main` push, `main` pull request, elle çalıştırma veya uygun sürüm etiketi
   ile tetiklenir.
2. Windows'ta .NET 8 kurar; LAS/HAG regresyonlarını çalıştırır.
   Blok dışa aktarma dosya adı/çakışma testleri de çalıştırılır.
3. HAG, CoPre360 ve UnifiedMenu projelerini aynı depodan restore/publish eder.
4. DLL'leri ve gerekli bağımlılıkları tek
   `BricsCAD-HAG-CoPre360.bundle\Contents\Win64` altında toplar; BricsCAD
   derleme DLL'lerini ayıklar, gerekli dosyaları kontrol eder ve ZIP üretir.
5. Her başarılı build `BricsCAD-HAG-CoPre360-Unified-Menu` adlı **artifact**
   üretir; saklama süresi 30 gündür. Artifact genellikle GitHub'a giriş
   gerektirir ve son kullanma tarihi vardır.
6. Sadece eşleşen sürüm etiketiyle çalıştırıldığında GitHub **Release** üretir.
   `main` push, tek başına kalıcı Release oluşturmaz.

Gerçek PDAL runtime CI'ya indirilmediğinden GitHub'daki varsayılan test adımı
PDAL Noise/Building entegrasyon testlerini çalıştırmaz. Başarılı CI yalnız
çalıştırdığı testleri doğrular.

### Kullanıcıya ZIP teslim kontrolü

1. Kullanıcı istediğinde değişiklikleri uygun commit ile gönderin. Önce
   uzak dalı ve çalışma ağacını kontrol edin; başka çalışmaları ezmeyin.
2. GitHub Actions çalışmasının **istenen commit'e** ait olduğunu ve başarılı
   bittiğini doğrulayın.
3. Artifact'i indirin; ZIP içinde menü/HAG/CoPre DLL'lerini ve yerel
   bağımlılıkları, `PackageContents.xml` sürümünü ve menü DLL dosya sürümünü
   kontrol edin. PDAL arşivi normal pakette olmamalıdır.
4. Kullanıcıya indirilebilir ZIP, Actions bağlantısı, sürüm, kurulum/NETLOAD
   adımları, test kapsamı ve yapılmamış gerçek uygulama testlerini bildirin.
   Artifact ve Release arasındaki farkı, gerekirse son kullanma tarihini belirtin.
5. Ürüne ait ZIP'i runtime ZIP'iyle karıştırmayın. Runtime kuruluysa yeniden
   indirmek gerekmez.

## 9. Kurulum ve gerçek uygulama testi

1. BricsCAD'i kapatın; eski yüklü DLL'lerin yeni dosyalarla karışmamasına
   dikkat edin.
2. Üretilen ZIP'i çıkarın; `BricsCAD-HAG-CoPre360.bundle` klasörünü bütünüyle
   `%APPDATA%\Bricsys\ApplicationPlugins` altına koyabilirsiniz.
3. BricsCAD V26'yı başlatın. Elle yüklemede `NETLOAD` komutuyla bundle içindeki
   `Contents\Win64\BricsCadUnifiedMenu.dll` dosyasını seçin. Yan DLL'leri ayrı
   klasörlere taşımayın.
4. Ribbon'ın ve `HAGCLASSIFY` komutunun açıldığını kontrol edin. Noise için
   daha önce kurulmuş PDAL runtime veya ayrı runtime arşivi gerekir.
5. Yedeklenmiş küçük gerçek LAS üzerinde önce yalnız Noise, ardından Noise +
   HAG deneyin; class 7 sayısını, nokta sayısını, sırasını ve HAG no-data
   davranışını bağımsız bir LAS okuyucuyla inceleyin.
6. Mevcut class 7 içeren LAS, yalnız HAG ve tekli/çoklu Build/vegetation
   kombinasyonlarını ayrı ayrı deneyin. Zemin değerlerinin Noise noktalarından
   etkilenmediğini gerçek veride karşılaştırın.
7. CoPre projesi/CRS, panorama, layer araçları ve orbit gibi değişiklikle
   ilgili diğer yüzeylerde gerektiği kadar duman testi yapın.

HAG 1.2 ve 1.4 çıktılarını hedef üçüncü taraf uygulamada ayrıca test edin.
CI veya sentetik fixture başarısı, her hedef okuyucuyla uyumluluk garantisi
değildir.

## 10. Testler ve bilinen kapsam

[`tests/LasCompatibility/Program.cs`](tests/LasCompatibility/Program.cs)
üretim HAG projesini kullanır; BricsCAD uygulamasının çalışması gerekmez.
Fixture klasörü boş/yeni olmalıdır; eski çıktıların varlığı bazı testlerin
yeniden çalışmasını engelleyebilir. Örneğin:

```powershell
Set-Location C:\BricsCAD_Plugins\MyBricscadPlugin
$fixtures = Join-Path $env:TEMP ("hag-las-" + [guid]::NewGuid().ToString("N"))
dotnet run --project .\tests\LasCompatibility\LasCompatibility.csproj -c Release -- $fixtures
# PDAL runtime hazırsa, aynı fixture klasörü üzerinde:
dotnet run --project .\tests\LasCompatibility\LasCompatibility.csproj -c Release --no-build -- --test-pdal-noise $fixtures
```

İlk komutun başarıyla tamamlandığını kontrol edin; hata varsa ikinci komutu
çalıştırmayın. Testler, LAS 1.2/1.4, örnek PF0/2/3/7, HAG değerleri,
class 7/NaN, bayraklar, GPS/RGB ve sentetik class koruma durumlarını kapsar.
PDAL komutu ayrıca SOR/radius, Noise sonrası HAG, mevcut Noise'un komşuluk ve
bina kümesi hesaplarından dışlanması ve tümü Noise senaryolarını çalıştırır.
İsteğe bağlı `laspy` kontrolü ve ek araçlar
[`tests/LasCompatibility/README.md`](tests/LasCompatibility/README.md)
içindedir. Test fixture'ları ve kişisel nokta bulutları Git'e eklenmemelidir.

Testler BricsCAD UI otomasyonu değildir; büyük gerçek veride performans,
gerçek saha doğruluğu, her kombinasyonun kullanıcı arayüzünden uçtan uca
çalışması, CoPre projesi ve üçüncü taraf LAS uyumluluğu ayrıca doğrulanmalıdır.

Blok aktarımının Windows dosya adı/mevcut dosya koruma ve blok merkezi seçim
politikası testleri:

```powershell
dotnet run --project .\tests\BlockExport\BlockExport.csproj -c Release
```

Bu testler gerçek CAD seçimini, blok geometrisinin konumunun korunmasını veya
üretilen DWG'nin BricsCAD'de açılmasını sınamaz.

[`tests/BlockCadIntegration`](tests/BlockCadIntegration) ayrı bir BricsCAD
oturumunda çalıştırılabilecek CAD entegrasyon testidir. Çıktı DWG'sini yeniden
açarak blok referansını, iç içe blokları, başlangıç noktasını, birimleri ve
varsayılan özniteliği kontrol eder. Gerçek çizimle isteğe bağlı kontrol ve
çalıştırma adımları test klasöründeki README'dedir. GitHub CI'da BricsCAD
kurulu olmadığından bu CAD entegrasyon testi orada çalıştırılmaz.

## 11. Referans geçmişi ve açık durum

Bu bölüm gelecekte değişebilir; tarihleri ve commit'leri kontrol edin:

- `c4fd61d`: birleşik repo ve üç kaynak projenin başlangıcı.
- `c8b832d`: Noise önceliği, class 7 dışlama ve LAS regresyonları.
- `21ac880`: ürün sürümü 1.6.21; paket sürümü proje sürümünden alınır.
- 1.6.22 çalışması: Blok İşlemleri düğmesi ve ayrı DWG aktarımı.
- 1.6.23 çalışması: Blok Merkezi Düzenle; BricsCAD içinde manuel test edilmedi.
- 1.6.24 çalışması: DWG dışa aktarma artık model alanında blok referansı içerir;
  BricsCAD V26 üzerinde sentetik ve gerçek çizimde beş blok tanımı ile test edildi.
- 1.6.25 çalışması: `BLOKSVGOLUSTUR` DWG klasöründen SVG üretir; kapsam,
  yaklaşık çizgi gösterimi ve desteklenmeyen nesneler ana README'de açıklanır.
  CAD içi `BLOCKSVGTEST` sentetik örnek ve isteğe bağlı DWG klasörüyle çalışır.
  Sabit RGB, QGIS SVG önbelleğiyle test edilmiştir; QGIS parametreli renk
  kontrolleri kullanılmaz.
- 1.6.26 çalışması: XY düzlemindeki SOLID hatch sınırları ve Normal, Outer,
  Ignore dolgu stilleri SVG'ye aktarılır; desenli ve gradyanlı hatch'ler
  raporlanır. Metin filtreleme bu sürüme dahil değildir. Gerçek hatch örnekleri
  `BLOCK_SVG_HATCH_SAMPLE` ortam değişkeni ile CAD testinde sınanabilir.
- 1.6.27 çalışması: desenli hatch'lerde BricsCAD tarafından hesaplanmış
  çizgi/noktalar SVG'ye aktarılır; 100.000 çizgiden yoğun ve desteklenmeyen
  nesne içeren desenler raporlanır. Gradyan hatch henüz desteklenmez.
- 1.6.28 çalışması: desenli hatch arka planında üretilen SOLID parçaları
  kendi renkleri ve çizim sıraları korunarak aktarılır.
- [1.6.21 GitHub Actions çalışması](https://github.com/yalcinsahin53/MyBricscadPlugin/actions/runs/46417403811):
  derleme ve CI LAS/HAG testleri başarılı. Bu bir **test artifact'i**, otomatik
  olarak kalıcı Release değil.
- Önceki geliştirme sırasında gerçek PDAL 2.10.2 ile sentetik Noise/Building
  regresyonları yerelde başarılı çalıştırıldı. Bu, BricsCAD içinde kullanıcının
  kendi gerçek verisiyle doğrulama yapıldığı anlamına gelmez.
- 1.6.21 paketi verildikten sonra bu rehber hazırlanırken gerçek BricsCAD testi
  veya sonuçları bu sohbet bağlamında henüz bildirilmemiştir. Kullanıcı test
  sonuçlarını bildirirse bu durumu ve ilgili sonraki işleri güncelleyin.
- Sonraki geliştirme odağı kullanıcının yönlendirmesine bağlıdır; özellikle
  Build, Low Vegetation ve High Vegetation doğruluğu kullanıcı tarafından
  ayrıca ele alınacaktır. İstek gelmeden bunların davranışını yeniden
  tasarlamayın.

## 12. Bu belge nasıl güncellenir?

Mimari, komut, sürüm, bağımlılık, test veya dağıtım davranışı değişince ilgili
bölümleri aynı değişiklikle güncelleyin. Tamamlanmış testleri yalnız gerçekte
çalıştırıldıkları kapsamda, tarihi ve sınırlamalarıyla kaydedin. Kullanıcıdan
gelen yeni talepleri yapılmış gibi yazmayın; bağlantıların hedeflerini ve
kod yollarını kontrol edin. Geçici fixture'ları veya oturum içi yerel indirme
yollarını kalıcı sürüm kaynağı olarak belgelendirmeyin.
