using System;
using System.Windows.Forms;
using MPAC.Middleware.Engine;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Forms
{
    /// <summary>Login ke API internal. Username hasil login dipakai sebagai created_by / updated_by.</summary>
    public class LoginForm : Form
    {
        private readonly TextBox _user = new TextBox { Left = 100, Top = 18, Width = 220 };
        private readonly TextBox _pass = new TextBox { Left = 100, Top = 50, Width = 220, UseSystemPasswordChar = true };
        private readonly Label _msg = new Label { Left = 12, Top = 84, Width = 320, Height = 34, ForeColor = System.Drawing.Color.Firebrick };
        private readonly Button _ok = new Button { Text = "Login", Left = 164, Top = 122, Width = 76 };
        private readonly Button _cancel = new Button { Text = "Batal", Left = 246, Top = 122, Width = 76, DialogResult = DialogResult.Cancel };

        public LoginForm()
        {
            Text = "Login";
            Width = 350; Height = 205;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            Controls.Add(new Label { Text = "Username", Left = 12, Top = 21, Width = 80 });
            Controls.Add(new Label { Text = "Password", Left = 12, Top = 53, Width = 80 });
            Controls.AddRange(new Control[] { _user, _pass, _msg, _ok, _cancel });
            AcceptButton = _ok; CancelButton = _cancel;

            _ok.Click += OnLogin;
            Shown += delegate { _user.Focus(); };
        }

        private void OnLogin(object s, EventArgs e)
        {
            if (_user.Text.Trim().Length == 0 || _pass.Text.Length == 0) { _msg.Text = "Username dan password wajib diisi."; return; }

            _ok.Enabled = false; _msg.Text = ""; Cursor = Cursors.WaitCursor;
            try
            {
                ConfigManager cfg = Session.Config;
                Session.Set(AuthService.Login(cfg.ApiUrl, _user.Text.Trim(), _pass.Text, cfg.ApiSystem));
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { _msg.Text = ex.Message; _pass.Clear(); _pass.Focus(); }
            finally { _ok.Enabled = true; Cursor = Cursors.Default; }
        }
    }
}
