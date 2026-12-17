using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MPAC.Middleware.Engine;
using MPAC.Middleware.Models;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    /// <summary>
    /// Detail cell. Hanya kolom Standard (parameter_machine.write_value) yang bisa diubah; DM/Parameter/Unit/Min/Max read-only,
    /// baris tidak bisa ditambah atau dihapus dari form ini.
    /// Mengubah Standard butuh login + alasan, lalu disimpan ATOMIK (write_value + PENDING + history_parameter dalam satu transaksi).
    /// Actual/Status/Read Time live dari database. Kolom tampil disinkronkan dari database tiap 2 detik,
    /// selama user tidak sedang mengedit.
    /// </summary>
    public class ParameterForm : Form
    {
        private readonly SqlService _sql;
        private readonly SyncEngine _engine;
        private readonly string _processId;
        private readonly DataGridView _grid = Ui.Grid(false);
        private readonly Timer _timer = new Timer { Interval = 2000 };
        private DataTable _table;
        private Dictionary<string, MachineParameter> _live = new Dictionary<string, MachineParameter>();
        private bool _syncing;

        public ParameterForm(SqlService sql, SyncEngine engine, string processId, string title)
        {
            _sql = sql; _engine = engine; _processId = processId;
            Text = "Parameters - " + title;
            Width = 1100; Height = 300;
            StartPosition = FormStartPosition.CenterParent;

            var bar = Ui.ButtonBar();
            bar.Controls.Add(Ui.Button("Save", OnSave));
            bar.Controls.Add(Ui.Button("Reload", delegate { LoadTable(); }));
            bar.Controls.Add(Ui.Button("Sync With PLC", delegate { _engine.RequestRefresh(_processId); }));
            bar.Controls.Add(Ui.Button("Push Standard", OnPush, 120));

            Controls.Add(_grid);
            Controls.Add(bar);

            _grid.CellFormatting += OnCellFormatting;
            _grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e)
            {
                MessageBox.Show(this, e.Exception.Message, "Input tidak valid");
                e.ThrowException = false;
            };

            LoadTable();
            _timer.Tick += delegate { RefreshLive(); };
            _timer.Start();
            FormClosed += delegate { _timer.Stop(); _timer.Dispose(); };
        }

        // ---------- tabel ----------
        private static DataTable NewTable()
        {
            var t = new DataTable();
            t.Columns.Add("id", typeof(string));
            t.Columns.Add("dm_address", typeof(string));
            t.Columns.Add("name", typeof(string));
            t.Columns.Add("unit", typeof(string));
            t.Columns.Add("write_value", typeof(int));      // Standard (boleh NULL)
            t.Columns.Add("min_value", typeof(int));        // lower_limit - lower_tolerance
            t.Columns.Add("max_value", typeof(int));        // upper_limit + upper_tolerance
            return t;
        }

        private static void FillRow(DataRow r, MachineParameter p)
        {
            r["id"] = p.Id;
            r["dm_address"] = p.DmAddress;
            r["name"] = p.Name;
            r["unit"] = p.Unit;
            r["write_value"] = p.WriteValue.HasValue ? (object)p.WriteValue.Value : DBNull.Value;
            r["min_value"] = p.MinAllowed;
            r["max_value"] = p.MaxAllowed;
        }

        private void LoadTable()
        {
            try
            {
                List<MachineParameter> list = _sql.GetParameters(_processId);
                _live = list.ToDictionary(p => p.Id);

                _table = NewTable();
                foreach (MachineParameter p in list)
                {
                    DataRow r = _table.NewRow();
                    FillRow(r, p);
                    _table.Rows.Add(r);
                }
                _table.AcceptChanges();                       // semua baris = Unchanged

                Ui.ResetGrid(_grid);
                _grid.DataSource = _table;

                // Tidak ada tambah / hapus baris dari form ini
                _grid.AllowUserToAddRows = false;
                _grid.AllowUserToDeleteRows = false;

                _grid.Columns["id"].Visible = false;

                _grid.Columns["dm_address"].HeaderText = "DM";
                _grid.Columns["dm_address"].FillWeight = 70;
                _grid.Columns["name"].HeaderText = "Parameter";
                _grid.Columns["name"].FillWeight = 160;
                _grid.Columns["unit"].HeaderText = "Unit";
                _grid.Columns["unit"].FillWeight = 150;
                _grid.Columns["write_value"].HeaderText = "Standard";
                _grid.Columns["min_value"].HeaderText = "Min";
                _grid.Columns["max_value"].HeaderText = "Max";

                // Hanya Standard yang bisa diedit
                foreach (string c in new[] { "dm_address", "name", "unit", "min_value", "max_value" })
                {
                    _grid.Columns[c].ReadOnly = true;
                    _grid.Columns[c].DefaultCellStyle.BackColor = Color.WhiteSmoke;
                }

                AddLiveColumn("colActual", "Actual", 70, 60);
                AddLiveColumn("colStatus", "Status", 90, 90);
                AddLiveColumn("colReadTime", "Read Time", 150, 100);    
                int at = _grid.Columns["write_value"].DisplayIndex;
                _grid.Columns["colActual"].DisplayIndex = at + 1;
                _grid.Columns["colStatus"].DisplayIndex = at + 2;
                _grid.Columns["colReadTime"].DisplayIndex = at + 3;

                _grid.Invalidate();
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }

        private void AddLiveColumn(string name, string header, int weight, int minWidth)
        {
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = header, ReadOnly = true, FillWeight = weight, MinimumWidth = minWidth,
                DefaultCellStyle = { BackColor = Color.WhiteSmoke }
            });
        }

        private void RefreshLive()
        {
            try
            {
                List<MachineParameter> list = _sql.GetParameters(_processId);
                _live = list.ToDictionary(p => p.Id);
                SyncGridFromLive();
                _grid.Invalidate();
            }
            catch { /* DB sesaat tidak terjangkau */ }
        }

        /// <summary>
        /// Salin DM/Nama/Unit/Standard/Min/Max terbaru dari DB ke grid.
        /// Dilewati kalau user sedang mengetik atau ada perubahan yang belum disimpan, supaya ketikan tidak tertimpa.
        /// </summary>
        private void SyncGridFromLive()
        {
            if (_syncing || _table == null) return;
            if (_grid.IsCurrentCellInEditMode) return;            // user sedang mengetik

            foreach (DataRow r in _table.Rows)
                if (r.RowState != DataRowState.Unchanged) return; // ada perubahan belum disimpan: jangan ditimpa

            _syncing = true;
            try
            {
                // Baris ditambah / dihapus dari luar -> muat ulang penuh
                var tableIds = new HashSet<string>();
                foreach (DataRow r in _table.Rows) tableIds.Add(r["id"].ToString());
                if (tableIds.Count != _live.Count || _live.Keys.Any(k => !tableIds.Contains(k)))
                {
                    LoadTable();
                    return;
                }

                foreach (DataRow r in _table.Rows)
                {
                    MachineParameter p;
                    if (!_live.TryGetValue(r["id"].ToString(), out p)) continue;

                    bool changed = false;
                    changed |= SetIfDiff(r, "dm_address", p.DmAddress);
                    changed |= SetIfDiff(r, "name", p.Name);
                    changed |= SetIfDiff(r, "unit", p.Unit);
                    changed |= SetIfDiff(r, "write_value", p.WriteValue.HasValue ? (object)p.WriteValue.Value : DBNull.Value);
                    changed |= SetIfDiff(r, "min_value", p.MinAllowed);
                    changed |= SetIfDiff(r, "max_value", p.MaxAllowed);

                    if (changed) r.AcceptChanges();               // ini nilai dari DB, bukan edit user
                }
            }
            finally { _syncing = false; }
        }

        private static bool SetIfDiff(DataRow r, string col, object value)
        {
            object cur = r[col];
            object cmp = value ?? DBNull.Value;
            if (cur is DBNull && cmp is DBNull) return false;
            if (!(cur is DBNull) && !(cmp is DBNull) &&
                Convert.ToString(cur) == Convert.ToString(cmp)) return false;
            r[col] = cmp;
            return true;
        }

        private MachineParameter LiveOf(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return null;
            DataRowView v = _grid.Rows[rowIndex].DataBoundItem as DataRowView;
            if (v == null || v["id"] == DBNull.Value) return null;
            MachineParameter p;
            return _live.TryGetValue(v["id"].ToString(), out p) ? p : null;
        }

        private void OnCellFormatting(object s, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;                       // header kolom
            string col = _grid.Columns[e.ColumnIndex].Name;
            if (col != "colActual" && col != "colStatus" && col != "colReadTime") return;

            MachineParameter p = LiveOf(e.RowIndex);
            if (p == null) { e.Value = ""; return; }

            if (col == "colActual") e.Value = p.ReadValue.HasValue ? p.ReadValue.Value.ToString() : "";
            else if (col == "colReadTime") e.Value = p.ReadTime.HasValue ? p.ReadTime.Value.ToString("yyyy-MM-dd HH:mm:ss") : "";
            else
            {
                e.Value = p.SyncStatus;
                e.CellStyle.BackColor = Ui.StatusColor(p.SyncStatus);
            }
            e.FormattingApplied = true;
        }

        // ---------- actions ----------
        private void OnSave(object s, EventArgs e)
        {
            bool saved = false;
            bool loggedIn = false;
            try
            {
                Ui.Commit(this, _grid, _table);

                // Standard yang berubah -> perlu alasan + history
                var changes = new List<StandardChange>();
                foreach (DataRow r in _table.Rows)
                {
                    if (r.RowState != DataRowState.Modified) continue;
                    int? o = Ui.ToInt(r["write_value", DataRowVersion.Original]);
                    int? n = Ui.ToInt(r["write_value", DataRowVersion.Current]);
                    if (n != null && o != n) changes.Add(new StandardChange { Id = r["id"].ToString(), Old = o, New = n.Value });
                }

                if (changes.Count == 0)
                {
                    Toast.Error(this, "Tidak ada perubahan Standard untuk disimpan.");
                    return;                                   // belum login, tidak ada sesi yang perlu dihapus
                }

                // Semua pengecekan lolos -> baru minta login
                if (!Ui.RequireLogin(this)) return;
                loggedIn = true;

                string user = Session.Username;
                if (user == null) throw new Exception("Sesi login berakhir. Login ulang lalu Save lagi.");

                string reason = Ui.Prompt(this, "Alasan perubahan Standard", "Alasan perubahan (wajib, masuk history):");
                if (string.IsNullOrEmpty(reason)) { MessageBox.Show(this, "Dibatalkan: alasan wajib diisi."); return; }

                // Satu transaksi: write_value + write_time + PENDING + updated_by + history. Gagal = rollback semua.
                _sql.SaveStandard(changes, reason, user);
                saved = true;
            }
            catch (Exception ex) { Ui.Error(this, ex); }
            finally
            {
                if (loggedIn) Session.Logout();               // sesi selalu dihapus setelah login, apa pun hasilnya
            }

            if (saved)
            {
                LoadTable();                                  // data sudah masuk DB -> grid selalu disegarkan dari DB
                Toast.Success(this, "Parameter berhasil disimpan.");
            }
        }

        private List<string> SelectedIds()
        {
            return _grid.SelectedCells.Cast<DataGridViewCell>()
                .Select(c => c.RowIndex).Distinct()
                .Select(i => _grid.Rows[i].DataBoundItem as DataRowView)
                .Where(v => v != null && v.Row.RowState != DataRowState.Added && v["id"] != DBNull.Value)
                .Select(v => v["id"].ToString()).ToList();
        }

        private void OnPush(object s, EventArgs e)
        {
            List<string> ids = SelectedIds();
            if (ids.Count == 0)
            {
                Toast.Error(this, "Pilih dulu parameter yang mau di-push.");
                return;                                       // belum login
            }

            if (!Ui.RequireLogin(this)) return;
            try
            {
                string user = Session.Username;
                foreach (string id in ids) _sql.MarkPending(id, user);
                RefreshLive();
                Toast.Success(this, ids.Count + " parameter dikirim ulang ke PLC (PENDING).");
            }
            catch (Exception ex) { Ui.Error(this, ex); }
            finally { Session.Logout(); }                     // sesi tidak disimpan
        }
    }
}