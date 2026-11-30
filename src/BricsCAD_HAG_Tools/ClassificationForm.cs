using System.Globalization;
using System.Windows.Forms;
using Bricscad.EditorInput;

namespace BricsCadHag;

internal sealed class ClassificationForm : Form
{
    private readonly Editor? _editor;
    private readonly CheckBox _hagClassify = new()
    {
        Text = "HAG Sınıflandırma",
        Checked = true,
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
    private readonly CheckBox _noiseClassify = new()
    {
        Text = "Yansıma Noktaları (Noise)",
        Checked = false,
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
    private readonly CheckBox _buildingClassify = new()
    {
        Text = "Build Sınıflandırması",
        Checked = false,
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
    private readonly CheckBox _lowVegetationClassify = new()
    {
        Text = "Low Vegetation",
        Checked = false,
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
    private readonly CheckBox _highVegetationClassify = new()
    {
        Text = "High Vegetation",
        Checked = false,
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
    private readonly Button _hagAccordionButton = new() { Text = "▼", Width = 34, Height = 30 };
    private readonly Button _noiseAccordionButton = new() { Text = "▶", Width = 34, Height = 30 };
    private readonly Button _buildingAccordionButton = new() { Text = "▶", Width = 34, Height = 30 };
    private readonly Button _lowVegetationAccordionButton = new() { Text = "▶", Width = 34, Height = 30 };
    private readonly Button _highVegetationAccordionButton = new() { Text = "▶", Width = 34, Height = 30 };
    private readonly TextBox _source = new() { ReadOnly = true };
    private readonly TextBox _boundaries = new() { Text = "0.30, 1.00, 2.00" };
    private readonly ComboBox _outputFormat = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430 };
    private readonly NumericUpDown _cellSize = CreateNumeric(0.25M, 5.00M, 1.00M, 2, 0.25M);
    private readonly NumericUpDown _histogramBin = CreateNumeric(0.005M, 0.10M, 0.020M, 3, 0.005M);
    private readonly NumericUpDown _stableWindow = CreateNumeric(0.02M, 0.30M, 0.08M, 2, 0.01M);
    private readonly NumericUpDown _searchDepth = CreateNumeric(1.00M, 5.00M, 1.00M, 2, 0.25M);
    private readonly NumericUpDown _minStablePoints = CreateNumeric(1M, 100M, 5M, 0, 1M);
    private readonly ComboBox _noiseMethod = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly NumericUpDown _noiseMeanK = CreateNumeric(2M, 128M, 8M, 0, 1M);
    private readonly NumericUpDown _noiseMultiplier = CreateNumeric(0.10M, 5.00M, 2.00M, 2, 0.10M);
    private readonly NumericUpDown _noiseRadius = CreateNumeric(0.01M, 10.00M, 1.00M, 2, 0.10M);
    private readonly NumericUpDown _noiseMinNeighbors = CreateNumeric(1M, 100M, 2M, 0, 1M);
    private readonly NumericUpDown _buildingMinimumHeight = CreateNumeric(0M, 100M, 2.00M, 2, 0.10M);
    private readonly NumericUpDown _buildingNeighbors = CreateNumeric(3M, 128M, 12M, 0, 1M);
    private readonly NumericUpDown _buildingPlanarity = CreateNumeric(0M, 1M, 0.85M, 2, 0.05M);
    private readonly NumericUpDown _buildingClusterTolerance = CreateNumeric(0.05M, 5.00M, 0.50M, 2, 0.05M);
    private readonly NumericUpDown _buildingMinimumClusterPoints = CreateNumeric(2M, 100000M, 20M, 0, 1M);
    private readonly NumericUpDown _lowVegetationMinimum = CreateNumeric(0M, 20M, 0.05M, 2, 0.10M);
    private readonly NumericUpDown _lowVegetationMaximum = CreateNumeric(0.01M, 20M, 0.50M, 2, 0.10M);
    private readonly NumericUpDown _highVegetationMinimum = CreateNumeric(0M, 100M, 2.00M, 2, 0.10M);
    private readonly Label _preview = new()
    {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        ForeColor = System.Drawing.Color.DarkSlateGray
    };
    private readonly Label _status = new()
    {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        ForeColor = System.Drawing.Color.DimGray
    };
    private readonly Button _apply = new() { Text = "Sınıflandır", Height = 44 };
    private readonly Button _cancel = new() { Text = "İptal", Width = 100, Height = 36, Enabled = false };
    private CancellationTokenSource? _cts;

    public ClassificationForm(Editor? editor)
    {
        _editor = editor;
        Text = "Nokta Bulutu Sınıflandırma";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(700, 640);
        Size = new Size(820, 760);
        Font = new Font("Segoe UI", 9F);
        BuildUi();
        UpdatePreview();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 2,
            RowCount = 8,
            AutoScroll = true
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        AddLabel(root, "Nokta bulutu (.las)", 0);
        var sourceRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        _source.Width = 390;
        var browse = new Button { Text = "Seç...", Width = 80 };
        browse.Click += Browse_Click;
        sourceRow.Controls.Add(_source);
        sourceRow.Controls.Add(browse);
        root.Controls.Add(sourceRow, 1, 0);

        root.Controls.Add(BuildAccordion(_noiseClassify, _noiseAccordionButton, BuildNoiseDetails(), false), 0, 1);
        root.SetColumnSpan(root.GetControlFromPosition(0, 1)!, 2);
        root.Controls.Add(BuildAccordion(_hagClassify, _hagAccordionButton, BuildHagDetails(), true), 0, 2);
        root.SetColumnSpan(root.GetControlFromPosition(0, 2)!, 2);
        root.Controls.Add(BuildAccordion(_buildingClassify, _buildingAccordionButton, BuildBuildingDetails(), false), 0, 3);
        root.SetColumnSpan(root.GetControlFromPosition(0, 3)!, 2);
        root.Controls.Add(BuildAccordion(_lowVegetationClassify, _lowVegetationAccordionButton, BuildLowVegetationDetails(), false), 0, 4);
        root.SetColumnSpan(root.GetControlFromPosition(0, 4)!, 2);
        root.Controls.Add(BuildAccordion(_highVegetationClassify, _highVegetationAccordionButton, BuildHighVegetationDetails(), false), 0, 5);
        root.SetColumnSpan(root.GetControlFromPosition(0, 5)!, 2);

        root.Controls.Add(_status, 1, 6);
        root.SetColumnSpan(_status, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var close = new Button { Text = "Kapat", Width = 100, Height = 36 };
        close.Click += (_, _) => Close();
        _cancel.Click += (_, _) => _cts?.Cancel();
        buttons.Controls.Add(close);
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_apply);
        _apply.Click += Apply_Click;
        root.Controls.Add(buttons, 1, 7);
        root.SetColumnSpan(buttons, 2);

        _noiseMethod.Items.Add("İstatistiksel (SOR)");
        _noiseMethod.Items.Add("Komşu yarıçapı");
        _noiseMethod.SelectedIndex = 0;
        _noiseMethod.SelectedIndexChanged += (_, _) => UpdateNoiseMethodControls();
        UpdateNoiseMethodControls();
    }

    private Control BuildAccordion(CheckBox selection, Button toggle, Control details, bool expanded)
    {
        var section = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 4, 0, 4)
        };
        section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = new Panel { Height = 36, Dock = DockStyle.Top, Padding = new Padding(6, 2, 2, 2) };
        selection.Dock = DockStyle.Fill;
        toggle.Dock = DockStyle.Right;
        toggle.Text = expanded ? "▼" : "▶";
        toggle.AccessibleName = expanded ? "Bölümü daralt" : "Bölümü genişlet";
        var tooltip = new ToolTip();
        tooltip.SetToolTip(toggle, toggle.AccessibleName);
        header.Controls.Add(selection);
        header.Controls.Add(toggle);

        var body = new Panel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Padding = new Padding(20, 2, 4, 8), Visible = expanded };
        body.Controls.Add(details);
        toggle.Click += (_, _) =>
        {
            body.Visible = !body.Visible;
            toggle.Text = body.Visible ? "▼" : "▶";
            toggle.AccessibleName = body.Visible ? "Bölümü daralt" : "Bölümü genişlet";
            tooltip.SetToolTip(toggle, toggle.AccessibleName);
            section.PerformLayout();
        };

        section.Controls.Add(header, 0, 0);
        section.Controls.Add(body, 0, 1);
        return section;
    }

    private Control BuildHagDetails()
    {
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 9, Dock = DockStyle.Top };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddLabel(details, "Dışa aktarma biçimi", 0);
        _outputFormat.Items.Add("Standart LAS 1.4 / PF6+ (özel sınıf kodları 222+)");
        _outputFormat.Items.Add("Eski yazılımlar: LAS 1.2 / PF3 (özel sınıf kodları 20-31)");
        _outputFormat.SelectedIndex = 0;
        _hagClassify.CheckedChanged += (_, _) =>
        {
            _outputFormat.Enabled = _hagClassify.Checked;
            _boundaries.Enabled = _hagClassify.Checked;
        };
        details.Controls.Add(_outputFormat, 1, 0);

        AddLabel(details, "HAG sınır değerleri (m)", 1);
        details.Controls.Add(_boundaries, 1, 1);
        _boundaries.TextChanged += (_, _) => UpdatePreview();
        AddLabel(details, "Sınıf önizleme", 2);
        details.Controls.Add(_preview, 1, 2);
        AddNumericRow(details, "XY grid hücre boyutu (m)", _cellSize, 3);
        AddNumericRow(details, "Z histogram adımı (m)", _histogramBin, 4);
        AddNumericRow(details, "Güvenilir yüzey penceresi (m)", _stableWindow, 5);
        AddNumericRow(details, "Ground arama blok derinliği (m)", _searchDepth, 6);
        AddNumericRow(details, "Normal minimum güvenilir nokta", _minStablePoints, 7);

        var info = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = "Bu değerler GroundZ ve HAG hesabını belirler; Low/High Vegetation sınıfları da bu zemini kullanır. Histogram adımı, güvenilir yüzey penceresini aşamaz.",
            ForeColor = System.Drawing.Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        };
        details.Controls.Add(info, 1, 8);
        return details;
    }

    private Control BuildNoiseDetails()
    {
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 6, Dock = DockStyle.Top };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddLabel(details, "Noise algılama yöntemi", 0);
        details.Controls.Add(_noiseMethod, 1, 0);
        AddNumericRow(details, "Komşu sayısı (mean K)", _noiseMeanK, 1);
        AddNumericRow(details, "Standart sapma çarpanı", _noiseMultiplier, 2);
        AddNumericRow(details, "Komşu arama yarıçapı (m)", _noiseRadius, 3);
        AddNumericRow(details, "Minimum komşu sayısı", _noiseMinNeighbors, 4);
        var info = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = "Noise noktaları LAS class 7 olur. Noise önce çalışır; mevcut ve yeni class 7 noktaları zemin, HAG, Build ve bitki hesaplarına katılmaz. Noise noktalarının HAG değeri hesaplanmaz. Yalnız Noise seçilirse kaynak LAS biçimi korunur.",
            ForeColor = System.Drawing.Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        };
        details.Controls.Add(info, 1, 5);
        return details;
    }

    private Control BuildLowVegetationDetails()
    {
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 3, Dock = DockStyle.Top };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddNumericRow(details, "Minimum HAG (m, dahil)", _lowVegetationMinimum, 0);
        AddNumericRow(details, "Maximum HAG (m, hariç)", _lowVegetationMaximum, 1);
        details.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = "Aralıktaki noktalar LAS class 3 (Low Vegetation) olur. HAG kapalıysa mevcut Ground ve diğer sınıflar korunur; çıktı kaynak LAS biçimini korur.",
            ForeColor = System.Drawing.Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        }, 1, 2);
        return details;
    }

    private Control BuildBuildingDetails()
    {
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 6, Dock = DockStyle.Top };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddNumericRow(details, "Minimum HAG (m)", _buildingMinimumHeight, 0);
        AddNumericRow(details, "Komşu sayısı (KNN)", _buildingNeighbors, 1);
        AddNumericRow(details, "Minimum planarlık (0-1)", _buildingPlanarity, 2);
        AddNumericRow(details, "3D küme toleransı (m)", _buildingClusterTolerance, 3);
        AddNumericRow(details, "Minimum küme noktası", _buildingMinimumClusterPoints, 4);
        details.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = "PDAL HAG + yerel düzlemsellik + 3D küme ölçütleriyle bina adayı bulur; adayları LAS class 6 yapar. Bu geometrik bir heuristiktir, kesin bina tanıyıcı değildir. Noise class 7 ve Ground class 2 korunur.",
            ForeColor = System.Drawing.Color.DarkSlateGray,
            Padding = new Padding(0, 8, 0, 8)
        }, 1, 5);
        return details;
    }

    private Control BuildHighVegetationDetails()
    {
        var details = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 2, Dock = DockStyle.Top };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddNumericRow(details, "Minimum HAG (m, dahil)", _highVegetationMinimum, 0);
        details.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            Text = "Bu eşik ve üzerindeki noktalar LAS class 5 (High Vegetation) olur. HAG kapalıysa mevcut Ground ve diğer sınıflar korunur; çıktı kaynak LAS biçimini korur.",
            ForeColor = System.Drawing.Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        }, 1, 1);
        return details;
    }

    private static void AddNumericRow(TableLayoutPanel root, string label, NumericUpDown control, int row)
    {
        AddLabel(root, label, row);
        root.Controls.Add(control, 1, row);
    }

    private void UpdateNoiseMethodControls()
    {
        bool statistical = _noiseMethod.SelectedIndex == 0;
        _noiseMeanK.Enabled = statistical;
        _noiseMultiplier.Enabled = statistical;
        _noiseRadius.Enabled = !statistical;
        _noiseMinNeighbors.Enabled = !statistical;
    }

    private static void AddLabel(TableLayoutPanel root, string text, int row)
    {
        root.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 3) }, 0, row);
    }

    private static NumericUpDown CreateNumeric(decimal minimum, decimal maximum, decimal value, int decimals, decimal increment) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Value = value,
        DecimalPlaces = decimals,
        Increment = increment,
        Dock = DockStyle.Left,
        Width = 170
    };

    private void Browse_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Sınıflandırılacak nokta bulutu (.las) seçin",
            Filter = "LAS nokta bulutu (*.las)|*.las|Tüm dosyalar (*.*)|*.*"
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        _source.Text = dlg.FileName;
    }

    private bool TryParseBoundaries(out List<double> boundaries)
    {
        boundaries = new List<double>();
        var parts = _boundaries.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                return false;
            if (!double.IsFinite(value)) return false;
            if (boundaries.Count > 0 && value <= boundaries[^1]) return false;
            boundaries.Add(value);
        }
        return true;
    }

    private void UpdatePreview()
    {
        if (!TryParseBoundaries(out var boundaries) || boundaries.Count == 0)
        {
            _preview.Text = "Geçerli sınır girin (ör. 0.30, 1.00, 2.00).";
            return;
        }
        try { _preview.Text = "Sınıflar: " + CustomHagBandFactory.Preview(boundaries); }
        catch (Exception ex) { _preview.Text = "Sınır hatası: " + ex.Message; }
    }

    private async void Apply_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_source.Text) || !File.Exists(_source.Text))
        {
            MessageBox.Show("Lütfen geçerli bir .las nokta bulutu dosyası seçin.", "Sınıflandırma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool runHag = _hagClassify.Checked;
        bool runNoise = _noiseClassify.Checked;
        bool runBuilding = _buildingClassify.Checked;
        bool runLowVegetation = _lowVegetationClassify.Checked;
        bool runHighVegetation = _highVegetationClassify.Checked;
        bool runVegetation = runLowVegetation || runHighVegetation;
        bool buildHagStage = runHag || runBuilding || runVegetation;
        if (!runHag && !runNoise && !runBuilding && !runVegetation)
        {
            MessageBox.Show("Lütfen en az bir sınıflandırma yöntemi seçin.", "Sınıflandırma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var boundaries = new List<double>();
        if (runHag && (!TryParseBoundaries(out boundaries) || boundaries.Count == 0))
        {
            MessageBox.Show("Geçerli HAG sınır değerleri girin (küçükten büyüğe, virgülle ayrılmış).", "Sınıflandırma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (buildHagStage && _stableWindow.Value < _histogramBin.Value)
        {
            MessageBox.Show("Güvenilir yüzey penceresi, Z histogram adımından küçük olamaz.", "HAG ayarları", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (runNoise || runBuilding)
        {
            try { PdalService.ValidateInput(_source.Text); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "PDAL sınıflandırma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        var options = new HagOptions(
            _source.Text,
            (double)_cellSize.Value,
            (double)_histogramBin.Value,
            (double)_stableWindow.Value,
            (double)_searchDepth.Value,
            (int)_minStablePoints.Value,
            LasReadVersionPreference.Auto, LasWriteVersionPreference.Las14);
        var exportFormat = runHag && _outputFormat.SelectedIndex == 1
            ? ClassificationExportFormat.Las12Legacy
            : ClassificationExportFormat.Las14Extended;
        if (runHag && exportFormat == ClassificationExportFormat.Las12Legacy && boundaries.Count + 1 > 12)
        {
            MessageBox.Show("LAS 1.2 / PF3 en fazla 12 özel HAG sınıfı (20-31) destekler. Sınır değerlerini azaltın veya LAS 1.4 seçin.", "Sınıf sayısı sınırı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var noiseOptions = new NoiseClassificationOptions(
            _noiseMethod.SelectedIndex == 1 ? NoiseDetectionMethod.Radius : NoiseDetectionMethod.Statistical,
            (int)_noiseMeanK.Value,
            (double)_noiseMultiplier.Value,
            (double)_noiseRadius.Value,
            (int)_noiseMinNeighbors.Value);
        var buildingOptions = new BuildingClassificationOptions(
            (double)_buildingMinimumHeight.Value,
            (int)_buildingNeighbors.Value,
            (double)_buildingPlanarity.Value,
            (double)_buildingClusterTolerance.Value,
            (int)_buildingMinimumClusterPoints.Value);
        double lowVegetationMinimum = (double)_lowVegetationMinimum.Value;
        double lowVegetationMaximum = (double)_lowVegetationMaximum.Value;
        double highVegetationMinimum = (double)_highVegetationMinimum.Value;
        var hagStageBoundaries = runHag ? boundaries : new List<double> { 0.30, 1.00, 2.00 };

        string sourceDir = Path.GetDirectoryName(Path.GetFullPath(_source.Text)) ?? Environment.CurrentDirectory;
        string baseName = Path.GetFileNameWithoutExtension(_source.Text);
        var selectedMethods = new List<string>();
        if (runNoise) selectedMethods.Add("NOISE");
        if (runBuilding) selectedMethods.Add("BUILD");
        if (runVegetation) selectedMethods.Add("VEGETATION");
        string outputSuffix = runHag
            ? exportFormat == ClassificationExportFormat.Las12Legacy ? "_CLASSIFIED_LAS12_PF3" : "_CLASSIFIED"
            : "_" + string.Join("_", selectedMethods) + "_CLASSIFIED";
        string outputFile = Path.Combine(sourceDir, baseName + outputSuffix + ".las");
        bool temporaryHagStage = buildHagStage && (runBuilding || runVegetation);
        string hagStageFile = temporaryHagStage
            ? Path.Combine(sourceDir, baseName + "_HAG_STAGE_" + Guid.NewGuid().ToString("N") + ".las")
            : outputFile;
        string vegetationWorkingFile = outputFile + ".vegetation-working.las";
        string? noiseStageFile = null;
        string? buildingStageFile = null;
        var temporaryFiles = new List<string>();
        if (runNoise && buildHagStage)
        {
            noiseStageFile = Path.Combine(sourceDir, baseName + "_NOISE_STAGE_" + Guid.NewGuid().ToString("N") + ".las");
            temporaryFiles.Add(noiseStageFile);
        }
        if (runBuilding && runVegetation)
        {
            buildingStageFile = Path.Combine(sourceDir, baseName + "_BUILD_STAGE_" + Guid.NewGuid().ToString("N") + ".las");
            temporaryFiles.Add(buildingStageFile);
        }

        _apply.Enabled = false;
        _cancel.Enabled = true;
        _status.Text = "Sınıflandırma başlatılıyor...";
        _cts = new CancellationTokenSource();
        var progress = new Progress<HagProgress>(p => _status.Text = $"%{p.Percent} {p.Message}");

        try
        {
            ClassificationResult? hagResult = null;
            VegetationClassificationResult? vegetationResult = null;
            ulong? buildingCount = null;
            await Task.Run(async () =>
            {
                string currentInput = options.SourceFile;
                if (runNoise)
                {
                    string noiseOutput = noiseStageFile ?? outputFile;
                    await PdalService.ClassifyNoiseAsync(currentInput, noiseOutput, noiseOptions, progress, _cts.Token);
                    currentInput = noiseOutput;
                }

                if (buildHagStage)
                {
                    var stageResult = HagEngineClassify.Process(options with { SourceFile = currentInput }, hagStageBoundaries, hagStageFile,
                        exportFormat, progress, _cts.Token);
                    if (runHag) hagResult = stageResult;
                    if (runHag) currentInput = hagStageFile;
                }

                if (runBuilding)
                {
                    string buildingOutput = buildingStageFile ?? outputFile;
                    buildingCount = await PdalService.ClassifyBuildingsAsync(
                        currentInput, hagStageFile, buildingOutput, buildingOptions,
                        preserveExistingClasses: !runHag, progress, _cts.Token);
                    currentInput = buildingOutput;
                }

                if (runVegetation)
                {
                    vegetationResult = VegetationClassificationWriter.Apply(
                        currentInput,
                        hagStageFile,
                        vegetationWorkingFile,
                        runLowVegetation,
                        lowVegetationMinimum,
                        lowVegetationMaximum,
                        runHighVegetation,
                        highVegetationMinimum,
                        preserveExistingNonVegetationClasses: !runHag,
                        progress,
                        _cts.Token);
                    File.Move(vegetationWorkingFile, outputFile, true);
                }
            }, _cts.Token);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Çıktı: {outputFile}");
            if (hagResult != null)
            {
                sb.AppendLine($"Biçim: {(exportFormat == ClassificationExportFormat.Las12Legacy ? "LAS 1.2 / PF3 (20-31)" : "LAS 1.4 / PF6+ (222+)")}");
                sb.AppendLine($"Kaynak nokta: {hagResult.SourcePointCount:N0}");
                ulong eligible = hagResult.Classes.Aggregate(0UL, (sum, item) => sum + item.PointCount);
                sb.AppendLine($"HAG dışında tutulan class 7: {hagResult.SourcePointCount - eligible:N0}");
                sb.AppendLine(eligible == 0 ? "HAG: hesaplanacak Noise dışı nokta yok."
                    : $"HAG: min {hagResult.MinHag:0.###} / max {hagResult.MaxHag:0.###} / ort {hagResult.MeanHag:0.###} m");
                sb.AppendLine();
                sb.AppendLine("HAG sınıfları:");
                foreach (var c in hagResult.Classes)
                    sb.AppendLine($"  Kod {c.Code} | {c.BandDisplay} | {c.PointCount:N0} nokta");
                foreach (var warning in hagResult.CollisionWarnings) sb.AppendLine("Uyarı: " + warning);
            }
            if (runNoise)
                sb.AppendLine($"Noise: LAS class 7 (Low Point/Noise), {(_noiseMethod.SelectedIndex == 0 ? $"SOR mean K={_noiseMeanK.Value}, σ={_noiseMultiplier.Value}" : $"Radius={_noiseRadius.Value} m, min komşu={_noiseMinNeighbors.Value}")}");
            if (buildingCount.HasValue)
                sb.AppendLine($"Build (LAS class 6): {buildingCount.Value:N0} nokta | HAG >= {_buildingMinimumHeight.Value} m | planarlık >= {_buildingPlanarity.Value:0.##} | minimum küme {_buildingMinimumClusterPoints.Value:N0}");
            if (vegetationResult != null)
            {
                if (runLowVegetation)
                    sb.AppendLine($"Low Vegetation (class 3, {_lowVegetationMinimum.Value}-{_lowVegetationMaximum.Value} m): {vegetationResult.LowCount:N0} nokta");
                if (runHighVegetation)
                    sb.AppendLine($"High Vegetation (class 5, >= {_highVegetationMinimum.Value} m): {vegetationResult.HighCount:N0} nokta");
                if (!runHag)
                    sb.AppendLine("Biçim: Kaynak LAS biçimi (yalnız class alanları güncellendi).");
            }

            _status.Text = "Tamamlandı.";
            MessageBox.Show(sb.ToString(), "Sınıflandırma tamamlandı", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Sınıflandırma iptal edildi.";
        }
        catch (Exception ex)
        {
            _status.Text = "Hata oluştu.";
            MessageBox.Show(ex.Message, "Sınıflandırma hatası", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (temporaryHagStage) temporaryFiles.Add(hagStageFile);
            temporaryFiles.Add(vegetationWorkingFile);
            foreach (string temporaryFile in temporaryFiles)
            {
                try { if (File.Exists(temporaryFile)) File.Delete(temporaryFile); }
                catch (Exception ex) { _editor?.WriteMessage($"\nGeçici dosya silinemedi: {temporaryFile}: {ex.Message}"); }
            }
            _apply.Enabled = true;
            _cancel.Enabled = false;
            _cts.Dispose();
            _cts = null;
        }
    }
}
