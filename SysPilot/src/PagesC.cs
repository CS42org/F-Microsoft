using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SysPilot
{
    public partial class MainController
    {
        // =============== INTERNET ACCESS FOR APPS (firewall) ===============
        readonly ObservableCollection<AppEntry> fwApps = new ObservableCollection<AppEntry>();
        ICollectionView fwView;
        bool fwLoading, fwReloadQueued;
        string fwSelectAfterLoad, fwInfoText;

        void InitFirewallApps()
        {
            var grid = F<DataGrid>("FwGrid");
            fwView = Bind(grid, fwApps, FwFilter);
            grid.SelectionChanged += (s, e) => UpdateFwDetail();
            F<TextBox>("FwSearch").TextChanged += (s, e) => RefreshFwView();
            F<ComboBox>("FwFilter").SelectionChanged += (s, e) => RefreshFwView();
            Click("FwBtnBrowse", BlockAppFromFile);
            Click("FwBtnToggle", () => ToggleBlock(SelectedFwApp));
            Click("FwBtnOpen", () => { var a = SelectedFwApp; if (a != null) OpenLocation(a.FilePath); });
        }

        AppEntry SelectedFwApp { get { return F<DataGrid>("FwGrid").SelectedItem as AppEntry; } }

        bool FwFilter(object o)
        {
            var a = (AppEntry)o;
            string q = F<TextBox>("FwSearch").Text.Trim();
            if (q.Length > 0 && !Has(a.Name, q) && !Has(a.Publisher, q) && !Has(a.FilePath, q)) return false;
            switch (F<ComboBox>("FwFilter").SelectedIndex)
            {
                case 1: return a.Blocked;
                case 2: return !a.Blocked;
                case 3: return a.Running;
            }
            return true;
        }

        void RefreshFwView()
        {
            if (fwView == null) return;
            fwView.Refresh();
            int shown = Count(fwView);
            F<TextBlock>("FwCount").Text = fwLoading && fwApps.Count == 0
                ? "Finding apps…"
                : "Showing " + shown + " of " + fwApps.Count + " apps · " + fwApps.Count(x => x.Blocked) + " blocked";
            F<TextBlock>("FwEmpty").Visibility = shown == 0 && !fwLoading ? Visibility.Visible : Visibility.Collapsed;
        }

        // Reads SysPilot's firewall rules and finds the installed and running apps that can be blocked.
        async void LoadFirewall()
        {
            if (fwLoading) { fwReloadQueued = true; return; }
            fwLoading = true;
            RefreshFwView();
            try
            {
                var sel = SelectedFwApp;
                string selPath = fwSelectAfterLoad ?? (sel != null ? sel.FilePath : null);
                bool forceShow = fwSelectAfterLoad != null;
                fwSelectAfterLoad = null;
                var apps = await Task.Run(() =>
                {
                    var rules = FirewallManager.Load();
                    return AppFinder.Find(AppFinder.RunningPaths(), rules);
                });
                fwApps.Clear();
                foreach (var a in apps) fwApps.Add(a);
                if (forceShow)
                {
                    F<TextBox>("FwSearch").Text = "";
                    F<ComboBox>("FwFilter").SelectedIndex = 0;
                }
                if (selPath != null)
                {
                    var again = fwApps.FirstOrDefault(x => string.Equals(x.FilePath, selPath, StringComparison.OrdinalIgnoreCase));
                    if (again != null)
                    {
                        var grid = F<DataGrid>("FwGrid");
                        grid.SelectedItem = again;
                        try { grid.ScrollIntoView(again); } catch { }
                    }
                }
                bool off = await Task.Run(() => FirewallManager.FirewallOff());
                if (fwInfoText == null) fwInfoText = F<TextBlock>("FwInfo").Text;
                F<TextBlock>("FwInfo").Text = off
                    ? "Windows Firewall is turned off for the network you're using (or replaced by another security app), so blocks added here may not take effect."
                    : fwInfoText;
                RefreshBlockedFlags();
                UpdateOverviewCounts();
                VerifySignatures(apps, null);
            }
            catch (Exception ex) { Status("Couldn't read firewall rules: " + ex.Message); }
            finally
            {
                fwLoading = false;
                RefreshFwView();
                UpdateFwDetail();
                if (fwReloadQueued) { fwReloadQueued = false; LoadFirewall(); }
            }
        }

        void UpdateFwDetail()
        {
            var a = SelectedFwApp;
            ShowDetail("FwNone", "FwDetail", a);
            if (a == null) return;
            bool exists = a.Meta != null && a.Meta.Exists;
            bool refused = !a.Blocked && a.RefusedReason != null;
            var btn = F<Button>("FwBtnToggle");
            btn.IsEnabled = a.Blocked || (!refused && exists);
            btn.Style = (Style)Window.FindResource(a.Blocked ? "BtnBase" : "Primary");
            F<TextBlock>("FwBtnToggleText").Text = a.Blocked ? "Allow internet access again" : "Block internet access";
            F<TextBlock>("FwBtnToggleIcon").Text = a.Blocked ? "" : "";
            string note;
            if (refused) note = a.RefusedReason;
            else if (a.Blocked) note = "Windows Firewall stops this app sending or receiving anything over the network or internet.";
            else if (!exists) note = "The program file can't be found, so it can't be blocked.";
            else note = "Adds Windows Firewall rules for this program file. The app still opens, but can't connect to the network or internet. You can allow it again any time.";
            string path = a.FilePath ?? "";
            if (!a.Blocked && exists && path.IndexOf("\\app-", StringComparison.OrdinalIgnoreCase) >= 0)
                note += " This app installs each update into a new folder, so you may need to block it again after it updates.";
            if (!a.Blocked && exists && path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0)
                note += " Microsoft Store apps may not be fully blocked by a program rule.";
            F<TextBlock>("FwToggleNote").Text = note;
        }

        // Still available for programs that aren't in the list.
        async void BlockAppFromFile()
        {
            if (!NeedAdmin("Changing Windows Firewall")) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose the program to block from the internet",
                Filter = "Programs (*.exe)|*.exe",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };
            if (dlg.ShowDialog(Window) != true) return;
            string path = dlg.FileName;
            var m = MetaCache.Get(path, true);
            string name = m != null && !string.IsNullOrWhiteSpace(m.Description) ? m.Description.Trim() : Path.GetFileNameWithoutExtension(path);
            if (FirewallManager.IsBlocked(path)) { Info(name + " is already blocked."); fwSelectAfterLoad = path; LoadFirewall(); return; }
            string refusal = FirewallManager.BlockRefusal(path);
            if (refusal != null) { Info(refusal); return; }
            if (!Confirm("Block \"" + name + "\" from the network and internet?\n\n" + path +
                         "\n\nThe app will still open, but can't connect. You can allow it again any time.")) return;
            if (await Do("Adding firewall block…", () => FirewallManager.Block(path, name), name + " is now blocked from the internet."))
            {
                fwSelectAfterLoad = path;
                LoadFirewall();
            }
        }

        // =============== PASSWORDS ===============
        readonly ObservableCollection<CredItem> creds = new ObservableCollection<CredItem>();
        readonly ObservableCollection<BrowserInfo> browsers = new ObservableCollection<BrowserInfo>();
        ICollectionView credView;
        ListCollectionView wifiView;
        bool pwLoaded, wifiShown;
        string shownCredPassword;

        void InitPasswords()
        {
            F<RadioButton>("PwTabWin").Checked += (s, e) => PwTab(0);
            F<RadioButton>("PwTabWifi").Checked += (s, e) => PwTab(1);
            F<RadioButton>("PwTabWeb").Checked += (s, e) => PwTab(2);
            Click("PwBtnRefresh", LoadPasswords);

            var cg = F<DataGrid>("CredGrid");
            credView = Bind(cg, creds, CredFilter);
            cg.SelectionChanged += (s, e) => UpdateCredDetail();
            F<TextBox>("CredSearch").TextChanged += (s, e) => RefreshCredView();
            F<ComboBox>("CredType").SelectionChanged += (s, e) => RefreshCredView();
            Click("CredBtnAdd", AddCred);
            Click("CredBtnEdit", EditCred);
            Click("CredBtnShow", ShowCredPassword);
            Click("CredBtnCopy", () =>
            {
                if (shownCredPassword == null) ShowCredPassword();
                if (shownCredPassword != null && CopySecret(shownCredPassword)) Status("Password copied. It will be cleared from the clipboard in 30 seconds.");
            });
            Click("CredBtnDelete", DeleteCred);

            wifiView = new ListCollectionView(nets) { Filter = WifiFilter };
            F<DataGrid>("WifiGrid").ItemsSource = wifiView;
            F<TextBox>("WifiSearch").TextChanged += (s, e) => RefreshWifiView();
            Click("WifiBtnShowAll", ToggleAllWifiPasswords);
            Click("WifiBtnCopy", CopySelectedWifi);

            var bl = F<ItemsControl>("BrowserList");
            bl.ItemsSource = browsers;
            bl.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                var info = b != null ? b.DataContext as BrowserInfo : null;
                if (info == null) return;
                try
                {
                    UserLauncher.Start(info.Exe, info.Url);
                    Status("Opening " + info.Name + "'s saved passwords. The browser may ask for your Windows PIN or password.");
                }
                catch (Exception ex) { Warn("Couldn't open " + info.Name + ": " + ex.Message); }
            }));
            Click("PwBtnCredMgr", () =>
            {
                try { Process.Start(Path.Combine(Environment.SystemDirectory, "control.exe"), "/name Microsoft.CredentialManager"); }
                catch (Exception ex) { Warn(ex.Message); }
            });
        }

        void PwTab(int i)
        {
            F<FrameworkElement>("PwPaneWin").Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            F<FrameworkElement>("PwPaneWifi").Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            F<FrameworkElement>("PwPaneWeb").Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        }

        async void LoadPasswords()
        {
            pwLoaded = true;
            HideSecrets();
            await LoadCreds(null);
            try
            {
                var br = await Task.Run(() => BrowserFinder.Find());
                browsers.Clear();
                foreach (var b in br) browsers.Add(b);
                F<TextBlock>("BrowserNone").Visibility = br.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Program.Log(ex); }
            LoadNetwork(); // Wi-Fi list
        }

        async Task LoadCreds(CredItem select)
        {
            try
            {
                var sel = select ?? SelectedCred;
                string key = sel != null ? sel.Type + "|" + sel.Target : null;
                var cl = await Run("Reading saved logins…", () => CredentialManager.Load());
                creds.Clear();
                foreach (var c in cl) creds.Add(c);
                RefreshCredView();
                if (key != null)
                {
                    var again = creds.FirstOrDefault(x => string.Equals(x.Type + "|" + x.Target, key, StringComparison.OrdinalIgnoreCase));
                    if (again != null) F<DataGrid>("CredGrid").SelectedItem = again;
                }
                Status(cl.Count + " saved Windows logins.");
            }
            catch (Exception ex) { Status("Couldn't read saved logins: " + ex.Message); }
        }

        // Passwords on screen are hidden again whenever the user leaves the Passwords page.
        void HideSecrets()
        {
            if (shownPassword != null) HideNetPassword();
            if (wifiShown) HideWifiPasswords();
            if (shownCredPassword != null)
            {
                shownCredPassword = null;
                F<TextBlock>("CredPassword").Text = "••••••••••";
                F<Button>("CredBtnShow").Content = "Show";
            }
        }

        // ---- Windows Credential Manager ----
        CredItem SelectedCred { get { return F<DataGrid>("CredGrid").SelectedItem as CredItem; } }

        bool CredFilter(object o)
        {
            var c = (CredItem)o;
            string q = F<TextBox>("CredSearch").Text.Trim();
            if (q.Length > 0 && !Has(c.Target, q) && !Has(c.UserName, q) && !Has(c.RawTarget, q)) return false;
            int t = F<ComboBox>("CredType").SelectedIndex;
            return t <= 0 || c.Category == t;
        }

        void RefreshCredView()
        {
            if (credView == null) return;
            credView.Refresh();
            F<TextBlock>("CredCount").Text = "Showing " + Count(credView) + " of " + creds.Count;
        }

        void UpdateCredDetail()
        {
            var c = SelectedCred;
            shownCredPassword = null;
            F<TextBlock>("CredPassword").Text = "••••••••••";
            F<Button>("CredBtnShow").Content = "Show";
            ShowDetail("CredEmpty", "CredDetail", c);
            if (c == null) return;
            F<FrameworkElement>("CredPassBox").Visibility = c.HasReadablePassword ? Visibility.Visible : Visibility.Collapsed;
            string noPass = c.HasReadablePassword ? ""
                : c.Category == 2 ? "Windows never shows passwords saved for network computers, not even to administrators. You can still change it."
                : c.Category == 3 ? "This is a sign-in token Windows manages, not a password you can view."
                : "No readable password is saved for this login.";
            var np = F<TextBlock>("CredNoPass");
            np.Text = noPass;
            np.Visibility = noPass.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("CredBtnEdit").Visibility = c.CanEdit ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("CredDeleteNote").Text = c.Category == 3
                ? "Windows, OneDrive, Office or a work network uses this login. Removing it can sign you out."
                : c.Category == 2
                    ? "After removing it, Windows asks for the password next time you open that computer's shared folders or Remote Desktop."
                    : "After removing it, the app or site asks you to sign in again.";
        }

        void ShowCredPassword()
        {
            var c = SelectedCred;
            if (c == null) return;
            if (shownCredPassword != null)
            {
                shownCredPassword = null;
                F<TextBlock>("CredPassword").Text = "••••••••••";
                F<Button>("CredBtnShow").Content = "Show";
                return;
            }
            try
            {
                shownCredPassword = CredentialManager.ReadPassword(c);
                F<TextBlock>("CredPassword").Text = shownCredPassword.Length == 0 ? "(empty)" : shownCredPassword;
                F<Button>("CredBtnShow").Content = "Hide";
            }
            catch (Exception ex) { F<TextBlock>("CredPassword").Text = ex.Message; }
        }

        void DeleteCred()
        {
            var c = SelectedCred;
            if (c == null) return;
            string msg = c.Category == 3
                ? "\"" + c.Target + "\" is used by Windows, your Microsoft account or a work network.\n\nRemoving it can sign you out of OneDrive, Office, Teams, the Microsoft Store or network drives, and they may stop syncing until you sign in again.\n\nOnly remove it if you are fixing a sign-in problem.\n\nFull name: " + c.RawTarget + "\n\nRemove it anyway?"
                : c.Category == 2
                    ? "Remove the saved login for the network computer \"" + c.Target + "\"?\n\nFull name: " + c.RawTarget + "\n\nWindows will ask for the user name and password next time you connect to it."
                    : "Remove the saved login for \"" + c.Target + "\"?\n\nFull name: " + c.RawTarget + "\n\nThe app or site will ask you to sign in again. This can't be undone, so make sure you know the password.";
            if (!Confirm(msg, true)) return;
            try
            {
                CredentialManager.Delete(c);
                creds.Remove(c);
                RefreshCredView();
                Status("Removed saved login for " + c.Target + ".");
            }
            catch (Exception ex) { Warn(ex.Message); }
        }

        async void EditCred()
        {
            var c = SelectedCred;
            if (c == null) return;
            if (!c.CanEdit) { Info("Windows manages this login itself, so SysPilot doesn't change it."); return; }
            string pw = "";
            if (c.Type == 1 && c.HasReadablePassword)
            {
                try { pw = CredentialManager.ReadPassword(c); }
                catch (Exception ex) { Info("This login can't be edited: " + ex.Message); return; }
            }
            var f = ShowLoginDialog("Change saved login", new LoginForm { Target = c.RawTarget, Type = c.Type, User = c.UserName == "—" ? "" : c.UserName, Password = pw }, false, c.Target);
            if (f == null) return;
            string target = c.RawTarget; int type = c.Type;
            if (await Do("Saving login…", () => CredentialManager.Save(target, type, f.User, f.Password, false), "Saved changes to " + c.Target + "."))
                await LoadCreds(c);
        }

        async void AddCred()
        {
            var f = ShowLoginDialog("Add a login", new LoginForm(), true, null);
            if (f == null) return;
            var existing = creds.FirstOrDefault(x => x.Type == f.Type && (string.Equals(x.Target, f.Target, StringComparison.OrdinalIgnoreCase) || string.Equals(x.RawTarget, f.Target, StringComparison.OrdinalIgnoreCase)));
            if (existing != null)
            {
                if (!existing.CanEdit) { Info("Windows already keeps its own login under this name, so SysPilot won't replace it."); return; }
                if (!Confirm("A saved login for \"" + existing.Target + "\" already exists.\n\nReplace its user name and password?", true)) return;
            }
            string target = existing != null ? existing.RawTarget : f.Target;
            bool isNew = existing == null;
            if (await Do("Saving login…", () => CredentialManager.Save(target, f.Type, f.User, f.Password, isNew), "Saved a login for " + f.Target + "."))
            {
                F<TextBox>("CredSearch").Text = "";
                F<ComboBox>("CredType").SelectedIndex = 0;
                await LoadCreds(new CredItem { RawTarget = target, Target = f.Target, Type = f.Type });
            }
        }

        class LoginForm { public string Target = "", User = "", Password = ""; public int Type = 1; }

        TextBlock FormLabel(string text)
        {
            var t = new TextBlock { Text = text };
            var st = Window.TryFindResource("Label") as Style;
            if (st != null) t.Style = st; else { t.Margin = new Thickness(0, 14, 0, 4); t.FontSize = 11; }
            return t;
        }

        TextBlock FormNote(string text)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            var st = Window.TryFindResource("Small") as Style;
            if (st != null) t.Style = st;
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        // A small window for adding or changing a login. Returns null if cancelled.
        LoginForm ShowLoginDialog(string title, LoginForm init, bool isNew, string displayTarget)
        {
            var dlg = new System.Windows.Window
            {
                Title = title,
                Owner = Window,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Background = Brushes.White,
                FontFamily = Window.FontFamily,
                FontSize = Window.FontSize
            };
            foreach (var key in Window.Resources.Keys) dlg.Resources[key] = Window.Resources[key];

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold });
            RadioButton rApp = null, rNet = null;
            TextBox tTarget = null;
            if (isNew)
            {
                root.Children.Add(FormLabel("SAVE FOR"));
                rApp = new RadioButton { Content = "A website or app", IsChecked = init.Type != 2, GroupName = "logintype", Margin = new Thickness(0, 2, 0, 6) };
                rNet = new RadioButton { Content = "A network computer (shared folders, NAS, Remote Desktop)", IsChecked = init.Type == 2, GroupName = "logintype" };
                root.Children.Add(rApp);
                root.Children.Add(rNet);
                root.Children.Add(FormLabel("ADDRESS OR NAME"));
                tTarget = new TextBox { Text = init.Target ?? "", Padding = new Thickness(6, 5, 6, 5) };
                root.Children.Add(tTarget);
                root.Children.Add(FormNote("Website or app: its address or name, for example github.com. Network computer: its name or IP address, for example NAS or 192.168.1.20. For Remote Desktop, type TERMSRV/ and then the computer name."));
            }
            else
            {
                root.Children.Add(FormLabel("SAVED FOR"));
                root.Children.Add(new TextBlock { Text = displayTarget ?? init.Target, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            }
            root.Children.Add(FormLabel("USER NAME"));
            var tUser = new TextBox { Text = init.User ?? "", Padding = new Thickness(6, 5, 6, 5) };
            root.Children.Add(tUser);
            root.Children.Add(FormLabel(isNew ? "PASSWORD" : "PASSWORD (change it here)"));
            var pBox = new PasswordBox { Password = init.Password ?? "", Padding = new Thickness(6, 5, 6, 5) };
            var tPass = new TextBox { Visibility = Visibility.Collapsed, FontFamily = new FontFamily("Consolas"), Padding = new Thickness(6, 5, 6, 5) };
            var passGrid = new Grid();
            passGrid.Children.Add(pBox);
            passGrid.Children.Add(tPass);
            root.Children.Add(passGrid);
            var show = new CheckBox { Content = "Show password", Margin = new Thickness(0, 8, 0, 0) };
            show.Checked += (s, e) => { tPass.Text = pBox.Password; pBox.Visibility = Visibility.Collapsed; tPass.Visibility = Visibility.Visible; };
            show.Unchecked += (s, e) => { pBox.Password = tPass.Text; tPass.Text = ""; tPass.Visibility = Visibility.Collapsed; pBox.Visibility = Visibility.Visible; };
            root.Children.Add(show);
            if (!isNew && init.Type == 2)
                root.Children.Add(FormNote("Windows doesn't show the current password for network computers. Type the new one."));
            var err = new TextBlock { Foreground = Palette.RedFg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
            root.Children.Add(err);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
            var save = new Button { Content = isNew ? "Add login" : "Save changes", IsDefault = true, MinWidth = 120, Margin = new Thickness(8, 0, 0, 0) };
            var primary = Window.TryFindResource("Primary") as Style;
            if (primary != null) save.Style = primary;
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            root.Children.Add(buttons);

            LoginForm result = null;
            save.Click += (s, e) =>
            {
                string pw = show.IsChecked == true ? tPass.Text : pBox.Password;
                int type = isNew ? (rNet.IsChecked == true ? 2 : 1) : init.Type;
                string target = isNew ? tTarget.Text.Trim() : init.Target;
                string user = tUser.Text.Trim();
                string problem = null;
                if (string.IsNullOrEmpty(target)) problem = "Type the website, app or computer name.";
                else if (target.Length > 256) problem = "That name is too long.";
                else if (type == 2 && user.Length == 0) problem = "Network computers need a user name.";
                else if (pw.Length == 0 && (isNew || type == 2)) problem = "Type the password.";
                else if (pw.Length > 1000) problem = "That password is too long.";
                if (problem != null) { err.Text = problem; err.Visibility = Visibility.Visible; return; }
                result = new LoginForm { Target = target, Type = type, User = user, Password = pw };
                dlg.DialogResult = true;
            };
            dlg.Content = root;
            dlg.Loaded += (s, e) => { if (isNew) tTarget.Focus(); else tUser.Focus(); };
            try { dlg.ShowDialog(); }
            finally { tPass.Text = ""; pBox.Clear(); }
            return result;
        }

        // ---- Wi-Fi passwords ----
        bool WifiFilter(object o)
        {
            var n = (NetItem)o;
            if (!n.IsWifi) return false;
            string q = F<TextBox>("WifiSearch").Text.Trim();
            return q.Length == 0 || Has(n.Name, q);
        }

        void RefreshWifiView()
        {
            if (wifiView == null) return;
            wifiView.Refresh();
            int shown = Count(wifiView), total = nets.Count(x => x.IsWifi);
            F<TextBlock>("WifiCount").Text = "Showing " + shown + " of " + total + " Wi-Fi networks";
            F<TextBlock>("WifiEmpty").Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("WifiBtnShowAllText").Text = wifiShown ? "Hide passwords" : "Show all passwords";
        }

        void HideWifiPasswords()
        {
            foreach (var n in nets) n.HidePassword();
            wifiShown = false;
            RefreshWifiView();
        }

        async void ToggleAllWifiPasswords()
        {
            if (wifiShown) { HideWifiPasswords(); return; }
            if (!NeedAdmin("Showing saved Wi-Fi passwords")) return;
            var list = nets.Where(n => n.IsWifi).ToList();
            if (list.Count == 0) return;
            var res = await Run("Reading Wi-Fi passwords…", () => list.Select(n =>
            {
                try { return NetworkManager.GetPassword(n) ?? ""; }
                catch { return (string)null; }
            }).ToList());
            if (currentPage != "Passwords") return; // the user left the page meanwhile
            for (int i = 0; i < list.Count; i++)
            {
                string pw = res[i];
                if (pw == null) list[i].ShowPassword(null, "(couldn't read)");
                else if (pw.Length == 0) list[i].ShowPassword(null, "(no password: open or company network)");
                else list[i].ShowPassword(pw, pw);
            }
            wifiShown = true;
            RefreshWifiView();
            Status("Showing " + list.Count + " Wi-Fi passwords. They are hidden again when you leave this page.");
        }

        void CopySelectedWifi()
        {
            var n = F<DataGrid>("WifiGrid").SelectedItem as NetItem;
            if (n == null) { Info("Select a Wi-Fi network in the list first."); return; }
            CopyWifiPassword(n, n.PasswordValue);
        }
    }
}
