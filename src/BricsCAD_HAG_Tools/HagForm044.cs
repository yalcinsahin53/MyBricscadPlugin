using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using Bricscad.EditorInput;

namespace BricsCadHag;

internal sealed class HagForm044 : Form
{
    private readonly Editor? _editor;
    private readonly TextBox _source = new();
    private readonly ComboBox _writeVersion = new();
    private readonly NumericUpDown _cell = new();
    private readonly NumericUpDown _histBin = new();
    private readonly NumericUpDown _stableWindow = new();
    private readonly NumericUpDown _searchDepth = new();
    private readonly NumericUpDown _minStablePoints = new();
    private readonly CheckBox _customGrouping = new();
    private readonly DataGridView _boundaryGrid = new();
    private readonly Button _addBoundary = new();
    private readonly Button _removeBoundary = new();
    private readonly Button _resetBoundaries = new();
    private readonly Label _groupPreview = new();
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Button _process = new();
    private readonly Button _openFolder = new();
    private CancellationTokenSource? _cts;
    private string? _lastOutput;

    public HagForm044(Editor? editor)
    {
        _editor = editor;
        Text = "BricsCAD HAG Point Cloud Tools v0.4.6.1 - Pure LAS";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 820);
        Size = new Size(980, 920);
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
            RowCount = 15,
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
        SetupCombo(_writeVersion, "Kaynakla aynı (önerilen)", "LAS 1.2", "LAS 1.3", "LAS 1.4");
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

        AddLabel(root, "HAG çıktı grupları", 7);
        var groupingBox = BuildGroupingBox();
        root.Controls.Add(groupingBox, 1, 7);
        root.SetColumnSpan(groupingBox, 2);

