using System.Windows.Input;
using Bricscad.Ribbon;
using Bricscad.Windows;
using BcadApplication = Bricscad.ApplicationServices.Application;

namespace BricsCadCoPre360;

internal static class RibbonManager
{
    private const string TabId = "COPRE360_RIBBON_TAB";
    private const string PanelId = "COPRE360_RIBBON_PANEL";
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        try { EnsureRibbon(); } catch { }
    }

    public static void EnsureRibbon()
    {
        try
        {
            if (RibbonServices.RibbonPaletteSet == null)
                RibbonServices.CreateRibbonPaletteSet();

            var palette = RibbonServices.RibbonPaletteSet;
            var ribbon = palette?.RibbonControl;
            if (ribbon == null) return;

            foreach (var existing in ribbon.Tabs)
            {
                if (string.Equals(existing.Id, TabId, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            var source = new RibbonPanelSource
            {
                Id = PanelId + "_SOURCE",
                Name = "CoPre360",
                Title = "CoPre360"
            };

            var row1 = new RibbonRowPanel();
            row1.Items.Add(Button("COPRE360_BTN_PALETTE", "CoPre360 Paneli", "Dockable/floating CoPre360 PaletteSet kontrol panelini aç.", "COPRE360PALETTE"));
            row1.Items.Add(Button("COPRE360_BTN_LOAD", "Proje Ekle", "Yeni CoPre AUTOSOLVE projesini mevcut proje koleksiyonuna ekle.", "COPRE360"));
            row1.Items.Add(Button("COPRE360_BTN_OPEN", "360 Aç", "Haritada seçilen/en yakın görünür kamera panoramasını aç.", "COPRE360OPEN"));
            row1.Items.Add(Button("COPRE360_BTN_ZOOM", "Tümüne Zoom", "Görünür tüm projelerin kamera istasyonlarını ekrana sığdır.", "COPRE360ZOOM"));
            row1.Items.Add(Button("COPRE360_BTN_REFRESH", "Yenile", "Kamera transient overlay'lerini yeniden çiz.", "COPRE360REFRESH"));

            var row2 = new RibbonRowPanel();
            row2.Items.Add(Button("COPRE360_BTN_SHOW", "Göster", "Kamera overlay'lerini global olarak göster.", "COPRE360SHOW"));
            row2.Items.Add(Button("COPRE360_BTN_HIDE", "Gizle", "Kamera overlay'lerini global olarak gizle.", "COPRE360HIDE"));
            row2.Items.Add(Button("COPRE360_BTN_WPSIZE", "Waypoint Boyutu", "CAD ekranındaki kamera waypoint sembollerinin boyutunu %20-%200 aralığında değiştir.", "COPRE360WPSIZE"));
            row2.Items.Add(Button("COPRE360_BTN_VPON", "Viewport Aç", "Aktif layout+viewport için kamera overlay'lerini aç.", "COPRE360VPON"));
            row2.Items.Add(Button("COPRE360_BTN_VPOFF", "Viewport Kapat", "Aktif layout+viewport için kamera overlay'lerini kapat.", "COPRE360VPOFF"));
            row2.Items.Add(Button("COPRE360_BTN_CLEAR", "Projeleri Temizle", "Yüklü tüm CoPre360 projelerini oturumdan kaldır.", "COPRE360CLEAR"));
            row2.Items.Add(Button("COPRE360_BTN_ABOUT", "Hakkında", "CoPre360 sürüm ve özellik bilgisini göster.", "COPRE360ABOUT"));

            source.Items.Add(row1);
            source.Items.Add(new RibbonRowBreak());
            source.Items.Add(row2);

            var panel = new RibbonPanel { Source = source };
            var tab = new RibbonTab
            {
                Id = TabId,
                Title = "CoPre360",
                IsContextualTab = false
            };
            tab.Panels.Add(panel);
            ribbon.Tabs.Add(tab);
        }
        catch
        {
            // Ribbon creation must never prevent NETLOAD or command usage.
        }
    }

    private static RibbonButton Button(string id, string text, string tooltip, string command)
    {
        return new RibbonButton
        {
            Id = id,
            Name = text,
            Text = text,
            ToolTip = tooltip,
            ShowText = true,
            ShowImage = false,
            CommandHandler = new CadCommandHandler(command),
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
}
