using BcadApplication = Bricscad.ApplicationServices.Application;
using Bricscad.ApplicationServices;
using Bricscad.EditorInput;
using Teigha.Geometry;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BricsCadCoPre360.Commands))]
[assembly: ExtensionApplication(typeof(BricsCadCoPre360.Commands))]

namespace BricsCadCoPre360;

public sealed class Commands : IExtensionApplication
{
    private static readonly HashSet<Document> HookedDocuments = new();
    private static Point3d? _lastMousePoint;
    private static string? _lastOpenedImage;
    private static DateTime _lastOpenedAt = DateTime.MinValue;

    public void Initialize()
    {
        try { BcadApplication.BeginDoubleClick += OnBeginDoubleClick; } catch { }
        try { RibbonManager.Initialize(); } catch { }
        try { PaletteManager.Initialize(); } catch { }
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc != null) HookDocument(doc);
        doc?.Editor.WriteMessage("\nCoPre360 for BricsCAD v0.8.0 yüklendi. Process klasörü seçimi + genişletilmiş gerçek CAD geometri 360 overlay hazır. Komut: COPRE360");
    }

    public void Terminate()
    {
        try { BcadApplication.BeginDoubleClick -= OnBeginDoubleClick; } catch { }
        try { TransientOverlayManager.Clear(BcadApplication.DocumentManager.MdiActiveDocument); } catch { }
    }

    [CommandMethod("COPRE360")]
    public void ImportCoPre360()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        HookDocument(doc);
        try { RibbonManager.EnsureRibbon(); } catch { }

        using var dlg = new FolderBrowserDialog
        {
            Description = "CoPre process sonrası oluşturulan proje klasörünü seçin (ör. CHC_20260914102735); mevcut CoPre360 projeleri korunacaktır.",
            ShowNewFolderButton = false
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;

        try
        {
            doc.Editor.WriteMessage("\n[CoPre360 v0.7.2] Yeni proje analiz ediliyor; mevcut projeler korunuyor...");
            var project = CoPreReader.Read(dlg.SelectedPath);

            if (project.CameraCrs == null)
            {
                MessageBox.Show("Kamera pose koordinat sistemi güvenilir biçimde tespit edilemedi.\n\n" + project.DiagnosticSummary,
                    "CoPre360 - Kamera CRS bulunamadı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (project.ProjectCrs == null)
            {
                MessageBox.Show("E57/CoPre proje koordinat sistemi tespit edilemedi.\n\n" + project.DiagnosticSummary +
                    "\n\nKamera overlay'i oluşturulmadı.",
                    "CoPre360 - Proje CRS bulunamadı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var commonTarget = TransientOverlayManager.WorkingTarget;
            using var crsDlg = new CrsSelectionDialog(project, commonTarget);
            if (crsDlg.ShowDialog() != DialogResult.OK) return;

            var selectedTarget = crsDlg.SelectedTarget;
            var selectedCheck = crsDlg.Validation;
            var confirmedProject = project with
            {
                ProjectCrs = selectedTarget,
                TransformCheck = selectedCheck?.RoundTrip
            };

            int oldBlocks = 0;
            try { oldBlocks = CadStationManager.RemoveLegacyBlocks(doc); } catch { }

            ProjectOverlayInfo added = TransientOverlayManager.AddProject(doc, confirmedProject);
            bool zoomed = TransientOverlayManager.ZoomToProject(doc, added.Id);
            PaletteManager.RefreshStatus();

            doc.Editor.WriteMessage($"\n[CoPre360] '{added.Name}' eklendi: {added.StationCount:N0} kamera. Toplam {TransientOverlayManager.ProjectCount:N0} proje / {TransientOverlayManager.StationCount:N0} kamera.");
            doc.Editor.WriteMessage($"\n[CoPre360] Yeni proje extent: {TransientOverlayManager.ExtentsDescription(added.Id)}");
            if (!zoomed) doc.Editor.WriteMessage("\n[CoPre360] Yeni projeye otomatik zoom uygulanamadı; PaletteSet > proje kartı > Bu Projeye Zoom veya Tümüne Zoom kullanılabilir.");
            if (oldBlocks > 0)
                doc.Editor.WriteMessage($"\n[CoPre360] Önceki sürümlerden kalan {oldBlocks:N0} kamera bloğu çizimden kaldırıldı.");

            string targetText = selectedTarget.Epsg.HasValue ? selectedTarget.Display : "E57 WKT (özgün proje tanımı)";
            string e57Diff = selectedCheck == null ? "-" : $"ort. {selectedCheck.MeanDifferenceFromE57Meters:0.######} m / maks. {selectedCheck.MaxDifferenceFromE57Meters:0.######} m";
            MessageBox.Show(
                $"'{added.Name}' CoPre360 oturumuna eklendi.\n\n" +
                $"Bu proje: {added.StationCount:N0} panorama istasyonu\n" +
                $"Toplam: {TransientOverlayManager.ProjectCount:N0} proje / {TransientOverlayManager.StationCount:N0} kamera\n\n" +
                $"Ortak CAD CRS: {targetText}\n" +
                $"Kamera CRS: {project.CameraCrs.Display}\n" +
                $"E57 WKT uyum farkı: {e57Diff}\n" +
                $"Yeni proje extent: {TransientOverlayManager.ExtentsDescription(added.Id)}\n\n" +
                "Mevcut projeler korunur. PaletteSet'te proje başlığını açarak ayrıntıları görebilir; checkbox'larla birden fazla projeyi seçip toplu Göster/Gizle/Zoom/Kaldır işlemleri uygulayabilirsiniz.",
                "CoPre360 v0.7.2", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "CoPre360 v0.7.2", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (System.Exception ex)
        {
            MessageBox.Show(ex.ToString(), "CoPre360 v0.7.2 - Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    [CommandMethod("COPRE360OPEN")]
    public void OpenNearestPanorama()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        if (!TransientOverlayManager.HasProject)
        {
            doc.Editor.WriteMessage("\nYüklü CoPre360 projesi yok. Önce Proje Ekle / COPRE360 çalıştırın.");
            return;
        }

        PaletteManager.SetOpenModeActive(true);
        try
        {
            while (true)
            {
                var res = doc.Editor.GetPoint("\n360 görüntü açmak için kamera waypoint'inin yakınına tıklayın (ESC çıkış): ");
                if (res.Status != PromptStatus.OK) break;
                var data = TransientOverlayManager.FindNearest(res.Value, HitTolerance(doc));
                if (data == null)
                {
                    doc.Editor.WriteMessage("\nSeçilen konumun yakınında görünür bir CoPre360 kamera istasyonu bulunamadı.");
                    continue;
                }
                ShowViewer(data);
                doc.Editor.WriteMessage($"\n[360 AÇ] 360 görüntü açıldı: {data.StationId}");
            }
        }
        finally
        {
            PaletteManager.SetOpenModeActive(false);
        }
    }

    [CommandMethod("COPRE360ZOOM")]
    public void ZoomCameras()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        if (!TransientOverlayManager.HasProject)
        {
            doc.Editor.WriteMessage("\nYüklü CoPre360 projesi yok. Önce Proje Ekle / COPRE360 çalıştırın.");
            return;
        }
        if (TransientOverlayManager.ZoomToStations(doc))
            doc.Editor.WriteMessage($"\nGörünür projelerin tüm kamera istasyonlarına zoom yapıldı. {TransientOverlayManager.ExtentsDescription()}");
        else
            doc.Editor.WriteMessage("\nGörünür kamera istasyonlarına zoom yapılamadı.");
    }

    [CommandMethod("COPRE360CLEAR")]
    public void ClearProjects()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null || !TransientOverlayManager.HasProject) return;
        if (MessageBox.Show($"Yüklü {TransientOverlayManager.ProjectCount:N0} CoPre360 projesi oturumdan kaldırılsın mı?\n\nDWG verileri etkilenmez.",
                "CoPre360", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        TransientOverlayManager.Clear(doc);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage("\nTüm CoPre360 projeleri oturumdan kaldırıldı.");
    }

    [CommandMethod("COPRE360VPON")]
    public void ViewportOn()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        TransientOverlayManager.SetCurrentViewportVisible(doc, true);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage($"\nCoPre360 overlay AÇIK: {TransientOverlayManager.CurrentViewportDescription()}");
    }

    [CommandMethod("COPRE360VPOFF")]
    public void ViewportOff()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        TransientOverlayManager.SetCurrentViewportVisible(doc, false);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage($"\nCoPre360 overlay KAPALI: {TransientOverlayManager.CurrentViewportDescription()}");
    }

    [CommandMethod("COPRE360SHOW")]
    public void ShowOverlay()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        TransientOverlayManager.SetGlobalVisible(doc, true);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage("\nCoPre360 overlay global olarak açıldı.");
    }

    [CommandMethod("COPRE360HIDE")]
    public void HideOverlay()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        TransientOverlayManager.SetGlobalVisible(doc, false);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage("\nCoPre360 overlay global olarak gizlendi.");
    }

    [CommandMethod("COPRE360REFRESH")]
    public void RefreshOverlay()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        TransientOverlayManager.Refresh(doc);
        PaletteManager.RefreshStatus();
        doc.Editor.WriteMessage("\nCoPre360 overlay yenilendi.");
    }

    [CommandMethod("COPRE360RIBBON")]
    public void RestoreRibbon()
    {
        RibbonManager.EnsureRibbon();
        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nCoPre360 ribbon sekmesi kontrol edildi/oluşturuldu.");
    }

    [CommandMethod("COPRE360PALETTE")]
    public void ShowPalette()
    {
        PaletteManager.Show();
        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nCoPre360 dockable/floating PaletteSet açıldı.");
    }

    [CommandMethod("COPRE360PALETTECLOSE")]
    public void HidePalette()
    {
        PaletteManager.Hide();
    }

    [CommandMethod("COPRE360ABOUT")]
    public void About()
    {
        BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            "\nCoPre360 for BricsCAD v0.7.2 | Çoklu proje + gerçek geometri 360 overlay + DGN zero-length LINE→POINT + LINE/Polyline/3DPolyline/Arc/Circle/3DFace/PolyFaceMesh/Region/Hatch desteği.");
    }

    private static void HookDocument(Document doc)
    {
        if (!HookedDocuments.Add(doc)) return;
        try { doc.Editor.PointMonitor += OnPointMonitor; } catch { }
        try { doc.LayoutSwitched += OnLayoutSwitched; } catch { }
    }

    private static void OnPointMonitor(object sender, PointMonitorEventArgs e)
    {
        try
        {
            object ctx = e.Context;
            foreach (string name in new[] { "RawPoint", "ComputedPoint", "Point" })
            {
                var p = ctx.GetType().GetProperty(name);
                if (p?.GetValue(ctx) is Point3d point)
                {
                    _lastMousePoint = point;
                    return;
                }
            }
        }
        catch { }
    }

    private static void OnLayoutSwitched(object sender, LayoutSwitchedEventArgs e)
    {
        try
        {
            var active = BcadApplication.DocumentManager.MdiActiveDocument;
            if (active != null) TransientOverlayManager.Refresh(active);
            PaletteManager.RefreshStatus();
        }
        catch { }
    }

    private static void OnBeginDoubleClick(object sender, BeginDoubleClickEventArgs e)
    {
        try
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || !_lastMousePoint.HasValue || !TransientOverlayManager.HasProject) return;
            var data = TransientOverlayManager.FindNearest(_lastMousePoint.Value, HitTolerance(doc));
            if (data == null) return;
            ShowViewer(data);

            var cancel = e.GetType().GetProperty("Cancel");
            if (cancel?.CanWrite == true && cancel.PropertyType == typeof(bool)) cancel.SetValue(e, true);
        }
        catch { }
    }

    private static double HitTolerance(Document doc)
    {
        try
        {
            using var view = doc.Editor.GetCurrentView();
            return Math.Clamp(Math.Abs(view.Width) / 250.0, 0.75, 3.0);
        }
        catch { return 1.5; }
    }

    private static void ShowViewer(StationEntityData data)
    {
        if (!File.Exists(data.ImagePath))
        {
            MessageBox.Show($"Panorama dosyası bulunamadı:\n{data.ImagePath}", "CoPre360", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // Aynı panoramanın kısa süre içinde iki kez açılmasını engelle
        // (ör. "360 Aç" GetPoint + çift tıklama BeginDoubleClick aynı anda tetiklenir).
        var now = DateTime.UtcNow;
        if (string.Equals(_lastOpenedImage, data.ImagePath, StringComparison.OrdinalIgnoreCase) &&
            (now - _lastOpenedAt) < TimeSpan.FromMilliseconds(800))
        {
            return;
        }
        _lastOpenedImage = data.ImagePath;
        _lastOpenedAt = now;

        var form = new PanoramaViewerForm(data);
        BcadApplication.ShowModelessDialog(form);
    }
}
