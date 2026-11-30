using Bricscad.ApplicationServices;
using Teigha.Runtime;
using System.Windows.Forms;
using BcadApplication = Bricscad.ApplicationServices.Application;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.LayerMaintenanceCommands))]

namespace BricsCadUnifiedMenu;

public sealed class LayerMaintenanceCommands
{
    [CommandMethod("UNUSEDLAYERTOOLS")]
    public void ShowUnusedLayerTools()
    {
        var document = BcadApplication.DocumentManager.MdiActiveDocument;
        if (document == null) return;

        if (LayerMaintenanceRun.IsRunning)
        {
            MessageBox.Show(
                "Düzenleme işlemi halen devam ediyor. Lütfen mevcut işlem tamamlandıktan sonra yeniden deneyin.",
                "Kullanılmayan Layer Düzenleme",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var dialog = new LayerMaintenanceDialog();
        if (dialog.ShowDialog() != DialogResult.OK) return;

        bool repairAuditErrors = false;
        if (dialog.RunAudit)
        {
            var auditChoice = MessageBox.Show(
                "AUDIT sırasında tespit edilen çizim hataları düzeltilecek mi?\n\n" +
                "Evet: Hataları denetle ve düzelt.\n" +
                "Hayır: Yalnız denetle, değişiklik yapma.\n" +
                "İptal: İşlemlerin tamamını iptal et.",
                "AUDIT Ayarı",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (auditChoice == DialogResult.Cancel) return;
            repairAuditErrors = auditChoice == DialogResult.Yes;
        }

        LayerMaintenanceRun.Start(document, dialog.RunAudit, dialog.RunLayerPurge, repairAuditErrors);
    }

    private sealed class LayerMaintenanceDialog : Form
    {
        private readonly CheckBox _audit = new()
        {
            AutoSize = true,
            Checked = true,
            Text = "AUDIT — BricsCAD’in yerleşik denetim seçeneklerini aç"
        };

        private readonly CheckBox _purge = new()
        {
            AutoSize = true,
            Checked = true,
            Text = "PURGE — BricsCAD’in yerleşik temizleme penceresini aç"
        };

        public bool RunAudit => _audit.Checked;
        public bool RunLayerPurge => _purge.Checked;

        public LayerMaintenanceDialog()
        {
            Text = "Kullanılmayan Layer Düzenleme";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new System.Drawing.Size(570, 310);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(16)
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            root.Controls.Add(new Label
            {
                AutoSize = true,
                Text = "Aktif çizim için uygulanacak işlemleri seçin:",
                Font = new System.Drawing.Font(System.Drawing.SystemFonts.DefaultFont, System.Drawing.FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 12)
            });

            root.Controls.Add(_audit);
            root.Controls.Add(_purge);

            root.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new System.Drawing.Size(530, 0),
                Text = "Uyarı: İşlemler yalnız açık ve aktif çizimde yürütülür. AUDIT seçilirse başlamadan önce hataların düzeltilip düzeltilmeyeceği sorulur; tercih BricsCAD’in yerleşik AUDIT komutuna iletilir. PURGE aşamasında BricsCAD’in kendi temizleme penceresi açılır; buradan Layers bölümünü ve temizlenecek layerları kullanıcı belirler. İşlem öncesinde çizimi kaydetmeniz önerilir.",
                ForeColor = System.Drawing.Color.DarkRed,
                Margin = new Padding(0, 16, 0, 8)
            });

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            var cancel = new Button { Text = "İptal", DialogResult = DialogResult.Cancel, AutoSize = true };
            var start = new Button { Text = "İşlemleri Başlat", AutoSize = true };
            start.Click += (_, _) =>
            {
                if (!_audit.Checked && !_purge.Checked)
                {
                    MessageBox.Show(
                        "Devam etmek için AUDIT veya PURGE işlemlerinden en az birini seçin.",
                        "Kullanılmayan Layer Düzenleme",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                DialogResult = DialogResult.OK;
                Close();
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(start);
            root.Controls.Add(buttons);

            AcceptButton = start;
            CancelButton = cancel;
        }
    }

    private static class LayerMaintenanceRun
    {
        private enum Step { None, Audit, Purge }

        private static Document? _document;
        private static bool _runAudit;
        private static bool _runPurge;
        private static bool _repairAuditErrors;
        private static Step _step;

        public static bool IsRunning => _document != null;

        public static void Start(Document document, bool runAudit, bool runPurge, bool repairAuditErrors)
        {
            if (IsRunning) return;

            _document = document;
            _runAudit = runAudit;
            _runPurge = runPurge;
            _repairAuditErrors = repairAuditErrors;
            _step = Step.None;

            document.CommandEnded += OnCommandEnded;
            document.CommandCancelled += OnCommandCancelled;
            document.CommandFailed += OnCommandFailed;

            if (_runAudit)
                StartAudit();
            else
                StartPurge();
        }

        private static void StartAudit()
        {
            if (_document == null) return;
            _step = Step.Audit;
            string choice = _repairAuditErrors ? "hataları düzelt" : "yalnız denetle";
            _document.Editor.WriteMessage($"\n[Düzenleme Araçları] AUDIT başlatılıyor ({choice})...");
            string answer = _repairAuditErrors ? "_Yes " : "_No ";
            _document.SendStringToExecute("_.AUDIT " + answer, true, false, false);
        }

        private static void StartPurge()
        {
            if (_document == null) return;
            _step = Step.Purge;
            _document.Editor.WriteMessage("\n[Düzenleme Araçları] BricsCAD PURGE penceresi açılıyor. Layers bölümünden temizlenecek layerları seçin...");
            _document.SendStringToExecute("_.PURGE ", true, false, false);
        }

        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            string name = Normalize(e.GlobalCommandName);

            if (_step == Step.Audit && name == "AUDIT")
            {
                if (_runPurge)
                {
                    MessageBox.Show(
                        "AUDIT komutu kullanıcı seçimleriyle tamamlandı. Yapılan veya yapılamayan denetim/onarım ayrıntıları BricsCAD komut satırı geçmişinde (F2) görüntülenebilir.\n\nSıradaki işlem: BricsCAD’in yerleşik PURGE penceresi.",
                        "Düzenleme Araçları",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    StartPurge();
                }
                else
                {
                    Finish("AUDIT komutu kullanıcı seçimleriyle tamamlandı. Yapılan veya yapılamayan denetim/onarım ayrıntıları BricsCAD komut satırı geçmişinde (F2) görüntülenebilir.");
                }
                return;
            }

            if (_step == Step.Purge && name.EndsWith("PURGE", StringComparison.OrdinalIgnoreCase))
                Finish("PURGE penceresi kullanıcı seçimiyle kapatıldı. Temizlenen veya temizlenemeyen öğelere ilişkin ayrıntılar BricsCAD’in yerleşik PURGE sonucu ve komut geçmişinde (F2) görüntülenebilir.");
        }

        private static void OnCommandCancelled(object sender, CommandEventArgs e)
        {
            if (!MatchesCurrentStep(e.GlobalCommandName)) return;
            StopWithWarning($"{StepName()} işlemi kullanıcı tarafından iptal edildi. Sıradaki işlem çalıştırılmadı.");
        }

        private static void OnCommandFailed(object sender, CommandEventArgs e)
        {
            if (!MatchesCurrentStep(e.GlobalCommandName)) return;
            StopWithWarning($"{StepName()} işlemi tamamlanamadı. Sıradaki işlem çalıştırılmadı.");
        }

        private static bool MatchesCurrentStep(string commandName)
        {
            string name = Normalize(commandName);
            return (_step == Step.Audit && name == "AUDIT") ||
                   (_step == Step.Purge && name.EndsWith("PURGE", StringComparison.OrdinalIgnoreCase));
        }

        private static string Normalize(string? commandName) =>
            (commandName ?? string.Empty).Trim().TrimStart('_', '.').ToUpperInvariant();

        private static string StepName() => _step == Step.Audit ? "AUDIT" : "PURGE";

        private static void Finish(string message)
        {
            Cleanup();
            MessageBox.Show(
                message,
                "Düzenleme Araçları — Tamamlandı",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static void StopWithWarning(string message)
        {
            Cleanup();
            MessageBox.Show(
                message,
                "Düzenleme Araçları",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private static void Cleanup()
        {
            if (_document != null)
            {
                _document.CommandEnded -= OnCommandEnded;
                _document.CommandCancelled -= OnCommandCancelled;
                _document.CommandFailed -= OnCommandFailed;
            }

            _document = null;
            _runAudit = false;
            _runPurge = false;
            _repairAuditErrors = false;
            _step = Step.None;
        }
    }
}
