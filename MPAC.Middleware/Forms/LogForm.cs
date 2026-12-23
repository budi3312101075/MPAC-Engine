using System;
using System.Data;
using System.Windows.Forms;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    public class LogForm : Form
    {
        private readonly SqlService _sql;
        private readonly DataGridView _grid = Ui.Grid(true);
        private readonly ComboBox _type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        private readonly NumericUpDown _top = new NumericUpDown { Minimum = 10, Maximum = 10000, Value = 500, Width = 70 };

        public LogForm(SqlService sql)
        {
            _sql = sql;
            Text = "Machine Log";
            Width = 1200; Height = 520;
            StartPosition = FormStartPosition.CenterParent;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4) };
            bar.Controls.Add(new Label { Text = "Type", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            bar.Controls.Add(_type);
            bar.Controls.Add(new Label { Text = "Rows", AutoSize = true, Padding = new Padding(8, 8, 0, 0) });
            bar.Controls.Add(_top);
            bar.Controls.Add(Ui.Button("Refresh", delegate { LoadLogs(); }, 90));

            Controls.Add(_grid);
            Controls.Add(bar);

            _type.Items.AddRange(new object[] { "ALL", "SUCCESS", "ERROR", "ABNORMAL", "INFO", "CHANGE" });
            _type.SelectedIndex = 0;

            _grid.CellFormatting += delegate (object s, DataGridViewCellFormattingEventArgs e)
            {
                if (e.RowIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "log_type" && e.Value != null)
                    e.CellStyle.BackColor = Ui.StatusColor(e.Value.ToString());
            };

            LoadLogs();
        }

        private void LoadLogs()
        {
            try
            {
                string type = _type.SelectedItem.ToString();
                _grid.DataSource = _sql.GetLogs(_sql.MasterId, type == "ALL" ? null : type, (int)_top.Value);

                // Kolom lain: ukuran sesuai isi
                _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells;

                SetHeader("dc_date", "Date");
                SetHeader("model", "Model");
                SetHeader("line", "Line");
                SetHeader("dm_address", "DM");
                SetHeader("parameter_name", "Parameter");
                SetHeader("log_type", "Type");
                SetHeader("field_name", "Field");
                SetHeader("old_value", "Old");
                SetHeader("new_value", "New");
                SetHeader("message", "Message / Reason");
                SetHeader("changed_by", "Changed By");

                var dc = _grid.Columns["dc_date"];
                if (dc != null)
                {
                    dc.DefaultCellStyle.Format = "yyyy-MM-dd HH:mm:ss";
                    dc.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                    dc.Width = 115;
                }

                var msg = _grid.Columns["message"];
                if (msg != null)
                {
                    msg.MinimumWidth = 300;
                    msg.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                    msg.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                }
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }

        private void SetHeader(string column, string header)
        {
            var col = _grid.Columns[column];
            if (col != null) col.HeaderText = header;
        }
    }
}