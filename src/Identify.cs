using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace LoadBar
{
    sealed class ProcInfo
    {
        public int Pid, Parent;
        public long Created, Memory;
        public double Cpu, Gpu;
        public string Exe, Path;
        public string Runtime, Script;          // for example "Python" and "backup.py"
    }

    sealed class ServiceInfo { public string Id, Title; }

    /// Turns raw processes into rows a person can recognise.
    static class Grouping
    {
        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// The parent, unless its ID was reused by a process that started later.
        static ProcInfo ParentOf(ProcInfo p, Dictionary<int, ProcInfo> all)
        {
            ProcInfo up;
            return p.Parent != 0 && p.Parent != p.Pid && all.TryGetValue(p.Parent, out up) && up.Created <= p.Created ? up : null;
        }

        /// Embedded web views belong to the app that opened them.
        static ProcInfo Owner(ProcInfo p, Dictionary<int, ProcInfo> all)
        {
            ProcInfo at = p;
            for (int i = 0; i < 16 && at != null && Is(at.Exe, "msedgewebview2.exe"); i++) at = ParentOf(at, all);
            if (at == null || IsLauncher(at.Exe)) at = p;
            // So do the workers of a script, and the real Python behind the small one in a virtual environment.
            for (int i = 0; i < 16 && at.Runtime != null; i++)
            {
                ProcInfo up = ParentOf(at, all);
                if (up == null || up.Runtime != at.Runtime || (at.Script != null && !Is(at.Script, up.Script))) break;
                at = up;
            }
            return at;
        }

        /// The same file name in two folders can be two different programs. Windows itself keeps
        /// 32-bit and 64-bit copies of one program in two folders, and those stay together.
        static string KeyOf(ProcInfo p)
        {
            string key = p.Path == null ? p.Exe : Regex.Replace(p.Path, @"^([A-Z]:\\Windows\\)SysWOW64\\", "$1System32\\", RegexOptions.IgnoreCase);
            return p.Script == null ? key : key + "|" + p.Script;
        }

        static bool IsLauncher(string exe)
        {
            foreach (string s in new[] { "explorer.exe", "svchost.exe", "services.exe", "wininit.exe", "winlogon.exe", "userinit.exe", "sihost.exe", "smss.exe", "System" })
                if (Is(exe, s)) return true;
            return false;
        }

        public static List<AppUsage> Build(List<ProcInfo> procs, Dictionary<int, List<ServiceInfo>> services)
        {
            Dictionary<int, ProcInfo> all = new Dictionary<int, ProcInfo>();
            foreach (ProcInfo p in procs) all[p.Pid] = p;
            Dictionary<string, AppUsage> groups = new Dictionary<string, AppUsage>(StringComparer.OrdinalIgnoreCase);
            Dictionary<AppUsage, ProcInfo> roots = new Dictionary<AppUsage, ProcInfo>();

            foreach (ProcInfo p in procs)
            {
                ProcInfo owner = Owner(p, all);
                string key = KeyOf(owner);
                List<ServiceInfo> hosted = null;
                if (Is(owner.Exe, "svchost.exe") && services.TryGetValue(owner.Pid, out hosted))
                {
                    // Each service host becomes its own row, named after what runs inside it.
                    List<string> ids = new List<string>();
                    foreach (ServiceInfo s in hosted) ids.Add(s.Id);
                    ids.Sort(StringComparer.OrdinalIgnoreCase);
                    key = "svchost:" + string.Join(",", ids.ToArray());
                }
                AppUsage a;
                if (!groups.TryGetValue(key, out a))
                {
                    groups[key] = a = new AppUsage { Key = key, Exe = owner.Exe, Runtime = owner.Runtime, Script = owner.Script };
                    roots[a] = owner;
                }
                else if (owner.Created < roots[a].Created) roots[a] = owner;
                a.Count++;
                a.Cpu += p.Cpu; a.Gpu += p.Gpu; a.Memory += p.Memory;
            }
            foreach (KeyValuePair<AppUsage, ProcInfo> r in roots)
            {
                r.Key.Pid = r.Value.Pid; r.Key.Path = r.Value.Path;
                services.TryGetValue(r.Value.Pid, out r.Key.Services);
                ProcInfo up = ParentOf(r.Value, all);
                if (up != null && !IsLauncher(up.Exe) && !Is(up.Exe, r.Key.Exe)) { r.Key.StarterExe = up.Exe; r.Key.StarterPath = up.Path; }
            }
            return new List<AppUsage>(groups.Values);
        }
    }

    /// Name, plain-language explanation, publisher and location of an app.
    sealed class Identity
    {
        public string Name, About, Path, Details;
    }

    sealed class Identifier
    {
        readonly Dictionary<string, Identity> cache = new Dictionary<string, Identity>(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, List<ServiceInfo>> services = new Dictionary<int, List<ServiceInfo>>();
        DateTime servicesRead = DateTime.MinValue, appsRead = DateTime.MinValue;
        Dictionary<int, ProcInfo> known = new Dictionary<int, ProcInfo>();

        public Dictionary<int, List<ServiceInfo>> Services()
        {
            if ((DateTime.UtcNow - servicesRead).TotalSeconds > 15)
            {
                try { services = ServiceReader.Running(); } catch (Exception ex) { Debug.WriteLine(ex); }
                servicesRead = DateTime.UtcNow;
            }
            return services;
        }

        /// Adds the path and script of every process. Both stay the same while a process runs, so each is read once.
        public void Locate(List<ProcInfo> procs)
        {
            Dictionary<int, ProcInfo> now = new Dictionary<int, ProcInfo>();
            foreach (ProcInfo p in procs)
            {
                ProcInfo before;
                if (known.TryGetValue(p.Pid, out before) && before.Created == p.Created)
                {
                    p.Path = before.Path; p.Runtime = before.Runtime; p.Script = before.Script;
                }
                else
                {
                    p.Path = PathOf(p.Pid);
                    p.Runtime = Scripts.Runtime(p.Exe);
                    if (p.Runtime != null) p.Script = Scripts.Running(p.Pid, p.Runtime);
                }
                now[p.Pid] = p;
            }
            known = now;
        }

        public Identity Get(AppUsage a)
        {
            if ((DateTime.UtcNow - appsRead).TotalMinutes > 5)
            {
                InstalledApps.Load();
                cache.Clear();
                appsRead = DateTime.UtcNow;
            }
            string key = a.Key + "|" + a.Pid + "|" + (a.Services == null ? 0 : a.Services.Count);
            Identity id;
            if (cache.TryGetValue(key, out id)) return id;
            if (cache.Count > 500) cache.Clear();

            string path = a.Path, description = null, company = null;
            ReadVersion(path, out description, out company);
            string starter = null;
            if (a.StarterExe != null)
            {
                string c;
                ReadVersion(a.StarterPath, out starter, out c);
                if (starter == null) starter = Known.Title(a.StarterExe) ?? Bare(a.StarterExe);
            }
            string serviceText = a.Services != null && a.Services.Count > 0 ? ServiceReader.Description(a.Services[0].Id) : null;
            id = Compose(a, path, InstalledApps.NameFor(path), description, company, starter, serviceText);
            cache[key] = id;
            return id;
        }

        public static Identity Compose(AppUsage a, string path, string app, string description, string company, string starter, string serviceText)
        {
            Identity id = new Identity { Path = path };
            bool host = string.Equals(a.Exe, "svchost.exe", StringComparison.OrdinalIgnoreCase);
            bool trusted = Known.InSystemPlace(path);
            string knownTitle = trusted ? Known.Title(a.Exe) : null, knownText = trusted ? Known.Text(a.Exe) : null;

            if (host && trusted && a.Services != null && a.Services.Count > 0)
            {
                id.Name = a.Services[0].Title + (a.Services.Count > 1 ? " + " + (a.Services.Count - 1) + " more" : "");
                id.About = "Windows service" + (serviceText == null ? "" : ": " + serviceText);
            }
            else
            {
                id.Name = knownTitle ?? NameOf(a, app, description);
                if (knownText != null) id.About = knownText;
                else if (serviceText != null) id.About = "Background service: " + serviceText;
                else
                {
                    List<string> parts = new List<string>();
                    parts.Add(company ?? "No publisher listed");
                    if (starter != null) parts.Add("started by " + starter);
                    else if (company == null && path != null) parts.Add("in " + ShortFolder(path));
                    if (!string.Equals(id.Name, Bare(a.Exe), StringComparison.OrdinalIgnoreCase)) parts.Add(a.Exe);
                    id.About = string.Join(" · ", parts.ToArray());
                }
            }

            StringBuilder d = new StringBuilder();
            d.AppendLine(id.Name).AppendLine(Wrap(id.About, 70)).AppendLine();
            if (a.Services != null && a.Services.Count > 1)
            {
                d.AppendLine("Services inside:");
                foreach (ServiceInfo s in a.Services) d.AppendLine("  " + s.Title);
            }
            if (app != null) d.AppendLine("Installed app: " + app);
            if (a.Script != null) d.AppendLine("Running: " + a.Script);
            d.AppendLine("File: " + a.Exe);
            d.AppendLine("Publisher: " + (company ?? "not listed"));
            if (starter != null) d.AppendLine("Started by: " + starter);
            if (path != null) d.AppendLine("Location: " + System.IO.Path.GetDirectoryName(path));
            id.Details = d.ToString().TrimEnd();
            return id;
        }

        /// Puts the app in front of a part that does not name it, for example "Adobe Creative Cloud: Helper".
        static string NameOf(AppUsage a, string app, string description)
        {
            if (app != null && a.Runtime != null && Scripts.IsRuntimeApp(app)) app = null;
            if (a.Script != null) return (app ?? a.Runtime) + ": " + a.Script;
            string own = description ?? Bare(a.Exe);
            return app == null || HasWords(own, app) || HasWords(app, own) ? own : app + ": " + own;
        }

        static bool HasWords(string text, string words)
        {
            return Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(words) + @"(?!\w)", RegexOptions.IgnoreCase);
        }

        /// Rows that still have the same name get their folder in front of the explanation.
        public static void TellApart(List<AppUsage> apps)
        {
            Dictionary<string, int> count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (AppUsage a in apps) { int n; count.TryGetValue(a.Name, out n); count[a.Name] = n + 1; }
            foreach (AppUsage a in apps)
                if (count[a.Name] > 1 && a.Path != null && !a.About.Contains(ShortFolder(a.Path))) a.About = "In " + ShortFolder(a.Path) + " · " + a.About;
        }

        static string Bare(string exe) { return exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe.Substring(0, exe.Length - 4) : exe; }

        static string ShortFolder(string path)
        {
            string[] parts = path.Split('\\');
            return parts.Length < 3 ? path : parts.Length == 3 ? parts[0] + "\\" + parts[1] : "…\\" + parts[parts.Length - 3] + "\\" + parts[parts.Length - 2];
        }

        static string Wrap(string text, int width)
        {
            StringBuilder sb = new StringBuilder(); int col = 0;
            foreach (string w in text.Split(' '))
            {
                if (col > 0 && col + w.Length > width) { sb.AppendLine(); col = 0; }
                else if (col > 0) { sb.Append(' '); col++; }
                sb.Append(w); col += w.Length;
            }
            return sb.ToString();
        }

        static string PathOf(int pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h != IntPtr.Zero)
            {
                try
                {
                    StringBuilder sb = new StringBuilder(1024); int n = sb.Capacity;
                    if (Native.QueryFullProcessImageName(h, 0, sb, ref n)) return sb.ToString();
                }
                finally { Native.CloseHandle(h); }
            }
            return SystemPathOf(pid);
        }

        /// Works without a handle, so it also covers services and elevated apps.
        static string SystemPathOf(int pid)
        {
            const int Bytes = 2048;
            IntPtr text = Marshal.AllocHGlobal(Bytes), info = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt64(info, 0, pid);
                Marshal.WriteInt64(info, 8, 0);
                Marshal.WriteInt16(info, 10, Bytes);
                Marshal.WriteIntPtr(info, 16, text);
                int needed;
                if (Native.NtQuerySystemInformation(88, info, 24, out needed) != 0) return null;
                int len = (ushort)Marshal.ReadInt16(info, 8);
                string device = len > 0 ? Marshal.PtrToStringUni(text, len / 2) : "";       // \Device\HarddiskVolume3\...
                foreach (string drive in Environment.GetLogicalDrives())
                {
                    StringBuilder target = new StringBuilder(512);
                    string letter = drive.TrimEnd('\\');
                    if (Native.QueryDosDeviceW(letter, target, target.Capacity) == 0) continue;
                    if (device.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)) return letter + device.Substring(target.Length);
                }
                return null;
            }
            finally { Marshal.FreeHGlobal(text); Marshal.FreeHGlobal(info); }
        }

        static void ReadVersion(string path, out string description, out string company)
        {
            description = company = null;
            if (path == null) return;
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                description = Clean(v.FileDescription) ?? Clean(v.ProductName);
                company = Clean(v.CompanyName);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Clean(string s) { s = s == null ? "" : s.Trim(); return s.Length < 2 ? null : s; }
    }

    static class ServiceReader
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManagerW(string machine, string db, int access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenServiceW(IntPtr scm, string name, int access);
        [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool EnumServicesStatusExW(IntPtr scm, int level, int type, int state, IntPtr buf, int size, out int needed, out int count, ref int resume, string group);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryServiceConfig2W(IntPtr service, int level, IntPtr buf, int size, out int needed);

        // Per-user services carry a random suffix, for example "Clipboard User Service_5a3f1".
        static readonly Regex Suffix = new Regex("_[0-9a-f]{4,8}$", RegexOptions.Compiled);

        public static Dictionary<int, List<ServiceInfo>> Running()
        {
            Dictionary<int, List<ServiceInfo>> map = new Dictionary<int, List<ServiceInfo>>();
            IntPtr scm = OpenSCManagerW(null, null, 0x5);       // connect + enumerate
            if (scm == IntPtr.Zero) return map;
            const int Size = 256 * 1024;
            IntPtr buf = Marshal.AllocHGlobal(Size);
            try
            {
                int resume = 0;
                for (int round = 0; round < 20; round++)
                {
                    int needed, count;
                    bool done = EnumServicesStatusExW(scm, 0, 0x30, 1, buf, Size, out needed, out count, ref resume, null);
                    if (!done && Marshal.GetLastWin32Error() != 234) break;
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr p = IntPtr.Add(buf, i * 56);
                        int pid = Marshal.ReadInt32(p, 44);
                        if (pid == 0) continue;
                        ServiceInfo s = new ServiceInfo { Id = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) };
                        s.Title = Suffix.Replace(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 8)) ?? s.Id, "");
                        List<ServiceInfo> list;
                        if (!map.TryGetValue(pid, out list)) map[pid] = list = new List<ServiceInfo>();
                        list.Add(s);
                    }
                    if (done) break;
                }
            }
            finally { Marshal.FreeHGlobal(buf); CloseServiceHandle(scm); }
            return map;
        }

        /// The description shown in the Windows Services console, in the Windows display language.
        public static string Description(string id)
        {
            IntPtr scm = OpenSCManagerW(null, null, 1);
            if (scm == IntPtr.Zero) return null;
            IntPtr svc = OpenServiceW(scm, id, 1), buf = Marshal.AllocHGlobal(8192);
            try
            {
                int needed;
                if (svc == IntPtr.Zero || !QueryServiceConfig2W(svc, 1, buf, 8192, out needed)) return null;
                IntPtr p = Marshal.ReadIntPtr(buf);
                string s = p == IntPtr.Zero ? null : Marshal.PtrToStringUni(p);
                return string.IsNullOrWhiteSpace(s) || s[0] == '@' || s[0] == '$' ? null : Regex.Replace(s.Trim(), @"\s+", " ");
            }
            finally { Marshal.FreeHGlobal(buf); if (svc != IntPtr.Zero) CloseServiceHandle(svc); CloseServiceHandle(scm); }
        }
    }

    /// Plain explanations for Windows processes whose own names say little.
    static class Known
    {
        static readonly Dictionary<string, string[]> Map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        static void Add(string exe, string title, string text) { Map[exe] = new[] { title, text }; }

        static Known()
        {
            Add("System", "Windows kernel", "Core of Windows, including drivers and disk access");
            Add("Registry", "Windows registry", "Keeps Windows and app settings in memory");
            Add("Memory Compression", "Memory compression", "Squeezes idle memory so more apps fit in RAM");
            Add("Secure System", "Secure system", "Isolated memory that protects Windows security data");
            Add("svchost.exe", "Windows service host", "Runs Windows background services");
            Add("dwm.exe", "Window display", "Draws every window, animation and effect on screen");
            Add("explorer.exe", "Windows Explorer", "Desktop, taskbar and File Explorer");
            Add("csrss.exe", "Windows session manager", "Essential part of every Windows session");
            Add("wininit.exe", "Windows startup", "Starts the core Windows services");
            Add("winlogon.exe", "Windows sign-in", "Handles sign-in, lock and sign-out");
            Add("services.exe", "Service manager", "Starts and stops Windows services");
            Add("lsass.exe", "Windows security", "Checks passwords and sign-ins");
            Add("fontdrvhost.exe", "Font renderer", "Draws fonts for apps");
            Add("sihost.exe", "Windows shell host", "Runs parts of the desktop, such as notifications");
            Add("taskhostw.exe", "Scheduled task host", "Runs Windows tasks that are built as libraries");
            Add("taskmgr.exe", "Task Manager", "Windows Task Manager");
            Add("ctfmon.exe", "Keyboard and language input", "Handles typing, language switching and handwriting");
            Add("TextInputHost.exe", "Touch keyboard and emoji", "Emoji panel, clipboard history and touch keyboard");
            Add("RuntimeBroker.exe", "App permissions", "Checks what Store apps are allowed to access");
            Add("dllhost.exe", "Windows component host", "Runs helper parts of other apps, such as thumbnails");
            Add("conhost.exe", "Console window", "Window behind command line programs");
            Add("audiodg.exe", "Windows audio", "Sound processing and audio effects");
            Add("spoolsv.exe", "Printing", "Sends documents to printers");
            Add("WmiPrvSE.exe", "System information provider", "Answers other programs that ask about this PC");
            Add("WUDFHost.exe", "Device driver host", "Runs drivers for USB and other devices");
            Add("SearchIndexer.exe", "Windows Search indexing", "Reads your files so that search is fast");
            Add("SearchProtocolHost.exe", "Windows Search indexing", "Reads your files so that search is fast");
            Add("SearchFilterHost.exe", "Windows Search indexing", "Reads your files so that search is fast");
            Add("SearchHost.exe", "Windows Search", "Search box and results in the Start menu");
            Add("StartMenuExperienceHost.exe", "Start menu", "Shows the Windows Start menu");
            Add("ShellExperienceHost.exe", "Windows desktop panels", "Calendar, notifications and quick settings");
            Add("ShellHost.exe", "Windows desktop panels", "Quick settings and other desktop panels");
            Add("Widgets.exe", "Windows Widgets", "News and weather board on the taskbar");
            Add("backgroundTaskHost.exe", "Store app background work", "Lets Store apps update in the background");
            Add("MsMpEng.exe", "Windows Defender antivirus", "Scans files for viruses; busy during a scan");
            Add("NisSrv.exe", "Windows Defender network check", "Checks network traffic for attacks");
            Add("MpDefenderCoreService.exe", "Windows Defender core", "Keeps Windows Defender running");
            Add("SecurityHealthService.exe", "Windows Security", "Reports the state of Windows protection");
            Add("TiWorker.exe", "Windows Update installer", "Installing or cleaning up updates; stops by itself");
            Add("TrustedInstaller.exe", "Windows Update installer", "Installing or cleaning up updates; stops by itself");
            Add("MoUsoCoreWorker.exe", "Windows Update", "Looks for and prepares updates");
            Add("CompatTelRunner.exe", "Windows compatibility check", "Collects diagnostic data for Microsoft");
            Add("mscorsvw.exe", ".NET optimizer", "Speeds up .NET apps after an update; stops by itself");
            Add("vmmem", "Virtual machine", "Memory and CPU of WSL, Docker or a virtual machine");
            Add("vmmemWSL", "Linux on Windows (WSL)", "Memory and CPU used by WSL or Docker");
            Add("vmwp.exe", "Virtual machine", "Runs a Hyper-V virtual machine");
        }

        public static string Title(string exe) { string[] v; return Map.TryGetValue(exe, out v) ? v[0] : null; }
        public static string Text(string exe) { string[] v; return Map.TryGetValue(exe, out v) ? v[1] : null; }

        /// A file that only borrows a Windows name from another folder must not get the friendly text.
        public static bool InSystemPlace(string path)
        {
            if (path == null) return true;      // kernel processes have no readable path
            foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles })
            {
                string root = Environment.GetFolderPath(f);
                if (root.Length > 0 && path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return data.Length > 0 && path.StartsWith(data + @"\Microsoft\Windows Defender\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
