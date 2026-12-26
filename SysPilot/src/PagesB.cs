using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SysPilot
{
    public partial class MainController
    {
        // =============== NETWORK ===============
        readonly ObservableCollection<NetItem> nets = new ObservableCollection<NetItem>();
        bool netLoaded;
        string shownPassword;

        void InitNetwork()
        {
            F<DataGrid>("NetGrid").ItemsSource = nets;
            F<DataGrid>("NetGrid").SelectionChanged += (s, e) => UpdateNetDetail();

            F<RadioButton>("NetTabNets").Checked += (s, e) => NetTab(0);
            F<RadioButton>("NetTabFw").Checked += (s, e) => NetTab(1);

            Click("NetBtnRefresh", LoadNetwork);
            Click("NetBtnPrivate", () => SetNetCategory(1));
            Click("NetBtnPublic", () => SetNetCategory(0));
            Click("NetBtnShow", ShowWifiPassword);
            Click("NetBtnCopy", () => CopyWifiPassword(SelectedNet, shownPassword));
            Click("NetBtnForget", ForgetNetwork);
            InitFirewallApps();
        }

        // Copies the password of a Wi-Fi network without showing it on screen.
        async void CopyWifiPassword(NetItem n, string known)
        {
            if (n == null || !n.IsWifi) return;
            string pw = known;
            if (pw == null)
            {
                try { pw = await Task.Run(() => NetworkManager.GetPassword(n)); }
                catch (Exception ex)
                {
                    if (!isAdmin) NeedAdmin("Reading saved Wi-Fi passwords");
                    else Warn(ex.Message);
                    return;
                }
            }
            if (string.IsNullOrEmpty(pw)) { Info("\"" + n.Name + "\" has no saved password (open or company network)."); return; }
            if (CopySecret(pw)) Status("Password for " + n.Name + " copied. It will be cleared from the clipboard in 30 seconds.");
        }

        string copiedSecret;

        // Removes the last copied password from the clipboard, unless something else was copied since.
        void ClearCopiedSecret()
        {
            if (copiedSecret == null) return;
            try { if (Clipboard.ContainsText() && Clipboard.GetText() == copiedSecret) Clipboard.Clear(); } catch { }
            copiedSecret = null;
        }

        // Copies a password so that clipboard history and cloud sync skip it,
        // then clears it after 30 seconds if it is still on the clipboard.
        bool CopySecret(string secret)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, secret);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[] { 0, 0, 0, 0 }));
                data.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(new byte[] { 0, 0, 0, 0 }));
                data.SetData("CanUploadToCloudClipboard", new System.IO.MemoryStream(new byte[] { 0, 0, 0, 0 }));
                Clipboard.SetDataObject(data, true);
            }
            catch (Exception ex) { Warn("Couldn't copy to the clipboard: " + ex.Message); return false; }
            copiedSecret = secret;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (ReferenceEquals(copiedSecret, secret)) ClearCopiedSecret(); // a newer copy has its own timer
            };
            timer.Start();
            return true;
        }

        void NetTab(int i)
        {
            F<FrameworkElement>("NetPaneNets").Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            F<FrameworkElement>("NetPaneFw").Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        async void LoadNetwork()
        {
            netLoaded = true;
            try
            {
                var list = await Run("Reading saved networks…", () => NetworkManager.Load());
                nets.Clear();
                foreach (var n in list) nets.Add(n);
                wifiShown = false;
                RefreshWifiView();
                Status(list.Count + " saved networks.");
            }
            catch (Exception ex) { Status("Couldn't read networks: " + ex.Message); }
            LoadFirewall();
        }

        NetItem SelectedNet { get { return F<DataGrid>("NetGrid").SelectedItem as NetItem; } }

        void UpdateNetDetail()
        {
            var n = SelectedNet;
            HideNetPassword();
            ShowDetail("NetEmpty", "NetDetail", n);
            if (n == null) return;
            F<FrameworkElement>("NetWifiBox").Visibility = n.IsWifi ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("NetBtnPrivate").IsEnabled = n.HasNlm && n.Category != 1;
            F<Button>("NetBtnPublic").IsEnabled = n.HasNlm && n.Category != 0;
            F<Button>("NetBtnForget").IsEnabled = n.IsWifi || !n.Connected;
        }

        async void SetNetCategory(int cat)
        {
            var n = SelectedNet;
            if (n == null || !NeedAdmin("Changing the network profile")) return;
            if (cat == 1 && !Confirm("Make \"" + n.Name + "\" a Private network?\n\nOther devices on this network will be able to find your PC. Only do this for your home or work network.")) return;
            if (await Do("Changing network profile…", () => NetworkManager.SetCategory(n, cat), "\"" + n.Name + "\" is now a " + (cat == 1 ? "Private" : "Public") + " network."))
                UpdateNetDetail();
        }

        void HideNetPassword()
        {
            shownPassword = null;
            F<TextBlock>("NetPassword").Text = "••••••••••";
            F<Button>("NetBtnShow").Content = "Show";
        }

        async void ShowWifiPassword()
        {
            var n = SelectedNet;
            if (n == null || !n.IsWifi) return;
            if (shownPassword != null) { HideNetPassword(); return; }
            try
            {
                string pw = await Task.Run(() => NetworkManager.GetPassword(n));
                if (SelectedNet != n || currentPage != "Network") return; // the user moved on meanwhile
                if (pw == null) { F<TextBlock>("NetPassword").Text = "(no password — open network or company login)"; return; }
                shownPassword = pw;
                F<TextBlock>("NetPassword").Text = pw;
                F<Button>("NetBtnShow").Content = "Hide";
            }
            catch (Exception ex)
            {
                if (!isAdmin) NeedAdmin("Showing saved Wi-Fi passwords");
                else Warn(ex.Message);
            }
        }

        async void ForgetNetwork()
        {
            var n = SelectedNet;
            if (n == null) return;
            if (!NeedAdmin("Forgetting networks")) return;
            string live = n.Connected ? "\n\nYou're connected to it right now, so the PC will disconnect immediately." : "";
            if (!Confirm("Forget \"" + n.Name + "\"?\n\nWindows will remove its saved password and settings. You'll need to enter the password again to reconnect." + live, true)) return;
            if (await Do("Forgetting " + n.Name + "…", () => NetworkManager.Forget(n), "Forgot \"" + n.Name + "\"."))
                LoadNetwork();
        }

        // =============== DEVICES ===============
        readonly ObservableCollection<DevItem> devices = new ObservableCollection<DevItem>();
        ICollectionView devView;
        bool devLoaded;

        void InitDevices()
        {
            var grid = F<DataGrid>("DevGrid");
            devView = Bind(grid, devices, DevFilter);
            grid.SelectionChanged += (s, e) => UpdateDevDetail();
            F<TextBox>("DevSearch").TextChanged += (s, e) => RefreshDevView();
            F<ComboBox>("DevType").SelectionChanged += (s, e) => RefreshDevView();
            F<ComboBox>("DevState").SelectionChanged += (s, e) => RefreshDevView();
            Click("DevBtnRefresh", LoadDevices);
            Click("DevBtnForget", ForgetDevice);
        }

        DevItem SelectedDev { get { return F<DataGrid>("DevGrid").SelectedItem as DevItem; } }

        bool DevFilter(object o)
        {
            var d = (DevItem)o;
            string q = F<TextBox>("DevSearch").Text.Trim();
            if (q.Length > 0 && !Has(d.Name, q) && !Has(d.Maker, q) && !Has(d.Category, q)) return false;
            int t = F<ComboBox>("DevType").SelectedIndex;
            if (t > 0)
            {
                bool ok = d.CategoryIndex == t;
                if (t == 2 && (d.Glyph == "" || d.Glyph == "")) ok = true;
                if (t == 3 && (d.Glyph == "" || d.Glyph == "")) ok = true;
                if (!ok) return false;
            }
            int st = F<ComboBox>("DevState").SelectedIndex;
            if (st == 1 && !d.IsConnectedNow) return false;
            if (st == 2 && d.IsConnectedNow) return false;
            return true;
        }

        void RefreshDevView()
        {
            devView.Refresh();
            F<TextBlock>("DevCount").Text = "Showing " + Count(devView) + " of " + devices.Count;
        }

        async void LoadDevices()
        {
            devLoaded = true;
            try
            {
                var list = await Run("Reading devices…", () => DeviceManager.Load());
                devices.Clear();
                foreach (var d in list) devices.Add(d);
                RefreshDevView();
                Status("Found " + list.Count + " devices (" + list.Count(x => x.BtAddress != 0) + " Bluetooth).");
            }
            catch (Exception ex) { Status("Couldn't read devices: " + ex.Message); }
        }

        void UpdateDevDetail()
        {
            var d = SelectedDev;
            ShowDetail("DevEmpty", "DevDetail", d);
            if (d == null) return;
            string note;
            bool canForget = d.BtAddress != 0 || !d.Present;
            if (d.BtAddress != 0) note = "Unpairs the device. To use it again, put it in pairing mode and add it from Windows Bluetooth settings.";
            else if (d.Present) note = "This device is connected and in use, so SysPilot won't remove it (removing an in-use keyboard, mouse, screen or speaker can leave you without it). Unplug it first, refresh, then forget it.";
            else note = "Removes this saved device from Windows. If you connect it again, Windows simply sets it up from scratch.";
            F<TextBlock>("DevForgetNote").Text = note;
            F<Button>("DevBtnForget").IsEnabled = canForget;
        }

        async void ForgetDevice()
        {
            var d = SelectedDev;
            if (d == null) return;
            if (d.BtAddress == 0 && d.Present) { UpdateDevDetail(); return; } // in-use wired/built-in devices are never removed
            if (!NeedAdmin("Forgetting devices")) return;
            string extra = d.BtAddress != 0 && d.BtConnected
                ? "\n\nIt's connected right now and will disconnect immediately."
                : "";
            if (d.BtAddress != 0 && d.BtConnected && DeviceManager.IsInputDevice(d))
                extra = "\n\nWARNING: this is a connected Bluetooth " + (d.Category ?? "input device").Replace("Bluetooth · ", "").ToLowerInvariant() +
                        ". If it's the only one you use, you won't be able to control the PC to pair it again. Make sure you have a wired or other keyboard and mouse first.";
            if (!Confirm("Forget \"" + d.Name + "\"?" + extra, true)) return;
            if (await Do("Forgetting " + d.Name + "…", () => DeviceManager.Forget(d), "Forgot " + d.Name + "."))
            {
                devices.Remove(d);
                RefreshDevView();
            }
        }

        // =============== CLEANUP ===============
        List<CleanItem> cleanItems;
        bool scanning, cleaning, cleanScanned;

        void InitCleanup()
        {
            cleanItems = Cleaner.Categories();
            foreach (var c in cleanItems) c.PropertyChanged += (s, e) => { if (e.PropertyName == "IsChecked" || e.PropertyName == "Size") UpdateCleanTotal(); };
            var list = F<ItemsControl>("CleanList");
            list.ItemsSource = cleanItems;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                var c = b != null ? b.Tag as CleanItem : null;
                if (c != null && c.OpenFolder != null)
                {
                    try { System.Diagnostics.Process.Start(PathUtil.Explorer, "\"" + c.OpenFolder + "\""); } catch { }
                }
            }));
            Click("CleanBtnScan", ScanCleanup);
            Click("CleanBtnClean", CleanSelected);
            Click("CleanBtnFreeMem", FreeCachedMemory);
            Click("CleanBtnTrim", async () =>
            {
                if (!NeedAdmin("Trimming app memory")) return;
                var m1 = SystemStats.Memory();
                if (await Do("Trimming app memory…", MemoryTools.EmptyWorkingSets, null))
                {
                    var m2 = SystemStats.Memory();
                    long freed = (long)m2.ullAvailPhys - (long)m1.ullAvailPhys;
                    Status("Trimmed app memory" + (freed > 0 ? " — " + Fmt.Bytes(freed) + " more RAM available now." : "."));
                }
            });
            Click("CleanBtnDns", () =>
            {
                try { Native.DnsFlushResolverCache(); Status("DNS cache flushed. Websites will be looked up fresh."); }
                catch (Exception ex) { Warn(ex.Message); }
            });
            Click("CleanBtnRestore", CreateRestorePoint);
            F<CheckBox>("CleanRecentOnly").Click += (s, e) => { if (cleanItems.Any(c => c.Size >= 0)) ScanCleanup(); };
        }

        void UpdateCleanTotal()
        {
            var sel = cleanItems.Where(c => c.IsChecked && c.Size > 0).ToList();
            bool anyScanned = cleanItems.Any(c => c.Size >= 0);
            F<TextBlock>("CleanTotal").Text = anyScanned ? Fmt.Bytes(sel.Sum(c => c.Size)) : "–";
            F<TextBlock>("CleanTotalSub").Text = anyScanned
                ? "can be freed from " + cleanItems.Count(c => c.IsChecked) + " selected items"
                : "Click Scan to measure";
        }

        // Only one scan or clean at a time, and no changed options halfway through.
        void UpdateCleanButtons()
        {
            bool free = !scanning && !cleaning;
            F<Button>("CleanBtnScan").IsEnabled = free;
            F<Button>("CleanBtnClean").IsEnabled = free;
            F<CheckBox>("CleanRecentOnly").IsEnabled = free;
        }

        // Measures one item and shows the result, or the reason it couldn't be measured.
        async Task Measure(CleanItem item, bool keep)
        {
            var r = await Task.Run(() => Cleaner.Scan(item, keep));
            item.Files = r.Files;
            item.Size = r.Note == null ? r.Bytes : -1;
            if (r.Note != null) item.State = r.Note;
        }

        async void ScanCleanup()
        {
            if (scanning || cleaning) return;
            scanning = cleanScanned = true;
            UpdateCleanButtons();
            bool keep = F<CheckBox>("CleanRecentOnly").IsChecked == true;
            Busy(true, "Scanning for junk files…");
            F<TextBlock>("CleanTotalSub").Text = "Measuring…";
            try
            {
                foreach (var c in cleanItems) c.State = "scanning";
                foreach (var c in cleanItems)
                {
                    try
                    {
                        await Measure(c, keep);
                        if (c.State == "scanning") c.State = null; // otherwise it holds the reason it wasn't measured
                    }
                    catch (Exception ex) { Program.Log(ex); c.State = "Couldn't be scanned"; }
                }
                Status("Scan finished: " + Fmt.Bytes(cleanItems.Sum(c => Math.Max(0, c.Size))) + " found in total.");
            }
            finally { scanning = false; Busy(false); UpdateCleanButtons(); UpdateCleanTotal(); }
        }

        async void CleanSelected()
        {
            if (scanning || cleaning) return;
            var sel = cleanItems.Where(c => c.IsChecked).ToList();
            if (sel.Count == 0) { Info("Tick at least one item to clean."); return; }
            if (!isAdmin && sel.Any(c => c.Key != "usertemp" && c.Key != "browsers" && c.Key != "thumbs" && c.Key != "shader" && c.Key != "recycle"))
            {
                if (!Confirm("Some selected items are system folders and need administrator rights. Without them only your own files will be cleaned.\n\nContinue anyway? (Choose No to restart as administrator.)"))
                {
                    Elevate();
                    return;
                }
            }
            string list = string.Join("\n", sel.Select(c => "• " + c.Title + (c.Size >= 0 ? "  (" + Fmt.Bytes(c.Size) + ")" : "")));
            if (!Confirm("Permanently delete these files?\n\n" + list + "\n\nDeleted files don't go to the Recycle Bin. Files in use are skipped.", true)) return;
            bool keep = F<CheckBox>("CleanRecentOnly").IsChecked == true;
            IntPtr hwnd = new WindowInteropHelper(Window).Handle;
            long total = 0; int deleted = 0, skipped = 0;
            var notes = new List<string>();
            cleaning = true;
            UpdateCleanButtons();
            Busy(true, "Cleaning…");
            try
            {
                foreach (var c in sel)
                {
                    var item = c;
                    item.State = "Cleaning…";
                    try // a problem with one item must not stop the others
                    {
                        var r = await Task.Run(() => Cleaner.Clean(item, keep, hwnd));
                        total += r.Bytes; deleted += r.Files; skipped += r.Skipped;
                        item.State = r.Note ?? "Freed " + Fmt.Bytes(r.Bytes) + (r.Skipped > 0 ? " · " + r.Skipped + " in use" : "");
                        if (r.Note != null) notes.Add(item.Title + ": " + r.Note);
                        await Measure(item, keep);
                    }
                    catch (Exception ex)
                    {
                        Program.Log(ex);
                        item.State = "Couldn't be cleaned";
                        notes.Add(item.Title + ": " + ex.Message);
                    }
                }
            }
            finally { cleaning = false; Busy(false); UpdateCleanButtons(); }
            UpdateCleanTotal();
            Status("Freed " + Fmt.Bytes(total) + " (" + deleted.ToString("N0") + " files deleted" + (skipped > 0 ? ", " + skipped.ToString("N0") + " in use or protected" : "") + ").");
            Info("Done! Freed " + Fmt.Bytes(total) + ".\n\n" + deleted.ToString("N0") + " files deleted." +
                 (skipped > 0 ? "\n" + skipped.ToString("N0") + " files were in use or protected and were skipped — that's normal." : "") +
                 (notes.Count > 0 ? "\n\nNot cleaned:\n• " + string.Join("\n• ", notes) : ""));
        }
    }
}
