using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;
using Microsoft.Win32;

namespace SysPilot
{
    // ===================== Shortcut (.lnk) files =====================
    static class ShellLink
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, int flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr hwnd, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        public static bool Read(string lnk, out string target, out string args)
        {
            target = null; args = null;
            object o = null;
            try
            {
                o = new CShellLink();
                ((IPersistFile)o).Load(lnk, 0);
                var l = (IShellLinkW)o;
                var sb = new StringBuilder(1024);
                l.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                target = sb.ToString();
                var ab = new StringBuilder(2048);
                l.GetArguments(ab, ab.Capacity);
                args = ab.ToString();
                return !string.IsNullOrEmpty(target);
            }
            catch { return false; }
            finally { if (o != null) Marshal.ReleaseComObject(o); }
        }

        public static void Write(string lnk, string target, string args)
        {
            object o = new CShellLink();
            try
            {
                var l = (IShellLinkW)o;
                l.SetPath(target);
                if (!string.IsNullOrEmpty(args)) l.SetArguments(args);
                try { l.SetWorkingDirectory(Path.GetDirectoryName(target)); } catch { }
                ((IPersistFile)o).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(o); }
        }
    }

    // ===================== Start apps with normal (not admin) rights =====================
    // SysPilot usually runs as administrator. Browsers and other everyday apps must not:
    // they are handed to Explorer, which starts them with the user's normal rights.
    public static class UserLauncher
    {
        static string Dir
        {
            get
            {
                string d = Path.Combine(AppData.Dir, "launch");
                Directory.CreateDirectory(d);
                foreach (var f in Directory.GetFiles(d))
                {
                    try { if (File.GetCreationTime(f) < DateTime.Now.AddMinutes(-2)) File.Delete(f); } catch { }
                }
                return d;
            }
        }

        static void ViaExplorer(string file)
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, "\"" + file + "\"") { UseShellExecute = false });
        }

        public static void Start(string exe, string args)
        {
            if (!SystemTools.IsAdmin())
            {
                Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = true });
                return;
            }
            string lnk = Path.Combine(Dir, "open-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".lnk");
            ShellLink.Write(lnk, exe, args);
            ViaExplorer(lnk);
        }

        public static void OpenUrl(string url)
        {
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Only web addresses can be opened.");
            if (!SystemTools.IsAdmin()) { Process.Start(url); return; }
            string f = Path.Combine(Dir, "open-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".url");
            File.WriteAllText(f, "[InternetShortcut]\r\nURL=" + url.Replace("\r", "").Replace("\n", "") + "\r\n");
            ViaExplorer(f);
        }
    }

    // ===================== Apps that can be blocked from the internet =====================
    public class AppEntry : ItemBase
    {
        public AppEntry()
        {
            PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "Blocked") { Raise("StateText"); Raise("StateBg"); Raise("StateFg"); }
            };
        }

        public string Name { get; set; }
        public string Origin { get; set; }
        public string RefusedReason;
        bool _running;
        public bool Running { get { return _running; } set { if (Set(ref _running, value)) Raise("RunningText"); } }
        public string RunningText { get { return _running ? "Running now" : ""; } }
        public string StateText { get { return Blocked ? "Blocked" : "Allowed"; } }
        public Brush StateBg { get { return Blocked ? Palette.RedBg : Palette.GreenBg; } }
        public Brush StateFg { get { return Blocked ? Palette.RedFg : Palette.GreenFg; } }
    }

    public static class AppFinder
    {
        // Programs that are currently running (full paths).
        public static List<string> RunningPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Process[] procs;
            try { procs = Process.GetProcesses(); } catch { return new List<string>(); }
            foreach (var p in procs)
            {
                try
                {
                    if (p.Id > 4)
                    {
                        string path = Native.GetProcessPath(p.Id);
                        if (!string.IsNullOrEmpty(path)) set.Add(path);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set.ToList();
        }

        // Collects installed and running apps: Start menu shortcuts, installed programs,
        // registered app paths, running programs and apps that already have a block rule.
        public static List<AppEntry> Find(List<string> running, List<FwItem> rules)
        {
            var map = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

            Func<string, string, string, AppEntry> add = (raw, name, origin) =>
            {
                string path = Clean(raw);
                if (path == null) return null;
                AppEntry e;
                if (map.TryGetValue(path, out e)) return e;
                if (LooksLikeUninstaller(path, name)) return null;
                if (FirewallManager.BlockRefusal(path) != null && !FirewallManager.IsBlocked(path)) return null;
                e = new AppEntry { Name = name, Origin = origin, FilePath = path };
                map[path] = e;
                return e;
            };

            // 1. Start menu shortcuts (the names people know apps by)
            foreach (var root in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            })
            {
                foreach (var lnk in Files(root, "*.lnk", 0))
                {
                    string t, a;
                    if (!ShellLink.Read(lnk, out t, out a)) continue;
                    t = ResolveSquirrel(t, a);
                    add(t, Path.GetFileNameWithoutExtension(lnk), "Start menu");
                }
            }

            // 2. Installed programs (Settings > Apps)
            foreach (var reg in new[]
            {
                new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryKey, string>(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryKey, string>(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            })
            {
                try
                {
                    using (var k = reg.Key.OpenSubKey(reg.Value))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                        {
                            try
                            {
                                using (var s = k.OpenSubKey(sub))
                                {
                                    if (s == null) continue;
                                    var dn = s.GetValue("DisplayName") as string;
                                    var icon = s.GetValue("DisplayIcon") as string;
                                    if (string.IsNullOrEmpty(dn) || string.IsNullOrEmpty(icon)) continue;
                                    if (s.GetValue("SystemComponent") is int && (int)s.GetValue("SystemComponent") == 1) continue;
                                    add(icon, dn, "Installed apps");
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // 3. Registered app paths (Office, browsers, tools)
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                try
                {
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                        {
                            try
                            {
                                using (var s = k.OpenSubKey(sub))
                                    if (s != null) add(s.GetValue("") as string, null, "Installed apps");
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // 4. Running programs
            foreach (var p in running)
            {
                var e = add(p, null, "Running now");
                if (e != null) e.Running = true;
            }

            // 5. Apps that already have a SysPilot block rule (even if the file is gone)
            foreach (var r in rules)
            {
                if (string.IsNullOrEmpty(r.FilePath)) continue;
                var e = add(r.FilePath, r.Name, "Blocked by SysPilot");
                if (e == null && !map.ContainsKey(r.FilePath))
                    map[r.FilePath] = new AppEntry { Name = r.Name, Origin = "Blocked by SysPilot", FilePath = r.FilePath };
            }

            foreach (var kv in map)
            {
                var e = kv.Value;
                FileMeta m = null;
                try { m = MetaCache.Get(kv.Key, true); } catch { }
                e.ApplyMeta(m);
                e.FilePath = kv.Key;
                if (string.IsNullOrWhiteSpace(e.Name))
                    e.Name = m != null && !string.IsNullOrWhiteSpace(m.Description) ? m.Description.Trim() : Path.GetFileNameWithoutExtension(kv.Key);
                e.Blocked = FirewallManager.IsBlocked(kv.Key);
                e.RefusedReason = FirewallManager.BlockRefusal(kv.Key);
            }
            return map.Values.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string Clean(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                string p = Environment.ExpandEnvironmentVariables(raw.Trim()).Trim('"').Trim();
                int i = p.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                p = p.Substring(0, i + 4).Trim('"');
                if (!Path.IsPathRooted(p)) return null;
                p = Path.GetFullPath(p);
                return File.Exists(p) ? p : null;
            }
            catch { return null; }
        }

        static bool LooksLikeUninstaller(string path, string name)
        {
            string f = Path.GetFileName(path).ToLowerInvariant();
            if (f.StartsWith("unins") || f.Contains("uninstall") || f == "update.exe") return true;
            return name != null && name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Apps such as Discord or Slack start through "Update.exe --processStart App.exe".
        // The program that actually uses the internet is App.exe in the newest app-x.y.z folder.
        static string ResolveSquirrel(string target, string args)
        {
            try
            {
                if (target == null || !Path.GetFileName(target).Equals("Update.exe", StringComparison.OrdinalIgnoreCase)) return target;
                if (args == null) return target;
                int i = args.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase);
                if (i < 0) return target;
                string rest = args.Substring(i + 14).Trim();
                string exe = rest.StartsWith("\"") ? rest.Substring(1).Split('"')[0] : rest.Split(' ')[0];
                if (string.IsNullOrEmpty(exe)) return target;
                string dir = Path.GetDirectoryName(target);
                var best = Directory.GetDirectories(dir, "app-*")
                    .Select(d => new { d, v = ParseVersion(Path.GetFileName(d).Substring(4)) })
                    .OrderByDescending(x => x.v)
                    .Select(x => Path.Combine(x.d, exe))
                    .FirstOrDefault(File.Exists);
                if (best != null) return best;
                string direct = Path.Combine(dir, exe);
                return File.Exists(direct) ? direct : target;
            }
            catch { return target; }
        }

        static Version ParseVersion(string s)
        {
            Version v;
            return Version.TryParse(s, out v) ? v : new Version(0, 0);
        }

        static IEnumerable<string> Files(string dir, string pattern, int depth)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(dir) || depth > 6) return result;
            try
            {
                if (!Directory.Exists(dir)) return result;
                if ((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0 && depth > 0) return result;
                result.AddRange(Directory.GetFiles(dir, pattern));
                foreach (var sub in Directory.GetDirectories(dir)) result.AddRange(Files(sub, pattern, depth + 1));
            }
            catch { }
            return result;
        }
    }

    // ===================== Web browsers' own password managers =====================
    public class BrowserInfo
    {
        public string Name { get; set; }
        public string Exe { get; set; }
        public string Url { get; set; }
        public ImageSource Icon { get; set; }
    }

    public static class BrowserFinder
    {
        // name, exe file name, password page, likely install paths
        static readonly string[][] Known =
        {
            new[] { "Microsoft Edge", "msedge.exe", "edge://settings/passwords",
                    @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe" },
            new[] { "Google Chrome", "chrome.exe", "chrome://password-manager/passwords",
                    @"%ProgramFiles%\Google\Chrome\Application\chrome.exe", @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe", @"%LocalAppData%\Google\Chrome\Application\chrome.exe" },
            new[] { "Brave", "brave.exe", "brave://settings/passwords",
                    @"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe", @"%LocalAppData%\BraveSoftware\Brave-Browser\Application\brave.exe" },
            new[] { "Mozilla Firefox", "firefox.exe", "about:logins",
                    @"%ProgramFiles%\Mozilla Firefox\firefox.exe", @"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe", @"%LocalAppData%\Mozilla Firefox\firefox.exe" },
            new[] { "Opera", "opera.exe", "opera://settings/passwords",
                    @"%LocalAppData%\Programs\Opera\opera.exe", @"%ProgramFiles%\Opera\opera.exe" },
            new[] { "Opera GX", "", "opera://settings/passwords",
                    @"%LocalAppData%\Programs\Opera GX\opera.exe" },
            new[] { "Vivaldi", "vivaldi.exe", "vivaldi://settings/privacy",
                    @"%LocalAppData%\Vivaldi\Application\vivaldi.exe", @"%ProgramFiles%\Vivaldi\Application\vivaldi.exe" },
        };

        public static List<BrowserInfo> Find()
        {
            var list = new List<BrowserInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in Known)
            {
                string found = null;
                for (int i = 3; i < k.Length && found == null; i++)
                {
                    string p = Environment.ExpandEnvironmentVariables(k[i]);
                    if (PathUtil.SafeExists(p)) found = p;
                }
                if (found == null && k[1].Length > 0) found = AppPath(k[1]);
                if (found == null || !seen.Add(found)) continue;
                FileMeta m = null;
                try { m = MetaCache.Get(found, true); } catch { }
                list.Add(new BrowserInfo { Name = k[0], Exe = found, Url = k[2], Icon = m != null ? m.Icon : null });
            }
            return list;
        }

        static string AppPath(string exe)
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    {
                        var v = k == null ? null : k.GetValue("") as string;
                        if (v != null)
                        {
                            v = Environment.ExpandEnvironmentVariables(v.Trim().Trim('"'));
                            if (PathUtil.SafeExists(v)) return v;
                        }
                    }
                }
                catch { }
            }
            return null;
        }
    }
}
