using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LoadBar
{
    /// Finds the installed app a file belongs to, by comparing its folder with the Windows list of installed apps.
    static class InstalledApps
    {
        const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        const string Packages = @"Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages\";

        // Folder without a trailing backslash; the name is null when different apps claim the same folder.
        static Dictionary<string, string> byFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHLoadIndirectString(string source, StringBuilder text, int size, IntPtr reserved);

        public static void Load()
        {
            Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> shared = SharedFolders();
            Read(RegistryHive.LocalMachine, RegistryView.Registry64, found, shared);
            Read(RegistryHive.LocalMachine, RegistryView.Registry32, found, shared);
            Read(RegistryHive.CurrentUser, RegistryView.Registry64, found, shared);
            byFolder = found;
        }

        static void Read(RegistryHive hive, RegistryView view, Dictionary<string, string> found, HashSet<string> shared)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey list = root.OpenSubKey(Uninstall))
                {
                    if (list == null) return;
                    foreach (string id in list.GetSubKeyNames())
                        using (RegistryKey k = list.OpenSubKey(id))
                        {
                            // Hidden parts and updates of other apps would only give misleading names.
                            if (k == null || Convert.ToString(k.GetValue("SystemComponent")) == "1" || k.GetValue("ParentKeyName") != null) continue;
                            string name = CleanName(k.GetValue("DisplayName") as string);
                            string folder = Folder(k.GetValue("InstallLocation") as string, false)
                                ?? Folder(k.GetValue("DisplayIcon") as string, true)
                                ?? Folder(k.GetValue("UninstallString") as string, true);
                            if (name != null && folder != null) Add(found, shared, folder, name);
                        }
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex); }       // one unreadable list must not hide the others
        }

        public static void Add(Dictionary<string, string> found, HashSet<string> shared, string folder, string name)
        {
            if (shared.Contains(folder) || Inside(folder, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return;
            string other;
            if (!found.TryGetValue(folder, out other)) found[folder] = name;
            else if (!string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) found[folder] = null;
        }

        static bool Inside(string folder, string root)
        {
            return root.Length > 0 && (folder + "\\").StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// Folders that hold many apps, so being inside one says nothing.
        static HashSet<string> SharedFolders()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Environment.SpecialFolder f in new[] {
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments })
            {
                string path = Environment.GetFolderPath(f);
                if (path.Length == 0) continue;
                set.Add(path);
                set.Add(path + @"\Programs");
                set.Add(path + @"\Microsoft");
            }
            set.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\Downloads");
            return set;
        }

        /// The folder in a registry value. Icon and uninstall values hold a file, sometimes quoted or with arguments.
        public static string Folder(string value, bool isFile)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string s = Environment.ExpandEnvironmentVariables(value.Trim());
            if (s[0] == '"')
            {
                int end = s.IndexOf('"', 1);
                s = end < 0 ? s.Substring(1) : s.Substring(1, end - 1);
            }
            else if (isFile)
            {
                Match m = Regex.Match(s, @"^.*?\.(exe|ico|dll)(?=$|[\s,])", RegexOptions.IgnoreCase);
                if (m.Success) s = m.Value;
            }
            s = s.Replace('/', '\\').Trim();
            if (!Regex.IsMatch(s, @"^[A-Za-z]:\\")) return null;
            try
            {
                s = Path.GetFullPath(s);
                if (isFile) s = Path.GetDirectoryName(s);
            }
            catch (Exception) { return null; }                  // not a usable path
            s = s == null ? "" : s.TrimEnd('\\');
            return s.Length > 3 ? s : null;                     // a whole drive is not an app folder
        }

        /// "Mozilla Firefox (x64 en-US)" and "Git version 2.44.0" without the parts that do not help to recognise them.
        public static string CleanName(string name)
        {
            if (name == null) return null;
            string s = Regex.Replace(name.Trim(), @"\s+", " ");
            s = Regex.Replace(s, @"\s+-\s+[a-z]{2,3}-[a-z]{2,4}$", "", RegexOptions.IgnoreCase);
            for (int i = 0; i < 3; i++)
            {
                s = Regex.Replace(s, @"\s*\([^()]*\)$", "");
                s = Regex.Replace(s, @"\s+-?\s*(version\s+|v)?\d+(\.\d+)+\S*$", "", RegexOptions.IgnoreCase);
            }
            return s.Length < 2 ? null : s;
        }

        /// Null when no installed app claims the folder of this file.
        public static string NameFor(string path)
        {
            if (path == null) return null;
            Match store = Regex.Match(path, @"\\WindowsApps\\([^\\]+)\\", RegexOptions.IgnoreCase);
            if (store.Success) return StoreName(store.Groups[1].Value);
            string name;
            for (int at = path.LastIndexOf('\\'); at > 2; at = path.LastIndexOf('\\', at - 1))
                if (byFolder.TryGetValue(path.Substring(0, at), out name)) return name;     // the closest folder wins
            return null;
        }

        /// Store apps are not in the classic list. Their name is usually a reference to a text inside the package.
        public static string StoreName(string package)
        {
            try
            {
                using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(Packages + package))
                {
                    string s = k == null ? null : k.GetValue("DisplayName") as string;
                    if (string.IsNullOrEmpty(s)) return null;
                    if (s[0] == '@')
                    {
                        StringBuilder text = new StringBuilder(512);
                        if (SHLoadIndirectString(s, text, text.Capacity, IntPtr.Zero) != 0) return null;
                        s = text.ToString();
                    }
                    return s.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ? null : CleanName(s);
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex); return null; }
        }
    }

    /// Python, Node.js and Java run other people's programs, so their own name says little.
    /// A command line can hold passwords: only the name of the running file ever leaves this class,
    /// and when it is not certain which part that is, nothing does.
    static class Scripts
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string line, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int cls, IntPtr buf, int len, out int needed);

        // Options whose value is the next argument.
        static readonly HashSet<string> NodeValues = new HashSet<string> {
            "-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions", "--env-file", "--env-file-if-exists",
            "--title", "--icu-data-dir", "--openssl-config", "--input-type", "--max-old-space-size", "--stack-trace-limit" };
        static readonly HashSet<string> JavaValues = new HashSet<string> {
            "-cp", "-classpath", "--class-path", "-p", "--module-path", "--upgrade-module-path", "--add-modules", "--limit-modules",
            "--add-exports", "--add-opens", "--add-reads", "--patch-module", "--enable-native-access", "--source" };

        /// "Python", "Node.js" or "Java"; null for every other program.
        public static string Runtime(string exe)
        {
            string s = exe.ToLowerInvariant();
            if (Regex.IsMatch(s, @"^(pythonw?[\d.]*|pyw?)\.exe$")) return "Python";
            if (s == "node.exe") return "Node.js";
            return s == "java.exe" || s == "javaw.exe" ? "Java" : null;
        }

        /// Whether an installed app is the runtime itself instead of a program that brought its own copy.
        public static bool IsRuntimeApp(string app)
        {
            return Regex.IsMatch(app, @"python|conda|node\.?js|java|jdk|jre|corretto|zulu|semeru|graalvm", RegexOptions.IgnoreCase);
        }

        public static string Running(int pid, string runtime)
        {
            string line = CommandLine(pid);
            if (string.IsNullOrWhiteSpace(line)) return null;
            int count;
            IntPtr list = CommandLineToArgvW(line, out count);
            if (list == IntPtr.Zero) return null;
            try
            {
                string[] args = new string[Math.Max(0, count - 1)];
                for (int i = 0; i < args.Length; i++) args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, (i + 1) * IntPtr.Size));
                return Find(runtime, args);
            }
            finally { LocalFree(list); }
        }

        /// Unlike reading the memory of the other process, this needs only limited access (Windows 8.1 and later).
        static string CommandLine(int pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;                  // elevated apps and services
            IntPtr buf = IntPtr.Zero;
            try
            {
                int needed;
                NtQueryInformationProcess(h, 60, IntPtr.Zero, 0, out needed);
                if (needed <= 16 || needed > 1 << 17) return null;
                buf = Marshal.AllocHGlobal(needed);
                if (NtQueryInformationProcess(h, 60, buf, needed, out needed) != 0) return null;
                int len = (ushort)Marshal.ReadInt16(buf);
                IntPtr text = Marshal.ReadIntPtr(buf, 8);
                return len == 0 || text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, len / 2);
            }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); Native.CloseHandle(h); }
        }

        /// The arguments exclude the program itself.
        public static string Find(string runtime, string[] args)
        {
            return runtime == "Python" ? Python(args) : runtime == "Node.js" ? Node(args) : Java(args);
        }

        static string Python(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Length == 0 || a == "-") return null;
                if (a[0] != '-') return FileName(a);
                if (Regex.IsMatch(a, @"^-(\d|V:)")) continue;                       // py.exe version choice, such as -3.12
                if (a.StartsWith("--", StringComparison.Ordinal))
                {
                    if (a == "--check-hash-based-pycs") i++;
                    else return null;
                    continue;
                }
                for (int c = 1; c < a.Length; c++)                                  // short options can be joined, such as -um
                {
                    if (a[c] == 'c') return null;                                   // code on the command line
                    bool last = c == a.Length - 1;
                    if (a[c] == 'm') return Plain(last ? Next(args, i) : a.Substring(c + 1));
                    if (a[c] == 'W' || a[c] == 'X') { if (last) i++; break; }
                }
            }
            return null;
        }

        static string Node(string[] args)
        {
            bool unsure = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Length == 0 || a == "-") return null;
                if (a == "--") return FileName(Next(args, i));
                if (a[0] != '-')
                {
                    // After an unknown option this could be its value, so it has to look like a script.
                    return unsure && !Regex.IsMatch(a, @"\.[cm]?[jt]sx?$", RegexOptions.IgnoreCase) ? null : FileName(a);
                }
                if (Regex.IsMatch(a, @"^(-[ep]+|--eval|--print)(=|$)")) return null;    // code on the command line
                if (NodeValues.Contains(a)) i++;
                else if (a.IndexOf('=') < 0) unsure = true;
            }
            return null;
        }

        static string Java(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Length == 0 || a[0] == '@') return null;                      // more arguments in a file
                if (a == "-jar") return FileName(Next(args, i));
                if (a == "-m" || a == "--module") return Plain(Next(args, i));
                if (a.StartsWith("--module=", StringComparison.Ordinal)) return Plain(a.Substring(9));
                if (a[0] != '-') return a.EndsWith(".java", StringComparison.OrdinalIgnoreCase) ? FileName(a) : Plain(a);
                if (JavaValues.Contains(a)) i++;
                else if (a.StartsWith("--", StringComparison.Ordinal) && a.IndexOf('=') < 0 && a != "--enable-preview") return null;
            }
            return null;
        }

        static string Next(string[] args, int i) { return i + 1 < args.Length ? args[i + 1] : null; }

        /// A module or class name, such as "http.server" or "net.example.Main".
        static string Plain(string s) { return s != null && s.Length <= 100 && Regex.IsMatch(s, @"^[\w.$/-]+$") ? s : null; }

        static string FileName(string s)
        {
            if (s == null) return null;
            s = s.TrimEnd('\\', '/');
            s = s.Substring(s.LastIndexOfAny(new[] { '\\', '/' }) + 1).Trim();
            return s.Length == 0 || s.Length > 100 || s.Trim('.').Length == 0 || Regex.IsMatch(s, "[\\x00-\\x1f:*?\"<>|]") ? null : s;
        }
    }
}
