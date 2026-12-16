using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MPAC.Middleware.Services
{
    public class UserSession
    {
        public string Username;
        public string Fullname;
        public string Role;
        public DateTime ExpiresUtc;

        public bool IsExpired { get { return DateTime.UtcNow >= ExpiresUtc; } }
    }

    /// <summary>
    /// Login ke API internal (POST {username, password, system}) lalu baca JWT-nya.
    /// Username dari payload JWT dipakai sebagai created_by / updated_by. Signature TIDAK diverifikasi
    /// (secret ada di server) -> dipakai hanya untuk atribusi audit, bukan otorisasi.
    /// </summary>
    public static class AuthService
    {
        private static readonly Regex JwtRegex =
            new Regex(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*", RegexOptions.Compiled);

        public static UserSession Login(string url, string username, string password, string system)
        {
            string body = "{\"username\":" + J(username) + ",\"password\":" + J(password) + ",\"system\":" + J(system) + "}";
            byte[] data = Encoding.UTF8.GetBytes(body);

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Accept = "application/json";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.Proxy = null;                       // alamat internal, jangan lewat proxy
            req.ContentLength = data.Length;
            using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);

            string text;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                    text = ReadAll(resp);
            }
            catch (WebException ex)
            {
                if (ex.Response == null) throw new Exception("API login tidak terjangkau: " + ex.Message);
                string err = ReadAll(ex.Response);
                Match m = Regex.Match(err, "\"message\"\\s*:\\s*\"([^\"]*)\"");
                throw new Exception(m.Success ? m.Groups[1].Value : "Login gagal (" + ex.Message + ")");
            }

            Match jwt = JwtRegex.Match(text);
            if (!jwt.Success)
            {
                Match m = Regex.Match(text, "\"message\"\\s*:\\s*\"([^\"]*)\"");
                throw new Exception(m.Success ? m.Groups[1].Value : "Respon login tidak berisi token.");
            }
            return ParseToken(jwt.Value);
        }

        public static UserSession ParseToken(string jwt)
        {
            string[] parts = jwt.Split('.');
            if (parts.Length < 2) throw new Exception("Token tidak valid.");

            string p = parts[1].Replace('-', '+').Replace('_', '/');
            switch (p.Length % 4) { case 2: p += "=="; break; case 3: p += "="; break; }
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(p));

            string username = Field(json, "username");
            if (string.IsNullOrEmpty(username)) throw new Exception("Token tidak berisi username.");

            DateTime exp = DateTime.UtcNow.AddHours(8);
            Match m = Regex.Match(json, "\"exp\"\\s*:\\s*(\\d+)");
            if (m.Success)
                exp = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(double.Parse(m.Groups[1].Value));

            return new UserSession
            {
                Username = username,
                Fullname = Field(json, "fullname"),
                Role = Field(json, "role"),
                ExpiresUtc = exp
            };
        }

        private static string Field(string json, string name)
        {
            Match m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
        }

        private static string ReadAll(WebResponse r)
        {
            using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }

        private static string J(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c); else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
