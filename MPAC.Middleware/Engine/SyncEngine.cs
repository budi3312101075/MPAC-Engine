using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using MPAC.Middleware.Models;
using MPAC.Middleware.Services;

namespace MPAC.Middleware.Engine
{
    public class MachineState
    {
        public bool? Online;          // null = belum pernah dicoba
        public string LastError;
        public DateTime? LastSeen;
        public DateTime NextRetry = DateTime.MinValue;
    }

    /// <summary>
    /// Loop utama (1 thread, semua akses PLC lewat thread ini -> tanpa lock ke PLC). "Unit" = satu baris tabel process (cell/PLC).
    ///  - tiap PollingIntervalMs : push parameter yang PENDING / write_value != read_value
    ///  - tiap VerificationIntervalMin : baca semua parameter aktif, tandai SYNC / ABNORMAL
    /// Engine tidak butuh login dan tidak mengubah updated_by (itu jejak perubahan manusia).
    /// </summary>
    public class SyncEngine
    {
        private class FailInfo { public int WriteValue; public string Message; public DateTime NextRetry; }

        private readonly SqlService _sql;
        private readonly ConfigManager _config;
        private readonly Dictionary<string, PlcClient> _clients = new Dictionary<string, PlcClient>();
        private readonly Dictionary<string, MachineState> _states = new Dictionary<string, MachineState>();
        private readonly Dictionary<string, FailInfo> _paramFail = new Dictionary<string, FailInfo>();
        private readonly Queue<string> _refreshQueue = new Queue<string>();
        private readonly object _queueLock = new object();
        private readonly ManualResetEvent _stopSignal = new ManualResetEvent(false);
        private readonly object _stateLock = new object();

        private Thread _thread;
        private AppSettings _cfg;
        private volatile bool _reloadRequested = true;
        private DateTime _lastVerify = DateTime.MinValue;
        private DateTime _lastCleanup = DateTime.MinValue;
        private DateTime _lastHeartbeatSlot = DateTime.MinValue;

        public SyncEngine(SqlService sql, ConfigManager config)
        {
            _sql = sql; _config = config;
            _cfg = AppSettings.From(config);
        }

        public bool IsRunning { get { return _thread != null && _thread.IsAlive; } }
        public string LastEngineError { get; private set; }
        public DateTime? LastTick { get; private set; }

        // ---------- kontrol ----------
        public void Start()
        {
            if (IsRunning) return;
            _stopSignal.Reset();
            _lastVerify = DateTime.MinValue;      // verifikasi langsung saat start
            _lastHeartbeatSlot = DateTime.MinValue;
            _reloadRequested = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "SyncEngine" };
            _thread.Start();
        }

        public void Stop()
        {
            if (_thread == null) return;
            _stopSignal.Set();
            _thread.Join(10000);
            _thread = null;
            foreach (PlcClient c in _clients.Values) c.Close();
            _clients.Clear();
        }

        /// <summary>Dipanggil UI setelah Settings → Engine disimpan.</summary>
        public void ReloadSettings() { _reloadRequested = true; }

        /// <summary>Tombol Refresh: reconnect + baca ulang semua parameter cell tsb sekarang.</summary>
        public void RequestRefresh(string processId)
        {
            lock (_queueLock) { _refreshQueue.Enqueue(processId); }
        }

        public MachineState GetState(string processId)
        {
            lock (_stateLock)
            {
                MachineState s;
                if (!_states.TryGetValue(processId, out s)) return null;
                return new MachineState { Online = s.Online, LastError = s.LastError, LastSeen = s.LastSeen, NextRetry = s.NextRetry };
            }
        }

        // ---------- loop ----------
        private void Run()
        {
            while (!_stopSignal.WaitOne(0, false))
            {
                DateTime t0 = DateTime.Now;
                try
                {
                    Tick();
                    LastEngineError = null;
                    LastTick = DateTime.Now;
                }
                catch (Exception ex) { LastEngineError = ex.Message; }   // biasanya DB tidak terjangkau; coba lagi next tick

                int wait = _cfg.PollingIntervalMs - (int)(DateTime.Now - t0).TotalMilliseconds;
                _stopSignal.WaitOne(Math.Max(50, wait), false);
            }
        }

