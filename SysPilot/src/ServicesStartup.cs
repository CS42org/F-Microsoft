using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace SysPilot
{
    public static class AppData
    {
        public static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SysPilot");
                Directory.CreateDirectory(d);
                return d;
            }
        }
    }

    public static class ServicesManager
    {
        const string SvcKey = @"SYSTEM\CurrentControlSet\Services\";

        public static List<ServiceItem> Load()
        {
            var list = new List<ServiceItem>();
            using (var s = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name, DisplayName, Description, State, StartMode, PathName, ProcessId FROM Win32_Service"))
            using (var results = s.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        var it = new ServiceItem();
                        it.Name = (string)mo["Name"];
                        it.DisplayName = (string)mo["DisplayName"] ?? it.Name;
                        string desc = Fmt.Clean((string)mo["Description"]);
                        if (desc != null && !desc.StartsWith("@")) { it.Description = desc; it.HasOwnDescription = true; }
                        it.Status = (string)mo["State"] ?? "";
                        it.StartMode = MapMode((string)mo["StartMode"], IsDelayed(it.Name));
                        try { it.Pid = Convert.ToInt32(mo["ProcessId"]); } catch { }
                        it.ImageCommand = (string)mo["PathName"];
                        list.Add(it);
                    }
                }
            }
            foreach (var it in list)
            {
                string exe = PathUtil.ExtractExe(it.ImageCommand);
                string bin = exe;
                string fn = "";
                try { fn = Path.GetFileName(exe ?? "") ?? ""; } catch { }
                if (fn.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string dll = GetServiceDll(it.Name);
                    if (dll != null) bin = dll;
                }
                it.ApplyMeta(MetaCache.Get(bin, false));
                KnownDb.ApplyServiceAdvice(it);
            }
            list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static string GetServiceDll(string name)
        {
            foreach (var n in new[] { name, TemplateName(name) })
            {
                if (n == null) continue;
                foreach (var sub in new[] { SvcKey + n + "\\Parameters", SvcKey + n })
                {
                    try
                    {
                        using (var k = Registry.LocalMachine.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            var v = k.GetValue("ServiceDll") as string;
                            if (!string.IsNullOrEmpty(v)) return Environment.ExpandEnvironmentVariables(v);
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        static string TemplateName(string name)
        {
            int us = name.LastIndexOf('_');
            return us > 0 ? name.Substring(0, us) : null;
        }

        static bool IsDelayed(string name)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(SvcKey + name))
                {
                    if (k == null) return false;
                    object v = k.GetValue("DelayedAutostart");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        static string MapMode(string wmiMode, bool delayed)
        {
            switch (wmiMode)
            {
                case "Auto": return delayed ? "Automatic (delayed)" : "Automatic";
                case "Manual": return "Manual";
                case "Disabled": return "Disabled";
                default: return "Boot / System";
            }
        }

        static string CurrentScMode(string name)
        {
            using (var k = Registry.LocalMachine.OpenSubKey(SvcKey + name))
            {
                if (k == null) return null;
                object st = k.GetValue("Start");
                if (!(st is int)) return null;
                switch ((int)st)
                {
                    case 2: return IsDelayed(name) ? "delayed-auto" : "auto";
                    case 3: return "demand";
                    case 4: return "disabled";
                }
                return null;
            }
        }

        public static void RefreshItem(ServiceItem it)
        {
            using (var sc = new ServiceController(it.Name))
            {
                sc.Refresh();
                it.Status = StatusText(sc.Status);
                string m;
                switch (sc.StartType)
                {
                    case ServiceStartMode.Automatic: m = IsDelayed(it.Name) ? "Automatic (delayed)" : "Automatic"; break;
                    case ServiceStartMode.Manual: m = "Manual"; break;
                    case ServiceStartMode.Disabled: m = "Disabled"; break;
                    default: m = "Boot / System"; break;
                }
                it.StartMode = m;
            }
        }

        static string StatusText(ServiceControllerStatus s)
        {
            switch (s)
            {
                case ServiceControllerStatus.Running: return "Running";
                case ServiceControllerStatus.Stopped: return "Stopped";
                case ServiceControllerStatus.Paused: return "Paused";
                case ServiceControllerStatus.StartPending: return "Starting";
                case ServiceControllerStatus.StopPending: return "Stopping";
                default: return s.ToString();
            }
        }

        public static string[] RunningDependents(string name)
        {
            try
            {
                using (var sc = new ServiceController(name))
                    return sc.DependentServices.Where(d => d.Status != ServiceControllerStatus.Stopped).Select(d => d.DisplayName).ToArray();
            }
            catch { return new string[0]; }
        }

        public static void Start(string name)
        {
            using (var sc = new ServiceController(name))
            {
                if (sc.Status == ServiceControllerStatus.Running) return;
                if (sc.StartType == ServiceStartMode.Disabled)
                    throw new Exception("This service is Disabled. Set its startup type to Manual or Automatic first, then start it.");
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            }
        }

        public static void Stop(string name)
        {
            using (var sc = new ServiceController(name))
            {
                if (sc.Status == ServiceControllerStatus.Stopped) return;
                if (!sc.CanStop) throw new Exception("Windows doesn't allow this service to be stopped while it's running.");
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }

        // Restart: Windows stops every running dependent service first, so note them
        // and start them again afterwards (in the order found: closest dependents first).
        public static string[] Restart(string name)
        {
            var order = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>();
            queue.Enqueue(name);
            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                try
                {
                    using (var sc = new ServiceController(cur))
                        foreach (var d in sc.DependentServices)
                        {
                            if (d.Status != ServiceControllerStatus.Stopped && seen.Add(d.ServiceName))
                            {
                                order.Add(d.ServiceName);
                                queue.Enqueue(d.ServiceName);
                            }
                            d.Dispose();
                        }
                }
                catch { }
            }
            try { Stop(name); }
            catch
            {
                // Windows may already have stopped some dependents: don't leave them off.
                foreach (var d in order) { try { Start(d); } catch { } }
                throw;
            }
            Start(name);
            var failed = new List<string>();
            foreach (var d in order)
            {
                try { Start(d); }
                catch { failed.Add(d); }
            }
            return failed.ToArray();
        }

        // ---- startup type with backup ----
        static string BackupFile { get { return Path.Combine(AppData.Dir, "service-backup.txt"); } }

        public static Dictionary<string, string> LoadBackup()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(BackupFile))
                    foreach (var line in File.ReadAllLines(BackupFile))
                    {
                        var p = line.Split('\t');
                        if (p.Length == 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            return d;
        }

        static void SaveBackup(Dictionary<string, string> d)
        {
            if (d.Count == 0) { try { File.Delete(BackupFile); } catch { } return; }
            File.WriteAllLines(BackupFile, d.Select(kv => kv.Key + "\t" + kv.Value).ToArray());
        }

        /// <param name="mode">auto | delayed-auto | demand | disabled</param>
        public static void SetStartMode(string name, string mode, bool backup)
        {
            if (backup)
            {
                var d = LoadBackup();
                if (!d.ContainsKey(name))
                {
                    string cur = CurrentScMode(name);
                    if (cur != null && cur != mode) { d[name] = cur; SaveBackup(d); }
                }
            }
            RunSc("config \"" + name + "\" start= " + mode);
        }

        static readonly string[] ScModes = { "auto", "delayed-auto", "demand", "disabled" };

        // The backup is a plain text file and SysPilot runs as administrator, so only
        // well-formed lines about services that exist are ever passed on to Windows.
        static bool CanRestore(string name, string mode)
        {
            if (!ScModes.Contains(mode) || string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '"', '\\', '/' }) >= 0) return false;
            using (var k = Registry.LocalMachine.OpenSubKey(SvcKey + name)) return k != null;
        }

        public static string RestoreBackup(out int ok, out int failed)
        {
            ok = 0; failed = 0;
            var d = LoadBackup();
            var remaining = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var errors = new StringBuilder();
            foreach (var kv in d)
            {
                try
                {
                    if (!CanRestore(kv.Key, kv.Value)) continue; // the service was uninstalled: nothing left to restore
                    RunSc("config \"" + kv.Key + "\" start= " + kv.Value);
                    ok++;
                }
                catch (Exception ex) { failed++; remaining[kv.Key] = kv.Value; errors.AppendLine(kv.Key + ": " + ex.Message); }
            }
            SaveBackup(remaining);
            return errors.ToString();
        }

        static void RunSc(string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode == 5)
                    throw new Exception(SystemTools.IsAdmin()
                        ? "Windows protects this service and doesn't allow it to be changed, even by administrators."
                        : "Administrator rights are needed. Use 'Restart as administrator'.");
                if (p.ExitCode != 0) throw new Exception("Windows refused the change (code " + p.ExitCode + "). " + o.Trim());
            }
        }
    }

    public static class StartupManager
    {
        const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32Path = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        const string AppModel = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        const string AppRepo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        static RegistryKey Base(RegistryHive h) { return RegistryKey.OpenBaseKey(h, RegistryView.Registry64); }

        public static List<StartupItem> Load()
        {
            var list = new List<StartupItem>();
            Try(() => AddRun(list, RegistryHive.CurrentUser, RunPath, "Run", "Registry · Current user"));
            Try(() => AddRun(list, RegistryHive.LocalMachine, RunPath, "Run", "Registry · All users"));
            Try(() => AddRun(list, RegistryHive.LocalMachine, Run32Path, "Run32", "Registry · All users (32-bit)"));
            Try(() => AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "Startup folder · Current user"));
            Try(() => AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "Startup folder · All users"));
            Try(() => AddPackaged(list));
            foreach (var it in list)
            {
                if (it.Kind != StartupKind.Packaged || it.ExePath != null)
                    it.ApplyMeta(MetaCache.Get(it.ExePath, true));
                if (it.Kind == StartupKind.Packaged)
                {
                    bool ms = it.PackageFamily.EndsWith("_8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase);
                    if (it.Meta == null || !it.Meta.Exists)
                    {
                        it.Source = ms ? SourceKind.Microsoft : SourceKind.ThirdParty;
                        it.Publisher = ms ? "Microsoft Corporation" : "Microsoft Store app";
                        it.Signature = "Store apps are signed through the Microsoft Store";
                    }
                    if (string.IsNullOrEmpty(it.Description)) { it.Description = "Microsoft Store app that starts when you sign in"; }
                }
                it.Advice = KnownDb.StartupAdvice(it);
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static void Try(Action a) { try { a(); } catch { } }

        static void AddRun(List<StartupItem> list, RegistryHive hive, string path, string approved, string label)
        {
            using (var bk = Base(hive))
            using (var k = bk.OpenSubKey(path))
            {
                if (k == null) return;
                foreach (string vn in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(vn)) continue;
                    string cmd = k.GetValue(vn) as string;
                    if (cmd == null) continue;
                    var it = new StartupItem
                    {
                        Name = vn, ValueName = vn, Command = cmd, Kind = StartupKind.RegistryRun, Hive = hive,
                        RunKey = path, ApprovedKey = ApprovedBase + approved, LocationLabel = label
                    };
                    it.Enabled = ReadApproved(hive, it.ApprovedKey, vn);
                    it.ExePath = PathUtil.ExtractExe(cmd);
                    list.Add(it);
                }
            }
        }

        static bool ReadApproved(RegistryHive hive, string key, string name)
        {
            using (var bk = Base(hive))
            using (var k = bk.OpenSubKey(key))
            {
                if (k == null) return true;
                var b = k.GetValue(name) as byte[];
                if (b == null || b.Length == 0) return true;
                return (b[0] & 1) == 0;
            }
        }

        static void AddFolder(List<StartupItem> list, string dir, RegistryHive hive, string label)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
            {
                string fn = Path.GetFileName(f);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var it = new StartupItem
                {
                    Name = Path.GetFileNameWithoutExtension(f), ValueName = fn, ShortcutPath = f, Kind = StartupKind.Folder,
                    Hive = hive, ApprovedKey = ApprovedBase + "StartupFolder", LocationLabel = label
                };
                string target = f, args = "";
                if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var r = ResolveShortcut(f);
                    if (r != null && !string.IsNullOrEmpty(r[0])) { target = r[0]; args = r[1]; }
                }
                it.Command = (target + " " + args).Trim();
                it.ExePath = target;
                it.Enabled = ReadApproved(hive, it.ApprovedKey, fn);
                list.Add(it);
            }
        }

        static string[] ResolveShortcut(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                try
                {
                    object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                    try
                    {
                        string target = (string)sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
                        string args = (string)sc.GetType().InvokeMember("Arguments", BindingFlags.GetProperty, null, sc, null);
                        return new[] { target, args ?? "" };
                    }
                    finally { Marshal.ReleaseComObject(sc); }
                }
                finally { Marshal.ReleaseComObject(sh); }
            }
            catch { return null; }
        }

        static void AddPackaged(List<StartupItem> list)
        {
            using (var bk = Base(RegistryHive.CurrentUser))
            using (var root = bk.OpenSubKey(AppModel))
            {
                if (root == null) return;
                foreach (var pkg in root.GetSubKeyNames())
                {
                    using (var pk = root.OpenSubKey(pkg))
                    {
                        if (pk == null) continue;
                        foreach (var t in pk.GetSubKeyNames())
                        {
                            using (var tk = pk.OpenSubKey(t))
                            {
                                if (tk == null) continue;
                                object st = tk.GetValue("State");
                                if (!(st is int)) continue;
                                int s = (int)st;
                                var it = new StartupItem
                                {
                                    Kind = StartupKind.Packaged, Hive = RegistryHive.CurrentUser,
                                    StateKey = AppModel + "\\" + pkg + "\\" + t, Name = PrettyPackage(pkg),
                                    ValueName = t, LocationLabel = "Microsoft Store app", Command = pkg + "  (task: " + t + ")",
                                    PackageFamily = pkg, PolicyState = s
                                };
                                it.Enabled = s == 2 || s == 4;
                                Try(() => FillPackageInfo(it, pkg, t));
                                list.Add(it);
                            }
                        }
                    }
                }
            }
        }

        static string PrettyPackage(string family)
        {
            string n = family;
            int us = n.IndexOf('_');
            if (us > 0) n = n.Substring(0, us);
            int dot = n.LastIndexOf('.');
            if (dot > 0 && dot < n.Length - 1) n = n.Substring(dot + 1);
            return n;
        }

        static void FillPackageInfo(StartupItem it, string family, string taskId)
        {
            int us = family.IndexOf('_');
            if (us <= 0) return;
            string name = family.Substring(0, us), pub = family.Substring(us + 1);
            using (var bk = Base(RegistryHive.CurrentUser))
            using (var repo = bk.OpenSubKey(AppRepo))
            {
                if (repo == null) return;
                foreach (var full in repo.GetSubKeyNames())
                {
                    if (!full.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase) || !full.EndsWith("_" + pub, StringComparison.OrdinalIgnoreCase)) continue;
                    using (var pk = repo.OpenSubKey(full))
                    {
                        if (pk == null) continue;
                        string root = pk.GetValue("PackageRootFolder") as string;
                        string disp = pk.GetValue("DisplayName") as string;
                        if (!string.IsNullOrEmpty(disp) && !disp.StartsWith("@") && !disp.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) it.Name = disp;
                        if (string.IsNullOrEmpty(root)) continue;
                        string manifest = Path.Combine(root, "AppxManifest.xml");
                        if (!File.Exists(manifest)) continue;
                        var doc = new XmlDocument();
                        doc.Load(manifest);
                        foreach (XmlElement task in doc.SelectNodes("//*[local-name()='StartupTask']"))
                        {
                            if (!string.Equals(task.GetAttribute("TaskId"), taskId, StringComparison.OrdinalIgnoreCase)) continue;
                            string td = task.GetAttribute("DisplayName");
                            if (!string.IsNullOrEmpty(td) && !td.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) it.Name = td;
                            XmlNode n = task;
                            while (n != null && n.LocalName != "Application") n = n.ParentNode;
                            var app = n as XmlElement;
                            string exe = app != null ? app.GetAttribute("Executable") : task.GetAttribute("Executable");
                            if (!string.IsNullOrEmpty(exe)) { it.ExePath = Path.Combine(root, exe); it.Command = it.ExePath; }
                        }
                        return;
                    }
                }
            }
        }

        public static void SetEnabled(StartupItem it, bool enable)
        {
            if (it.Kind == StartupKind.Packaged)
            {
                if (it.PolicyState == 3 || it.PolicyState == 4)
                    throw new Exception("This startup task is controlled by a policy set by your organisation and can't be changed here.");
                using (var bk = Base(RegistryHive.CurrentUser))
                using (var k = bk.OpenSubKey(it.StateKey, true))
                {
                    if (k == null) throw new Exception("The startup entry no longer exists.");
                    k.SetValue("State", enable ? 2 : 1, RegistryValueKind.DWord);
                }
                it.PolicyState = enable ? 2 : 1;
            }
            else
            {
                using (var bk = Base(it.Hive))
                using (var k = bk.CreateSubKey(it.ApprovedKey))
                {
                    byte[] data = new byte[12];
                    data[0] = (byte)(enable ? 2 : 3);
                    if (!enable) Array.Copy(BitConverter.GetBytes(DateTime.Now.ToFileTime()), 0, data, 4, 8);
                    k.SetValue(it.ValueName, data, RegistryValueKind.Binary);
                }
            }
            it.Enabled = enable;
        }

        /// <summary>Removes the entry, keeping a backup (.reg file or the moved shortcut).</summary>
        public static string Remove(StartupItem it)
        {
            string dir = Path.Combine(AppData.Dir, "RemovedStartup");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            if (it.Kind == StartupKind.Folder)
            {
                string dest = Path.Combine(dir, stamp + " " + Path.GetFileName(it.ShortcutPath));
                File.Move(it.ShortcutPath, dest);
                return dest;
            }
            if (it.Kind == StartupKind.RegistryRun)
            {
                using (var bk = Base(it.Hive))
                using (var k = bk.OpenSubKey(it.RunKey, true))
                {
                    if (k == null) throw new Exception("The startup entry no longer exists.");
                    string raw = k.GetValue(it.ValueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
                    string hiveName = it.Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
                    string reg = RegBackup(hiveName + "\\" + it.RunKey, it.ValueName, raw, k.GetValueKind(it.ValueName));
                    string safe = string.Join("_", it.ValueName.Split(Path.GetInvalidFileNameChars()));
                    string file = Path.Combine(dir, stamp + " " + safe + ".reg");
                    File.WriteAllText(file, reg, Encoding.Unicode);
                    k.DeleteValue(it.ValueName, false);
                    return file;
                }
            }
            throw new Exception("Store app startup tasks can be disabled but not removed.");
        }

        // Text of a .reg file that puts the entry back exactly as it was. Entries containing
        // variables such as %ProgramFiles% have their own type, which .reg files store as hex(2).
        public static string RegBackup(string key, string name, string raw, RegistryValueKind kind)
        {
            string value = kind == RegistryValueKind.ExpandString
                ? "hex(2):" + string.Join(",", Encoding.Unicode.GetBytes(raw + "\0").Select(b => b.ToString("x2")).ToArray())
                : "\"" + Esc(raw) + "\"";
            return "Windows Registry Editor Version 5.00\r\n\r\n[" + key + "]\r\n\"" + Esc(name) + "\"=" + value + "\r\n";
        }

        static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
    }
}
