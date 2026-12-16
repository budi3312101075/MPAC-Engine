using System;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Engine
{
    /// <summary>User yang sedang login (dari API). Engine tidak butuh login; UI butuh untuk mengubah data.</summary>
    public static class Session
    {
        public static ConfigManager Config;
        public static UserSession Current { get; private set; }
        public static event EventHandler Changed;

        public static bool IsLoggedIn { get { return Current != null && !Current.IsExpired; } }
        public static string Username { get { return IsLoggedIn ? Current.Username : null; } }

        public static void Set(UserSession s)
        {
            Current = s;
            if (Changed != null) Changed(null, EventArgs.Empty);
        }

        public static void Logout() { Set(null); }
    }
}
