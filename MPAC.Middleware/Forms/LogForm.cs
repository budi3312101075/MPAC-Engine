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
            Width = 1050; Height = 520;
            StartPosition = FormStartPosition.CenterParent;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4) };
            bar.Controls.Add(new Label { Text = "Type", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            bar.Controls.Add(_type);
            bar.Controls.Add(new Label { Text = "Rows", AutoSize = true, Padding = new Padding(8, 8, 0, 0) });
            bar.Controls.Add(_top);
            bar.Controls.Add(Ui.Button("Refresh", delegate { LoadLogs(); }, 90));

            Controls.Add(_grid);
            Controls.Add(bar);

            _type.Items.AddRange(new object[] { "ALL", "SUCCESS", "ERROR", "ABNORMAL", "INFO" });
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

                if (_grid.Columns["dc_date"] != null) _grid.Columns["dc_date"].DefaultCellStyle.Format = "yyyy-MM-dd HH:mm:ss";
                if (_grid.Columns["message"] != null) _grid.Columns["message"].FillWeight = 300;
            }
            catch (Exception ex) { Ui.Error(this, ex); }
        }
    }
}
