using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MPAC.Middleware.Engine;
using MPAC.Middleware.Models;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    public class MainForm : Form
    {
        private readonly ConfigManager _config = new ConfigManager();
        private SqlService _sql;
        private SyncEngine _engine;

        private readonly DataGridView _grid = Ui.Grid(true);
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        private readonly ToolStripButton _btnToggle = new ToolStripButton();
        private readonly ToolStripStatusLabel _lblEngine = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _lblDb = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleRight };
        private static readonly string[] SettingsAdmins = { "peb2240605", "peb2111832" };

        // ---- tray ----
        private NotifyIcon _tray;
        private ToolStripMenuItem _trayToggle;
        private bool _reallyExit;
        private bool _trayHintShown;
        private EventWaitHandle _showSignal;

        public MainForm()
        {
            Session.Config = _config;
            Text = "MPAC";
            Width = 1250; Height = 520;
            StartPosition = FormStartPosition.CenterScreen;

            var tools = new ToolStrip();
            tools.Items.Add(_btnToggle);
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add(new ToolStripButton("Cells", null, delegate { OpenDialog(() => new MachineForm(_sql, _engine, MachineTitle())); }));
            tools.Items.Add(new ToolStripButton("Logs", null, delegate { OpenDialog(() => new LogForm(_sql)); }));
            tools.Items.Add(new ToolStripButton("Settings", null, delegate { OpenSettings(); }));
            _btnToggle.Click += delegate { ToggleEngine(); };

            var status = new StatusStrip();
            status.Items.Add(_lblEngine);
            status.Items.Add(_lblDb);

            BuildGridColumns();
            _grid.CellContentClick += OnGridButton;

            Controls.Add(_grid);
            Controls.Add(tools);
            Controls.Add(status);

            InitTray();

            _timer.Tick += delegate
            {
                // DB belum tersambung -> coba lagi otomatis tiap ~30 detik
                if (_sql == null && ++_retryTick >= 15) { _retryTick = 0; TryConnect(false); }
                if (Visible) RefreshGrid();      // tersembunyi di tray: tidak perlu query summary
                else UpdateToggle();
            };
            Shown += delegate { Startup(); };
            FormClosing += OnClosing;
        }

        // ---------- tray ----------
        private void InitTray()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, delegate { RestoreFromTray(); });
            _trayToggle = new ToolStripMenuItem("Stop Engine", null, delegate { ToggleEngine(); });
            menu.Items.Add(_trayToggle);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitApp(); });

            _tray = new NotifyIcon
            {
                Icon = Icon ?? SystemIcons.Application,
                Text = "MPAC",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += delegate { RestoreFromTray(); };

            // Instance kedua (exe dibuka lagi) mengirim sinyal ini -> tampilkan jendela ini
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowSignalName);
            var t = new Thread(delegate ()
            {
                while (true)
                {
                    _showSignal.WaitOne();
                    if (_reallyExit) return;
                    try { if (IsHandleCreated) BeginInvoke((MethodInvoker)RestoreFromTray); }
                    catch { }
                }
            }) { IsBackground = true, Name = "ShowSignal" };
            t.Start();
        }

        private void HideToTray()
        {
            if (Session.IsLoggedIn) Session.Logout();     // pengaman: tidak ada sesi tertinggal
            Hide();
            ShowInTaskbar = false;

            if (!_trayHintShown && _tray != null)
            {
                _trayHintShown = true;
                _tray.ShowBalloonTip(3000, "MPAC",
                    "Engine tetap berjalan di tray. Klik kanan ikon > Keluar untuk menutup.", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            Show();
            ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            RefreshGrid();
        }

        private void ExitApp()
        {
            if (MessageBox.Show("Keluar? Engine akan berhenti dan parameter tidak lagi dikirim ke PLC.",
                    "Konfirmasi", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _reallyExit = true;
            Close();                              // FormClosing -> lolos -> engine berhenti
        }

        // ---------- startup / services ----------
        private int _retryTick;

        private void Startup()
        {
            // Tanpa login: koneksi DB + engine langsung jalan. Login hanya diminta saat mengubah data.
            TryConnect(true);
            _timer.Start();
        }

        /// <summary>Konek ke DB (hardcode di ConfigManager); kalau berhasil bangun service + start engine.</summary>
        private bool _connecting;

        private bool TryConnect(bool showError)
        {
            if (_connecting) return false;          // timer / klik tidak boleh membangun service dobel saat dialog terbuka
            _connecting = true;
            try { return DoConnect(showError); }
            finally { _connecting = false; }
        }

        private bool DoConnect(bool showError)
        {
            string err;
            if (!SqlService.TestConnection(_config.GetConnectionString(), out err))
            {
                _lblDb.Text = "Database: " + err.Split('\r', '\n')[0];
                if (showError && Visible)           // jangan memunculkan dialog saat aplikasi tersembunyi di tray
                    MessageBox.Show(this, err, "Koneksi database gagal", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            BuildServices(true);
            return true;
        }

        private void BuildServices(bool autoStart)
        {
            if (_engine != null) _engine.Stop();
            var sql = new SqlService(_config.GetConnectionString());
            EnsureMaster(sql);
            var engine = new SyncEngine(sql, _config);
            _sql = sql; _engine = engine;           // pasangan sql+engine dipasang bersamaan (timer tidak pernah lihat setengah jadi)
            if (autoStart && sql.MasterId != null) engine.Start();
            UpdateTitle();
            UpdateToggle();
            RefreshGrid();
        }

        /// <summary>Cari machine_master untuk Model/Line/Process di Settings; kalau belum ada, daftarkan (butuh login).</summary>
        private void EnsureMaster(SqlService sql)
        {
            sql.MasterId = null;
            try
            {
                if (!_config.HasMachine)
                {
                    MessageBox.Show(this, "Isi Model, Line, dan Process mesin ini di Settings dulu.", "Mesin belum diatur",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    bool mc;
                    ShowSettings(out mc);
                    if (!_config.HasMachine) { _lblDb.Text = "Mesin belum diatur (Settings)"; return; }
                }

                string id = sql.FindMasterId(_config.MachineModel, _config.MachineLine, _config.MachineProcess);
                if (id == null)
                {
                    MessageBox.Show(this, "Mesin \"" + MachineTitle() + "\" belum terdaftar di database.\nLogin untuk mendaftarkannya.",
                        "Daftarkan mesin", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    if (!Ui.RequireLogin(this)) { _lblDb.Text = "Mesin belum terdaftar - login untuk mendaftarkan"; return; }
                    id = sql.CreateMaster(_config.MachineModel, _config.MachineLine, _config.MachineProcess, Session.Username);
                    Session.Logout();               // sesi tidak disimpan
                }
                sql.MasterId = id;
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }

        private string MachineTitle()
        {
            return _config.MachineModel + " | " + _config.MachineLine + " | " + _config.MachineProcess;
        }

        private void UpdateTitle()
        {
            Text = _config.HasMachine ? "MPAC - " + MachineTitle() : "MPAC";
        }

private bool CanOpenSettings()
{
    if (!Ui.RequireLogin(this)) return false;
    try
    {
        string user = Session.Username;
        foreach (string a in SettingsAdmins)
            if (string.Equals(a, user, StringComparison.OrdinalIgnoreCase)) return true;

        MessageBox.Show(this, "User \"" + user + "\" tidak punya akses ke Settings.",
            "Akses ditolak", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }
    finally { Session.Logout(); }        // sesi tidak disimpan, sama seperti aksi lain
}

private bool ShowSettings(out bool machineChanged)
{
    machineChanged = false;
    if (!CanOpenSettings()) return false;

    using (var f = new SettingsForm(_config))
    {
        f.ShowDialog(this);
        machineChanged = f.MachineChanged;
        return f.SettingsChanged;
    }
}
        private void OpenSettings()
        {
            bool machineChanged;
            bool changed = ShowSettings(out machineChanged);
            if (machineChanged && _sql != null) BuildServices(true);       // model/line/process berubah -> resolve ulang
            else if (changed && _engine != null) _engine.ReloadSettings();
        }

        private void OpenDialog(Func<Form> create)
        {
            if (_sql == null && !TryConnect(true)) return;
            if (_sql.MasterId == null && !TryConnect(true)) return;
            if (_sql.MasterId == null) return;
            using (Form f = create()) f.ShowDialog(this);
        }

        private void ToggleEngine()
        {
            if (_engine == null || _sql.MasterId == null) { TryConnect(true); UpdateToggle(); return; }
            if (_engine.IsRunning) _engine.Stop(); else _engine.Start();
            UpdateToggle();
        }

        private void UpdateToggle()
        {
            bool run = _engine != null && _engine.IsRunning;
            _btnToggle.Text = run ? "Stop Engine" : "Start Engine";
            _lblEngine.Text = run ? "Engine: RUNNING" : "Engine: STOPPED";
            if (_trayToggle != null) _trayToggle.Text = run ? "Stop Engine" : "Start Engine";
            if (_tray != null) _tray.Text = "MPAC - " + (run ? "RUNNING" : "STOPPED");   // maks 63 karakter
        }

        // ---------- grid ----------
        private void BuildGridColumns()
        {
            Action<string, string, int> col = (name, header, weight) =>
                _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight });

            col("cell", "Cell", 80);
            col("addr", "PLC Address", 105);
            col("conn", "Connection", 75);
            col("status", "Status", 75);
            col("sync", "SYNC", 42);
            col("pend", "PENDING", 52);
            col("err", "ERROR", 42);
            col("abn", "ABNORMAL", 62);
            col("oos", "OUT OF SPEC", 62);
            col("last", "Last Update", 120);

            _grid.Columns.Add(new DataGridViewButtonColumn { Name = "detail", HeaderText = "", Text = "Detail", UseColumnTextForButtonValue = true, FillWeight = 55 });
            _grid.Columns.Add(new DataGridViewButtonColumn { Name = "refresh", HeaderText = "", Text = "Refresh", UseColumnTextForButtonValue = true, FillWeight = 55 });
        }

        private void RefreshGrid()
        {
            UpdateToggle();
            SqlService sql = _sql;
            SyncEngine engine = _engine;
            if (sql == null || engine == null) return;

            List<MachineSummary> list;
            try
            {
                list = sql.GetMachineSummaries();
                _lblDb.Text = engine.LastEngineError == null ? "Database: OK" : "Engine: " + engine.LastEngineError;
            }
            catch (Exception ex) { _lblDb.Text = "Database: " + ex.Message; return; }

            var ids = new HashSet<string>(list.Select(x => x.ProcessId));
            for (int i = _grid.Rows.Count - 1; i >= 0; i--)
                if (!ids.Contains((string)_grid.Rows[i].Tag)) _grid.Rows.RemoveAt(i);

            foreach (MachineSummary s in list)
            {
                DataGridViewRow row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => (string)r.Tag == s.ProcessId);
                if (row == null) { row = _grid.Rows[_grid.Rows.Add()]; row.Tag = s.ProcessId; }

                MachineState st = engine.GetState(s.ProcessId);
                string conn = !s.IsActive ? "DISABLED" : !engine.IsRunning ? "-" :
                              st == null || st.Online == null ? "..." : st.Online == true ? "ONLINE" : "OFFLINE";
                string overall = !s.IsActive ? "DISABLED" : conn == "OFFLINE" ? "OFFLINE" :
                                s.Error > 0 ? "ERROR" : s.Abnormal > 0 ? "ABNORMAL" :
                                s.OutOfSpec > 0 ? "OUT_OF_SPEC" :
                                s.Pending > 0 ? "PENDING" : s.Total == 0 ? "-" :
                                s.Sync == 0 && s.Unset > 0 ? "UNSET" : "SYNC";

                row.Cells["cell"].Value = s.Cell;
                row.Cells["addr"].Value = s.IpAddress + ":" + s.PortNumber;
                row.Cells["conn"].Value = conn;
                row.Cells["status"].Value = overall;
                row.Cells["status"].Style.BackColor = Ui.StatusColor(overall);
                row.Cells["conn"].Style.BackColor = Ui.StatusColor(conn);
                row.Cells["conn"].ToolTipText = st == null ? "" : st.LastError;
                row.Cells["sync"].Value = s.Sync;
                row.Cells["pend"].Value = s.Pending;
                row.Cells["err"].Value = s.Error;
                row.Cells["abn"].Value = s.Abnormal;
                row.Cells["oos"].Value = s.OutOfSpec;
                row.Cells["last"].Value = s.LastUpdate.HasValue ? s.LastUpdate.Value.ToString("yyyy-MM-dd HH:mm:ss") : "";
            }
        }

        private void OnGridButton(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _sql == null || _engine == null) return;
            string col = _grid.Columns[e.ColumnIndex].Name;
            string id = _grid.Rows[e.RowIndex].Tag as string;
            if (id == null) return;
            // Grid tidak punya kolom "model" (Model/Line/Process ada di Settings) -> pakai MachineTitle()
            string title = _grid.Rows[e.RowIndex].Cells["cell"].Value + " (" + MachineTitle() + ")";

            if (col == "detail") OpenDialog(() => new ParameterForm(_sql, _engine, id, title));
            else if (col == "refresh") _engine.RequestRefresh(id);
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            // Klik X oleh user -> sembunyikan ke tray. Windows shutdown / ExitApp() lanjut menutup sungguhan.
            if (!_reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            _reallyExit = true;
            _timer.Stop();
            if (_engine != null) _engine.Stop();
            if (_showSignal != null) _showSignal.Set();     // bangunkan thread sinyal supaya berhenti
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }   // cegah ikon hantu di tray
        }
    }
}