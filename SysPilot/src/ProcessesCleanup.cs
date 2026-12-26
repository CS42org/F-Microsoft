using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;

namespace SysPilot
{
    public class ProcSample
    {
        public int Pid, ParentPid;
        public string Name;
        public long CpuTime, PrivateWs, Ws, CreateTime;
        public double CpuPercent;
        public string Path;
    }

    public class ProcRow
    {
        public string Key, Name, Exe, Description;
        public List<int> Pids = new List<int>();
        public double Cpu;
        public long Mem;
        public FileMeta Meta;
        public bool Critical;
    }

    /// <summary>Takes process snapshots via NtQuerySystemInformation (same data Task Manager uses).</summary>
    public class ProcessSampler
    {
        class Prev { public long Create, Cpu; }
        readonly Dictionary<int, Prev> prev = new Dictionary<int, Prev>();
        readonly Dictionary<int, KeyValuePair<long, string>> paths = new Dictionary<int, KeyValuePair<long, string>>();
        readonly Stopwatch sw = Stopwatch.StartNew();
        long lastTicks;
        readonly int cpus = Environment.ProcessorCount;
        public readonly int SelfPid = Process.GetCurrentProcess().Id;

        public List<ProcSample> Sample()
        {
            var list = Take();
            long now = sw.ElapsedTicks;
            double wall100ns = (now - lastTicks) * 1e7 / Stopwatch.Frequency;
            bool first = lastTicks == 0;
            lastTicks = now;
            var seen = new HashSet<int>();
            foreach (var s in list)
            {
                seen.Add(s.Pid);
                Prev p;
                if (!first && prev.TryGetValue(s.Pid, out p) && p.Create == s.CreateTime && wall100ns > 0)
                    s.CpuPercent = Math.Max(0, Math.Min(100, (s.CpuTime - p.Cpu) / (wall100ns * cpus) * 100.0));
                prev[s.Pid] = new Prev { Create = s.CreateTime, Cpu = s.CpuTime };

                KeyValuePair<long, string> pp;
                if (paths.TryGetValue(s.Pid, out pp) && pp.Key == s.CreateTime) s.Path = pp.Value;
                else
                {
                    s.Path = Native.GetProcessPath(s.Pid);
                    paths[s.Pid] = new KeyValuePair<long, string>(s.CreateTime, s.Path);
                }
            }
            foreach (var k in prev.Keys.Where(k => !seen.Contains(k)).ToList()) { prev.Remove(k); paths.Remove(k); }
            return list;
        }

        static List<ProcSample> Take()
        {
            int size = 1 << 20;
            IntPtr buf = IntPtr.Zero;
            try
            {
                while (true)
                {
                    buf = Marshal.AllocHGlobal(size);
                    int ret;
                    int st = Native.NtQuerySystemInformation(5, buf, size, out ret);
                    if (st == unchecked((int)0xC0000004))
                    {
                        Marshal.FreeHGlobal(buf); buf = IntPtr.Zero;
                        size = Math.Max(size * 2, ret + 65536);
                        if (size > 64 << 20) return new List<ProcSample>();
                        continue;
                    }
                    if (st != 0) return new List<ProcSample>();
                    break;
                }
                var list = new List<ProcSample>();
                long offset = 0;
                while (true)
                {
                    IntPtr p = new IntPtr(buf.ToInt64() + offset);
                    int next = Marshal.ReadInt32(p, 0);
                    var s = new ProcSample();
                    s.PrivateWs = Marshal.ReadInt64(p, 8);
                    s.CreateTime = Marshal.ReadInt64(p, 32);
                    s.CpuTime = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    int nameLen = Marshal.ReadInt16(p, 56) & 0xFFFF;
                    IntPtr namePtr = Marshal.ReadIntPtr(p, 64);
                    s.Name = namePtr == IntPtr.Zero ? null : Marshal.PtrToStringUni(namePtr, nameLen / 2);
                    s.Pid = (int)Marshal.ReadIntPtr(p, 80).ToInt64();
                    s.ParentPid = (int)Marshal.ReadIntPtr(p, 88).ToInt64();
                    s.Ws = Marshal.ReadInt64(p, 144);
                    if (s.Pid != 0 && s.Name != null) list.Add(s);
                    if (next == 0) break;
                    offset += next;
                }
                return list;
            }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        }

