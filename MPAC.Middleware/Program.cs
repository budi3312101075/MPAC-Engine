using System;
using System.Threading;
using System.Windows.Forms;
using MPAC.Middleware.Forms;

namespace MPAC.Middleware
{
    static class Program
    {
        public const string ShowSignalName = "Global\\MPAC.Middleware.Show";

        [STAThread]
        static void Main()
        {
            // Satu instance saja: dua engine sekaligus = double write ke PLC.
            bool created;
            using (var mutex = new Mutex(true, "Global\\MPAC.Middleware", out created))
            {
                if (!created)
                {
                    // Instance pertama mungkin sedang di tray -> minta ia menampilkan jendelanya
                    try
                    {
                        EventWaitHandle h = EventWaitHandle.OpenExisting(ShowSignalName);
                        h.Set();
                    }
                    catch
                    {
                        MessageBox.Show("MPAC sudah berjalan.", "MPAC",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}