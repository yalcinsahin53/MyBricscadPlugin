using WinForms = System.Windows.Forms;

namespace BricsCadUnifiedMenu;

internal sealed class BlockSvgTextDialog : WinForms.Form
{
    private readonly WinForms.CheckedListBox choices;
    private readonly bool hasText;
    private readonly IReadOnlyList<string> tags;

    public BlockSvgTextDialog(string label, BlockSvgTextInventory inventory, bool selectedInstances = false)
    {
        hasText = inventory.HasText;
        tags = inventory.AttributeTags;
        Text = "SVG: Metin ve Attribute Seçimi";
        Width = 580;
        Height = 440;
        StartPosition = WinForms.FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;

        var description = new WinForms.Label
        {
            Dock = WinForms.DockStyle.Top,
            Height = 85,
            Text = $"{label}\nSVG'ye dahil edilecek türleri işaretleyin. İşaretlenmeyenler eklenmez.\n" +
                   (selectedInstances ? "Seçili blok örneklerinin Attribute değerleri kullanılır. " :
                       "Ana blokta Attribute varsayılan değerleri kullanılır. ") +
                   "Metnin görünümü yazı tipine göre farklılaşabilir."
        };
        choices = new WinForms.CheckedListBox
        {
            Dock = WinForms.DockStyle.Fill,
            CheckOnClick = true,
            HorizontalScrollbar = true
        };
        if (hasText) choices.Items.Add("Metin (tek ve çok satırlı)", false);
        foreach (string tag in tags) choices.Items.Add("Attribute: " + tag, false);
        var buttons = new WinForms.FlowLayoutPanel
        {
            Dock = WinForms.DockStyle.Bottom,
            Height = 45,
            FlowDirection = WinForms.FlowDirection.RightToLeft
        };
        var cancel = new WinForms.Button { Text = "İptal", DialogResult = WinForms.DialogResult.Cancel, AutoSize = true };
        var ok = new WinForms.Button { Text = "Devam", DialogResult = WinForms.DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        Controls.Add(choices);
        Controls.Add(description);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public BlockSvgTextOptions GetOptions()
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int offset = hasText ? 1 : 0;
        for (int i = 0; i < tags.Count; i++)
            if (choices.GetItemChecked(i + offset)) selected.Add(tags[i]);
        return new BlockSvgTextOptions(hasText && choices.GetItemChecked(0), selected);
    }
}
