using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SysPilot
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log(e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, e) => { Log(e.Exception); e.SetObserved(); };
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true; // never crash: log it and tell the user (at most every 15 seconds)
                Log(e.Exception);
                if ((DateTime.Now - lastShown).TotalSeconds < 15) return;
                lastShown = DateTime.Now;
                MessageBox.Show("Something went wrong, but SysPilot will keep running:\n\n" + e.Exception.Message, "SysPilot", MessageBoxButton.OK, MessageBoxImage.Warning);
            };
            MainController ctrl;
            try { ctrl = new MainController(args); }
            catch (Exception ex)
            {
                Log(ex);
                MessageBox.Show("SysPilot couldn't start:\n\n" + ex.Message, "SysPilot", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            app.Run(ctrl.Window);
        }

        static DateTime lastShown = DateTime.MinValue;
        static readonly object logLock = new object();

        public static void Log(Exception ex)
        {
            if (ex == null) return;
            try
            {
                lock (logLock)
                {
                    string f = System.IO.Path.Combine(AppData.Dir, "error-log.txt");
                    if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                    File.AppendAllText(f, DateTime.Now.ToString("s") + "  " + ex + "\r\n\r\n");
                }
            }
            catch { }
        }
    }

    public partial class MainController
    {
        public Window Window;
        readonly bool isAdmin;
        readonly string[] args;
        int busyCount;
        readonly DispatcherTimer timer;
        int tick;
        string currentPage = "Overview";
        readonly Dictionary<string, FrameworkElement> pages = new Dictionary<string, FrameworkElement>();
        readonly Queue<double> cpuHist = new Queue<double>(), memHist = new Queue<double>();
        readonly ProcessSampler sampler = new ProcessSampler();
        bool sampling;

        public MainController(string[] args)
        {
            this.args = args ?? new string[0];
            using (var s = typeof(MainController).Assembly.GetManifestResourceStream("SysPilot.MainWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            isAdmin = SystemTools.IsAdmin();

            // Fit small or high-scaling screens: open maximised when the default size doesn't fit.
            var wa = SystemParameters.WorkArea;
            if (wa.Width < Window.Width + 40 || wa.Height < Window.Height + 40)
            {
                Window.Width = Math.Max(Window.MinWidth, wa.Width * 0.95);
                Window.Height = Math.Max(Window.MinHeight, wa.Height * 0.95);
                Window.WindowState = WindowState.Maximized;
            }

            InitCore();
            InitOverview();
            InitProcesses();
            InitStartup();
            InitServices();
            InitNetwork();
            InitPasswords();
            InitDevices();
            InitCleanup();

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => OnTick();
            Window.Loaded += (s, e) => OnLoaded();
            Window.Closing += (s, e) =>
            {
                if (cleaning && !Confirm("SysPilot is still cleaning.\n\nClose it anyway? Files that aren't deleted yet will stay.", true)) e.Cancel = true;
            };
            Window.Closed += (s, e) => { timer.Stop(); ClearCopiedSecret(); };
            Window.PreviewKeyDown += (s, e) => { if (e.Key == Key.F5) RefreshCurrent(); };
        }

        // ---------- helpers ----------
        T F<T>(string name) where T : class
        {
            var o = Window.FindName(name) as T;
            if (o == null) throw new Exception("UI element missing: " + name);
            return o;
        }

        void Click(string name, Action a) { F<Button>(name).Click += (s, e) => a(); }

        void Status(string text) { F<TextBlock>("StatusText").Text = text; }

        void Busy(bool on, string text = null)
        {
            busyCount += on ? 1 : -1;
            if (busyCount < 0) busyCount = 0;
            F<ProgressBar>("BusyBar").Visibility = busyCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (text != null) Status(text);
        }

        async Task<T> Run<T>(string busyText, Func<T> work)
        {
            Busy(true, busyText);
            try { return await Task.Run(work); }
            finally { Busy(false); }
        }

        async Task<bool> Do(string busyText, Action work, string doneText)
        {
            Busy(true, busyText);
            try
            {
                await Task.Run(work);
                if (doneText != null) Status(doneText);
                return true;
            }
            catch (Exception ex)
            {
                Status("Didn't work: " + ex.Message);
                Warn(ex.Message);
                return false;
            }
            finally { Busy(false); }
        }

        bool Confirm(string text, bool danger = false)
        {
            return MessageBox.Show(Window, text, "SysPilot", MessageBoxButton.YesNo, danger ? MessageBoxImage.Warning : MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        void Warn(string text) { MessageBox.Show(Window, text, "SysPilot", MessageBoxButton.OK, MessageBoxImage.Warning); }
        void Info(string text) { MessageBox.Show(Window, text, "SysPilot", MessageBoxButton.OK, MessageBoxImage.Information); }

        bool NeedAdmin(string what)
        {
            if (isAdmin) return true;
            if (Confirm(what + " needs administrator rights.\n\nRestart SysPilot as administrator now?")) Elevate();
            return false;
        }

        void Elevate()
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
                Application.Current.Shutdown();
            }
            catch (Win32Exception) { Status("Administrator restart was cancelled."); }
        }

        static bool Has(string field, string q)
        {
            return field != null && field.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        ICollectionView Bind(DataGrid grid, IEnumerable source, Predicate<object> filter, params string[] liveProps)
        {
            var view = CollectionViewSource.GetDefaultView(source);
            view.Filter = filter;
            grid.ItemsSource = view;
            var live = view as ICollectionViewLiveShaping;
            if (live != null && liveProps.Length > 0 && live.CanChangeLiveSorting)
            {
                foreach (var p in liveProps) live.LiveSortingProperties.Add(p);
                live.IsLiveSorting = true;
            }
            return view;
        }

        static int Count(ICollectionView v) { int n = 0; foreach (var o in v) n++; return n; }

        void ShowDetail(string emptyName, string detailName, object item)
        {
            var detail = F<FrameworkElement>(detailName);
            detail.DataContext = item;
            detail.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
            F<FrameworkElement>(emptyName).Visibility = item == null ? Visibility.Visible : Visibility.Collapsed;
        }

        void OpenLocation(string path)
        {
            try { SystemTools.OpenFileLocation(path); } catch (Exception ex) { Warn(ex.Message); }
        }

        // Fills in digital-signature checks in the background, then updates the rows on screen.
        void VerifySignatures<TItem>(IList<TItem> items, Action after) where TItem : ItemBase
        {
            var arr = items.ToList();
            Task.Run(() =>
            {
                foreach (var it in arr)
                {
                    var m = it.Meta;
                    if (m == null || m.Sig != -1) continue;
                    MetaCache.EnsureSig(m);
                }
            }).ContinueWith(t => Window.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var it in arr) if (it.Meta != null) it.ApplyMeta(it.Meta);
                if (after != null) after();
            })));
        }

        // ---------- core / navigation ----------
        void InitCore()
        {
            F<TextBlock>("AdminText").Text = isAdmin ? "Running as administrator" : "Standard user (limited)";
            F<Ellipse>("AdminDot").Fill = isAdmin ? Palette.Green : Palette.Amber;
            F<TextBlock>("OsText").Text = SystemStats.OsName();
            F<Border>("AdminBanner").Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
            Click("BtnElevate", Elevate);

            string[] names = { "Overview", "Processes", "Startup", "Services", "Network", "Passwords", "Devices", "Cleanup" };
            foreach (var n in names)
            {
                string name = n;
                pages[name] = F<FrameworkElement>("Page" + name);
                F<RadioButton>("Nav" + name).Checked += (s, e) => ShowPage(name);
            }
        }

        void Navigate(string name) { F<RadioButton>("Nav" + name).IsChecked = true; }

        void ShowPage(string name)
        {
            currentPage = name;
            foreach (var kv in pages) kv.Value.Visibility = kv.Key == name ? Visibility.Visible : Visibility.Collapsed;
            if (name == "Processes") SampleProcesses();
            HideSecrets();
            if (name == "Network" && !netLoaded) LoadNetwork();
            if (name == "Passwords" && !pwLoaded) LoadPasswords();
            if (name == "Devices" && !devLoaded) LoadDevices();
            if (name == "Cleanup" && !cleanScanned) ScanCleanup(); // measuring only, nothing is deleted
        }

        void RefreshCurrent()
        {
            switch (currentPage)
            {
                case "Services": LoadServices(); break;
                case "Startup": LoadStartup(); break;
                case "Network": LoadNetwork(); break;
                case "Passwords": LoadPasswords(); break;
                case "Devices": LoadDevices(); break;
                case "Processes": SampleProcesses(); break;
                case "Cleanup": ScanCleanup(); break;
            }
        }

        void OnLoaded()
        {
            SystemStats.CpuPercent();
            OnTick();
            timer.Start();
            LoadServices();
            LoadStartup();
            LoadFirewall();
            SampleProcesses();
#if SNAPSHOT
            StartSnapshots();
#endif
        }

        void OnTick()
        {
            tick++;
            try
            {
                UpdateSystemStats();
                if (tick % 2 == 0 && (currentPage == "Processes" || currentPage == "Overview")) SampleProcesses();
            }
            catch (Exception ex) { Program.Log(ex); } // a failed refresh must never pop up errors every second
        }

        // ---------- overview ----------
        void InitOverview()
        {
            F<TextBlock>("OvCpuSub").Text = SystemStats.CpuName() + " · " + Environment.ProcessorCount + " threads";
            F<TextBlock>("OvSubtitle").Text = Environment.MachineName + " · " + SystemStats.OsName();
            Click("OvBtnFreeMem", FreeCachedMemory);
            Click("OvBtnClean", () => { Navigate("Cleanup"); ScanCleanup(); });
            Click("OvBtnProcs", () => Navigate("Processes"));
            Click("OvBtnStartup", () => Navigate("Startup"));
            Click("OvBtnRestore", CreateRestorePoint);
            F<Canvas>("CpuSpark").SizeChanged += (s, e) => DrawSparks();
        }

        void UpdateSystemStats()
        {
            double cpu = SystemStats.CpuPercent();
            var m = SystemStats.Memory();
            double total = m.ullTotalPhys, used = m.ullTotalPhys - m.ullAvailPhys;
            double memPct = total > 0 ? used / total * 100 : 0;
            Push(cpuHist, cpu);
            Push(memHist, memPct);

            F<TextBlock>("OvCpu").Text = cpu.ToString("0") + "%";
            F<TextBlock>("OvMem").Text = memPct.ToString("0") + "%";
            F<TextBlock>("OvMemSub").Text = Fmt.Bytes(used) + " used of " + Fmt.Bytes(total);
            F<TextBlock>("CleanMemUse").Text = Fmt.Bytes(used) + " of " + Fmt.Bytes(total);
            DrawSparks();

            if (tick % 3 == 1)
            {
                long standby = MemoryTools.StandbyBytes();
                F<TextBlock>("OvCache").Text = Fmt.Bytes(standby);
                F<TextBlock>("CleanCache").Text = Fmt.Bytes(standby);
            }
            if (tick % 10 == 1)
            {
                try
                {
                    string root = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
                    var d = new DriveInfo(root);
                    double free = d.AvailableFreeSpace, size = d.TotalSize;
                    F<TextBlock>("OvDiskTitle").Text = "System drive (" + root.TrimEnd('\\') + ")";
                    F<TextBlock>("OvDisk").Text = Fmt.Bytes(free) + " free";
                    F<TextBlock>("OvDiskSub").Text = "of " + Fmt.Bytes(size) + " · " + ((size - free) / size * 100).ToString("0") + "% used";
                    var bar = F<ProgressBar>("OvDiskBar");
                    bar.Value = (size - free) / size * 100;
                    bar.Foreground = bar.Value > 90 ? Palette.Red : bar.Value > 75 ? Palette.Amber : (Brush)Window.FindResource("Accent");
                }
                catch { }
                var up = TimeSpan.FromMilliseconds(Native.GetTickCount64());
                F<TextBlock>("OvUptime").Text = (up.Days > 0 ? up.Days + "d " : "") + up.Hours + "h " + up.Minutes + "m";
            }
        }

        static void Push(Queue<double> q, double v)
        {
            q.Enqueue(v);
            while (q.Count > 60) q.Dequeue();
        }

        void DrawSparks()
        {
            DrawSpark(F<Canvas>("CpuSpark"), cpuHist, F<Polyline>("CpuLine"), F<Polygon>("CpuArea"));
            DrawSpark(F<Canvas>("MemSpark"), memHist, F<Polyline>("MemLine"), F<Polygon>("MemArea"));
        }

        static void DrawSpark(Canvas c, Queue<double> data, Polyline line, Polygon area)
        {
            double w = c.ActualWidth, h = c.ActualHeight;
            if (w <= 0 || data.Count < 2) return;
            var pts = new PointCollection();
            double step = w / 59.0;
            int i = 60 - data.Count;
            foreach (var v in data)
            {
                pts.Add(new Point(i * step, h - 1 - Math.Max(0, Math.Min(100, v)) / 100.0 * (h - 2)));
                i++;
            }
            line.Points = pts;
            var ap = new PointCollection(pts);
            ap.Add(new Point(pts[pts.Count - 1].X, h));
            ap.Add(new Point(pts[0].X, h));
            area.Points = ap;
        }

        void UpdateOverviewCounts()
        {
            if (startupItems.Count > 0)
                F<TextBlock>("OvStartup").Text = startupItems.Count(x => x.Enabled) + " of " + startupItems.Count;
            if (services.Count > 0)
            {
                F<TextBlock>("OvServices").Text = services.Count(x => x.IsRunning) + " of " + services.Count;
                F<TextBlock>("OvThird").Text = services.Count(x => x.IsRunning && x.Source == SourceKind.ThirdParty).ToString();
            }
            F<TextBlock>("OvBlocked").Text = FirewallManager.BlockedCount.ToString();
        }

        async void CreateRestorePoint()
        {
            if (!NeedAdmin("Creating a restore point")) return;
            if (!Confirm("Create a System Restore point now?\n\nIt takes up to a minute. Note: Windows creates at most one restore point every 24 hours, so if one was made recently it may skip this one.")) return;
            bool created = false;
            if (!await Do("Creating restore point… (this can take a minute)", () => { created = SystemTools.CreateRestorePoint(); }, null)) return;
            if (created)
            {
                Status("Restore point created. You can return to it from System Properties → System Restore.");
                Info("Restore point created.\n\nIf something goes wrong later, open Start → 'Create a restore point' → System Restore to go back.");
            }
            else
            {
                Status("No new restore point: Windows skipped it.");
                Warn("Windows didn't create a new restore point, because one was already made in the last 24 hours.\n\nYou can still go back to that earlier one: open Start → 'Create a restore point' → System Restore. Changes made since then would be undone too.");
            }
        }

        async void FreeCachedMemory()
        {
            if (!NeedAdmin("Freeing cached memory")) return;
            long before = MemoryTools.StandbyBytes();
            if (await Do("Freeing cached memory…", MemoryTools.PurgeStandby, null))
            {
                long after = MemoryTools.StandbyBytes();
                Status("Freed " + Fmt.Bytes(Math.Max(0, before - after)) + " of cached memory.");
                F<TextBlock>("OvCache").Text = Fmt.Bytes(after);
                F<TextBlock>("CleanCache").Text = Fmt.Bytes(after);
            }
        }

