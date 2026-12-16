using System;
using System.Drawing;
using System.Windows.Forms;

namespace MPAC.Middleware.Forms
{
    /// <summary>Notifikasi kecil ala SweetAlert: muncul di tengah form, hilang sendiri, tidak mengambil fokus.</summary>
    public class Toast : Form
    {
        private readonly Timer _timer = new Timer();

        private Toast(string title, string message, bool success, int ms)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Size(320, 150);
            BackColor = Color.White;

            Color accent = success ? Color.FromArgb(76, 175, 80) : Color.FromArgb(229, 57, 53);

            var icon = new Label
            {
                Text = success ? "\u2713" : "!",
                ForeColor = Color.White,
                BackColor = accent,
                Font = new Font("Segoe UI", 26, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(56, 56),
                Location = new Point((Width - 56) / 2, 14)
            };
            var t = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                ForeColor = Color.FromArgb(60, 60, 60),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(10, 76),
                Size = new Size(Width - 20, 26)
            };
            var m = new Label
            {
                Text = message,
                Font = new Font("Segoe UI", 9),
                ForeColor = Color.Gray,
                TextAlign = ContentAlignment.TopCenter,
                Location = new Point(10, 104),
                Size = new Size(Width - 20, 38)
            };
            Controls.Add(icon);
            Controls.Add(t);
            Controls.Add(m);

            Paint += delegate (object s, PaintEventArgs e)
            {
                using (var p = new Pen(accent, 2))
                    e.Graphics.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            };

            _timer.Interval = ms;
            _timer.Tick += delegate { _timer.Stop(); Close(); };
        }

        // Tampil tanpa mencuri fokus dari form di belakangnya
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Dispose();
            base.OnFormClosed(e);
        }

        public static void Show(Form owner, string title, string message, bool success, int ms)
        {
            var f = new Toast(title, message, success, ms);
            if (owner != null)
            {
                f.Location = new Point(
                    owner.Left + (owner.Width - f.Width) / 2,
                    owner.Top + (owner.Height - f.Height) / 2);
            }
            f.Show();
            f._timer.Start();
        }

        public static void Success(Form owner, string message)
        {
            Show(owner, "Berhasil", message, true, 1600);
        }

        public static void Error(Form owner, string message)
        {
            Show(owner, "Gagal", message, false, 2500);
        }
    }
}