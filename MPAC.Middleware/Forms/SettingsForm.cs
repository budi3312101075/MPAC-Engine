using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace MPAC.Middleware.Forms
{
    /// <summary>
    /// Settings: identitas mesin aplikasi ini (Model / Line / Process, hanya satu per aplikasi) + setting engine
    /// (dibangun otomatis dari AppSettings.Definitions). Koneksi DB & API login di-hardcode di ConfigManager.
    /// </summary>
    public class SettingsForm : Form
    {
        private readonly ConfigManager _cfg;
        private readonly TextBox _model = new TextBox(), _line = new TextBox(), _process = new TextBox();
        private readonly Dictionary<string, NumericUpDown> _engine = new Dictionary<string, NumericUpDown>();

        public bool SettingsChanged { get; private set; }
        /// <summary>True kalau Model/Line/Process berubah -> MainForm harus resolve ulang machine_master.</summary>
        public bool MachineChanged { get; private set; }

        public SettingsForm(ConfigManager cfg)
        {
            _cfg = cfg;
            Text = "Settings";
            Width = 560; Height = 470;
            StartPosition = FormStartPosition.CenterParent;

            var grpMachine = new GroupBox { Text = "Mesin (1 aplikasi = 1 Model / Process / Line)", Dock = DockStyle.Top, Height = 118 };
            var tMachine = NewTable(110);
            tMachine.Dock = DockStyle.Fill;
            AddRow(tMachine, "Model", _model);
            AddRow(tMachine, "Process", _process);
            AddRow(tMachine, "Line", _line);
            grpMachine.Controls.Add(tMachine);

            var grpEngine = new GroupBox { Text = "Engine", Dock = DockStyle.Fill };
            var tEngine = NewTable(330);
            tEngine.Dock = DockStyle.Top;
            foreach (SettingDef d in AppSettings.Definitions)
            {
                var n = new NumericUpDown { Minimum = d.Min, Maximum = 1000000, Width = 120, Value = Math.Max(d.Min, _cfg.GetInt(d.Key, d.Default)) };
                _engine[d.Key] = n;
                AddRow(tEngine, d.Label, n);
            }
            grpEngine.Controls.Add(tEngine);

            var bar = Ui.ButtonBar();
            bar.Controls.Add(Ui.Button("Save", OnSave));

            Controls.Add(grpEngine);
            Controls.Add(grpMachine);
            Controls.Add(bar);

            _model.Text = _cfg.MachineModel;
            _line.Text = _cfg.MachineLine;
            _process.Text = _cfg.MachineProcess;
        }

        private static TableLayoutPanel NewTable(int labelWidth)
        {
            var t = new TableLayoutPanel { ColumnCount = 2, Padding = new Padding(8), AutoSize = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }

        private static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            if (c is TextBox) c.Dock = DockStyle.Fill;
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 6) });
            t.Controls.Add(c);
        }

        private void OnSave(object s, EventArgs e)
        {
            string model = _model.Text.Trim(), line = _line.Text.Trim(), process = _process.Text.Trim();
            if (model.Length == 0 || line.Length == 0 || process.Length == 0)
            {
                MessageBox.Show(this, "Model, Line, dan Process wajib diisi.", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool machineDiff = _cfg.MachineModel != model || _cfg.MachineLine != line || _cfg.MachineProcess != process;
            _cfg.MachineModel = model; _cfg.MachineLine = line; _cfg.MachineProcess = process;
            foreach (var kv in _engine) _cfg.SetInt(kv.Key, (int)kv.Value.Value);

            try
            {
                _cfg.Save();
                SettingsChanged = true;
                if (machineDiff) MachineChanged = true;
                MessageBox.Show(this, "Tersimpan.");
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }
    }
}
