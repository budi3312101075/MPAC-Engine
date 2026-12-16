using System;

namespace MPAC.Middleware
{
    public class SettingDef
    {
        public string Key, Label;
        public int Default, Min;
        public SettingDef(string key, string label, int def, int min) { Key = key; Label = label; Default = def; Min = min; }
    }

    /// <summary>
    /// Setting engine. Disimpan di MPAC.ini dan diedit dari Settings → tab Engine.
    /// Tambah setting baru = tambah satu baris di Definitions + satu properti di bawah (UI otomatis ikut).
    /// </summary>
    public class AppSettings
    {
        public static readonly SettingDef[] Definitions = new[]
        {
            new SettingDef("PollingIntervalMs",       "Polling interval (ms)",                    1000, 200),
            new SettingDef("VerificationIntervalMin", "Verifikasi aktual PLC (menit, 0=off)",       10,   0),
            new SettingDef("LogRetentionDay",         "Hapus log lebih lama dari (hari, 0=jangan)", 30,  0),
            new SettingDef("PlcConnectTimeoutMs",     "Timeout connect PLC (ms)",                 3000, 500),
            new SettingDef("PlcReadTimeoutMs",        "Timeout baca/tulis PLC (ms)",              3000, 500),
            new SettingDef("RetryDelaySec",           "Jeda retry setelah gagal/offline (detik)",   30,   1)
        };

        public int PollingIntervalMs { get; private set; }
        public int VerificationIntervalMin { get; private set; }
        public int LogRetentionDay { get; private set; }
        public int PlcConnectTimeoutMs { get; private set; }
        public int PlcReadTimeoutMs { get; private set; }
        public int RetryDelaySec { get; private set; }

        public static AppSettings From(ConfigManager c)
        {
            return new AppSettings
            {
                PollingIntervalMs = Get(c, "PollingIntervalMs"),
                VerificationIntervalMin = Get(c, "VerificationIntervalMin"),
                LogRetentionDay = Get(c, "LogRetentionDay"),
                PlcConnectTimeoutMs = Get(c, "PlcConnectTimeoutMs"),
                PlcReadTimeoutMs = Get(c, "PlcReadTimeoutMs"),
                RetryDelaySec = Get(c, "RetryDelaySec")
            };
        }

        private static int Get(ConfigManager c, string key)
        {
            foreach (SettingDef d in Definitions)
                if (d.Key == key) return Math.Max(d.Min, c.GetInt(key, d.Default));
            throw new ArgumentException(key);
        }
    }
}
