using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Bricscad.EditorInput;

namespace BricsCadHag;

internal sealed class HagForm : Form
{
    private readonly Editor? _editor;
    private readonly TextBox _source = new();
    private readonly ComboBox _writeVersion = new();
    private readonly NumericUpDown _cell = new();
    private readonly NumericUpDown _histBin = new();
    private readonly NumericUpDown _stableWindow = new();
    private readonly NumericUpDown _searchDepth = new();
    private readonly NumericUpDown _minStablePoints = new();
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Button _process = new();
    private readonly Button _openFolder = new();
    private CancellationTokenSource? _cts;
    private string? _lastOutput;

    public HagForm(Editor? editor)
    {
        _editor = editor;
        Text = "BricsCAD HAG Point Cloud Tools v0.4.3 - Pure LAS";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 710);
        Size = new Size(870, 775);
        Font = new Font("Segoe UI", 9F);
        BuildUi();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 3,
            RowCount = 14,
            AutoScroll = true
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        Controls.Add(root);

        AddLabel(root, "Kaynak LAS", 0);
        _source.Dock = DockStyle.Fill;
        root.Controls.Add(_source, 1, 0);
        var browse = new Button { Text = "Seç...", Dock = DockStyle.Fill };
        browse.Click += Browse_Click;
        root.Controls.Add(browse, 2, 0);

        AddLabel(root, "Çıktı LAS sürümü", 1);
        SetupCombo(_writeVersion,
            "Kaynakla aynı (önerilen)",
            "LAS 1.2",
            "LAS 1.3",
            "LAS 1.4");
        AddWide(root, _writeVersion, 1);

        AddLabel(root, "XY grid hücre boyutu (m)", 2);
        SetupNumeric(_cell, 0.25M, 5.00M, 1.00M, 2, 0.25M);
        AddWide(root, _cell, 2);

        AddLabel(root, "Z histogram adımı (m)", 3);
        SetupNumeric(_histBin, 0.005M, 0.10M, 0.02M, 3, 0.005M);
        AddWide(root, _histBin, 3);

        AddLabel(root, "Güvenilir yüzey penceresi (m)", 4);
        SetupNumeric(_stableWindow, 0.02M, 0.30M, 0.08M, 2, 0.01M);
        AddWide(root, _stableWindow, 4);

        AddLabel(root, "Ground arama blok derinliği (m)", 5);
        SetupNumeric(_searchDepth, 1.00M, 5.00M, 1.00M, 2, 0.25M);
        AddWide(root, _searchDepth, 5);

        AddLabel(root, "Normal minimum güvenilir nokta", 6);
        SetupNumeric(_minStablePoints, 1M, 100M, 5M, 0, 1M);
        AddWide(root, _minStablePoints, 6);

