using System;
using System.Data;
using System.Data.Common;

namespace MPAC.Middleware.Services
{
    /// <summary>
    /// Akses MySQL lewat DbProviderFactory -> project TIDAK perlu reference ke MySql.Data saat compile.
    /// Cukup taruh MySql.Data.dll di folder yang sama dengan exe (provider didaftarkan di App.config).
    /// </summary>
    internal static class Db
    {
        public const string Provider = "MySql.Data.MySqlClient";
        private static DbProviderFactory _factory;

        public static DbProviderFactory Factory
        {
            get
            {
                if (_factory == null)
                {
                    try { _factory = DbProviderFactories.GetFactory(Provider); }
                    catch (Exception ex)
                    {
                        throw new Exception("Driver MySQL tidak ditemukan. Taruh MySql.Data.dll di folder yang sama dengan exe. (" + ex.Message + ")");
                    }
                }
                return _factory;
            }
        }

        public static DbConnection Connect(string connectionString)
        {
            try { return Open(connectionString); }
            catch (Exception ex)
            {
                // Fallback untuk server lama (< MySQL 5.5.3) yang belum punya utf8mb4.
                if (connectionString.IndexOf("Charset=utf8mb4", StringComparison.OrdinalIgnoreCase) >= 0 && IsCharsetProblem(ex))
                {
                    try { return Open(connectionString.Replace("Charset=utf8mb4", "Charset=latin1")); }
                    catch { }
                }
                throw;
            }
        }

        private static DbConnection Open(string connectionString)
        {
            DbConnection c = Factory.CreateConnection();
            try
            {
                c.ConnectionString = connectionString;
                c.Open();
                return c;
            }
            catch { c.Dispose(); throw; }
        }

        private static bool IsCharsetProblem(Exception ex)
        {
            if (ex is NullReferenceException) return true;
            string m = ex.Message ?? "";
            return m.IndexOf("character set", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("charset", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("collation", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Pesan error lengkap (tipe + inner exception) untuk ditampilkan ke user.</summary>
        public static string Describe(Exception ex)
        {
            string s = ex.GetType().Name + ": " + ex.Message;
            for (Exception i = ex.InnerException; i != null; i = i.InnerException)
                s += "\r\n  -> " + i.GetType().Name + ": " + i.Message;
            return s;
        }

        /// <summary>kv = pasangan nama, nilai: "@id", id, "@v", value ... (null -> NULL)</summary>
        public static void AddParams(IDbCommand cmd, object[] kv)
        {
            for (int i = 0; i + 1 < kv.Length; i += 2)
            {
                IDbDataParameter p = cmd.CreateParameter();
                p.ParameterName = (string)kv[i];
                p.Value = kv[i + 1] ?? DBNull.Value;
                cmd.Parameters.Add(p);
            }
        }
    }
}
