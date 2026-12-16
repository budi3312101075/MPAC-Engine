using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MPAC.Middleware.Services
{
    /// <summary>PLC menjawab dengan kode error (E0, E1, ...) -> koneksi OK, perintahnya yang bermasalah.</summary>
    public class PlcException : Exception
    {
        public PlcException(string message) : base(message) { }
    }

    /// <summary>Keyence Host-Link (ASCII, TCP). Satu instance = satu PLC, koneksi dipertahankan.</summary>
    public class PlcClient : IDisposable
    {
        public string IPAddress { get; private set; }
        public int Port { get; private set; }
        public int ConnectTimeoutMs { get; set; }
        public int ReadTimeoutMs { get; set; }

        private TcpClient _client;
        private NetworkStream _stream;

        public PlcClient(string ip, int port, int connectTimeoutMs = 3000, int readTimeoutMs = 3000)
        {
            IPAddress = ip; Port = port;
            ConnectTimeoutMs = connectTimeoutMs; ReadTimeoutMs = readTimeoutMs;
        }

        public bool IsConnected { get { return _client != null && _client.Connected; } }

        public void Connect()
        {
            Close();
            var c = new TcpClient { NoDelay = true };
            try
            {
                IAsyncResult ar = c.BeginConnect(IPAddress, Port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(ConnectTimeoutMs, false))
                    throw new TimeoutException("Connect timeout " + IPAddress + ":" + Port);
                c.EndConnect(ar);
            }
            catch { c.Close(); throw; }

            c.ReceiveTimeout = ReadTimeoutMs;
            c.SendTimeout = ReadTimeoutMs;
            _client = c;
            _stream = c.GetStream();
        }

        public void Close()
        {
            try { if (_stream != null) _stream.Close(); } catch { }
            try { if (_client != null) _client.Close(); } catch { }
            _stream = null; _client = null;
        }

        public void Dispose() { Close(); }

        // ---------- API ----------
        public int ReadDM(string dmAddress, string dataType)
        {
            string sfx = RequireSuffix(dataType);
            string resp = Execute("RDS " + NormalizeDm(dmAddress) + "." + sfx + " 1");
            string first = resp.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0];
            long v;
            if (!long.TryParse(first, out v))
                throw new PlcException("Respon baca tidak dikenal: " + resp);
            if (v > int.MaxValue || v < int.MinValue)
                throw new PlcException("Nilai " + v + " di luar jangkauan Int32");
            return (int)v;
        }

        public void WriteDM(string dmAddress, string dataType, int value)
        {
            string sfx = RequireSuffix(dataType);
            CheckRange(sfx, value);
            string resp = Execute("WRS " + NormalizeDm(dmAddress) + "." + sfx + " 1 " + value);
            if (!resp.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                throw new PlcException("Respon write tidak dikenal: " + resp);
        }

        /// <summary>Kirim perintah; kalau socket putus, reconnect lalu coba sekali lagi.</summary>
        public string Execute(string command)
        {
            try
            {
                if (!IsConnected) Connect();
                return SendReceive(command);
            }
            catch (PlcException) { throw; }
            catch (Exception)
            {
                Connect();                       // auto reconnect, jika gagal lagi exception naik ke engine
                return SendReceive(command);
            }
        }

        private string SendReceive(string command)
        {
            while (_stream.DataAvailable) _stream.ReadByte();   // buang sisa respon lama

            byte[] req = Encoding.ASCII.GetBytes(command + "\r");
            _stream.Write(req, 0, req.Length);

            var sb = new StringBuilder();
            byte[] buf = new byte[256];
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(ReadTimeoutMs);

            while (DateTime.UtcNow < deadline)
            {
                if (!_stream.DataAvailable)
                {
                    if (!_client.Connected) throw new IOException("Koneksi PLC terputus");
                    Thread.Sleep(5);
                    continue;
                }
                int n = _stream.Read(buf, 0, buf.Length);
                if (n == 0) throw new IOException("Koneksi PLC ditutup");
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (sb.ToString().IndexOf('\n') >= 0) break;
            }

            string resp = sb.ToString().Trim();
            if (resp.Length == 0) throw new TimeoutException("PLC tidak menjawab");
            if (resp.Length <= 3 && resp[0] == 'E') throw new PlcException("PLC error " + resp + " pada: " + command);
            return resp;
        }

        // ---------- helpers ----------
        public static string NormalizeDm(string dm)
        {
            return dm.Split('.')[0].Trim().ToUpperInvariant();   // "dm7060.U" -> "DM7060"
        }

        /// <summary>DataType kolom DB -> suffix Host-Link. null = tidak dikenal.</summary>
        public static string ToSuffix(string dataType)
        {
            switch ((dataType ?? "").Trim().ToUpperInvariant())
            {
                case "": case "U": case "UINT": case "UINT16": case "WORD": return "U";
                case "S": case "INT": case "INT16": return "S";
                case "D": case "UINT32": case "DWORD": return "D";
                case "L": case "INT32": case "LONG": return "L";
                default: return null;
            }
        }

        private static string RequireSuffix(string dataType)
        {
            string s = ToSuffix(dataType);
            if (s == null) throw new PlcException("DataType '" + dataType + "' tidak dikenal (pakai U, S, D, atau L)");
            return s;
        }

        private static void CheckRange(string sfx, int v)
        {
            long min, max;
            switch (sfx)
            {
                case "U": min = 0; max = 65535; break;
                case "S": min = -32768; max = 32767; break;
                case "D": min = 0; max = int.MaxValue; break;
                default: min = int.MinValue; max = int.MaxValue; break;
            }
            if (v < min || v > max)
                throw new PlcException("Nilai " + v + " di luar jangkauan tipe ." + sfx + " [" + min + ".." + max + "]");
        }
    }
}