        var method = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(580, 0),
            Text =
                "v0.4.3: Önce v0.4.2 ile aynı bağımsız 1×1 m baseline GroundZ üretilir. Sonra GroundZ-MinZ >0.30 m olan hücreler tek ek LAS taramasında tekrar incelenir. " +
                "0.30-1.00 m aralığında kompakt 2-3 noktalı düşük yüzeyler adaptif olarak değerlendirilebilir; >1.00 m sıçramalarda yalnız daha sıkı çekirdek + genişletilmiş destek kabul edilir.",
            ForeColor = Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        };
        root.Controls.Add(method, 1, 7);
        root.SetColumnSpan(method, 2);

        var integrity = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(580, 0),
            Text =
                "Hücreler yine tamamen bağımsızdır: komşu, smoothing, bilinear interpolasyon ve çoğunluk-Z yoktur. " +
                "Final HAG = Point.Z - aynı 1×1 m hücrenin final GroundZ değeri. Rapor v0.4.2 baseline ile v0.4.3 final GroundZ'yi aynı çalışma içinde karşılaştırır; tüm LAS bucket'ları yeniden okunarak doğrulanır.",
            ForeColor = Color.DarkSlateGray,
            Padding = new Padding(0, 4, 0, 10)
        };
        root.Controls.Add(integrity, 1, 8);
        root.SetColumnSpan(integrity, 2);

        _process.Text = "1×1 ADAPTİF GROUND + HAG ÜRET";
        _process.Height = 44;
        _process.Dock = DockStyle.Fill;
        _process.Click += Process_Click;
        root.Controls.Add(_process, 1, 9);

        var cancel = new Button { Text = "İptal", Dock = DockStyle.Fill };
        cancel.Click += (_, _) => _cts?.Cancel();
        root.Controls.Add(cancel, 2, 9);

        _progress.Dock = DockStyle.Fill;
        root.Controls.Add(_progress, 1, 10);
        root.SetColumnSpan(_progress, 2);

        _status.AutoSize = true;
        _status.MaximumSize = new Size(690, 0);
        _status.Text = "Hazır. Kaynak LAS seçildiğinde sürüm ve point format otomatik algılanır.";
        _status.Padding = new Padding(0, 8, 0, 8);
        root.Controls.Add(_status, 1, 11);
        root.SetColumnSpan(_status, 2);

        _openFolder.Text = "Çıktı klasörünü aç";
        _openFolder.Enabled = false;
        _openFolder.Dock = DockStyle.Fill;
        _openFolder.Click += OpenFolder_Click;
        root.Controls.Add(_openFolder, 1, 12);
        root.SetColumnSpan(_openFolder, 2);

        var outputs = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(690, 0),
            Text =
                "Çıktılar _HAG_OUTPUT_V043_LAS1x_<RUN> klasörüne yazılır. GROUND_GRID_1M.asc, GROUND_CELL_DIAGNOSTICS.csv, " +
                "HAG_VALUES_F32.bin, beş HAG LAS dosyası ve HAG_REPORT_V043_<RUN>.txt üretilir.",
            ForeColor = Color.DimGray
        };
        root.Controls.Add(outputs, 1, 13);
        root.SetColumnSpan(outputs, 2);

        for (int i = 0; i < root.RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    }

    private static void SetupCombo(ComboBox combo, params string[] items)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;
        combo.Dock = DockStyle.Left;
        combo.Width = 260;
    }

    private static void AddWide(TableLayoutPanel root, Control c, int row)
    {
        root.Controls.Add(c, 1, row);
        root.SetColumnSpan(c, 2);
    }

    private static void AddLabel(TableLayoutPanel root, string text, int row)
    {
        root.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 6, 0, 0)
        }, 0, row);
    }

    private static void SetupNumeric(NumericUpDown control, decimal min, decimal max, decimal value, int decimals, decimal increment)
    {
        control.Minimum = min;
        control.Maximum = max;
        control.Value = value;
        control.DecimalPlaces = decimals;
        control.Increment = increment;
        control.Dock = DockStyle.Left;
        control.Width = 170;
    }

    private void Browse_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog { Filter = "LAS|*.las", CheckFileExists = true, Multiselect = false };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _source.Text = dlg.FileName;
        InspectSelectedSource();
    }

    private void InspectSelectedSource()
    {
        try
        {
            var h = LasRawReader.ReadHeader(_source.Text);
            _status.Text = $"Otomatik algılandı: LAS {h.VersionMajor}.{h.VersionMinor} | Point Format {h.PointFormat} | " +
                           $"Record {h.PointRecordLength} byte | {h.PointCount:N0} nokta | Dosya {h.FileLength / 1024.0 / 1024.0 / 1024.0:0.00} GB";
        }
        catch (Exception ex) { _status.Text = "Kaynak LAS okunamadı: " + ex.Message; }
    }

    private LasWriteVersionPreference SelectedWritePreference() => _writeVersion.SelectedIndex switch
    {
        1 => LasWriteVersionPreference.Las12,
        2 => LasWriteVersionPreference.Las13,
        3 => LasWriteVersionPreference.Las14,
        _ => LasWriteVersionPreference.SameAsSource
    };

    private async void Process_Click(object? sender, EventArgs e)
    {
        if (!File.Exists(_source.Text) || !Path.GetExtension(_source.Text).Equals(".las", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Sıkıştırılmamış .LAS dosyası seçin.", "HAG Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            var header = LasRawReader.ReadHeader(_source.Text);
            byte target = LasVersionPolicy.ResolveOutputMinor(header, SelectedWritePreference());
            LasVersionPolicy.ValidateOutputCompatibility(header, target);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Çıktı LAS sürümü uyumsuz", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _status.Text = "Çıktı sürümü: " + ex.Message;
            return;
        }

        _process.Enabled = false;
        _openFolder.Enabled = false;
        _progress.Value = 0;
        _cts = new CancellationTokenSource();

        var options = new HagOptions(
            _source.Text,
            (double)_cell.Value,
            (double)_histBin.Value,
            (double)_stableWindow.Value,
            (double)_searchDepth.Value,
            (int)_minStablePoints.Value,
            LasReadVersionPreference.Auto,
            SelectedWritePreference());

        var uiProgress = new Progress<HagProgress>(p =>
        {
            _progress.Value = Math.Clamp(p.Percent, 0, 100);
            _status.Text = p.Message;
            _editor?.WriteMessage($"\n[HAG v0.4.3] {p.Percent}% - {p.Message}");
        });

        try
        {
            var result = await Task.Run(() => HagEngine043.Process(options, uiProgress, _cts.Token));
            _lastOutput = result.OutputFolder;
            _openFolder.Enabled = true;

            var h = LasRawReader.ReadHeader(_source.Text);
            byte outputMinor = LasVersionPolicy.ResolveOutputMinor(h, options.WriteVersion);
            _status.Text = $"Tamamlandı. v0.4.2 baseline / v0.4.3 refinement ve band audit geçti. {result.SourcePointCount:N0} nokta | " +
                           $"LAS 1.{h.VersionMinor} → LAS 1.{outputMinor}\n{result.OutputFolder}";

            MessageBox.Show(
                this,
                "HAG v0.4.3 Pure LAS tamamlandı.\n\n" +
                "GroundZ: bağımsız 1×1 m baseline + adaptif/strict ikinci kontrol\n" +
                "HAG: Z - aynı hücrenin final GroundZ değeri\n\n" +
                $"Kaynak: LAS 1.{h.VersionMinor} / PF{h.PointFormat}\n" +
                $"Çıktı: LAS 1.{outputMinor}\n" +
                $"Nokta: {result.SourcePointCount:N0}\n" +
                $"Negative: {result.NegativeCount:N0}\n" +
                $"0-0.30 m: {result.Count000030:N0}\n" +
                $"0.30-1.00 m: {result.Count030100:N0}\n" +
                $"1.00-2.00 m: {result.Count100200:N0}\n" +
                $"2.00+ m: {result.Count200Plus:N0}\n\n" +
                $"HAG min/max/mean: {result.MinHag:0.###} / {result.MaxHag:0.###} / {result.MeanHag:0.###} m\n\n" +
                "v0.4.2→v0.4.3 kazanım sayaçları HAG_REPORT_V043 dosyasındadır.",
                "HAG Tools v0.4.3",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (OperationCanceledException) { _status.Text = "İşlem iptal edildi."; }
        catch (Exception ex)
        {
            _status.Text = "Hata: " + ex.Message;
            MessageBox.Show(this, ex.ToString(), "HAG Tools v0.4.3 - Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _process.Enabled = true;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OpenFolder_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastOutput) || !Directory.Exists(_lastOutput)) return;
        Process.Start(new ProcessStartInfo { FileName = _lastOutput, UseShellExecute = true });
    }
}