#if SNAPSHOT
        // Test helper: SysPilot.exe --snap <folder> [Page,Page,...] renders the pages to PNG, then exits.
        void StartSnapshots()
        {
            int idx = Array.IndexOf(args, "--snap");
            if (idx < 0 || idx + 1 >= args.Length) return;
            string dir = args[idx + 1];
            Directory.CreateDirectory(dir);
            string[] order = { "Overview", "Processes", "Startup", "Services", "Network", "Network:NetTabFw", "Passwords", "Passwords:PwTabWifi", "Passwords:PwTabWeb", "Devices", "Cleanup" };
            if (idx + 2 < args.Length) { var only = args[idx + 2].Split(','); order = order.Where(o => only.Contains(o)).ToArray(); }
            int step = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
            t.Tick += (s, e) =>
            {
                if (step > 0) Snap(System.IO.Path.Combine(dir, step + "-" + order[step - 1].Replace(":", "-") + ".png"));
                if (step >= order.Length)
                {
                    t.Stop();
                    File.WriteAllText(System.IO.Path.Combine(dir, "done.txt"), "ok");
                    Application.Current.Shutdown();
                    return;
                }
                string[] parts = order[step].Split(':');
                Navigate(parts[0]);
                if (parts.Length > 1) F<RadioButton>(parts[1]).IsChecked = true;
                if (order[step] == "Passwords") SelectFirst(F<DataGrid>("CredGrid"));
                if (order[step] == "Network:NetTabFw") F<TextBox>("FwSearch").Text = "chrome";
                if (order[step] == "Services" && svcView != null) SelectFirst(F<DataGrid>("SvcGrid"));
                if (order[step] == "Startup") SelectFirst(F<DataGrid>("StGrid"));
                if (order[step] == "Processes") SelectFirst(F<DataGrid>("ProcGrid"));
                if (order[step] == "Network") SelectFirst(F<DataGrid>("NetGrid"));
                if (order[step] == "Devices") SelectFirst(F<DataGrid>("DevGrid"));
                if (order[step] == "Cleanup") ScanCleanup();
                step++;
            };
            t.Start();
        }

        void SelectFirst(DataGrid g)
        {
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (g.Items.Count > 0) g.SelectedIndex = 0;
            }));
        }

        void Snap(string file)
        {
            var root = (FrameworkElement)Window.Content;
            var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            root.UpdateLayout();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(Window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            rtb.Render(dv);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(file)) enc.Save(fs);
        }
#endif
    }
}
