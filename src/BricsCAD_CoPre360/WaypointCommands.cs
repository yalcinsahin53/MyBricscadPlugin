using BcadApplication = Bricscad.ApplicationServices.Application;
using Teigha.Runtime;

[assembly: CommandClass(typeof(BricsCadCoPre360.WaypointCommands))]

namespace BricsCadCoPre360;

public sealed class WaypointCommands
{
    [CommandMethod("COPRE360WPSIZE")]
    public void WaypointSize()
    {
        var doc = BcadApplication.DocumentManager.MdiActiveDocument;
        if (doc == null) return;

        using var dlg = new WaypointSizeDialog(doc);
        dlg.ShowDialog();
    }
}

internal sealed class WaypointSizeDialog : Form
{
    private readonly Bricscad.ApplicationServices.Document _doc;
    private readonly NumericUpDown _value = new()
    {
        Minimum = 20,
        Maximum = 200,
        Increment = 5,
        DecimalPlaces = 0,
        Width = 90,
        TextAlign = HorizontalAlignment.Right
    };
    private readonly TrackBar _slider = new()
    {
        Minimum = 20,
        Maximum = 200,
        TickFrequency = 20,
        SmallChange = 5,
        LargeChange = 20,
        Dock = DockStyle.Fill,
        Margin = new Padding(2, 3, 2, 3)
    };
    private readonly Label _status = new()
    {
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(4, 7, 4, 7)
    };
    private bool _syncing;

    public WaypointSizeDialog(Bricscad.ApplicationServices.Document doc)
    {
        _doc = doc;
        Text = "CoPre360 - Waypoint Boyutu";
        ClientSize = new Size(450, 310);
        MinimumSize = new Size(470, 350);
        MaximumSize = new Size(700, 500);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;

        int current = WaypointSettings.ScalePercent;
        _value.Value = current;
        _slider.Value = current;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(14)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "CAD kamera waypoint boyutu",
            AutoSize = true,
            Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold),
            Margin = new Padding(2, 0, 2, 8)
        }, 0, 0);

        root.Controls.Add(new Label
        {
            Text = "%100 mevcut otomatik boyuttur. Küçük projelerde veya yoğun kamera istasyonlarında değeri düşürebilirsiniz.",
            AutoSize = true,
            MaximumSize = new Size(410, 0),
            Margin = new Padding(2, 0, 2, 7)
        }, 0, 1);

        root.Controls.Add(_slider, 0, 2);

        var valueRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 3, 0, 3)
        };
        valueRow.Controls.Add(new Label { Text = "Boyut:", AutoSize = true, Margin = new Padding(2, 6, 4, 0) });
        valueRow.Controls.Add(_value);
        valueRow.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(2, 6, 4, 0) });
        root.Controls.Add(valueRow, 0, 3);
        root.Controls.Add(_status, 0, 4);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = false,
            Height = 44,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 0),
            Padding = new Padding(0, 2, 0, 2)
        };
        var close = new Button { Text = "Kapat", Width = 90, Height = 32, Margin = new Padding(4, 2, 0, 2) };
        var apply = new Button { Text = "Uygula", Width = 90, Height = 32, Margin = new Padding(4, 2, 0, 2) };
        var reset = new Button { Text = "%100", Width = 90, Height = 32, Margin = new Padding(4, 2, 0, 2) };
        buttons.Controls.Add(close);
        buttons.Controls.Add(apply);
        buttons.Controls.Add(reset);
        root.Controls.Add(buttons, 0, 5);

        _slider.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _value.Value = _slider.Value;
            _syncing = false;
            UpdatePreviewText();
        };
        _value.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            _slider.Value = (int)_value.Value;
            _syncing = false;
            UpdatePreviewText();
        };
        apply.Click += (_, _) => ApplySize();
        reset.Click += (_, _) =>
        {
            _value.Value = 100;
            ApplySize();
        };
        close.Click += (_, _) => Close();

        UpdatePreviewText();
    }

    private void ApplySize()
    {
        int percent = (int)_value.Value;
        WaypointSettings.SetScalePercent(_doc, percent);
        _status.Text = $"Uygulandı: %{percent}. CAD waypoint'leri yeniden çizildi.";
        _status.ForeColor = Color.DarkGreen;
    }

    private void UpdatePreviewText()
    {
        int percent = (int)_value.Value;
        _status.Text = percent switch
        {
            < 50 => $"Seçili: %{percent} — çok küçük",
            < 80 => $"Seçili: %{percent} — küçük",
            100 => "Seçili: %100 — varsayılan",
            < 130 => $"Seçili: %{percent} — biraz büyük",
            _ => $"Seçili: %{percent} — büyük"
        };
        _status.ForeColor = SystemColors.GrayText;
    }
}
