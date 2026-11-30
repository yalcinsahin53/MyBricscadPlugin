namespace BricsCadCoPre360;

internal sealed class CrsSelectionDialog : Form
{
    private readonly CoPreProject _project;
    private readonly ProjectCrsInfo? _preferredTarget;
    private readonly ComboBox _combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    private readonly Label _detected = new() { AutoSize = true, MaximumSize = new Size(640, 0) };
    private readonly Label _validation = new() { AutoSize = true, MaximumSize = new Size(640, 0) };
    private readonly Button _yes = new() { Text = "Evet", Width = 100, DialogResult = DialogResult.OK };
    private readonly Button _no = new() { Text = "Hayır", Width = 100, DialogResult = DialogResult.Cancel };
    private readonly List<ProjectCrsInfo> _targets;

    public ProjectCrsInfo SelectedTarget => (ProjectCrsInfo)_combo.SelectedItem!;
    public TargetCrsValidation? Validation { get; private set; }

    public CrsSelectionDialog(CoPreProject project, ProjectCrsInfo? preferredTarget = null)
    {
        _project = project;
        _preferredTarget = preferredTarget;
        if (project.CameraCrs == null || project.ProjectCrs == null)
            throw new InvalidOperationException("CRS bilgileri hazır değil.");

        Text = "CoPre360 v0.8 - CRS Seçimi ve Dönüşüm Onayı";
        Width = 720;
        Height = 630;
        MinimumSize = new Size(680, 570);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        AcceptButton = _yes;
        CancelButton = _no;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16), ColumnCount = 1, RowCount = 8 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var source = project.CameraCrs;
        var detected = project.ProjectCrs;
        string common = _preferredTarget == null
            ? string.Empty
            : $"\n\nORTAK CAD ÇALIŞMA CRS\n{_preferredTarget.Display}\nYeni proje varsayılan olarak bu hedef CRS ile açılır.";
        _detected.Text =
            $"KAMERA POSE CRS\n{source.Name} | EPSG:{source.Epsg} | Güven: {source.Confidence}\n\n" +
            $"PROJEDEN OTOMATİK TESPİT\n{detected.Display}\n" +
            $"Kaynak: {detected.SourceKind}\n{detected.SourceFile}" + common + "\n\n" +
            (_preferredTarget == null
                ? "Aşağıdaki seçim varsayılan olarak otomatik tespit edilen CRS'dir. Hatalı olduğunu düşünüyorsanız listeden değiştirebilirsiniz."
                : "Birden fazla proje aynı CAD oturumunda kullanılacağı için ortak CAD CRS'nin korunması önerilir.");

        var title = new Label { Text = "Proje / hedef koordinat sistemi:", AutoSize = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold), Margin = new Padding(0, 12, 0, 5) };
        var note = new Label { Text = "Liste: otomatik tespit + proje WKT + TUREF 3° TM zonları + WGS 84 UTM 6° zonları.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 4, 0, 10) };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Height = 42, AutoSize = true };
        buttons.Controls.Add(_no); buttons.Controls.Add(_yes);

        root.Controls.Add(_detected);
        root.Controls.Add(title);
        root.Controls.Add(_combo);
        root.Controls.Add(note);
        root.Controls.Add(new Label { Text = "Seçime göre kontrol:", AutoSize = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold), Margin = new Padding(0, 12, 0, 4) });
        root.Controls.Add(_validation);
        root.Controls.Add(new Label { Text = "Evet: seçili CRS'ye dönüşüm uygulanır ve kamera istasyonları mevcut CoPre360 proje koleksiyonuna eklenir.", AutoSize = true, Margin = new Padding(0, 14, 0, 6) });
        root.Controls.Add(buttons);

        _targets = ProjCrsEngine.GetSelectableTargets(detected).ToList();
        if (_preferredTarget != null && !_targets.Any(t => SameTarget(t, _preferredTarget)))
            _targets.Insert(0, _preferredTarget);

        _combo.DisplayMember = nameof(ProjectCrsInfo.Display);
        foreach (var t in _targets) _combo.Items.Add(t);

        int selectedIndex = -1;
        if (_preferredTarget != null)
            selectedIndex = _targets.FindIndex(x => SameTarget(x, _preferredTarget));
        if (selectedIndex < 0)
            selectedIndex = _targets.FindIndex(x => x.Epsg == detected.Epsg && x.Name == detected.Name);
        if (selectedIndex < 0) selectedIndex = 0;

        _combo.SelectedIndex = selectedIndex;
        _combo.SelectedIndexChanged += (_, _) => Recalculate();
        Shown += (_, _) => Recalculate();
    }

    private static bool SameTarget(ProjectCrsInfo a, ProjectCrsInfo b)
    {
        if (a.Epsg.HasValue && b.Epsg.HasValue) return a.Epsg.Value == b.Epsg.Value;
        return string.Equals(a.Definition, b.Definition, StringComparison.OrdinalIgnoreCase);
    }

    private void Recalculate()
    {
        if (_combo.SelectedItem is not ProjectCrsInfo target || _project.CameraCrs == null || _project.ProjectCrs == null) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            _yes.Enabled = false;
            Validation = ProjCrsEngine.ValidateTargetSelection(_project.Stations, _project.CameraCrs, target, _project.ProjectCrs);
            var v = Validation;
            string selected = target.Epsg.HasValue ? $"EPSG:{target.Epsg.Value} - {target.Name}" : "Proje WKT (özgün tanım)";
            string rt = v.RoundTrip == null ? "alınamadı" : $"{v.RoundTrip.Quality}; ort. {v.RoundTrip.MeanRoundTripMeters:0.######} m, maks. {v.RoundTrip.MaxRoundTripMeters:0.######} m";
            string first = v.FirstProjected == null ? "-" : $"{v.FirstProjected.X:0.###}, {v.FirstProjected.Y:0.###}, {v.FirstProjected.Z:0.###}";
            string commonWarning = _preferredTarget != null && !SameTarget(target, _preferredTarget)
                ? $"\n\nUYARI: Seçim mevcut ortak CAD CRS ({_preferredTarget.Display}) ile aynı değil. Bu seçimle proje koleksiyona eklenemez."
                : string.Empty;
            _validation.Text =
                $"SEÇİLİ HEDEF: {selected}\n" +
                $"İşlem: EPSG:{_project.CameraCrs.Epsg} → {(target.Epsg.HasValue ? $"EPSG:{target.Epsg.Value}" : "Proje WKT")}\n\n" +
                $"Proje WKT ile koordinat farkı: {v.E57MatchQuality}\n" +
                $"Ortalama: {v.MeanDifferenceFromE57Meters:0.######} m | Maksimum: {v.MaxDifferenceFromE57Meters:0.######} m\n\n" +
                $"Round-trip kontrolü: {rt}\n\n" +
                $"İlk panorama proje XYZ: {first}" + commonWarning;
            _yes.Enabled = _preferredTarget == null || SameTarget(target, _preferredTarget);
        }
        catch (Exception ex)
        {
            Validation = null;
            _validation.Text = "Bu seçim için dönüşüm hesaplanamadı:\n" + ex.Message;
            _yes.Enabled = false;
        }
        finally { Cursor = Cursors.Default; }
    }
}
