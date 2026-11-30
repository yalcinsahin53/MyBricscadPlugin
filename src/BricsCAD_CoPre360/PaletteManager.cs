using Bricscad.Windows;
using BcadApplication = Bricscad.ApplicationServices.Application;

namespace BricsCadCoPre360;

internal static class PaletteManager
{
    private static readonly Guid PaletteGuid = new("C68F980D-702A-4B17-A28B-762BD0CBE2CB");
    private static PaletteSet? _palette;
    private static CoPre360PaletteControl? _control;

    public static void Initialize()
    {
        try
        {
            EnsureCreated();
            if (_palette != null) _palette.Visible = true;
            RefreshStatus();
        }
        catch { }
    }

    public static void Show()
    {
        try
        {
            EnsureCreated();
            if (_palette != null) _palette.Visible = true;
            RefreshStatus();
        }
        catch { }
    }

    public static void Hide()
    {
        try { if (_palette != null) _palette.Visible = false; } catch { }
    }

    public static void Toggle()
    {
        try
        {
            EnsureCreated();
            if (_palette == null) return;
            _palette.Visible = !_palette.Visible;
            if (_palette.Visible) RefreshStatus();
        }
        catch { }
    }

    public static void RefreshStatus()
    {
        try { _control?.RefreshStatus(); } catch { }
    }

    public static void SetOpenModeActive(bool active)
    {
        try { _control?.SetOpenModeActive(active); } catch { }
    }

    private static void EnsureCreated()
    {
        if (_palette != null) return;

        _control = new CoPre360PaletteControl();
        _palette = new PaletteSet("CoPre360", PaletteGuid)
        {
            DockEnabled = DockSides.Left | DockSides.Right,
            MinimumSize = new System.Drawing.Size(340, 540),
            Size = new System.Drawing.Size(430, 820),
            KeepFocus = false
        };
        _palette.Add("CoPre360", _control);
    }

    private sealed class CoPre360PaletteControl : UserControl
    {
        private readonly HashSet<Guid> _checkedProjects = new();
        private readonly HashSet<Guid> _expandedProjects = new();
        private readonly TableLayoutPanel _projectHost = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Margin = new Padding(0)
        };

