using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace LoadBar
{
    enum Metric { Cpu = 0, Ram = 1, Gpu = 2 }

    sealed class AppUsage
    {
        public string Key, Exe, Name, About, Details, Path, StarterExe, StarterPath, Runtime, Script;
        public int Count, Pid;
        public List<ServiceInfo> Services;
        public double Cpu, Gpu;
        public long Memory;
        public double Get(Metric m) { return m == Metric.Cpu ? Cpu : m == Metric.Gpu ? Gpu : Memory; }
    }

    sealed class Snapshot
    {
        public double[] Value = new double[3];   // percent; negative = not available
        public double Ghz;
        public ulong UsedBytes, TotalBytes;
        public List<AppUsage> Apps;              // null unless requested and measured
    }

    /// Collects everything on its own thread. The UI thread shares an input queue with the
    /// taskbar while the strip is embedded, so it must never wait on a measurement.
    sealed class Sampler : IDisposable
    {
        public volatile bool WantApps;
        public volatile bool WantGpu = true;
        public volatile int IntervalMs = 1000;
        public event Action<Snapshot> Sampled;

        readonly Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool stop;

        long lastIdle, lastBusyTotal;
        const int FirstAppsMs = 400;
        long procBase;
        bool appsStarted;                        // the last sample was only the starting point for per-app CPU
        Dictionary<int, long> lastProc;
        readonly Identifier identify = new Identifier();
        IntPtr query, gpuCounter, perfCounter, freqCounter;
        IntPtr procBuf; int procLen;

        public Sampler()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "sampler" };
        }

        public void Start() { thread.Start(); }
        public void Wake() { wake.Set(); }
        public void Dispose() { stop = true; wake.Set(); thread.Join(1500); }

        void Run()
        {
            OpenCounters();
            ReadCpu(); Collect();
            wake.WaitOne(300);
            while (!stop)
            {
                Snapshot s = null;
                try { s = Take(); } catch (Exception ex) { Debug.WriteLine(ex); }
                Action<Snapshot> h = Sampled;
                if (s != null && h != null && !stop) h(s);
                if (!appsStarted) { wake.WaitOne(IntervalMs); continue; }
                // Always wait the full time here: a shorter span would give useless CPU numbers.
                // The next sample follows at once, so a wake-up during the wait is not lost.
                Thread.Sleep(FirstAppsMs);
                wake.Reset();
            }
            if (query != IntPtr.Zero) Native.PdhCloseQuery(query);
            if (gpuQuery != IntPtr.Zero) Native.PdhCloseQuery(gpuQuery);
            if (procBuf != IntPtr.Zero) Marshal.FreeHGlobal(procBuf);
        }

        Snapshot Take()
        {
            Snapshot s = new Snapshot();
            s.Value[0] = ReadCpu();

            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.Length = Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            Native.GlobalMemoryStatusEx(ref m);
            s.TotalBytes = m.TotalPhys;
            s.UsedBytes = m.TotalPhys - m.AvailPhys;
            s.Value[1] = m.TotalPhys == 0 ? 0 : 100.0 * s.UsedBytes / m.TotalPhys;

            Collect();
            double perf = First(perfCounter), freq = First(freqCounter);
            s.Ghz = perf > 0 && freq > 0 ? perf / 100 * freq / 1000 : 0;

            Dictionary<int, double> gpuByPid = null;
            s.Value[2] = -1;
            if (WantGpu && gpuCounter != IntPtr.Zero) s.Value[2] = ReadGpu(out gpuByPid);

            appsStarted = false;
            if (WantApps)
            {
                // CPU use is the difference between two readings, so the first one has nothing to show yet.
                bool first = lastProc == null;
                List<AppUsage> apps = ReadApps(gpuByPid, m.TotalPhys);
                if (first) appsStarted = lastProc != null; else s.Apps = apps;
            }
            else lastProc = null;
            return s;
        }

        // ---- CPU: share of time the cores were busy (same basis as the per-app numbers)
        double ReadCpu()
        {
            long idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return 0;
            long total = kernel + user;             // kernel time already includes idle time
            long dt = total - lastBusyTotal, di = idle - lastIdle;
            lastBusyTotal = total; lastIdle = idle;
            return dt <= 0 ? 0 : Clamp(100.0 * (dt - di) / dt);
        }

        static double Clamp(double v) { return v < 0 ? 0 : v > 100 ? 100 : v; }

        // ---- Performance counters. The "English" call works on every Windows display language.
        void OpenCounters()
        {
            try
            {
                if (Native.PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
                perfCounter = Add(@"\Processor Information(_Total)\% Processor Performance");
                freqCounter = Add(@"\Processor Information(_Total)\Processor Frequency");
            }
            catch (Exception ex) { Debug.WriteLine(ex); query = IntPtr.Zero; }
        }

        IntPtr Add(string path)
        {
            IntPtr c;
            return Native.PdhAddEnglishCounterW(query, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
        }

        IntPtr gpuQuery;
        void Collect()
        {
            if (query == IntPtr.Zero) return;
            Native.PdhCollectQueryData(query);
            // The GPU counter lists every process, so it is only collected while it is shown.
            if (WantGpu && gpuQuery == IntPtr.Zero)
            {
                if (Native.PdhOpenQueryW(null, IntPtr.Zero, out gpuQuery) == 0)
                    if (Native.PdhAddEnglishCounterW(gpuQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out gpuCounter) != 0)
                        gpuCounter = IntPtr.Zero;
            }
            if (WantGpu && gpuCounter != IntPtr.Zero) Native.PdhCollectQueryData(gpuQuery);
        }

        double First(IntPtr counter)
        {
            foreach (KeyValuePair<string, double> kv in ReadArray(counter)) return kv.Value;
            return 0;
        }

        static List<KeyValuePair<string, double>> ReadArray(IntPtr counter)
        {
            List<KeyValuePair<string, double>> list = new List<KeyValuePair<string, double>>();
            if (counter == IntPtr.Zero) return list;
            const uint Fmt = 0x200 | 0x8000;        // double, not capped at 100
            int size = 0, count = 0;
            if (Native.PdhGetFormattedCounterArrayW(counter, Fmt, ref size, ref count, IntPtr.Zero) != 0x800007D2 || size <= 0) return list;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (Native.PdhGetFormattedCounterArrayW(counter, Fmt, ref size, ref count, buf) != 0) return list;
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = IntPtr.Add(buf, i * 24);
                    if (Marshal.ReadInt32(p, 8) > 1) continue;      // 0 and 1 are valid data
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16));
                    list.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)), v));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }

        // Instance: pid_1234_luid_0x0_0xABCD_phys_0_eng_3_engtype_VideoEncode
        // Overall load = busiest engine, so video encoding counts as well as 3D.
        double ReadGpu(out Dictionary<int, double> byPid)
        {
            byPid = new Dictionary<int, double>();
            Dictionary<string, double> engines = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> kv in ReadArray(gpuCounter))
            {
                int at = kv.Key.IndexOf("_luid_", StringComparison.Ordinal), pid;
                if (at < 5 || !int.TryParse(kv.Key.Substring(4, at - 4), out pid)) continue;
                string engine = kv.Key.Substring(at);
                double sum, max;
                engines.TryGetValue(engine, out sum); engines[engine] = sum + kv.Value;
                byPid.TryGetValue(pid, out max); if (kv.Value > max) byPid[pid] = kv.Value;
            }
            if (engines.Count == 0) return -1;
            double top = 0;
            foreach (double v in engines.Values) if (v > top) top = v;
            return Clamp(top);
        }

        // ---- Per-app usage. One system call returns every process, including elevated ones.
        List<AppUsage> ReadApps(Dictionary<int, double> gpuByPid, ulong totalPhys)
        {
            int needed, status;
            if (procBuf == IntPtr.Zero) { procLen = 1 << 20; procBuf = Marshal.AllocHGlobal(procLen); }
            while ((status = Native.NtQuerySystemInformation(5, procBuf, procLen, out needed)) == unchecked((int)0xC0000004))
            {
                Marshal.FreeHGlobal(procBuf); procBuf = IntPtr.Zero;
                procLen = Math.Max(needed, procLen) + (1 << 18);
                procBuf = Marshal.AllocHGlobal(procLen);
            }
            if (status != 0) return null;

            long idle, kernel, user;
            Native.GetSystemTimes(out idle, out kernel, out user);
            long now = kernel + user;
            double span = lastProc == null ? 0 : now - procBase;

            Dictionary<int, long> current = new Dictionary<int, long>();
            List<ProcInfo> procs = new List<ProcInfo>();
            IntPtr p = procBuf;
            while (true)
            {
                int next = Marshal.ReadInt32(p, 0);
                int pid = (int)Marshal.ReadInt64(p, 80);
                if (pid != 0)
                {
                    long privateWs = Marshal.ReadInt64(p, 8);
                    long memory = privateWs > 0 ? privateWs : Marshal.ReadInt64(p, 144);
                    long time = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    int len = (ushort)Marshal.ReadInt16(p, 56);
                    IntPtr str = Marshal.ReadIntPtr(p, 64);
                    string exe = len > 0 && str != IntPtr.Zero ? Marshal.PtrToStringUni(str, len / 2) : "Process " + pid;
                    current[pid] = time;

                    ProcInfo info = new ProcInfo { Pid = pid, Parent = (int)Marshal.ReadInt64(p, 88), Created = Marshal.ReadInt64(p, 32), Exe = exe, Memory = memory };
                    long before; double g;
                    if (span > 0 && lastProc.TryGetValue(pid, out before) && time >= before) info.Cpu = 100.0 * (time - before) / span;
                    if (gpuByPid != null && gpuByPid.TryGetValue(pid, out g)) info.Gpu = g;
                    procs.Add(info);
                }
                if (next == 0) break;
                p = IntPtr.Add(p, next);
            }
            lastProc = current; procBase = now;

            // Only apps that can appear in a top list need a readable name.
            identify.Locate(procs);
            List<AppUsage> all = Grouping.Build(procs, identify.Services()), keep = new List<AppUsage>();
            foreach (Metric m in new[] { Metric.Cpu, Metric.Ram, Metric.Gpu })
            {
                Metric by = m;
                all.Sort((x, y) => y.Get(by).CompareTo(x.Get(by)));
                for (int i = 0; i < all.Count && i < 5; i++) if (!keep.Contains(all[i])) keep.Add(all[i]);
            }
            foreach (AppUsage a in keep)
            {
                a.Cpu = Clamp(a.Cpu); a.Gpu = Clamp(a.Gpu);
                Identity id = identify.Get(a);
                a.Name = id.Name; a.About = id.About; a.Details = id.Details; a.Path = id.Path;
            }
            Identifier.TellApart(keep);
            return keep;
        }
    }
}
