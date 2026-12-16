using System;
using System.Collections.Generic;
using System.Data;
using System.Windows.Forms;
using MPAC.Middleware.Engine;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    /// <summary>
    /// CRUD process (cell = satu PLC: IP + port Host-Link) milik machine_master aplikasi ini
    /// (Model / Line / Process diatur di Settings). Tambah cell = isi baris kosong paling bawah lalu Save
    /// (butuh login; created_by/updated_by = username login).
    /// </summary>
    public class MachineForm : Form
    {
        private readonly SqlService _sql;
        private readonly SyncEngine _engine;
        private readonly DataGridView _gridCell = Ui.Grid(false);
        private TableEditor _cell;

        public MachineForm(SqlService sql, SyncEngine engine, string machineTitle)
        {
            _sql = sql; _engine = engine;
            Text = "Cell (PLC) - " + machineTitle;
            Width = 900; Height = 460;
            StartPosition = FormStartPosition.CenterParent;

            var bar = Ui.ButtonBar();
            bar.Controls.Add(Ui.Button("Save", OnSave));
            bar.Controls.Add(Ui.Button("Reload", delegate { LoadCells(); }));
            bar.Controls.Add(Ui.Button("Test PLC", OnTestPlc));
            bar.Controls.Add(Ui.Button("Parameters...", OnParameters, 120));

            Controls.Add(_gridCell);
            Controls.Add(bar);

            _gridCell.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            LoadCells();
        }

        private void LoadCells()
        {
            try
            {
                _cell = _sql.Editor("process",
                    @"SELECT id, id_machine_master, cell, ip_address, port_number, is_active,
                             created_by, created_at, updated_by, updated_at
                      FROM `process` WHERE id_machine_master = @m ORDER BY cell", "@m", _sql.MasterId);
                _cell.Table.TableNewRow += delegate (object s, DataTableNewRowEventArgs e)
                {
                    Ui.Put(e.Row, "id", SqlService.NewId());
                    Ui.Put(e.Row, "id_machine_master", _sql.MasterId);   // cell selalu milik machine ini
                    Ui.Put(e.Row, "port_number", 8501);
                    Ui.Put(e.Row, "is_active", 1);
                };

                Ui.ResetGrid(_gridCell);
                _gridCell.DataSource = _cell.Table;
                foreach (string c in new[] { "id", "id_machine_master", "created_by", "created_at", "updated_by", "updated_at" })
                    _gridCell.Columns[c].Visible = false;

                _gridCell.Columns["cell"].HeaderText = "Cell";
                _gridCell.Columns["ip_address"].HeaderText = "IP PLC";
                _gridCell.Columns["port_number"].HeaderText = "Port (Host-Link)";
                _gridCell.Columns["is_active"].HeaderText = "Active";
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }

        private void OnSave(object s, EventArgs e)
        {
            if (!Ui.RequireLogin(this)) return;
            bool saved = false;
            try
            {
                string user = Session.Username;
                if (user == null) throw new Exception("Sesi login berakhir. Login ulang lalu Save lagi.");

                Ui.Commit(this, _gridCell, _cell.Table);
                Ui.DropBlankNewRows(_cell.Table, "cell", "ip_address");
                ValidateCells(_cell.Table);

                Ui.StampAudit(_cell.Table, user, _sql.ServerNow());
                _cell.Save();
                saved = true;
            }
            catch (Exception ex) { Ui.Error(this, ex); }

            if (saved) LoadCells();
        }

        /// <summary>Cek input sebelum ke database: wajib isi, IP valid, port valid, nama cell tidak kembar.</summary>
        private static void ValidateCells(DataTable t)
        {
            var names = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (DataRow r in t.Rows)
            {
                if (r.RowState == DataRowState.Deleted) continue;

                string cell = r["cell"].ToString().Trim();
                if (r.RowState != DataRowState.Unchanged)
                {
                    string ip = r["ip_address"].ToString().Trim();
                    if (cell.Length == 0 || ip.Length == 0)
                        throw new Exception("Cell dan IP PLC wajib diisi.");
                    if (!IsIPv4(ip))
                        throw new Exception("IP PLC '" + ip + "' tidak valid (contoh: 192.168.0.11).");

                    if (r.IsNull("port_number")) Ui.Put(r, "port_number", 8501);
                    int port = Convert.ToInt32(r["port_number"]);
                    if (port < 1 || port > 65535)
                        throw new Exception("Port " + port + " tidak valid (1-65535, Host-Link KV-7500 = 8501).");

                    if (r.IsNull("is_active")) Ui.Put(r, "is_active", 1);

                    // rapikan spasi tanpa menandai baris tak berubah sebagai Modified
                    if (!ip.Equals(r["ip_address"].ToString())) r["ip_address"] = ip;
                    if (!cell.Equals(r["cell"].ToString())) r["cell"] = cell;
                }

                if (cell.Length > 0)
                {
                    if (names.ContainsKey(cell)) throw new Exception("Nama cell '" + cell + "' dipakai dua kali.");
                    names[cell] = true;
                }
            }
        }

        private static bool IsIPv4(string s)
        {
            string[] parts = s.Split('.');
            if (parts.Length != 4) return false;
            foreach (string p in parts)
            {
                byte b;
                if (p.Length == 0 || p.Length > 3 || !byte.TryParse(p, out b)) return false;
            }
            return true;
        }

        private DataRow CurrentCell()
        {
            if (_gridCell.CurrentRow == null || _gridCell.CurrentRow.IsNewRow) return null;
            DataRowView v = _gridCell.CurrentRow.DataBoundItem as DataRowView;
            return v == null || v.Row.RowState == DataRowState.Added ? null : v.Row;
        }

        private void OnTestPlc(object s, EventArgs e)
        {
            DataRow r = CurrentCell();
            if (r == null) { MessageBox.Show(this, "Pilih baris cell yang sudah tersimpan."); return; }
            try
            {
                using (var plc = new PlcClient(r["ip_address"].ToString(), Convert.ToInt32(r["port_number"])))
                {
                    plc.Connect();
                    MessageBox.Show(this, "Terhubung ke " + plc.IPAddress + ":" + plc.Port, "Test PLC",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }

        private void OnParameters(object s, EventArgs e)
        {
            DataRow r = CurrentCell();
            if (r == null) { MessageBox.Show(this, "Pilih baris cell yang sudah tersimpan."); return; }
            using (var f = new ParameterForm(_sql, _engine, r["id"].ToString(), r["cell"].ToString()))
                f.ShowDialog(this);
        }
    }
}