        private readonly Label _selectionSummary = InfoLabel();
        private readonly Label _projectSummary = InfoLabel();
        private readonly Label _cameraCrs = InfoLabel();
        private readonly Label _targetCrs = InfoLabel();
        private readonly Label _stationCount = InfoLabel();
        private readonly Label _viewport = InfoLabel();
        private readonly Label _overlayState = InfoLabel();
        private readonly Label _mapState = new()
        {
            AutoSize = false,
            Height = 34,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 7),
            BorderStyle = BorderStyle.FixedSingle
        };

        private readonly Label _openModeState = new()
        {
            AutoSize = false,
            Height = 26,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
            ForeColor = SystemColors.GrayText,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 2, 0, 5),
            Text = "360 Aç: Kapalı"
        };

        private readonly CheckBox _selectedVectorMode = new()
        {
            Text = "Seçilen Vektör Veri Görüntüle",
            AutoSize = true,
            Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
            Margin = new Padding(2, 4, 2, 5)
        };
        private readonly Label _vectorSelectionState = new()
        {
            AutoSize = true,
            MaximumSize = new Size(390, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(2, 2, 2, 5),
            Text = "Kapalı."
        };
        private readonly TableLayoutPanel _vectorCameraHost = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Margin = new Padding(0)
        };
        private readonly System.Windows.Forms.Timer _vectorSelectionTimer = new() { Interval = 650 };
        private SelectedCadEntitySnapshot? _capturedVector;
        private string _capturedVectorSignature = string.Empty;

        private readonly Button _globalShow;
        private readonly Button _globalHide;
        private readonly Button _viewportOn;
        private readonly Button _viewportOff;

        public CoPre360PaletteControl()
        {
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Padding = new Padding(10);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 60,
                Padding = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(root);

            root.Controls.Add(new Label
            {
                Text = "CoPre360",
                AutoSize = true,
                Font = new Font(SystemFonts.DefaultFont.FontFamily, 13f, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 10)
            });

            root.Controls.Add(BigButton("+ Proje Ekle", "COPRE360"));
            root.Controls.Add(BigButton("360 Aç", "COPRE360OPEN"));
            root.Controls.Add(_openModeState);

            root.Controls.Add(Section("Vektör Kontrolü"));
            root.Controls.Add(_selectedVectorMode);
            root.Controls.Add(_vectorSelectionState);
            root.Controls.Add(_vectorCameraHost);

            root.Controls.Add(Section("Harita Gösterimi"));
            root.Controls.Add(_mapState);
            (_globalShow, _globalHide) = TwoButtonPair("Göster", "COPRE360SHOW", "Gizle", "COPRE360HIDE");
            root.Controls.Add(PairContainer(_globalShow, _globalHide));
            (_viewportOn, _viewportOff) = TwoButtonPair("Viewport Aç", "COPRE360VPON", "Viewport Kapat", "COPRE360VPOFF");
            root.Controls.Add(PairContainer(_viewportOn, _viewportOff));
            root.Controls.Add(BigButton("Overlay Yenile", "COPRE360REFRESH"));
            root.Controls.Add(BigButton("Waypoint Boyutu", "COPRE360WPSIZE"));

            root.Controls.Add(Section("Projeler"));
            root.Controls.Add(ThreeActionRow(
                "Tümünü Seç", SelectAll,
                "Seçimi Kaldır", ClearSelection,
                "Tersini Seç", InvertSelection));
            root.Controls.Add(_selectionSummary);
            root.Controls.Add(_projectHost);

            root.Controls.Add(Section("Seçili Projeler"));
            root.Controls.Add(TwoActionRow("Göster", () => SetSelectedVisible(true), "Gizle", () => SetSelectedVisible(false)));
            root.Controls.Add(TwoActionRow("Seçime Zoom", ZoomSelected, "Yenile", RefreshOverlay));
            root.Controls.Add(BigActionButton("Seçilenleri Kaldır", RemoveSelected));

            root.Controls.Add(Section("Tüm Projeler"));
            root.Controls.Add(TwoActionRow("Tümünü Göster", ShowAllProjects, "Tümünü Gizle", HideAllProjects));
            root.Controls.Add(TwoActionRow("Tümüne Zoom", ZoomAll, "Tümünü Temizle", ClearAll));

            root.Controls.Add(Section("Oturum Bilgisi"));
            root.Controls.Add(_projectSummary);
            root.Controls.Add(_stationCount);
            root.Controls.Add(_cameraCrs);
            root.Controls.Add(_targetCrs);
            root.Controls.Add(_viewport);
            root.Controls.Add(_overlayState);

            root.Controls.Add(Section("Araçlar"));
            root.Controls.Add(BigButton("Hakkında", "COPRE360ABOUT"));

            _selectedVectorMode.CheckedChanged += (_, _) => OnVectorModeChanged();
            _vectorSelectionTimer.Tick += (_, _) => PollSelectedVector();
            _vectorSelectionTimer.Start();

            RefreshStatus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _vectorSelectionTimer.Stop(); } catch { }
                try { _vectorSelectionTimer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        public void RefreshStatus()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshStatus));
                return;
            }

            var projectInfos = TransientOverlayManager.GetProjects();
            var existingIds = projectInfos.Select(p => p.Id).ToHashSet();
            _checkedProjects.RemoveWhere(id => !existingIds.Contains(id));
            _expandedProjects.RemoveWhere(id => !existingIds.Contains(id));

            RebuildProjectCards(projectInfos);
            _selectionSummary.Text = $"Toplu işlem seçimi: {_checkedProjects.Count:N0} / {projectInfos.Count:N0} proje";

            bool globalVisible = TransientOverlayManager.GlobalVisible;
            bool viewportEnabled = TransientOverlayManager.CurrentViewportEnabled;
            bool mapActive = TransientOverlayManager.MapDisplayActive;

            StyleToggleButton(_globalShow, globalVisible, true);
            StyleToggleButton(_globalHide, !globalVisible, false);
            StyleToggleButton(_viewportOn, viewportEnabled, true);
            StyleToggleButton(_viewportOff, !viewportEnabled, false);
            UpdateMapState(mapActive, globalVisible, viewportEnabled, projectInfos.Any(p => p.Visible));

            if (!TransientOverlayManager.HasProject)
            {
                _projectSummary.Text = "Projeler: 0";
                _stationCount.Text = "Kamera: 0";
                _cameraCrs.Text = "Kamera CRS: -";
                _targetCrs.Text = "Ortak CAD CRS: -";
                _viewport.Text = "Viewport: " + SafeViewport();
                _overlayState.Text = "Overlay: pasif";
                if (_selectedVectorMode.Checked)
                {
                    _vectorSelectionState.Text = "Önce en az bir CoPre360 projesi ekleyin.";
                    _vectorCameraHost.Controls.Clear();
                }
                return;
            }

            _projectSummary.Text = $"Projeler: {TransientOverlayManager.ProjectCount:N0} / görünür {TransientOverlayManager.VisibleProjectCount:N0}";
            _stationCount.Text = $"Kamera: {TransientOverlayManager.StationCount:N0} / görünür {TransientOverlayManager.VisibleStationCount:N0}";
            _cameraCrs.Text = "Kamera CRS: " + TransientOverlayManager.CameraCrsDisplay;
            _targetCrs.Text = "Ortak CAD CRS: " + TransientOverlayManager.TargetCrsDisplay;
            _viewport.Text = "Viewport: " + SafeViewport();
            _overlayState.Text = "Overlay: " + (mapActive
                ? "HARİTADA GÖSTERİLİYOR"
                : !globalVisible ? "global gizli"
                : !viewportEnabled ? "bu viewport'ta kapalı"
                : "görünür proje yok");
        }

        public void SetOpenModeActive(bool active)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => SetOpenModeActive(active)));
                return;
            }

            _openModeState.Text = active ? "360 AÇ: AKTİF — kamera waypoint'ine tıklayın (ESC çıkış)" : "360 Aç: Kapalı";
            _openModeState.ForeColor = active ? Color.DarkGreen : SystemColors.GrayText;
            _openModeState.BackColor = active ? Color.FromArgb(224, 255, 224) : SystemColors.Control;
        }

        private void OnVectorModeChanged()
        {
            if (!_selectedVectorMode.Checked)
            {
                _capturedVector = null;
                _capturedVectorSignature = string.Empty;
                _vectorCameraHost.Controls.Clear();
                _vectorSelectionState.Text = "Kapalı.";
                _vectorSelectionState.ForeColor = SystemColors.GrayText;
                return;
            }

            _vectorSelectionState.Text = "CAD ekranında tek bir vektör nesnesi seçin...";
            _vectorSelectionState.ForeColor = SystemColors.ControlText;
            PollSelectedVector();
        }

        private void PollSelectedVector()
        {
            if (!_selectedVectorMode.Checked) return;
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (!TransientOverlayManager.HasProject)
            {
                _vectorSelectionState.Text = "Önce en az bir CoPre360 projesi ekleyin.";
                return;
            }

            if (SelectedVectorManager.TryCaptureCurrent(doc, out var snapshot, out string message) && snapshot != null)
            {
                string signature = VectorSignature(snapshot);
                if (!string.Equals(signature, _capturedVectorSignature, StringComparison.Ordinal))
                {
                    _capturedVector = snapshot;
                    _capturedVectorSignature = signature;
                    _vectorSelectionState.ForeColor = Color.DarkGreen;
                    _vectorSelectionState.Text = "● Seçim yakalandı: " + message;
                    RebuildVectorCandidates(snapshot);
                }
                return;
            }

            if (_capturedVector == null)
            {
                _vectorSelectionState.ForeColor = SystemColors.GrayText;
                _vectorSelectionState.Text = message;
                _vectorCameraHost.Controls.Clear();
            }
            else
            {
                _vectorSelectionState.ForeColor = Color.DarkGoldenrod;
                _vectorSelectionState.Text = $"◐ Son yakalanan seçim korunuyor: {_capturedVector.TypeName} | Layer: {_capturedVector.Layer} | Handle: {_capturedVector.Handle}";
            }
        }

        private void RebuildVectorCandidates(SelectedCadEntitySnapshot snapshot)
        {
            var candidates = TransientOverlayManager.FindNearestPanoramas(snapshot, 6, visibleProjectsOnly: false);
            _vectorCameraHost.SuspendLayout();
            try
            {
                _vectorCameraHost.Controls.Clear();
                _vectorCameraHost.RowStyles.Clear();
                _vectorCameraHost.RowCount = Math.Max(1, candidates.Count);

                if (snapshot.ZLooksZero)
                {
                    _vectorCameraHost.Controls.Add(new Label
                    {
                        Text = "⚠ Seçili verinin Z değeri yaklaşık 0. Yatay konum kullanılabilir; 360 üzerindeki düşey çakışma gerçek zemin yüksekliği verilene kadar sınırlı olabilir.",
                        AutoSize = true,
                        MaximumSize = new Size(390, 0),
                        ForeColor = Color.DarkGoldenrod,
                        Margin = new Padding(2, 2, 2, 5)
                    });
                }

                if (candidates.Count == 0)
                {
                    _vectorCameraHost.Controls.Add(new Label
                    {
                        Text = "Yüklü projelerde panorama istasyonu bulunamadı.",
                        AutoSize = true,
                        ForeColor = SystemColors.GrayText,
                        Margin = new Padding(2, 4, 2, 5)
                    });
                    return;
                }

                _vectorCameraHost.Controls.Add(new Label
                {
                    Text = "Seçili objeye en yakın 360 görüntüler:",
                    AutoSize = true,
                    Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
                    Margin = new Padding(2, 4, 2, 4)
                });

                int no = 0;
                foreach (var candidate in candidates)
                {
                    no++;
                    _vectorCameraHost.Controls.Add(VectorCandidateRow(no, candidate, snapshot));
                }
            }
            finally { _vectorCameraHost.ResumeLayout(true); }
        }

        private Control VectorCandidateRow(int no, PanoramaCandidate candidate, SelectedCadEntitySnapshot snapshot)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Margin = new Padding(0, 1, 0, 2),
                Padding = new Padding(2),
                BorderStyle = BorderStyle.FixedSingle
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));

            string projectState = candidate.ProjectVisible ? string.Empty : " | proje gizli";
            var text = new Label
            {
                Text = $"{no}. {candidate.ProjectName} | {candidate.DistanceMeters:0.0} m | {Path.GetFileName(candidate.ImagePath)}{projectState}",
                AutoSize = true,
                MaximumSize = new Size(315, 0),
                Margin = new Padding(3, 6, 3, 4)
            };
            var open = new Button { Text = "Aç", Dock = DockStyle.Fill, Height = 30, Margin = new Padding(2) };
            open.Click += (_, _) => OpenVectorPanorama(candidate, snapshot);
            row.Controls.Add(text, 0, 0);
            row.Controls.Add(open, 1, 0);
            return row;
        }

        private void OpenVectorPanorama(PanoramaCandidate candidate, SelectedCadEntitySnapshot snapshot)
        {
            if (!File.Exists(candidate.ImagePath))
            {
                MessageBox.Show($"Panorama dosyası bulunamadı:\n{candidate.ImagePath}", "CoPre360", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc != null) SelectedVectorManager.RestoreSelection(doc, snapshot);
            var form = new PanoramaViewerForm(candidate, snapshot);
            BcadApplication.ShowModelessDialog(form);
        }

        private static string VectorSignature(SelectedCadEntitySnapshot snapshot)
        {
            Point3dLike c = new(snapshot.Center.X, snapshot.Center.Y, snapshot.Center.Z);
            return $"{snapshot.DocumentName}|{snapshot.Handle}|{snapshot.Layer}|{snapshot.TypeName}|{snapshot.Points.Count}|{c.X:0.######}|{c.Y:0.######}|{c.Z:0.######}";
        }

        private readonly record struct Point3dLike(double X, double Y, double Z);

        private void RebuildProjectCards(IReadOnlyList<ProjectOverlayInfo> infos)
        {
            _projectHost.SuspendLayout();
            try
            {
                _projectHost.Controls.Clear();
                _projectHost.RowStyles.Clear();
                _projectHost.RowCount = Math.Max(1, infos.Count);

                bool mapActive = TransientOverlayManager.MapDisplayActive;
                foreach (var info in infos)
                {
                    var card = new ProjectCard(
                        info,
                        _checkedProjects.Contains(info.Id),
                        _expandedProjects.Contains(info.Id),
                        mapActive,
                        id => ZoomOne(id),
                        id => ToggleOne(id));

                    card.SelectionChanged += (id, isChecked) =>
                    {
                        if (isChecked) _checkedProjects.Add(id);
                        else _checkedProjects.Remove(id);
                        _selectionSummary.Text = $"Toplu işlem seçimi: {_checkedProjects.Count:N0} / {TransientOverlayManager.ProjectCount:N0} proje";
                    };
                    card.ExpandedChanged += (id, expanded) =>
                    {
                        if (expanded) _expandedProjects.Add(id);
                        else _expandedProjects.Remove(id);
                    };
                    _projectHost.Controls.Add(card);
                }

                if (infos.Count == 0)
                {
                    _projectHost.Controls.Add(new Label
                    {
                        Text = "Henüz proje eklenmedi.",
                        AutoSize = true,
                        ForeColor = SystemColors.GrayText,
                        Margin = new Padding(2, 6, 2, 6)
                    });
                }
            }
            finally
            {
                _projectHost.ResumeLayout(true);
            }
        }

        private void UpdateMapState(bool active, bool globalVisible, bool viewportEnabled, bool anyProjectVisible)
        {
            if (!TransientOverlayManager.HasProject)
            {
                _mapState.Text = "○ HARİTA OVERLAY PASİF";
                _mapState.BackColor = SystemColors.Control;
                _mapState.ForeColor = SystemColors.GrayText;
            }
            else if (active)
            {
                _mapState.Text = "● HARİTADA GÖSTERİLİYOR";
                _mapState.BackColor = Color.LightGreen;
                _mapState.ForeColor = Color.DarkGreen;
            }
            else if (!globalVisible)
            {
                _mapState.Text = "○ HARİTADA GİZLİ";
                _mapState.BackColor = Color.MistyRose;
                _mapState.ForeColor = Color.DarkRed;
            }
            else if (!viewportEnabled)
            {
                _mapState.Text = "○ BU VIEWPORT'TA KAPALI";
                _mapState.BackColor = Color.LemonChiffon;
                _mapState.ForeColor = Color.DarkGoldenrod;
            }
            else if (!anyProjectVisible)
            {
                _mapState.Text = "○ GÖRÜNÜR PROJE YOK";
                _mapState.BackColor = Color.LemonChiffon;
                _mapState.ForeColor = Color.DarkGoldenrod;
            }
        }

        private static void StyleToggleButton(Button button, bool active, bool positive)
        {
            button.Font = new Font(SystemFonts.DefaultFont, active ? FontStyle.Bold : FontStyle.Regular);
            button.BackColor = active
                ? (positive ? Color.LightGreen : Color.MistyRose)
                : SystemColors.Control;
            button.UseVisualStyleBackColor = !active;
        }

        private void SelectAll()
        {
            foreach (var p in TransientOverlayManager.GetProjects()) _checkedProjects.Add(p.Id);
            RefreshStatus();
        }

        private void ClearSelection()
        {
            _checkedProjects.Clear();
            RefreshStatus();
        }

        private void InvertSelection()
        {
            foreach (var p in TransientOverlayManager.GetProjects())
            {
                if (!_checkedProjects.Remove(p.Id)) _checkedProjects.Add(p.Id);
            }
            RefreshStatus();
        }

        private Guid[] SelectedIds()
            => TransientOverlayManager.GetProjects()
                .Where(p => _checkedProjects.Contains(p.Id))
                .Select(p => p.Id)
                .ToArray();

        private Guid[] RequireSelection(string action)
        {
            var ids = SelectedIds();
            if (ids.Length == 0)
                MessageBox.Show($"'{action}' için en az bir proje kutusunu işaretleyin.", "CoPre360", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return ids;
        }

        private void SetSelectedVisible(bool visible)
        {
            var ids = RequireSelection(visible ? "Göster" : "Gizle");
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (ids.Length == 0 || doc == null) return;
            TransientOverlayManager.SetProjectsVisible(doc, ids, visible, ensureMapVisible: visible);
            RefreshStatus();
        }

        private void ZoomSelected()
        {
            var ids = RequireSelection("Seçime Zoom");
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (ids.Length == 0 || doc == null) return;
            if (!TransientOverlayManager.ZoomToProjects(doc, ids))
                MessageBox.Show("Seçili projelerin kamera extent'ine zoom uygulanamadı.", "CoPre360", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RemoveSelected()
        {
            var ids = RequireSelection("Kaldır");
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (ids.Length == 0 || doc == null) return;
            if (MessageBox.Show($"Seçili {ids.Length:N0} proje CoPre360 oturumundan kaldırılsın mı?\n\nDWG verileri etkilenmez.",
                    "CoPre360", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            TransientOverlayManager.RemoveProjects(doc, ids);
            foreach (var id in ids)
            {
                _checkedProjects.Remove(id);
                _expandedProjects.Remove(id);
            }
            RefreshStatus();
        }

        private void ShowAllProjects()
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || !TransientOverlayManager.HasProject) return;
            TransientOverlayManager.SetAllProjectsVisible(doc, true, ensureMapVisible: true);
            RefreshStatus();
        }

        private void HideAllProjects()
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || !TransientOverlayManager.HasProject) return;
            TransientOverlayManager.SetAllProjectsVisible(doc, false, ensureMapVisible: false);
            RefreshStatus();
        }

        private void ZoomAll()
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || !TransientOverlayManager.HasProject) return;
            if (!TransientOverlayManager.ZoomToProjects(doc, TransientOverlayManager.GetProjects().Select(p => p.Id)))
                MessageBox.Show("Projelerin kamera extent'ine zoom uygulanamadı.", "CoPre360", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ClearAll()
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || !TransientOverlayManager.HasProject) return;
            if (MessageBox.Show("Yüklü tüm CoPre360 projeleri oturumdan kaldırılsın mı?\n\nDWG verileri etkilenmez.",
                    "CoPre360", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            TransientOverlayManager.Clear(doc);
            _checkedProjects.Clear();
            _expandedProjects.Clear();
            RefreshStatus();
        }

        private void RefreshOverlay()
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            TransientOverlayManager.Refresh(doc);
            RefreshStatus();
        }

        private void ZoomOne(Guid id)
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            TransientOverlayManager.ZoomToProject(doc, id);
        }

        private void ToggleOne(Guid id)
        {
            var doc = BcadApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            TransientOverlayManager.ToggleProjectVisible(doc, id);
            RefreshStatus();
        }

        private static string SafeViewport()
        {
            try { return TransientOverlayManager.CurrentViewportDescription(); }
            catch { return "-"; }
        }

        private static Label InfoLabel() => new()
        {
            AutoSize = true,
            MaximumSize = new Size(390, 0),
            Margin = new Padding(2, 3, 2, 3)
        };

        private static Label Section(string text) => new()
        {
            Text = text,
            AutoSize = true,
            Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
            Margin = new Padding(0, 14, 0, 5)
        };

        private static Button BigButton(string text, string command)
            => BigActionButton(text, () => Execute(command));

        private static Button BigActionButton(string text, Action action)
        {
            var b = new Button
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 34,
                Margin = new Padding(0, 2, 0, 2)
            };
            b.Click += (_, _) => action();
            return b;
        }

        private static (Button Left, Button Right) TwoButtonPair(string leftText, string leftCommand, string rightText, string rightCommand)
        {
            var a = ActionButton(leftText, () => Execute(leftCommand));
            var b = ActionButton(rightText, () => Execute(rightCommand));
            return (a, b);
        }

        private static Control PairContainer(Button left, Button right)
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 2, 0, 2) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            left.Dock = DockStyle.Fill;
            right.Dock = DockStyle.Fill;
            left.Margin = new Padding(0, 0, 2, 0);
            right.Margin = new Padding(2, 0, 0, 0);
            p.Controls.Add(left, 0, 0);
            p.Controls.Add(right, 1, 0);
            return p;
        }

        private static Control TwoActionRow(string leftText, Action leftAction, string rightText, Action rightAction)
            => PairContainer(ActionButton(leftText, leftAction), ActionButton(rightText, rightAction));

        private static Control ThreeActionRow(string aText, Action aAction, string bText, Action bAction, string cText, Action cAction)
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 2, 0, 4) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            var a = ActionButton(aText, aAction);
            var b = ActionButton(bText, bAction);
            var c = ActionButton(cText, cAction);
            a.Dock = b.Dock = c.Dock = DockStyle.Fill;
            a.Margin = new Padding(0, 0, 2, 0);
            b.Margin = new Padding(2, 0, 2, 0);
            c.Margin = new Padding(2, 0, 0, 0);
            p.Controls.Add(a, 0, 0);
            p.Controls.Add(b, 1, 0);
            p.Controls.Add(c, 2, 0);
            return p;
        }

        private static Button ActionButton(string text, Action action)
        {
            var b = new Button { Text = text, Height = 32 };
            b.Click += (_, _) => action();
            return b;
        }

        private static void Execute(string command)
        {
            try
            {
                var doc = BcadApplication.DocumentManager.MdiActiveDocument;
                doc?.SendStringToExecute(command + " ", true, false, false);
            }
            catch { }
        }

        private sealed class ProjectCard : UserControl
        {
            private readonly ProjectOverlayInfo _info;
            private readonly CheckBox _selected;
            private readonly Button _expand;
            private readonly TableLayoutPanel _details;
            private bool _expanded;

            public event Action<Guid, bool>? SelectionChanged;
            public event Action<Guid, bool>? ExpandedChanged;

            public ProjectCard(
                ProjectOverlayInfo info,
                bool selected,
                bool expanded,
                bool mapActive,
                Action<Guid> zoom,
                Action<Guid> toggleVisibility)
            {
                _info = info;
                _expanded = expanded;
                Dock = DockStyle.Top;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                BorderStyle = BorderStyle.FixedSingle;
                Margin = new Padding(0, 2, 0, 3);

                var root = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 1,
                    Margin = new Padding(0),
                    Padding = new Padding(0)
                };
                Controls.Add(root);

                var header = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    Height = 32,
                    ColumnCount = 4,
                    Margin = new Padding(0),
                    Padding = new Padding(2)
                };
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

                _selected = new CheckBox { Checked = selected, Dock = DockStyle.Fill, Margin = new Padding(4, 3, 0, 0) };
                _expand = new Button { Text = expanded ? "▼" : "▶", Width = 26, Height = 24, Margin = new Padding(0, 1, 2, 1) };
                var name = new Label
                {
                    Text = info.Name,
                    Dock = DockStyle.Fill,
                    AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
                };
                var tip = new ToolTip();
                tip.SetToolTip(name, info.Folder);

                var status = new Label
                {
                    AutoSize = true,
                    TextAlign = ContentAlignment.MiddleRight,
                    Margin = new Padding(4, 5, 5, 0),
                    Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
                };

                bool actuallyOnMap = info.Visible && mapActive;
                if (actuallyOnMap)
                {
                    status.Text = "● Haritada";
                    status.ForeColor = Color.DarkGreen;
                    header.BackColor = Color.Honeydew;
                }
                else if (info.Visible)
                {
                    status.Text = "◐ Hazır";
                    status.ForeColor = Color.DarkGoldenrod;
                }
                else
                {
                    status.Text = "○ Gizli";
                    status.ForeColor = SystemColors.GrayText;
                }

                header.Controls.Add(_selected, 0, 0);
                header.Controls.Add(_expand, 1, 0);
                header.Controls.Add(name, 2, 0);
                header.Controls.Add(status, 3, 0);
                root.Controls.Add(header);

                _details = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 1,
                    Padding = new Padding(12, 6, 8, 8),
                    Margin = new Padding(0),
                    Visible = expanded
                };
                _details.Controls.Add(Detail("Kamera", info.StationCount.ToString("N0")));
                _details.Controls.Add(Detail("Görünürlük", info.Visible ? "Açık" : "Gizli"));
                _details.Controls.Add(Detail("Kamera CRS", info.CameraCrs));
                _details.Controls.Add(Detail("CAD CRS", info.TargetCrs));
                _details.Controls.Add(Detail("Renk", "ACI " + info.ColorIndex));
                _details.Controls.Add(Detail("Extent", TransientOverlayManager.ExtentsDescription(info.Id)));
                _details.Controls.Add(Detail("Klasör", info.Folder));
                _details.Controls.Add(TwoActionRow(
                    "Bu Projeye Zoom", () => zoom(info.Id),
                    info.Visible ? "Projeyi Gizle" : "Projeyi Göster", () => toggleVisibility(info.Id)));
                root.Controls.Add(_details);

                _selected.CheckedChanged += (_, _) => SelectionChanged?.Invoke(_info.Id, _selected.Checked);
                _expand.Click += (_, _) => ToggleExpanded();
                name.Click += (_, _) => ToggleExpanded();
            }

            private void ToggleExpanded()
            {
                _expanded = !_expanded;
                _details.Visible = _expanded;
                _expand.Text = _expanded ? "▼" : "▶";
                ExpandedChanged?.Invoke(_info.Id, _expanded);
            }

            private static Control Detail(string key, string value)
            {
                var p = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 1, 0, 1) };
                p.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
                p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                p.Controls.Add(new Label { Text = key + ":", AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 0);
                p.Controls.Add(new Label { Text = value, AutoSize = true, MaximumSize = new Size(280, 0) }, 1, 0);
                return p;
            }
        }
    }
}