        public List<ProcRow> BuildRows(List<ProcSample> samples, bool grouped)
        {
            var rows = new Dictionary<string, ProcRow>(StringComparer.OrdinalIgnoreCase);
            // Group by program file, not only by name: different apps can share a file name,
            // and a fake "svchost.exe" must not hide inside the real group.
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in samples)
            {
                if (s.Path == null || KnownDb.IsImpostor(s.Name, s.Path)) continue;
                if (!known.ContainsKey(s.Name)) known[s.Name] = s.Path;
            }
            foreach (var s in samples)
            {
                string path = s.Path;
                if (path == null && grouped) known.TryGetValue(s.Name, out path); // Windows hides the path of some protected processes
                string key = grouped ? (path ?? s.Name).ToLowerInvariant() : s.Pid + ":" + s.CreateTime;
                ProcRow r;
                if (!rows.TryGetValue(key, out r))
                {
                    bool impostor = KnownDb.IsImpostor(s.Name, path);
                    r = new ProcRow { Key = key, Exe = s.Name };
                    r.Meta = path != null ? MetaCache.Get(path, true) : null;
                    r.Critical = (KnownDb.IsCritical(s.Name) && !impostor) || s.Pid == SelfPid;
                    r.Description = impostor
                        ? "This program uses the name of a Windows process but isn't stored in a Windows folder. If you don't recognise it, end it and run a virus scan."
                        : KnownDb.ProcessDescription(s.Name);
                    string friendly = r.Meta != null ? (r.Meta.Description ?? r.Meta.Product) : null;
                    r.Name = !string.IsNullOrEmpty(friendly) ? friendly : (s.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s.Name.Substring(0, s.Name.Length - 4) : s.Name);
                    rows[key] = r;
                }
                if (s.Pid == SelfPid) r.Critical = true;
                r.Pids.Add(s.Pid);
                r.Cpu += s.CpuPercent;
                r.Mem += s.PrivateWs > 0 ? s.PrivateWs : s.Ws;
            }
            return rows.Values.ToList();
        }
    }

    public static class SystemStats
    {
        static long lastIdle, lastKernel, lastUser;

        public static double CpuPercent()
        {
            long idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return 0;
            long di = idle - lastIdle, dk = kernel - lastKernel, du = user - lastUser;
            bool first = lastKernel == 0;
            lastIdle = idle; lastKernel = kernel; lastUser = user;
            long total = dk + du;
            if (first || total <= 0) return 0;
            return Math.Max(0, Math.Min(100, (1.0 - (double)di / total) * 100.0));
        }

        public static Native.MEMORYSTATUSEX Memory()
        {
            var m = new Native.MEMORYSTATUSEX();
            Native.GlobalMemoryStatusEx(m);
            return m;
        }

        public static string CpuName()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    return Fmt.Clean(k.GetValue("ProcessorNameString") as string) ?? "Processor";
            }
            catch { return "Processor"; }
        }

        public static string OsName()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = k.GetValue("ProductName") as string ?? "Windows";
                    string ver = k.GetValue("DisplayVersion") as string ?? "";
                    int build;
                    int.TryParse(k.GetValue("CurrentBuild") as string ?? "0", out build);
                    if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    return name + (ver.Length > 0 ? " " + ver : "") + " · build " + build;
                }
            }
            catch { return "Windows"; }
        }
    }

    public static class MemoryTools
    {
        static bool privTried;

        static void EnsurePriv()
        {
            if (privTried) return;
            privTried = true;
            Native.EnablePrivilege("SeProfileSingleProcessPrivilege");
            Native.EnablePrivilege("SeIncreaseQuotaPrivilege");
        }

        public static long StandbyBytes()
        {
            EnsurePriv();
            int size = 8 * 22;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                int ret;
                if (Native.NtQuerySystemInformation(80, buf, size, out ret) == 0)
                {
                    long pages = 0;
                    for (int i = 0; i < 8; i++) pages += Marshal.ReadInt64(buf, 40 + i * 8);
                    return pages * Environment.SystemPageSize;
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            Native.PERFORMANCE_INFORMATION pi;
            if (Native.GetPerformanceInfo(out pi, (uint)Marshal.SizeOf(typeof(Native.PERFORMANCE_INFORMATION))))
                return (long)pi.SystemCache.ToUInt64() * (long)pi.PageSize.ToUInt64();
            return 0;
        }

        static void Command(int cmd)
        {
            EnsurePriv();
            int c = cmd;
            int st = Native.NtSetSystemInformation(80, ref c, 4);
            if (st != 0)
                throw new Exception(SystemTools.IsAdmin() ? "Windows refused the request (status 0x" + st.ToString("X8") + ")." : "Administrator rights are needed for this.");
        }

        public static void PurgeStandby() { Command(4); }
        public static void EmptyWorkingSets() { Command(2); }
    }

    public static class SystemTools
    {
        static bool? admin;
        public static bool IsAdmin()
        {
            if (admin == null)
            {
                try { admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
                catch { admin = false; }
            }
            return admin.Value;
        }

        // Number of the newest restore point, or 0 if there are none.
        static uint NewestRestorePoint()
        {
            uint max = 0;
            using (var s = new ManagementObjectSearcher(@"\\.\root\default", "SELECT SequenceNumber FROM SystemRestore"))
            using (var results = s.Get())
                foreach (ManagementObject mo in results)
                    using (mo) max = Math.Max(max, Convert.ToUInt32(mo["SequenceNumber"]));
            return max;
        }

        /// <returns>False if Windows skipped it: it makes at most one every 24 hours and still reports success.</returns>
        public static bool CreateRestorePoint()
        {
            uint before;
            try { before = NewestRestorePoint(); } catch { before = uint.MaxValue; } // list not readable
            using (var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
            {
                var inParams = cls.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = "SysPilot - before changes";
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                var outParams = cls.InvokeMethod("CreateRestorePoint", inParams, null);
                uint rv = Convert.ToUInt32(outParams["ReturnValue"]);
                if (rv == 1058) throw new Exception("System Protection is turned off for your system drive. Turn it on in System Properties → System Protection, then try again.");
                if (rv != 0) throw new Exception("Windows couldn't create the restore point (code " + rv + ").");
            }
            if (before == uint.MaxValue)
                throw new Exception("Windows accepted the request, but SysPilot couldn't confirm that the restore point exists. Check it in System Properties → System Protection → System Restore.");
            for (int i = 0; i < 5; i++)
            {
                if (NewestRestorePoint() > before) return true;
                System.Threading.Thread.Sleep(1000);
            }
            return false;
        }

        public static void OpenFileLocation(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (File.Exists(path)) Process.Start(PathUtil.Explorer, "/select,\"" + path + "\"");
            else if (Directory.Exists(path)) Process.Start(PathUtil.Explorer, "\"" + path + "\"");
            else throw new Exception("The file doesn't exist any more:\n" + path);
        }

        public static void SearchOnline(string query)
        {
            UserLauncher.OpenUrl("https://www.bing.com/search?q=" + Uri.EscapeDataString(query));
        }
    }

    public class CleanResult
    {
        public long Bytes;
        public int Files, Skipped;
        public string Note;   // why an item wasn't measured or cleaned
    }

    public static class Cleaner
    {
        static string Env(string v) { return Environment.GetEnvironmentVariable(v) ?? ""; }

        public static List<CleanItem> Categories()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string win = PathUtil.WinDir;
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string userTemp = Path.GetTempPath().TrimEnd('\\');
            var list = new List<CleanItem>();

            list.Add(new CleanItem
            {
                Key = "usertemp", Title = "Your temporary files", IsChecked = true, AgeFilter = true, OpenFolder = userTemp,
                Info = "Leftover files apps and installers put in your Temp folder.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = userTemp } }
            });
            list.Add(new CleanItem
            {
                Key = "wintemp", Title = "Windows temporary files", IsChecked = true, AgeFilter = true, OpenFolder = win + "\\Temp",
                Info = "Temporary files Windows and system installers left in C:\\Windows\\Temp.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = win + "\\Temp" } }
            });
            list.Add(new CleanItem
            {
                Key = "prefetch", Title = "Prefetch files", IsChecked = false, OpenFolder = win + "\\Prefetch",
                Info = "Records Windows keeps so apps open faster. Windows rebuilds them automatically.",
                Warning = "Apps may open a little slower the first time after cleaning. Only clean this if you need the space or are troubleshooting.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = win + "\\Prefetch", Pattern = "*.pf", Recursive = false } }
            });
            list.Add(new CleanItem
            {
                Key = "wu", Title = "Windows Update cache", IsChecked = false, NeedsUpdateServiceStop = true, OpenFolder = win + "\\SoftwareDistribution\\Download",
                Info = "Update files Windows has downloaded. Windows downloads them again if it still needs them.",
                Warning = "Windows Update is paused for a moment while this is cleaned. Don't clean it while an update is installing.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = win + "\\SoftwareDistribution\\Download" } }
            });
            list.Add(new CleanItem
            {
                Key = "do", Title = "Delivery Optimization files", IsChecked = true,
                Info = "Update pieces Windows keeps to share with other PCs.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = win + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache" } }
            });
            list.Add(new CleanItem
            {
                Key = "dumps", Title = "Crash dumps & error reports", IsChecked = true,
                Info = "Memory dumps and reports created when apps or Windows crashed.",
                Targets = () => new List<CleanTarget>
                {
                    new CleanTarget { Dir = local + "\\CrashDumps" },
                    new CleanTarget { Dir = win + "\\Minidump" },
                    new CleanTarget { SingleFile = win + "\\MEMORY.DMP" },
                    new CleanTarget { Dir = pd + @"\Microsoft\Windows\WER\ReportArchive" },
                    new CleanTarget { Dir = pd + @"\Microsoft\Windows\WER\ReportQueue" },
                    new CleanTarget { Dir = local + @"\Microsoft\Windows\WER\ReportArchive" },
                    new CleanTarget { Dir = local + @"\Microsoft\Windows\WER\ReportQueue" }
                }
            });
            list.Add(new CleanItem
            {
                Key = "thumbs", Title = "Thumbnail cache", IsChecked = false, OpenFolder = local + @"\Microsoft\Windows\Explorer",
                Info = "Picture and video previews File Explorer saved. They're rebuilt when you open folders.",
                Warning = "Files in use by File Explorer are skipped.",
                Targets = () => new List<CleanTarget> { new CleanTarget { Dir = local + @"\Microsoft\Windows\Explorer", Pattern = "thumbcache_*.db", Recursive = false } }
            });
            list.Add(new CleanItem
            {
                Key = "shader", Title = "Graphics shader cache", IsChecked = false,
                Info = "DirectX, NVIDIA and AMD shader caches.",
                Warning = "Games may load a little slower the first time after cleaning.",
                Targets = () => new List<CleanTarget>
                {
                    new CleanTarget { Dir = local + "\\D3DSCache" },
                    new CleanTarget { Dir = local + @"\NVIDIA\DXCache" },
                    new CleanTarget { Dir = local + @"\NVIDIA\GLCache" },
                    new CleanTarget { Dir = local + @"\AMD\DxCache" },
                    new CleanTarget { Dir = local + @"\AMD\DxcCache" }
                }
            });
            list.Add(new CleanItem
            {
                Key = "browsers", Title = "Browser cache (Edge, Chrome, Brave, Firefox)", IsChecked = false,
                Info = "Saved copies of web pages and images. Your passwords, history, cookies and logins are NOT touched.",
                Warning = "Close your browsers first for the best result — files in use are skipped.",
                Targets = () => BrowserTargets(local)
            });
            list.Add(new CleanItem
            {
                Key = "recycle", Title = "Recycle Bin", IsChecked = false, IsRecycleBin = true,
                Info = "Files you deleted. Emptying it removes them permanently.",
                Warning = "Check there's nothing you want to keep before emptying it."
            });
            return list;
        }

        static List<CleanTarget> BrowserTargets(string local)
        {
            var t = new List<CleanTarget>();
            string[] chromium =
            {
                local + @"\Microsoft\Edge\User Data", local + @"\Google\Chrome\User Data",
                local + @"\BraveSoftware\Brave-Browser\User Data", local + @"\Vivaldi\User Data"
            };
            foreach (var root in chromium)
            {
                if (!Directory.Exists(root)) continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(root); } catch { continue; }
                foreach (var prof in dirs)
                {
                    string n = Path.GetFileName(prof);
                    if (n != "Default" && !n.StartsWith("Profile ") && n != "Guest Profile") continue;
                    t.Add(new CleanTarget { Dir = prof + @"\Cache" });
                    t.Add(new CleanTarget { Dir = prof + @"\Code Cache" });
                    t.Add(new CleanTarget { Dir = prof + @"\GPUCache" });
                    t.Add(new CleanTarget { Dir = prof + @"\Service Worker\CacheStorage" });
                }
            }
            string ff = local + @"\Mozilla\Firefox\Profiles";
            if (Directory.Exists(ff))
            {
                try { foreach (var prof in Directory.GetDirectories(ff)) t.Add(new CleanTarget { Dir = prof + "\\cache2" }); } catch { }
            }
            return t;
        }

        static readonly string[] SafeLeafNames =
        {
            "temp", "tmp", "prefetch", "download", "cache", "crashdumps", "minidump", "reportarchive", "reportqueue",
            "explorer", "d3dscache", "dxcache", "glcache", "dxccache", "code cache", "gpucache", "cachestorage", "cache2"
        };

        /// <summary>Safety net: only ever delete inside folders that are clearly temp/cache folders and never a
        /// drive root, Windows, Program Files or a user-profile root — even if an environment variable is wrong.</summary>
        public static bool IsSafeCleanDir(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return false;
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (full.Length <= 3) return false; // drive root
                var di = new DirectoryInfo(full);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) return false; // never follow a junction/symlink root
                int depth = full.Split('\\').Length;
                if (depth < 3) return false; // e.g. C:\Windows
                string[] forbidden =
                {
                    PathUtil.WinDir, Environment.SystemDirectory,
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
                };
                foreach (var f in forbidden)
                    if (!string.IsNullOrEmpty(f) && string.Equals(full, f.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
                string leaf = Path.GetFileName(full).ToLowerInvariant();
                return SafeLeafNames.Contains(leaf);
            }
            catch { return false; }
        }

        class Folder { public string Path; public DateTime Newest; }

        static DateTime Cutoff(CleanItem it, bool keepRecent)
        {
            return keepRecent && it.AgeFilter ? DateTime.Now.AddHours(-24) : DateTime.MaxValue;
        }

        // The long form of a path, so files nested deeper than 260 characters are found and deleted too.
        static string LongPath(string p)
        {
            return p.StartsWith(@"\\") ? p : @"\\?\" + Path.GetFullPath(p);
        }

        /// <summary>Lists the files of a target that are older than the cutoff.</summary>
        /// <param name="folders">If given, receives every subfolder (parents before children) with the date it has now.</param>
        /// <returns>False if Windows didn't allow the target folder to be opened.</returns>
        static bool Enumerate(CleanTarget t, DateTime cutoff, Action<FileInfo> onFile, List<Folder> folders)
        {
            if (t.SingleFile != null)
            {
                try { var fi = new FileInfo(t.SingleFile); if (fi.Exists) onFile(fi); } catch { }
                return true;
            }
            if (string.IsNullOrEmpty(t.Dir) || !Directory.Exists(t.Dir) || !IsSafeCleanDir(t.Dir)) return true;
            bool opened = true, isRoot = true;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(LongPath(t.Dir)));
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                var entries = new FileSystemInfo[0];
                try { entries = t.Recursive ? d.GetFileSystemInfos() : (FileSystemInfo[])d.GetFiles(t.Pattern); }
                catch (UnauthorizedAccessException) { if (isRoot) opened = false; }
                catch { }
                isRoot = false;
                foreach (var e in entries)
                {
                    try
                    {
                        var sub = e as DirectoryInfo;
                        if (sub != null)
                        {
                            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue; // never follow a folder link
                            stack.Push(sub);
                            if (folders != null)
                                folders.Add(new Folder { Path = sub.FullName, Newest = sub.CreationTime > sub.LastWriteTime ? sub.CreationTime : sub.LastWriteTime });
                            continue;
                        }
                        var f = (FileInfo)e;
                        if (f.LastWriteTime > cutoff || f.CreationTime > cutoff) continue;
                        onFile(f);
                    }
                    catch { }
                }
            }
            return opened;
        }

        public static CleanResult Scan(CleanItem it, bool keepRecent)
        {
            var r = new CleanResult();
            if (it.IsRecycleBin)
            {
                var info = new Native.SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(Native.SHQUERYRBINFO));
                if (Native.SHQueryRecycleBin(null, ref info) == 0) { r.Bytes = info.i64Size; r.Files = (int)info.i64NumItems; }
                return r;
            }
            DateTime cutoff = Cutoff(it, keepRecent);
            bool opened = true;
            foreach (var t in it.Targets())
                if (!Enumerate(t, cutoff, f => { r.Bytes += f.Length; r.Files++; }, null)) opened = false;
            if (!opened && r.Files == 0) r.Note = SystemTools.IsAdmin() ? "Windows blocked access" : "Needs admin rights";
            return r;
        }

        // Windows has installed an update that finishes at the next restart: its files must stay.
        static bool UpdateRestartPending()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                    return k != null;
            }
            catch { return false; }
        }

        public static CleanResult Clean(CleanItem it, bool keepRecent, IntPtr hwnd)
        {
            var r = new CleanResult();
            if (it.IsRecycleBin)
            {
                var bin = Scan(it, false);
                if (bin.Files == 0) return r;
                if (Native.SHEmptyRecycleBin(hwnd, null, 1 | 2 | 4) == 0) { r.Bytes = bin.Bytes; r.Files = bin.Files; }
                else r.Note = "Windows couldn't empty the Recycle Bin";
                return r;
            }
            if (it.NeedsUpdateServiceStop && UpdateRestartPending())
            {
                r.Note = "Skipped: an update is waiting for a restart";
                return r;
            }
            ServiceController wu = null;
            bool restartWu = false;
            try
            {
                if (it.NeedsUpdateServiceStop)
                {
                    try
                    {
                        wu = new ServiceController("wuauserv");
                        if (wu.Status != ServiceControllerStatus.Stopped)
                        {
                            restartWu = true;
                            if (wu.Status != ServiceControllerStatus.StopPending) wu.Stop();
                            wu.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                        }
                    }
                    catch
                    {
                        // Never delete update files while Windows Update may be using them.
                        r.Note = "Skipped: couldn't pause Windows Update";
                        return r;
                    }
                }
                DateTime cutoff = Cutoff(it, keepRecent);
                foreach (var t in it.Targets())
                {
                    var folders = new List<Folder>();
                    Enumerate(t, cutoff, f =>
                    {
                        long len = f.Length;
                        if (TryDelete(f)) { r.Bytes += len; r.Files++; }
                        else r.Skipped++;
                    }, folders);
                    // Children come after their parents in the list, so go backwards. The dates were read before
                    // anything was deleted, because deleting a file changes the date of the folder it was in.
                    for (int i = folders.Count - 1; i >= 0; i--)
                        if (folders[i].Newest <= cutoff) RemoveIfEmpty(folders[i].Path);
                }
            }
            finally
            {
                if (wu != null)
                {
                    if (restartWu) { try { wu.Start(); } catch { } }
                    wu.Dispose();
                }
            }
            return r;
        }

        // Deletes the file. A read-only file has its attribute cleared only for a retry,
        // and the attribute is put back if the delete still fails.
        static bool TryDelete(FileInfo f)
        {
            try { f.Delete(); return true; }
            catch (UnauthorizedAccessException)
            {
                FileAttributes old;
                try { old = f.Attributes; } catch { return false; }
                if ((old & FileAttributes.ReadOnly) == 0) return false;
                try { f.Attributes = old & ~FileAttributes.ReadOnly; f.Delete(); return true; }
                catch { try { f.Refresh(); if (f.Exists) f.Attributes = old; } catch { } return false; }
            }
            catch { return false; }
        }

        static void RemoveIfEmpty(string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists || (di.Attributes & FileAttributes.ReparsePoint) != 0) return;
                if (!di.EnumerateFileSystemInfos().Any()) di.Delete(false);
            }
            catch { }
        }
    }
}
