using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SysPilot
{
    public enum SourceKind { Windows, Microsoft, ThirdParty, Unknown, Unverified }

    public static class Palette
    {
        public static SolidColorBrush B(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }
        public static readonly SolidColorBrush BlueBg = B("#DBEAFE"), BlueFg = B("#1D4ED8");
        public static readonly SolidColorBrush CyanBg = B("#CFFAFE"), CyanFg = B("#0E7490");
        public static readonly SolidColorBrush AmberBg = B("#FEF3C7"), AmberFg = B("#B45309");
        public static readonly SolidColorBrush RedBg = B("#FEE2E2"), RedFg = B("#B91C1C");
        public static readonly SolidColorBrush GreyBg = B("#F1F5F9"), GreyFg = B("#475569");
        public static readonly SolidColorBrush GreenBg = B("#DCFCE7"), GreenFg = B("#15803D");
        public static readonly SolidColorBrush Green = B("#22C55E"), Grey = B("#94A3B8"), Amber = B("#F59E0B"), Red = B("#EF4444");
    }

    public static class Fmt
    {
        public static string Bytes(double b)
        {
            if (b < 0) b = 0;
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return (i == 0 ? b.ToString("0") : b < 10 ? b.ToString("0.0") : b.ToString("0")) + " " + u[i];
        }
        public static string Date(DateTime d)
        {
            if (d == DateTime.MinValue || d.Year < 1990) return "Unknown";
            var days = (DateTime.Now.Date - d.Date).TotalDays;
            if (days < 1) return "Today " + d.ToString("HH:mm");
            if (days < 2) return "Yesterday";
            if (days < 30) return ((int)days) + " days ago";
            return d.ToString("d MMM yyyy");
        }
        public static string Clean(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }
    }

    public static class SourceInfo
    {
        public static string Label(SourceKind k)
        {
            switch (k)
            {
                case SourceKind.Windows: return "Windows";
                case SourceKind.Microsoft: return "Microsoft";
                case SourceKind.ThirdParty: return "Third-party";
                case SourceKind.Unverified: return "Unverified";
                default: return "Missing file";
            }
        }
        public static Brush Bg(SourceKind k)
        {
            switch (k)
            {
                case SourceKind.Windows: return Palette.BlueBg;
                case SourceKind.Microsoft: return Palette.CyanBg;
                case SourceKind.ThirdParty: return Palette.AmberBg;
                default: return Palette.RedBg;
            }
        }
        public static Brush Fg(SourceKind k)
        {
            switch (k)
            {
                case SourceKind.Windows: return Palette.BlueFg;
                case SourceKind.Microsoft: return Palette.CyanFg;
                case SourceKind.ThirdParty: return Palette.AmberFg;
                default: return Palette.RedFg;
            }
        }
        // The company name inside a file can say anything; the certificate can't.
        static bool SignedByMicrosoft(FileMeta m)
        {
            return string.IsNullOrEmpty(m.Signer) || m.Signer.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public static SourceKind Classify(FileMeta m)
        {
            if (m == null || !m.Exists) return SourceKind.Unknown;
            string c = m.Company ?? "";
            bool ms = c.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
            if (ms && (m.Sig == 0 || (m.Sig == 1 && !SignedByMicrosoft(m)))) return SourceKind.Unverified;
            if (ms) return m.InWindows ? SourceKind.Windows : SourceKind.Microsoft;
            if (m.InWindows && c.Length == 0 && m.Sig == 2) return SourceKind.Windows;
            return SourceKind.ThirdParty;
        }
    }

    public class FileMeta
    {
        public string Path;
        public bool Exists;
        public bool InWindows;
        public string Company, Description, Product, Version;
        public volatile int Sig = -1;
        public string Signer;
        public ImageSource Icon;
        public bool IconTried;

        public string SignatureText
        {
            get
            {
                if (!Exists) return "File not found";
                switch (Sig)
                {
                    case -1: return "Checking digital signature…";
                    case 0: return "No valid digital signature";
                    case 1: return "Digitally signed" + (string.IsNullOrEmpty(Signer) ? "" : " by " + Signer);
                    case 2: return "Signed through the Windows catalog";
                    case 3: return "Signed through the Microsoft Store";
                }
                return "";
            }
        }
    }

    public static class MetaCache
    {
        static readonly ConcurrentDictionary<string, FileMeta> cache = new ConcurrentDictionary<string, FileMeta>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] WinRoots;

        static MetaCache()
        {
            string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            WinRoots = new[]
            {
                PathUtil.WinDir + "\\",
                pf + "\\Windows Defender", pf + "\\Windows Defender Advanced Threat Protection",
                pf + "\\Windows ", pf86 + "\\Windows ", pf + "\\Common Files\\System", pf86 + "\\Common Files\\System",
                pd + "\\Microsoft\\Windows Defender", pf + "\\WindowsApps\\Microsoft.Windows", pf + "\\WindowsApps\\MicrosoftWindows",
                pf + "\\Internet Explorer", pf86 + "\\Internet Explorer"
            };
        }

        public static bool InWindows(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            foreach (var r in WinRoots)
                if (path.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Microsoft's own Store apps are signed as a package, not file by file. Windows protects the
        // WindowsApps folder, so a file inside one of Microsoft's packages there is genuine.
        static bool InMicrosoftPackage(string path)
        {
            string root = (Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) + "\\WindowsApps\\";
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
            string package = path.Substring(root.Length).Split('\\')[0];
            return package.EndsWith("__8wekyb3d8bbwe", StringComparison.OrdinalIgnoreCase) || package.EndsWith("__cw5n1h2txyewy", StringComparison.OrdinalIgnoreCase);
        }

        public static FileMeta Get(string path, bool icon)
        {
            if (string.IsNullOrEmpty(path)) return null;
            FileMeta m;
            if (cache.TryGetValue(path, out m))
            {
                if (icon && !m.IconTried && m.Exists) LoadIcon(m);
                return m;
            }
            m = new FileMeta { Path = path };
            m.Exists = PathUtil.SafeExists(path);
            if (m.Exists)
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    m.Company = Fmt.Clean(vi.CompanyName);
                    m.Description = Fmt.Clean(vi.FileDescription);
                    m.Product = Fmt.Clean(vi.ProductName);
                    m.Version = Fmt.Clean(vi.FileVersion);
                }
                catch { }
            }
            m.InWindows = InWindows(path);
            if (icon && m.Exists) LoadIcon(m);
            cache[path] = m;
            return m;
        }

        public static void LoadIcon(FileMeta m)
        {
            m.IconTried = true;
            try
            {
                using (var ic = System.Drawing.Icon.ExtractAssociatedIcon(m.Path))
                {
                    if (ic == null) return;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    m.Icon = src;
                }
            }
            catch { }
        }

        public static void EnsureSig(FileMeta m)
        {
            if (m == null || m.Sig != -1) return;
            if (!m.Exists) { m.Sig = 0; return; }
            string signer;
            int s = Trust.Verify(m.Path, out signer);
            if (s == 0 && InMicrosoftPackage(m.Path)) s = 3;
            m.Signer = signer;
            m.Sig = s;
        }
    }

    public static class PathUtil
    {
        public static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

        // Full path on purpose: SysPilot runs as administrator, so it must never start a file that
        // merely has the same name and sits next to it (for example in Downloads).
        public static readonly string Explorer = WinDir + "\\explorer.exe";

        public static bool SafeExists(string p)
        {
            try { return !string.IsNullOrEmpty(p) && File.Exists(p); } catch { return false; }
        }

        static string Normalize(string p)
        {
            if (p == null) return null;
            p = p.Trim().Trim('"');
            if (p.StartsWith(@"\??\")) p = p.Substring(4);
            if (p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) p = WinDir + p.Substring(11);
            else if (p.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase) || p.StartsWith(@"SysWOW64\", StringComparison.OrdinalIgnoreCase))
                p = WinDir + "\\" + p;
            return p;
        }

        static string Resolve(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            try { if (Path.IsPathRooted(p)) return p; } catch { return p; }
            var dirs = new List<string> { Environment.SystemDirectory, WinDir };
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var d in envPath.Split(';')) if (d.Trim().Length > 0) dirs.Add(Environment.ExpandEnvironmentVariables(d.Trim()));
            foreach (var d in dirs)
            {
                try
                {
                    string c = Path.Combine(d, p);
                    if (SafeExists(c)) return c;
                    if (!c.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && SafeExists(c + ".exe")) return c + ".exe";
                }
                catch { }
            }
            return p;
        }

        /// <summary>Gets the real program file from a command line (handles quotes, spaces, rundll32).</summary>
        public static string ExtractExe(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            string c = Environment.ExpandEnvironmentVariables(cmd.Trim());
            string exe = null, rest = "";
            if (c.StartsWith("\""))
            {
                int e = c.IndexOf('"', 1);
                if (e > 0) { exe = c.Substring(1, e - 1); rest = c.Substring(e + 1); }
                else exe = c.Trim('"');
            }
            else
            {
                string[] parts = c.Split(' ');
                string acc = null;
                for (int i = 0; i < parts.Length; i++)
                {
                    acc = i == 0 ? parts[0] : acc + " " + parts[i];
                    string n = Normalize(acc);
                    string found = null;
                    if (SafeExists(n)) found = n;
                    else if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && SafeExists(n + ".exe")) found = n + ".exe";
                    if (found != null)
                    {
                        exe = found;
                        rest = string.Join(" ", parts, i + 1, parts.Length - i - 1);
                        break;
                    }
                }
                if (exe == null)
                {
                    int idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0) { exe = c.Substring(0, idx + 4); rest = c.Substring(idx + 4); }
                    else { exe = parts[0]; rest = string.Join(" ", parts, 1, parts.Length - 1); }
                }
            }
            exe = Resolve(Normalize(exe));
            string fn = "";
            try { fn = Path.GetFileName(exe) ?? ""; } catch { }
            if (fn.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase))
            {
                string r = rest.Trim();
                if (r.StartsWith("\""))
                {
                    int e = r.IndexOf('"', 1);
                    if (e > 0) r = r.Substring(1, e - 1);
                }
                else
                {
                    int comma = r.IndexOf(',');
                    if (comma > 0) r = r.Substring(0, comma);
                }
                r = r.Trim();
                if (r.Length > 0)
                {
                    string dll = Resolve(Normalize(r));
                    if (SafeExists(dll)) return dll;
                }
            }
            return exe;
        }
    }

    // ===================== Item models =====================

    public abstract class ItemBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }

        public void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        SourceKind _source = SourceKind.Unknown;
        public SourceKind Source
        {
            get { return _source; }
            set { if (Set(ref _source, value)) { Raise("SourceLabel"); Raise("SourceBg"); Raise("SourceFg"); } }
        }
        public string SourceLabel { get { return SourceInfo.Label(_source); } }
        public Brush SourceBg { get { return SourceInfo.Bg(_source); } }
        public Brush SourceFg { get { return SourceInfo.Fg(_source); } }

        string _publisher = "", _description = "", _filePath = "", _signature = "";
        ImageSource _icon;
        bool _blocked;
        public string Publisher { get { return _publisher; } set { Set(ref _publisher, value); } }
        public string Description { get { return _description; } set { Set(ref _description, value); } }
        public string FilePath { get { return _filePath; } set { Set(ref _filePath, value); } }
        public string Signature { get { return _signature; } set { Set(ref _signature, value); } }
        public ImageSource Icon { get { return _icon; } set { Set(ref _icon, value); } }
        public bool Blocked { get { return _blocked; } set { if (Set(ref _blocked, value)) Raise("BlockedVisibility"); } }
        public Visibility BlockedVisibility { get { return _blocked ? Visibility.Visible : Visibility.Collapsed; } }

        public FileMeta Meta;

        public virtual void ApplyMeta(FileMeta m)
        {
            Meta = m;
            if (m == null) { Source = SourceKind.Unknown; Publisher = "Unknown"; Signature = "File not found"; return; }
            FilePath = m.Path;
            Publisher = !string.IsNullOrEmpty(m.Company) ? m.Company : (m.Exists ? "Not specified" : "Unknown (file missing)");
            Signature = m.SignatureText;
            Source = SourceInfo.Classify(m);
            if (m.Icon != null) Icon = m.Icon;
        }
    }

    public class ServiceItem : ItemBase
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string ImageCommand;
        public int Pid;

        string _status = "", _startMode = "";
        public string Status
        {
            get { return _status; }
            set { if (Set(ref _status, value)) { Raise("StatusBrush"); Raise("IsRunning"); } }
        }
        public bool IsRunning { get { return _status == "Running"; } }
        public Brush StatusBrush
        {
            get { return _status == "Running" ? Palette.Green : _status == "Stopped" ? Palette.Grey : Palette.Amber; }
        }
        public string StartMode { get { return _startMode; } set { Set(ref _startMode, value); } }

        string _level = "Keep", _adviceText = "";
        public string AdviceLevel
        {
            get { return _level; }
            set { if (Set(ref _level, value)) { Raise("AdviceBg"); Raise("AdviceFg"); Raise("AdviceTitle"); } }
        }
        public string AdviceText { get { return _adviceText; } set { Set(ref _adviceText, value); } }
        public string AdviceTitle
        {
            get
            {
                switch (_level)
                {
                    case "Essential": return "Essential — leave this running";
                    case "Optional": return "Optional — safe to change if you don't use it";
                    case "Review": return "Third-party — review";
                    default: return "Recommended — keep the default";
                }
            }
        }
        public Brush AdviceBg
        {
            get
            {
                switch (_level)
                {
                    case "Essential": return Palette.RedBg;
                    case "Optional": return Palette.GreenBg;
                    case "Review": return Palette.AmberBg;
                    default: return Palette.BlueBg;
                }
            }
        }
        public Brush AdviceFg
        {
            get
            {
                switch (_level)
                {
                    case "Essential": return Palette.RedFg;
                    case "Optional": return Palette.GreenFg;
                    case "Review": return Palette.AmberFg;
                    default: return Palette.BlueFg;
                }
            }
        }
        public bool HasOwnDescription;
        public override void ApplyMeta(FileMeta m)
        {
            base.ApplyMeta(m);
            if (!HasOwnDescription && m != null && !string.IsNullOrEmpty(m.Description)) Description = m.Description;
        }
    }

    public enum StartupKind { RegistryRun, Folder, Packaged }

    public class StartupItem : ItemBase
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string LocationLabel { get; set; }
        public string Advice { get; set; }
        public StartupKind Kind;
        public Microsoft.Win32.RegistryHive Hive;
        public string RunKey, ApprovedKey, ValueName, ShortcutPath, StateKey, PackageFamily, ExePath;
        public int PolicyState;

        bool _enabled;
        public bool Enabled
        {
            get { return _enabled; }
            set { if (Set(ref _enabled, value)) { Raise("StatusText"); Raise("StatusBg"); Raise("StatusFg"); } }
        }
        public string StatusText { get { return _enabled ? "Enabled" : "Disabled"; } }
        public Brush StatusBg { get { return _enabled ? Palette.GreenBg : Palette.GreyBg; } }
        public Brush StatusFg { get { return _enabled ? Palette.GreenFg : Palette.GreyFg; } }
        public bool HasOwnDescription;

        public override void ApplyMeta(FileMeta m)
        {
            base.ApplyMeta(m);
            if (!HasOwnDescription && m != null)
                Description = m.Description ?? m.Product ?? (m.Exists ? "" : "The program file no longer exists — this entry is probably left over from an uninstalled app.");
        }
    }

    public class ProcItem : ItemBase
    {
        public string Key;
        public List<int> Pids = new List<int>();
        string _name = "", _exe = "", _pidList = "";
        double _cpu;
        long _mem;
        int _count;
        bool _critical;
        public string Name { get { return _name; } set { Set(ref _name, value); } }
        public string ExeName { get { return _exe; } set { Set(ref _exe, value); } }
        public double Cpu { get { return _cpu; } set { if (Set(ref _cpu, value)) Raise("CpuText"); } }
        public string CpuText { get { return _cpu < 0.05 ? "0 %" : _cpu.ToString("0.0") + " %"; } }
        public long Memory { get { return _mem; } set { if (Set(ref _mem, value)) Raise("MemoryText"); } }
        public string MemoryText { get { return Fmt.Bytes(_mem); } }
        public int Count { get { return _count; } set { if (Set(ref _count, value)) Raise("PidText"); } }
        public bool Grouped;
        public string PidText { get { return Grouped ? (_count > 1 ? _count + " procs" : "1") : (Pids.Count > 0 ? Pids[0].ToString() : ""); } }
        public string PidList { get { return _pidList; } set { Set(ref _pidList, value); } }
        public bool Critical { get { return _critical; } set { if (Set(ref _critical, value)) Raise("CriticalVisibility"); } }
        public Visibility CriticalVisibility { get { return _critical ? Visibility.Visible : Visibility.Collapsed; } }
        public string CriticalText { get; set; }
        public bool HasOwnDescription;

        public override void ApplyMeta(FileMeta m)
        {
            base.ApplyMeta(m);
            if (!HasOwnDescription && m != null && !string.IsNullOrEmpty(m.Description)) Description = m.Description;
        }
    }

    public class CleanItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string n) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }

        public string Key { get; set; }
        public string Title { get; set; }
        public string Info { get; set; }
        public string Warning { get; set; }
        public bool AgeFilter;
        public bool IsRecycleBin;
        public bool NeedsUpdateServiceStop;
        public Func<List<CleanTarget>> Targets;
        public string OpenFolder;

        bool _checked;
        long _size = -1;
        int _files;
        string _state;
        public bool IsChecked { get { return _checked; } set { if (_checked != value) { _checked = value; Raise("IsChecked"); } } }
        public long Size { get { return _size; } set { _size = value; Raise("Size"); Raise("SizeText"); Raise("FilesText"); } }
        public int Files { get { return _files; } set { _files = value; Raise("FilesText"); } }
        public string State { get { return _state; } set { _state = value; Raise("FilesText"); Raise("SizeText"); } }
        public string SizeText { get { return _state == "scanning" ? "…" : _size < 0 ? "–" : Fmt.Bytes(_size); } }
        public string FilesText
        {
            get
            {
                if (_state == "scanning") return "Scanning…";
                if (!string.IsNullOrEmpty(_state)) return _state;
                if (_size < 0) return "Not scanned";
                return IsRecycleBin ? _files + " items" : _files.ToString("N0") + " files";
            }
        }
        public Visibility WarningVisibility { get { return string.IsNullOrEmpty(Warning) ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility FolderVisibility { get { return string.IsNullOrEmpty(OpenFolder) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public class CleanTarget
    {
        public string Dir;
        public string Pattern = "*";   // only used when Recursive is false
        public bool Recursive = true;
        public string SingleFile;
    }

    public class NetItem : ItemBase
    {
        string _pwText;
        public string PasswordText { get { return _pwText ?? "••••••••••"; } }
        public string PasswordValue { get; private set; }
        public void ShowPassword(string value, string display) { PasswordValue = value; _pwText = display; Raise("PasswordText"); }
        public void HidePassword() { PasswordValue = null; _pwText = null; Raise("PasswordText"); }
        public string Name { get; set; }
        public string Kind { get; set; }
        public string Glyph { get; set; }
        public string Security { get; set; }
        public string ProfileGuid;
        public string WlanProfileName;
        public List<Guid> WlanInterfaces = new List<Guid>();
        public bool HasNlm;
        public bool AutoConnect;
        public DateTime Created, LastConnected;
        bool _connected;
        int _category = -1;
        public bool Connected { get { return _connected; } set { if (Set(ref _connected, value)) Raise("StatusText"); } }
        public int Category
        {
            get { return _category; }
            set { if (Set(ref _category, value)) { Raise("CategoryText"); Raise("CategoryBg"); Raise("CategoryFg"); } }
        }
        public string CategoryText { get { return _category == 1 ? "Private" : _category == 0 ? "Public" : _category == 2 ? "Work domain" : "Not set yet"; } }
        public Brush CategoryBg { get { return _category == 1 ? Palette.GreenBg : _category == 0 ? Palette.BlueBg : Palette.GreyBg; } }
        public Brush CategoryFg { get { return _category == 1 ? Palette.GreenFg : _category == 0 ? Palette.BlueFg : Palette.GreyFg; } }
        public string StatusText { get { return _connected ? "Connected" : "Saved"; } }
        public string LastConnectedText { get { return _connected ? "Connected now" : Fmt.Date(LastConnected); } }
        public string CreatedText { get { return Fmt.Date(Created); } }
        public string AutoConnectText { get { return AutoConnect ? "Connects automatically when in range" : "Connects only when you choose it"; } }
        public bool IsWifi { get { return WlanProfileName != null; } }
    }

    public class FwItem : ItemBase
    {
        public string Name { get; set; }
        public string Direction { get; set; }
        public List<string> RuleNames = new List<string>();
        public int Tag;
    }

    public class CredItem : ItemBase
    {
        public string Target { get; set; }
        public string RawTarget { get; set; }
        public string UserName { get; set; }
        public string TypeText { get; set; }
        public int Type;
        public DateTime Changed { get; set; }
        public string ChangedText { get { return Fmt.Date(Changed); } }
        public bool HasReadablePassword;
        public int Category;   // 1 app/website, 2 network computer, 3 Windows/Microsoft/system
        public bool CanEdit;
    }

    public class DevItem : ItemBase
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public int CategoryIndex;
        public string Glyph { get; set; }
        public string Maker { get; set; }
        public string Connection { get; set; }
        public string InstanceId { get; set; }
        public List<string> InstanceIds = new List<string>();
        public ulong BtAddress;
        public bool Present;
        public bool BtConnected;
        public DateTime LastSeen { get; set; }
        public string LastSeenText { get { return Present && BtAddress == 0 ? "Connected now" : BtConnected ? "Connected now" : Fmt.Date(LastSeen); } }
        public string StatusText { get { return BtAddress != 0 ? (BtConnected ? "Connected" : "Paired") : (Present ? "Connected" : "Not connected"); } }
        public Brush StatusBg { get { return (BtAddress != 0 ? BtConnected : Present) ? Palette.GreenBg : Palette.GreyBg; } }
        public Brush StatusFg { get { return (BtAddress != 0 ? BtConnected : Present) ? Palette.GreenFg : Palette.GreyFg; } }
        public bool IsConnectedNow { get { return BtAddress != 0 ? BtConnected : Present; } }
    }

    public class TopRow
    {
        public string Name { get; set; }
        public string CpuText { get; set; }
        public string MemoryText { get; set; }
        public ImageSource Icon { get; set; }
    }
}
