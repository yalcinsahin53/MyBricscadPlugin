using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Bricscad.Ribbon;
using Bricscad.Windows;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;
using WinFormsTimer = System.Windows.Forms.Timer;

[assembly: ExtensionApplication(typeof(BricsCadUnifiedMenu.UnifiedMenuExtension))]
[assembly: CommandClass(typeof(BricsCadUnifiedMenu.UnifiedMenuExtension))]

namespace BricsCadUnifiedMenu;

public sealed class UnifiedMenuExtension : IExtensionApplication
{
    private const string UnifiedTabId = "HAG_COPRE360_UNIFIED_TAB";
    private const string LegacyCoPreTabId = "COPRE360_RIBBON_TAB";
    private WinFormsTimer? _timer;
    private static RibbonButton? _orbitButton;

    public void Initialize()
    {
        TryEnsureMenu();

        _timer = new WinFormsTimer { Interval = 500 };
        _timer.Tick += OnTimerTick;
        _timer.Start();

        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            "\nHAG & CoPre360 birleşik menüsü yüklendi. Klavye komutları: HAGABOUT, HAGTOOLS, COPRE360.");
    }

    public void Terminate()
    {
        CursorOrbitController.Shutdown();
        if (_timer is null) return;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _timer.Dispose();
        _timer = null;
    }

    [CommandMethod("HAGCOPREMENU")]
    [CommandMethod("UNIFIEDTOOLSMENU")]
    public void RestoreMenu()
    {
        TryEnsureMenu();
        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            "\nHAG & CoPre360 birleşik ribbon menüsü kontrol edildi/oluşturuldu.");
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        // CoPre360 burada başlatılmaz; panel yalnız kullanıcı düğmeye/komuta bastığında açılır.
        CursorOrbitController.Pulse();
        TryEnsureMenu();
    }

    private static void TryEnsureMenu()
    {
        try
        {
            if (RibbonServices.RibbonPaletteSet == null)
                RibbonServices.CreateRibbonPaletteSet();

            var ribbon = RibbonServices.RibbonPaletteSet?.RibbonControl;
            if (ribbon == null) return;

            // CoPre360'ın kendi kaynak koduna dokunmadan yalnız eski bağımsız sekmeyi kaldırır.
            // PaletteSet, komutlar ve bütün CoPre360 fonksiyonları çalışmaya devam eder.
            var legacy = ribbon.Tabs.FirstOrDefault(t =>
                string.Equals(t.Id, LegacyCoPreTabId, StringComparison.OrdinalIgnoreCase));
            if (legacy != null)
                ribbon.Tabs.Remove(legacy);

            if (ribbon.Tabs.Any(t =>
                string.Equals(t.Id, UnifiedTabId, StringComparison.OrdinalIgnoreCase)))
                return;

            var hagPanelSource = new RibbonPanelSource
            {
                Id = "HAG_UNIFIED_PANEL_SOURCE",
                Name = "HAG",
                Title = "HAG"
            };
            var hagRow = new RibbonRowPanel();
            hagRow.Items.Add(CreateButton(
                "HAG_UNIFIED_BTN_ABOUT",
                "HAG Hakkında",
                "Yüklü HAG Tools sürüm bilgisini gösterir.",
                "HAGABOUT",
                IconKind.Information));
            hagPanelSource.Items.Add(hagRow);

            var classifyPanelSource = new RibbonPanelSource
            {
                Id = "CLASSIFY_UNIFIED_PANEL_SOURCE",
                Name = "Sınıflandırma",
                Title = "Sınıflandırma"
            };
            var classifyRow = new RibbonRowPanel();
            classifyRow.Items.Add(CreateButton(
                "CLASSIFY_UNIFIED_BTN_RUN",
                "Sınıflandır",
                "Nokta Bulutu Sınıflandırma penceresini açar.",
                "HAGCLASSIFY",
                IconKind.HagTools));
            classifyPanelSource.Items.Add(classifyRow);

            var coprePanelSource = new RibbonPanelSource
            {
                Id = "COPRE_UNIFIED_PANEL_SOURCE",
                Name = "COPRE360",
                Title = "COPRE360"
            };
            var copreRow = new RibbonRowPanel();
            copreRow.Items.Add(CreateButton(
                "COPRE_UNIFIED_BTN_OPEN",
                "CoPre360",
                "CoPre360 gezdirilebilir panelini açar. Panel zaten açıksa işlem yapmaz.",
                "COPRE360PALETTE",
                IconKind.CoPre360));
            coprePanelSource.Items.Add(copreRow);

            var editingPanelSource = new RibbonPanelSource
            {
                Id = "EDITING_UNIFIED_PANEL_SOURCE",
                Name = "Düzenleme Araçları",
                Title = "Düzenleme Araçları"
            };
            var editingRow = new RibbonRowPanel();
            editingRow.Items.Add(CreateButton(
                "EDITING_UNUSED_LAYER_BTN",
                "Kullanılmayan Layer Düzenleme",
                "Aktif çizimde AUDIT ve kullanılmayan layer PURGE işlemlerini seçerek sırayla çalıştırır.",
                "UNUSEDLAYERTOOLS",
                IconKind.LayerCleanup));
            editingRow.Items.Add(CreateButton(
                "EDITING_LAYER_LABEL_BTN",
                "Etiket Olustur",
                "Secilen vektorlerin layer adini Arial metni olarak uygun konuma yerlestirir.",
                "ETIKETOLUSTUR",
                IconKind.Label));
            editingRow.Items.Add(CreateButton(
                "EDITING_TABLE_EXCEL_BTN", "Tabloyu Excel Kaydet",
                "İki köşeyle seçilen çizgi ve metin tablolarını Excel dosyalarına kaydeder.",
                "TABLOYUEXCELKAYDET", IconKind.BlockExport));
            editingPanelSource.Items.Add(editingRow);

            var blockPanelSource = new RibbonPanelSource
            {
                Id = "BLOCK_UNIFIED_PANEL_SOURCE",
                Name = "Blok İşlemleri",
                Title = "Blok İşlemleri"
            };
            var blockRow = new RibbonRowPanel();
            blockRow.Items.Add(CreateButton(
                "BLOCK_EXPORT_BTN",
                "Blok İşlemleri",
                "Seçilen blok tanımlarını adlarına göre ayrı DWG dosyalarına kaydeder.",
                "BLOKLARIDISAAKTAR",
                IconKind.BlockExport));
            blockRow.Items.Add(CreateButton(
                "BLOCK_CENTER_BTN",
                "Blok Merkezi Düzenle",
                "Seçilen blokların ortak tanımlarında merkezi geometriye göre düzenler.",
                "BLOKMERKEZDUZENLE",
                IconKind.BlockCenter));
            blockRow.Items.Add(CreateButton(
                "BLOCK_SVG_BTN",
                "SVG Oluştur",
                "DWG klasöründeki blokları QGIS uyumlu SVG dosyalarına dönüştürür.",
                "BLOKSVGOLUSTUR",
                IconKind.BlockExport));
            blockPanelSource.Items.Add(blockRow);

            var hatchPanelSource = new RibbonPanelSource
            {
                Id = "HATCH_UNIFIED_PANEL_SOURCE",
                Name = "Hatch İşlemleri",
                Title = "Hatch İşlemleri"
            };
            var hatchRow = new RibbonRowPanel();
            hatchRow.Items.Add(CreateButton(
                "HATCH_SVG_BTN", "SVG Oluştur",
                "Seçilen hatch nesnelerinden QGIS dolgu SVG karoları oluşturur.",
                "HATCHSVGOLUSTUR", IconKind.BlockExport));
            hatchPanelSource.Items.Add(hatchRow);

            var navigationPanelSource = new RibbonPanelSource
            {
                Id = "NAVIGATION_UNIFIED_PANEL_SOURCE",
                Name = "Gezinme Araçları",
                Title = "Gezinme Araçları"
            };
            var navigationRow = new RibbonRowPanel();
            _orbitButton = CreateButton(
                "NAVIGATION_CURSOR_ORBIT_BTN",
                "3D Döndürme (Kapalı)",
                "Shift + orta tuş sürüklemesini imleç altındaki noktayı merkez alan 3B döndürme olarak açar/kapatır.",
                "CURSORORBITTOGGLE",
                IconKind.Orbit);
            navigationRow.Items.Add(_orbitButton);
            navigationPanelSource.Items.Add(navigationRow);

            var tab = new RibbonTab
            {
                Id = UnifiedTabId,
                Title = "HAG & CoPre360",
                IsContextualTab = false
            };
            tab.Panels.Add(new RibbonPanel { Source = hagPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = classifyPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = coprePanelSource });
            tab.Panels.Add(new RibbonPanel { Source = editingPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = blockPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = hatchPanelSource });
            tab.Panels.Add(new RibbonPanel { Source = navigationPanelSource });
            ribbon.Tabs.Add(tab);
            UpdateOrbitButtonState(CursorOrbitController.Enabled);
        }
        catch
        {
            // Menü oluşturma sorunu hiçbir zaman mevcut klavye komutlarını engellememelidir.
        }
    }

    internal static void UpdateOrbitButtonState(bool enabled)
    {
        if (_orbitButton == null) return;
        _orbitButton.Text = enabled ? "3D Döndürme (Açık)" : "3D Döndürme (Kapalı)";
        _orbitButton.Name = _orbitButton.Text;
        _orbitButton.ToolTip = enabled
            ? "Aktif: Shift + orta tuş, imleç altındaki noktayı merkez alarak döndürür. Kapatmak için tıklayın."
            : "Pasif: BricsCAD'in varsayılan Shift + orta tuş davranışı geçerlidir. Açmak için tıklayın.";
    }

    private static RibbonButton CreateButton(
        string id,
        string text,
        string tooltip,
        string command,
        IconKind iconKind)
    {
        ImageSource small = IconFactory.Create(iconKind, 16);
        ImageSource large = IconFactory.Create(iconKind, 32);
        return new RibbonButton
        {
            Id = id,
            Name = text,
            Text = text,
            ToolTip = tooltip,
            ShowText = true,
            ShowImage = true,
            Image = small,
            LargeImage = large,
            Size = RibbonItemSize.Large,
            CommandHandler = string.Equals(command, "COPRE360PALETTE", StringComparison.OrdinalIgnoreCase)
                ? new CoPrePaletteCommandHandler()
                : new CadCommandHandler(command),
            CommandParameter = command
        };
    }

    private sealed class CadCommandHandler : ICommand
    {
        private readonly string _command;
        public CadCommandHandler(string command) => _command = command;
        public bool CanExecute(object? parameter) => true;
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public void Execute(object? parameter)
        {
            try
            {
                var doc = BcadApplication.DocumentManager.MdiActiveDocument;
                doc?.SendStringToExecute(_command + " ", true, false, false);
            }
            catch { }
        }
    }

    private sealed class CoPrePaletteCommandHandler : ICommand
    {
        public bool CanExecute(object? parameter) => true;
        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public void Execute(object? parameter)
        {
            try
            {
                if (ToolBridgeCommands.IsCoPrePaletteVisible()) return;
                BcadApplication.DocumentManager.MdiActiveDocument?
                    .SendStringToExecute("COPRE360PALETTE ", true, false, false);
            }
            catch { }
        }

    }

    private enum IconKind { HagTools, Information, CoPre360, LayerCleanup, Label, Orbit, BlockExport, BlockCenter }

    private static class IconFactory
    {
        public static ImageSource Create(IconKind kind, double size)
        {
            var group = new DrawingGroup();
            var transparent = Brushes.Transparent;
            var border = new Pen(new SolidColorBrush(Color.FromRgb(38, 57, 77)), Math.Max(1, size / 18));
            border.Freeze();

            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromRgb(247, 249, 252)),
                border,
                new RectangleGeometry(new Rect(1, 1, size - 2, size - 2), size * 0.14, size * 0.14)));

            if (kind == IconKind.HagTools)
            {
                AddRect(group, size * .18, size * .62, size * .64, size * .16, Color.FromRgb(82, 149, 70));
                AddRect(group, size * .18, size * .44, size * .64, size * .14, Color.FromRgb(205, 155, 74));
                AddRect(group, size * .18, size * .27, size * .64, size * .13, Color.FromRgb(84, 157, 211));
                var arrowPen = new Pen(new SolidColorBrush(Color.FromRgb(37, 69, 107)), Math.Max(1.4, size / 14));
                group.Children.Add(new GeometryDrawing(null, arrowPen,
                    Geometry.Parse($"M {size * .50},{size * .68} L {size * .50},{size * .17} M {size * .37},{size * .30} L {size * .50},{size * .17} L {size * .63},{size * .30}")));
            }
            else if (kind == IconKind.Information)
            {
                var blue = new SolidColorBrush(Color.FromRgb(49, 112, 181));
                group.Children.Add(new GeometryDrawing(blue, null,
                    new EllipseGeometry(new Point(size * .5, size * .5), size * .31, size * .31)));
                AddEllipse(group, size * .47, size * .25, size * .06, size * .06, Colors.White);
                AddRect(group, size * .46, size * .40, size * .08, size * .30, Colors.White);
            }
            else if (kind == IconKind.CoPre360)
            {
                var cyan = new SolidColorBrush(Color.FromRgb(31, 151, 190));
                group.Children.Add(new GeometryDrawing(cyan, null,
                    new EllipseGeometry(new Point(size * .5, size * .5), size * .32, size * .32)));
                var whitePen = new Pen(Brushes.White, Math.Max(1, size / 22));
                group.Children.Add(new GeometryDrawing(null, whitePen,
                    new EllipseGeometry(new Point(size * .5, size * .5), size * .15, size * .32)));
                group.Children.Add(new GeometryDrawing(null, whitePen,
                    Geometry.Parse($"M {size * .20},{size * .50} L {size * .80},{size * .50}")));
                AddEllipse(group, size * .64, size * .62, size * .15, size * .15, Color.FromRgb(239, 137, 46));
            }
            else if (kind == IconKind.LayerCleanup)
            {
                var layerPen = new Pen(new SolidColorBrush(Color.FromRgb(45, 83, 120)), Math.Max(1, size / 22));
                var top = Geometry.Parse($"M {size * .18},{size * .34} L {size * .50},{size * .18} L {size * .82},{size * .34} L {size * .50},{size * .50} Z");
                var middle = Geometry.Parse($"M {size * .18},{size * .48} L {size * .50},{size * .64} L {size * .82},{size * .48}");
                var bottom = Geometry.Parse($"M {size * .18},{size * .62} L {size * .50},{size * .78} L {size * .82},{size * .62}");
                group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(93, 173, 226)), layerPen, top));
                group.Children.Add(new GeometryDrawing(null, layerPen, middle));
                group.Children.Add(new GeometryDrawing(null, layerPen, bottom));
                AddRect(group, size * .67, size * .55, size * .13, size * .23, Color.FromRgb(231, 111, 81));
            }
            else if (kind == IconKind.Label)
            {
                var labelPen = new Pen(new SolidColorBrush(Color.FromRgb(45, 83, 120)), Math.Max(1, size / 22));
                group.Children.Add(new GeometryDrawing(null, labelPen,
                    Geometry.Parse($"M {size * .22},{size * .30} L {size * .78},{size * .30} M {size * .22},{size * .50} L {size * .68},{size * .50} M {size * .22},{size * .70} L {size * .58},{size * .70}")));
                AddRect(group, size * .68, size * .58, size * .13, size * .20, Color.FromRgb(231, 111, 81));
            }
            else if (kind == IconKind.BlockExport)
            {
                var blockPen = new Pen(new SolidColorBrush(Color.FromRgb(45, 83, 120)), Math.Max(1, size / 22));
                group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(93, 173, 226)), blockPen,
                    Geometry.Parse($"M {size * .20},{size * .30} L {size * .48},{size * .17} L {size * .76},{size * .30} L {size * .48},{size * .43} Z")));
                group.Children.Add(new GeometryDrawing(null, blockPen,
                    Geometry.Parse($"M {size * .20},{size * .30} L {size * .20},{size * .57} L {size * .48},{size * .72} L {size * .76},{size * .57} L {size * .76},{size * .30} M {size * .48},{size * .43} L {size * .48},{size * .72}")));
                group.Children.Add(new GeometryDrawing(null, new Pen(Brushes.DarkOrange, Math.Max(1.5, size / 14)),
                    Geometry.Parse($"M {size * .58},{size * .77} L {size * .82},{size * .77} M {size * .73},{size * .68} L {size * .82},{size * .77} L {size * .73},{size * .86}")));
            }
            else if (kind == IconKind.BlockCenter)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(45, 83, 120)), Math.Max(1, size / 22));
                group.Children.Add(new GeometryDrawing(null, pen,
                    new RectangleGeometry(new Rect(size * .20, size * .20, size * .60, size * .60))));
                group.Children.Add(new GeometryDrawing(null, pen,
                    Geometry.Parse($"M {size * .50},{size * .30} L {size * .50},{size * .70} M {size * .30},{size * .50} L {size * .70},{size * .50}")));
                AddEllipse(group, size * .44, size * .44, size * .12, size * .12, Color.FromRgb(231, 111, 81));
            }
            else
            {
                var orbitPen = new Pen(new SolidColorBrush(Color.FromRgb(70, 126, 181)), Math.Max(1.2, size / 17));
                group.Children.Add(new GeometryDrawing(null, orbitPen,
                    new EllipseGeometry(new Point(size * .50, size * .50), size * .27, size * .18)));
                group.Children.Add(new GeometryDrawing(null, orbitPen,
                    new EllipseGeometry(new Point(size * .50, size * .50), size * .18, size * .27)));
                AddEllipse(group, size * .44, size * .44, size * .12, size * .12, Color.FromRgb(237, 132, 54));
                var arrow = Geometry.Parse($"M {size * .70},{size * .28} L {size * .82},{size * .30} L {size * .76},{size * .40}");
                group.Children.Add(new GeometryDrawing(null, orbitPen, arrow));
            }

            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        private static void AddRect(DrawingGroup group, double x, double y, double w, double h, System.Windows.Media.Color color) =>
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null,
                new RectangleGeometry(new Rect(x, y, w, h), h * .2, h * .2)));

        private static void AddEllipse(DrawingGroup group, double x, double y, double w, double h, System.Windows.Media.Color color) =>
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null,
                new EllipseGeometry(new Rect(x, y, w, h))));
    }
}