        /// <summary>Bulatkan ke bawah per 10 menit: 09:06 -> 09:00, 09:13 -> 09:10.</summary>
        private static DateTime HeartbeatSlot(DateTime now)
        {
            return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute / 10 * 10, 0);
        }

        private void Tick()
        {
            DateTime slot = HeartbeatSlot(DateTime.Now);
            if (slot != _lastHeartbeatSlot)
            {
                try
                {
                    _sql.UpdateLastSeen();
                    _lastHeartbeatSlot = slot;     
                }
                catch { /* heartbeat tidak boleh menghalangi sync */ }
            }

            if (_reloadRequested)
            {
                _reloadRequested = false;
                _cfg = AppSettings.From(_config);
            }

            ProcessRefreshRequests();
            SyncPending();

            if (_cfg.VerificationIntervalMin > 0 &&
                (DateTime.Now - _lastVerify).TotalMinutes >= _cfg.VerificationIntervalMin)
            {
                _lastVerify = DateTime.Now;
                VerifyAll();
            }

            if ((DateTime.Now - _lastCleanup).TotalHours >= 24)
            {
                _lastCleanup = DateTime.Now;
                _sql.CleanupLogs(_cfg.LogRetentionDay);
            }
        }

        // ---------- push (write_value -> PLC) ----------
        private void SyncPending()
        {
            List<MachineParameter> pending = _sql.GetPendingParameters();
            if (pending.Count == 0) return;           // normal case: tidak ada akses PLC

            Dictionary<string, ProcessUnit> units = _sql.GetProcesses().ToDictionary(u => u.Id);

            foreach (var group in pending.GroupBy(p => p.ProcessId))
            {
                ProcessUnit u;
                if (!units.TryGetValue(group.Key, out u) || !u.IsActive) continue;
                if (!UnitReady(u)) continue;

                foreach (MachineParameter p in group)
                {
                    if (_stopSignal.WaitOne(0, false)) return;
                    if (!SyncOne(u, p)) break;        // PLC offline -> lewati sisa parameter
                }
            }
        }

        /// <returns>false jika PLC offline (komunikasi gagal).</returns>
        private static bool IsOutOfSpec(MachineParameter p, int value)
        {
            return value < p.MinAllowed || value > p.MaxAllowed;     // lower_limit - tol .. upper_limit + tol
        }

        private bool SyncOne(ProcessUnit u, MachineParameter p)
        {
            int w = p.WriteValue.Value;

            FailInfo fi;
            if (_paramFail.TryGetValue(p.Id, out fi) && fi.WriteValue == w && DateTime.Now < fi.NextRetry)
                return true;

            try
            {
                PlcClient plc = GetClient(u);
                plc.WriteDM(p.DmAddress, p.DataType, w);
                int actual = plc.ReadDM(p.DmAddress, p.DataType);     // read-back
                MarkOnline(u);

                if (actual == w)
                {
                    if (IsOutOfSpec(p, w))
                    {
                        _sql.UpdateReadValue(p.Id, actual, SyncStatus.OutOfSpec);
                        Log(LogType.Info, u, p, p.ReadValue, actual,
                            "Write OK, tapi Standard " + w + " di luar spec [" + p.MinAllowed + ".." + p.MaxAllowed + "]");
                    }
                    else
                    {
                        _sql.UpdateReadValue(p.Id, actual, SyncStatus.Sync);
                        Log(LogType.Success, u, p, p.ReadValue, actual, "Write + read-back OK");
                    }
                    _paramFail.Remove(p.Id);
                }
                else
                {
                    // PLC menjawab OK tapi nilai balik beda dari yang ditulis (mis. register dikunci / ditimpa ladder / DM salah).
                    // Jangan dibiarkan PENDING: tandai ERROR + log, retry tiap RetryDelaySec (bukan tiap detik).
                    FailParam(u, p, "Read-back " + actual + " tidak sama dengan Standard " + w + " (PLC menolak / menimpa nilai)", actual);
                }
                return true;
            }
            catch (PlcException ex)          // PLC online tapi menolak perintah
            {
                MarkOnline(u);
                FailParam(u, p, ex.Message);
                return true;
            }
            catch (Exception ex)             // socket / timeout
            {
                MarkOffline(u, ex.Message);
                return false;
            }
        }

        private void FailParam(ProcessUnit u, MachineParameter p, string msg, int? newValue = null, bool setStatus = true)
        {
            FailInfo old;
            bool changed = !_paramFail.TryGetValue(p.Id, out old) || old.Message != msg;

            _paramFail[p.Id] = new FailInfo
            {
                WriteValue = p.WriteValue.Value,
                Message = msg,
                NextRetry = DateTime.Now.AddSeconds(_cfg.RetryDelaySec)
            };

            // Status dipastikan ERROR walau pesannya sama (mis. setelah Push Standard men-set PENDING lagi).
            if (setStatus && p.SyncStatus != SyncStatus.Error) _sql.SetStatus(p.Id, SyncStatus.Error);

            if (!changed) return;                 // jangan spam log
            Log(LogType.Error, u, p, p.ReadValue, newValue, msg);
        }

        // ---------- verifikasi (PLC -> read_value) ----------
        private void ProcessRefreshRequests()
        {
            var ids = new HashSet<string>();
            lock (_queueLock)
            {
                while (_refreshQueue.Count > 0) ids.Add(_refreshQueue.Dequeue());
            }
            if (ids.Count == 0) return;

            foreach (ProcessUnit u in _sql.GetProcesses().Where(x => x.IsActive && ids.Contains(x.Id)))
            {
                DropClient(u.Id);
                SetState(u.Id, s => s.NextRetry = DateTime.MinValue);
                _paramFail.Clear();                // retry segera
                VerifyUnit(u);
            }
        }

        private void VerifyAll()
        {
            foreach (ProcessUnit u in _sql.GetProcesses().Where(x => x.IsActive))
            {
                if (_stopSignal.WaitOne(0, false)) return;
                if (UnitReady(u)) VerifyUnit(u);
            }
        }

        private void VerifyUnit(ProcessUnit u)
        {
            List<MachineParameter> list = _sql.GetParameters(u.Id).Where(x => x.IsActive).ToList();
            if (list.Count == 0) return;

            PlcClient plc = GetClient(u);

            foreach (MachineParameter p in list)
            {
                try
                {
                    int actual = plc.ReadDM(p.DmAddress, p.DataType);
                    MarkOnline(u);

                    string prev = p.SyncStatus ?? "";
                    string status;

                    if (p.WriteValue == null)
                        status = SyncStatus.Unset;
                    else if (actual == p.WriteValue.Value)
                    {
                        status = IsOutOfSpec(p, actual) ? SyncStatus.OutOfSpec : SyncStatus.Sync;
                        if (prev == SyncStatus.Abnormal || prev == SyncStatus.Error)
                            Log(LogType.Info, u, p, p.ReadValue, actual, "Kembali sesuai standard");
                    }
                    else if (prev == SyncStatus.Pending)
                        continue;                                   // perubahan sedang antre, biar SyncPending yang urus
                    else if (prev == SyncStatus.Error)
                        status = SyncStatus.Error;                  // tetap ERROR sampai standard diperbaiki
                    else
                    {
                        status = SyncStatus.Abnormal;               // PLC beda dari standard tanpa lewat sistem
                        if (prev != SyncStatus.Abnormal || p.ReadValue != actual)
                            Log(LogType.Abnormal, u, p, p.WriteValue, actual,
                                "PLC=" + actual + " berbeda dari standard " + p.WriteValue + " (diubah di luar sistem)");
                    }

                    _sql.UpdateVerification(p.Id, actual, status);
                }
                catch (PlcException ex)
                {
                    MarkOnline(u);
                    Log(LogType.Error, u, p, null, null, "Verifikasi: " + ex.Message);
                }
                catch (Exception ex)
                {
                    MarkOffline(u, ex.Message);
                    return;
                }
            }
        }

        // ---------- koneksi & state ----------
        private PlcClient GetClient(ProcessUnit u)
        {
            PlcClient c;
            if (_clients.TryGetValue(u.Id, out c) && (c.IPAddress != u.IpAddress || c.Port != u.PortNumber))
            {
                c.Close();                         // IP/port diubah dari UI -> pakai yang baru
                _clients.Remove(u.Id);
                c = null;
            }
            if (c == null)
            {
                c = new PlcClient(u.IpAddress, u.PortNumber);
                _clients[u.Id] = c;
            }
            c.ConnectTimeoutMs = _cfg.PlcConnectTimeoutMs;
            c.ReadTimeoutMs = _cfg.PlcReadTimeoutMs;
            return c;
        }

        private void DropClient(string id)
        {
            PlcClient c;
            if (_clients.TryGetValue(id, out c)) { c.Close(); _clients.Remove(id); }
        }

        private bool UnitReady(ProcessUnit u)
        {
            MachineState s = GetState(u.Id);
            return s == null || s.Online != false || DateTime.Now >= s.NextRetry;
        }

        private void SetState(string id, Action<MachineState> change)
        {
            lock (_stateLock)
            {
                MachineState s;
                if (!_states.TryGetValue(id, out s)) { s = new MachineState(); _states[id] = s; }
                change(s);
            }
        }

        private void MarkOnline(ProcessUnit u)
        {
            bool wasOffline = false;
            SetState(u.Id, s =>
            {
                wasOffline = s.Online == false;
                s.Online = true; s.LastError = null; s.LastSeen = DateTime.Now;
            });
            if (wasOffline) Log(LogType.Info, u, null, null, null, "PLC online kembali");
        }

        private void MarkOffline(ProcessUnit u, string error)
        {
            bool first = false;
            DropClient(u.Id);
            SetState(u.Id, s =>
            {
                first = s.Online != false;
                s.Online = false; s.LastError = error;
                s.NextRetry = DateTime.Now.AddSeconds(_cfg.RetryDelaySec);
            });
            if (first) Log(LogType.Error, u, null, null, null,
                           "PLC offline (" + u.IpAddress + ":" + u.PortNumber + "): " + error);
        }

        private void Log(string type, ProcessUnit u, MachineParameter p, int? oldV, int? newV, string msg)
        {
            try
            {
                _sql.InsertMachineLog(new MachineLog
                {
                    LogType = type,
                    MachineMasterId = u == null ? null : u.MachineMasterId,
                    ParameterId = p == null ? null : p.Id,
                    OldValue = oldV,
                    NewValue = newV,
                    Message = (u == null ? "" : "[" + u.Cell + "] ") + msg
                });
            }
            catch { /* log tidak boleh menjatuhkan engine */ }
        }
    }
}