        var method = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Text =
                "Varsayılan seçenekte v0.4.5'in Negative, 0-0.30, 0.30-1.00, 1.00-2.00 ve 2.00+ kod yolu aynen çalışır. Özel gruplandırma yalnız LAS çıktı aralıklarını değiştirir; GroundZ, refinement ve HAG hesabını değiştirmez.",
            ForeColor = Color.DimGray,
            Padding = new Padding(0, 8, 0, 8)
        };
        root.Controls.Add(method, 1, 8);
        root.SetColumnSpan(method, 2);

        var naming = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Text =
                "Özel sınırlar küçükten büyüğe girilir. Her sınır yeni bir grup oluşturur. Alt sınır gruba dahildir, üst sınır dahil değildir; ilk ve son gruplar tüm HAG değerlerini kapsar.",
            ForeColor = Color.DarkSlateGray,
            Padding = new Padding(0, 4, 0, 10)
        };
        root.Controls.Add(naming, 1, 9);
        root.SetColumnSpan(naming, 2);

        _process.Text = "1×1 ADAPTİF GROUND + HAG ÜRET";
        _process.Height = 44;
        _process.Dock = DockStyle.Fill;
        _process.Click += Process_Click;
        root.Controls.Add(_process, 1, 10);

        var cancel = new Button { Text = "İptal", Dock = DockStyle.Fill };
        cancel.Click += (_, _) => _cts?.Cancel();
        root.Controls.Add(cancel, 2, 10);

        _progress.Dock = DockStyle.Fill;
        root.Controls.Add(_progress, 1, 11);
        root.SetColumnSpan(_progress, 2);

        _status.AutoSize = true;
        _status.MaximumSize = new Size(790, 0);
        _status.Text = "Hazır. Varsayılan gruplandırma seçili; kaynak LAS seçildiğinde sürüm ve point format otomatik algılanır.";
        _status.Padding = new Padding(0, 8, 0, 8);
        root.Controls.Add(_status, 1, 12);
        root.SetColumnSpan(_status, 2);

        _openFolder.Text = "Çıktı klasörünü aç";
        _openFolder.Enabled = false;
        _openFolder.Dock = DockStyle.Fill;
        _openFolder.Click += OpenFolder_Click;
        root.Controls.Add(_openFolder, 1, 13);
        root.SetColumnSpan(_openFolder, 2);

        var outputs = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(790, 0),
            Text = "Varsayılan örnek: _NEGATIVE.las, _000_030.las ... | Özel örnek: _LT_0.las, _0_TO_0P5.las, _GE_0P5.las",
            ForeColor = Color.DimGray
        };
        root.Controls.Add(outputs, 1, 14);
        root.SetColumnSpan(outputs, 2);

        for (int i = 0; i < root.RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ResetBoundaries();
        SetGroupingControlsEnabled(false);
    }

    private Control BuildGroupingBox()
    {
        var box = new GroupBox
        {
            Text = "Varsayılan veya kullanıcı tanımlı ayrıştırma",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(10)
        };
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 4
        };
        box.Controls.Add(panel);

        _customGrouping.Text = "Özel HAG sınırlarını kullan";
        _customGrouping.AutoSize = true;
        _customGrouping.CheckedChanged += (_, _) =>
        {
            SetGroupingControlsEnabled(_customGrouping.Checked);
            UpdateGroupPreview();
        };
        panel.Controls.Add(_customGrouping, 0, 0);

        _boundaryGrid.Height = 125;
        _boundaryGrid.Dock = DockStyle.Fill;
        _boundaryGrid.AllowUserToAddRows = false;
        _boundaryGrid.AllowUserToDeleteRows = false;
        _boundaryGrid.AllowUserToResizeRows = false;
        _boundaryGrid.RowHeadersVisible = false;
        _boundaryGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _boundaryGrid.MultiSelect = true;
        _boundaryGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _boundaryGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Boundary",
            HeaderText = "Sınır değeri (m)"
        });
        _boundaryGrid.CellEndEdit += (_, _) => UpdateGroupPreview();
        _boundaryGrid.RowsRemoved += (_, _) => UpdateGroupPreview();
        panel.Controls.Add(_boundaryGrid, 0, 1);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        _addBoundary.Text = "Sınır ekle";
        _removeBoundary.Text = "Seçileni sil";
        _resetBoundaries.Text = "Varsayılana dön";
        _addBoundary.Click += (_, _) =>
        {
            double next = 0;
            try
            {
                var current = ReadBoundaries();
                next = current.Count == 0 ? 0 : current[^1] + 1.0;
            }
            catch { }
            _boundaryGrid.Rows.Add(next.ToString("0.###", CultureInfo.CurrentCulture));
            UpdateGroupPreview();
        };
        _removeBoundary.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in _boundaryGrid.SelectedRows.Cast<DataGridViewRow>().OrderByDescending(r => r.Index))
                if (!row.IsNewRow) _boundaryGrid.Rows.RemoveAt(row.Index);
            UpdateGroupPreview();
        };
        _resetBoundaries.Click += (_, _) => ResetBoundaries();
        buttons.Controls.AddRange(new Control[] { _addBoundary, _removeBoundary, _resetBoundaries });
        panel.Controls.Add(buttons, 0, 2);

        _groupPreview.AutoSize = true;
        _groupPreview.MaximumSize = new Size(650, 0);
        _groupPreview.ForeColor = Color.DarkSlateBlue;
        _groupPreview.Padding = new Padding(0, 4, 0, 4);
        panel.Controls.Add(_groupPreview, 0, 3);
        return box;
    }

    private void ResetBoundaries()
    {
        _boundaryGrid.Rows.Clear();
        foreach (double value in new[] { 0.0, 0.30, 1.00, 2.00 })
            _boundaryGrid.Rows.Add(value.ToString("0.##", CultureInfo.CurrentCulture));
        UpdateGroupPreview();
    }

    private void SetGroupingControlsEnabled(bool enabled)
    {
        _boundaryGrid.Enabled = enabled;
        _addBoundary.Enabled = enabled;
        _removeBoundary.Enabled = enabled;
        _resetBoundaries.Enabled = enabled;
    }

    private List<double> ReadBoundaries()
    {
        var values = new List<double>();
        foreach (DataGridViewRow row in _boundaryGrid.Rows)
        {
            string text = Convert.ToString(row.Cells[0].Value, CultureInfo.CurrentCulture)?.Trim() ?? "";
            if (text.Length == 0)
                throw new ArgumentException($"HAG sınır tablosunun {row.Index + 1}. satırı boş.");

            bool parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) ||
                          double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            if (!parsed || !double.IsFinite(value))
                throw new ArgumentException($"'{text}' geçerli bir HAG sınır değeri değil.");
            values.Add(value);
        }

        for (int i = 1; i < values.Count; i++)
            if (values[i] <= values[i - 1])
                throw new ArgumentException("HAG sınırları küçükten büyüğe ve birbirinden farklı olmalıdır.");

        if (values.Count > 31)
            throw new ArgumentException("En fazla 31 sınır değeriyle 32 çıktı grubu oluşturulabilir.");
        return values;
    }

    private void UpdateGroupPreview()
    {
        if (!_customGrouping.Checked)
        {
            _groupPreview.Text = "Varsayılan: Negative | 0-0.30 | 0.30-1.00 | 1.00-2.00 | 2.00+";
            return;
        }

        try
        {
            var boundaries = ReadBoundaries();
            _groupPreview.Text = $"Oluşacak {boundaries.Count + 1} grup: " + CustomHagBandFactory.Preview(boundaries);
        }
        catch (Exception ex)
        {
            _groupPreview.Text = "Sınır hatası: " + ex.Message;
        }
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

        List<double>? customBoundaries = null;
        if (_customGrouping.Checked)
        {
            try { customBoundaries = ReadBoundaries(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Özel HAG sınırları", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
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
            _editor?.WriteMessage($"\n[HAG v0.4.6.1] {p.Percent}% - {p.Message}");
        });

        try
        {
            if (customBoundaries is null)
            {
                // Critical backward-compatibility path: the existing v0.4.5 engine is called unchanged.
                var result = await Task.Run(() => HagEngine044.Process(options, uiProgress, _cts.Token));
                _lastOutput = result.OutputFolder;
                _openFolder.Enabled = true;
                SetCompletedStatus(result.SourcePointCount, options, result.OutputFolder);

                MessageBox.Show(
                    this,
                    "HAG v0.4.6.1 varsayılan gruplandırma tamamlandı.\n\n" +
                    $"Nokta: {result.SourcePointCount:N0}\n" +
                    $"Negative: {result.NegativeCount:N0}\n" +
                    $"0-0.30 m: {result.Count000030:N0}\n" +
                    $"0.30-1.00 m: {result.Count030100:N0}\n" +
                    $"1.00-2.00 m: {result.Count100200:N0}\n" +
                    $"2.00+ m: {result.Count200Plus:N0}\n\n" +
                    $"Çıktı klasörü:\n{result.OutputFolder}",
                    "HAG Tools v0.4.6.1",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            else
            {
                var result = await Task.Run(() => HagEngine046Custom.Process(options, customBoundaries, uiProgress, _cts.Token));
                _lastOutput = result.OutputFolder;
                _openFolder.Enabled = true;
                SetCompletedStatus(result.SourcePointCount, options, result.OutputFolder);

                var summary = new StringBuilder();
                summary.AppendLine("HAG v0.4.6.1 özel gruplandırma tamamlandı.");
                summary.AppendLine();
                summary.AppendLine($"Nokta: {result.SourcePointCount:N0}");
                summary.AppendLine($"Grup adedi: {result.Bands.Count:N0}");
                foreach (var band in result.Bands)
                    summary.AppendLine($"{band.Band.DisplayName}: {band.PointCount:N0}");
                summary.AppendLine();
                summary.AppendLine("Çıktı klasörü:");
                summary.AppendLine(result.OutputFolder);

                MessageBox.Show(this, summary.ToString(), "HAG Tools v0.4.6.1",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (OperationCanceledException) { _status.Text = "İşlem iptal edildi."; }
        catch (Exception ex)
        {
            _status.Text = "Hata: " + ex.Message;
            MessageBox.Show(this, ex.ToString(), "HAG Tools v0.4.6.1 - Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _process.Enabled = true;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void SetCompletedStatus(ulong count, HagOptions options, string outputFolder)
    {
        var h = LasRawReader.ReadHeader(_source.Text);
        byte outputMinor = LasVersionPolicy.ResolveOutputMinor(h, options.WriteVersion);
        _status.Text = $"Tamamlandı. {count:N0} nokta | LAS 1.{h.VersionMinor} → LAS 1.{outputMinor}\n{outputFolder}";
    }

    private void OpenFolder_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastOutput) || !Directory.Exists(_lastOutput)) return;
        Process.Start(new ProcessStartInfo { FileName = _lastOutput, UseShellExecute = true });
    }
}
