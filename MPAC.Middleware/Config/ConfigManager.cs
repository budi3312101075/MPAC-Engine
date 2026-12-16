using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MPAC.Middleware
{
    /// <summary>
    /// Konfigurasi aplikasi.
    /// - Koneksi MySQL dan API login di-HARDCODE di konstanta di bawah (ubah di sini, lalu build ulang).
    /// - Setting engine disimpan di MPAC.ini (folder exe) dan diedit dari Settings.
    /// </summary>
    public class ConfigManager
    {
        // ================== HARDCODE: DATABASE ==================
        private const string DbHost = "172.16.104.97";
        private const int DbPort = 3306;
        private const string DbName = "machine_parameter_control";
        private const string DbUser = "root";
        private const string DbPassword = "lumajang";
        private const string DbSslMode = "None";        // driver 6.x tidak bisa TLS modern -> None
        // JANGAN pakai "utf8" di MySQL 8: driver 6.7.9 crash (NullReferenceException) saat server
        // membalas warning deprecation 'utf8 = utf8mb3' pada "SET NAMES utf8".
        private const string DbCharset = "utf8mb4";

        // ================== HARDCODE: LOGIN API ==================
        private const string LoginApiUrl = "http://172.16.111.234:5009/api/v1/login";
        private const string LoginApiSystem = "mpac";

        public string Host { get { return DbHost; } }
        public int Port { get { return DbPort; } }
        public string Database { get { return DbName; } }
        public string UserID { get { return DbUser; } }
        public string Password { get { return DbPassword; } }
        public string SslMode { get { return DbSslMode; } }

        public string ApiUrl { get { return LoginApiUrl; } }
        public string ApiSystem { get { return LoginApiSystem; } }

        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static readonly string ConfigFile =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MPAC.ini");

        public ConfigManager()
        {
            Load();
        }

        // ================== IDENTITAS MESIN (1 aplikasi = 1 model/line/process) ==================
        // Diisi dari Settings, disimpan di .ini. Cell (PLC) milik machine_master ini saja.
        public string MachineModel { get { return GetString("MachineModel"); } set { _values["MachineModel"] = (value ?? "").Trim(); } }
        public string MachineLine { get { return GetString("MachineLine"); } set { _values["MachineLine"] = (value ?? "").Trim(); } }
        public string MachineProcess { get { return GetString("MachineProcess"); } set { _values["MachineProcess"] = (value ?? "").Trim(); } }

        public bool HasMachine
        {
            get { return MachineModel.Length > 0 && MachineLine.Length > 0 && MachineProcess.Length > 0; }
        }

        private string GetString(string key)
        {
            string s;
            return _values.TryGetValue(key, out s) ? s : "";
        }

        public int GetInt(string key, int def)
        {
            string s; int v;
            return _values.TryGetValue(key, out s) && int.TryParse(s, out v) ? v : def;
        }

        public void SetInt(string key, int value) { _values[key] = value.ToString(); }

        private void Load()
        {
            if (!File.Exists(ConfigFile)) return;

            foreach (string raw in File.ReadAllLines(ConfigFile))
            {
                string line = raw.Trim();
                int idx = line.IndexOf('=');
                if (line.Length == 0 || line.StartsWith("[") || line.StartsWith(";") || idx <= 0) continue;

                // Key lama (DbHost, ApiUrl, dll) ikut terbaca tapi tidak dipakai -> aman.
                _values[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
            }
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[MACHINE]");
            sb.AppendLine("MachineModel=" + MachineModel);
            sb.AppendLine("MachineLine=" + MachineLine);
            sb.AppendLine("MachineProcess=" + MachineProcess);
            sb.AppendLine("[ENGINE]");
            foreach (SettingDef d in AppSettings.Definitions)
                sb.AppendLine(d.Key + "=" + GetInt(d.Key, d.Default));
            File.WriteAllText(ConfigFile, sb.ToString(), new UTF8Encoding(false));
        }

        public string GetConnectionString()
        {
            return string.Format(
                "Server={0};Port={1};Database={2};Uid={3};Pwd=\"{4}\";SslMode={5};Connection Timeout=5;Charset={6};Old Guids=true;",
                DbHost, DbPort, DbName, DbUser, (DbPassword ?? "").Replace("\"", "\"\""), DbSslMode, DbCharset);
        }
    }
}
