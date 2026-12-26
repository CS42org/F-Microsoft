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

namespace SysPilot
{
    public partial class MainController
    {
        // =============== PROCESSES ===============
        readonly ObservableCollection<ProcItem> procs = new ObservableCollection<ProcItem>();
        readonly Dictionary<string, ProcItem> procMap = new Dictionary<string, ProcItem>();
        ICollectionView procView;
        bool procGrouped = true;

        void InitProcesses()
        {
            var grid = F<DataGrid>("ProcGrid");
            procView = Bind(grid, procs, ProcFilter, "Cpu", "Memory");
            procView.SortDescriptions.Add(new SortDescription("Cpu", ListSortDirection.Descending));
            grid.Columns[2].SortDirection = ListSortDirection.Descending; // CPU column
            grid.SelectionChanged += (s, e) => UpdateProcDetail();
            F<TextBox>("ProcSearch").TextChanged += (s, e) => RefreshProcView();
            F<ComboBox>("ProcSource").SelectionChanged += (s, e) => RefreshProcView();
            F<CheckBox>("ProcGroup").Click += (s, e) =>
            {
                procGrouped = F<CheckBox>("ProcGroup").IsChecked == true;
                procs.Clear();
                procMap.Clear();
                SampleProcesses();
            };
            Click("ProcBtnEnd", EndSelectedProcess);
            Click("ProcBtnBlock", () => ToggleBlock(SelectedProc));
            Click("ProcBtnOpen", () => { var p = SelectedProc; if (p != null) OpenLocation(p.FilePath); });
            Click("ProcBtnSearch", () => { var p = SelectedProc; if (p != null) SystemTools.SearchOnline(p.ExeName + " " + p.Name + " process"); });
        }

        ProcItem SelectedProc { get { return F<DataGrid>("ProcGrid").SelectedItem as ProcItem; } }

        bool ProcFilter(object o)
        {
            var p = (ProcItem)o;
            string q = F<TextBox>("ProcSearch").Text.Trim();
            if (q.Length > 0 && !Has(p.Name, q) && !Has(p.ExeName, q) && !Has(p.Publisher, q) && !Has(p.FilePath, q)) return false;
            return SourceMatch(p.Source, F<ComboBox>("ProcSource").SelectedIndex);
        }

        static bool SourceMatch(SourceKind k, int idx)
        {
            switch (idx)
            {
                case 1: return k == SourceKind.Windows;
                case 2: return k == SourceKind.Microsoft;
                case 3: return k == SourceKind.ThirdParty;
                case 4: return k == SourceKind.Unverified || k == SourceKind.Unknown;
                default: return true;
            }
        }

        void RefreshProcView()
        {
            procView.Refresh();
            F<TextBlock>("ProcCount").Text = "Showing " + Count(procView) + " of " + procs.Count;
        }

        async void SampleProcesses()
        {
            if (sampling) return;
            sampling = true;
            bool grouped = procGrouped;
            try
            {
                List<ProcSample> samples = null;
                List<ProcRow> rows = null, overview = null;
                await Task.Run(() =>
                {
                    samples = sampler.Sample();
                    rows = sampler.BuildRows(samples, grouped);
                    overview = grouped ? rows : sampler.BuildRows(samples, true);
                });
                if (grouped != procGrouped) return;
                ApplyProcRows(rows, grouped);
                UpdateTopLists(overview, samples.Count);
            }
            catch (Exception ex) { Status("Couldn't read processes: " + ex.Message); }
            finally { sampling = false; }
        }

        void ApplyProcRows(List<ProcRow> rows, bool grouped)
        {
            var seen = new HashSet<string>();
            bool added = false;
            foreach (var r in rows)
            {
                seen.Add(r.Key);
                ProcItem it;
                if (!procMap.TryGetValue(r.Key, out it))
                {
                    it = new ProcItem { Key = r.Key, Grouped = grouped, ExeName = r.Exe, Name = r.Name };
                    if (r.Description != null) { it.Description = r.Description; it.HasOwnDescription = true; }
                    it.Critical = r.Critical;
                    it.CriticalText = r.Pids.Contains(sampler.SelfPid)
                        ? "This is SysPilot itself — close it with the window's X button."
                        : "This is a core Windows process. Ending it can crash or restart Windows, so SysPilot won't end it.";
                    it.ApplyMeta(r.Meta);
                    if (r.Meta == null)
                    {
                        it.Source = KnownDb.ProcessDescription(r.Exe) != null ? SourceKind.Windows : SourceKind.Unknown;
                        it.Publisher = it.Source == SourceKind.Windows ? "Microsoft Corporation" : "Unknown (access denied)";
                        it.Signature = "Windows protects this process, so its file can't be inspected.";
                        it.FilePath = "";
                    }
                    procMap[r.Key] = it;
                    procs.Add(it);
                    added = true;
                }
                else if (it.Meta == null && r.Meta != null) it.ApplyMeta(r.Meta);
                it.Pids = r.Pids;
                it.Cpu = Math.Round(r.Cpu, 1);
                it.Memory = r.Mem;
                it.Count = r.Pids.Count;
                it.Raise("PidText");
                it.PidList = string.Join(", ", r.Pids.OrderBy(x => x).Take(40)) + (r.Pids.Count > 40 ? " …" : "");
                it.Blocked = FirewallManager.IsBlocked(it.FilePath);
            }
            for (int i = procs.Count - 1; i >= 0; i--)
            {
                if (!seen.Contains(procs[i].Key)) { procMap.Remove(procs[i].Key); procs.RemoveAt(i); }
            }
            F<TextBlock>("ProcCount").Text = "Showing " + Count(procView) + " of " + procs.Count;
            if (added) VerifySignatures(procs.Where(p => p.Meta != null && p.Meta.Sig == -1).ToList(), null);
            UpdateProcDetail();
        }

        void UpdateTopLists(List<ProcRow> rows, int processCount)
        {
            Func<ProcRow, TopRow> map = r => new TopRow
            {
                Name = r.Name + (r.Pids.Count > 1 ? " (" + r.Pids.Count + ")" : ""),
                CpuText = r.Cpu.ToString("0.0") + " %",
                MemoryText = Fmt.Bytes(r.Mem),
                Icon = r.Meta != null ? r.Meta.Icon : null
            };
            F<ItemsControl>("OvTopCpu").ItemsSource = rows.OrderByDescending(r => r.Cpu).Take(6).Select(map).ToList();
            F<ItemsControl>("OvTopMem").ItemsSource = rows.OrderByDescending(r => r.Mem).Take(6).Select(map).ToList();
            F<TextBlock>("OvProcs").Text = processCount.ToString();
        }

        void UpdateProcDetail()
        {
            var p = SelectedProc;
            ShowDetail("ProcEmpty", "ProcDetail", p);
            if (p == null) return;
            F<Button>("ProcBtnEnd").IsEnabled = !p.Critical;
            F<TextBlock>("ProcBtnEndText").Text = p.Count > 1 ? "End all " + p.Count + " processes" : "End task";
            bool canBlock = !string.IsNullOrEmpty(p.FilePath) && p.Source != SourceKind.Windows;
            F<Button>("ProcBtnBlock").IsEnabled = canBlock || p.Blocked;
            F<TextBlock>("ProcBtnBlockText").Text = p.Blocked ? "Allow internet access again" : "Block internet access";
        }

        async void EndSelectedProcess()
        {
            var p = SelectedProc;
            if (p == null || p.Critical) return;
            string msg = p.Count > 1
                ? "End all " + p.Count + " processes of \"" + p.Name + "\"?\n\nUnsaved work in this app will be lost."
                : "End \"" + p.Name + "\"?\n\nUnsaved work in this app will be lost.";
            if (!Confirm(msg, true)) return;
            var pids = p.Pids.ToList();
            string expected = p.ExeName ?? ""; // Windows only leaves out ".exe": "setup.tmp" keeps its ending
            if (expected.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) expected = expected.Substring(0, expected.Length - 4);
            int failed = 0, changed = 0;
            await Run("Ending " + p.Name + "…", () =>
            {
                foreach (var pid in pids)
                {
                    Process pr;
                    try { pr = Process.GetProcessById(pid); }
                    catch { continue; } // already closed: nothing to do
                    using (pr)
                    {
                        try
                        {
                            // The list can be a second or two old: make sure this ID still
                            // belongs to the same program and wasn't reused by another one.
                            if (pid == 0 || pid == 4 || pid == sampler.SelfPid) continue;
                            if (expected.Length > 0 && !string.Equals(pr.ProcessName, expected, StringComparison.OrdinalIgnoreCase)) { changed++; continue; }
                            if (pr.HasExited) continue;
                            pr.Kill();
                            pr.WaitForExit(3000);
                        }
                        catch { try { if (!pr.HasExited) failed++; } catch { failed++; } }
                    }
                }
                return 0;
            });
            if (changed == pids.Count) Status(p.Name + " had already closed.");
            else if (failed == 0) Status("Ended " + p.Name + ".");
            else if (failed == pids.Count) Warn("Windows didn't allow SysPilot to end \"" + p.Name + "\"." + (isAdmin ? " It may be protected." : " Try restarting SysPilot as administrator."));
            else Status("Ended " + p.Name + " (" + failed + " processes couldn't be ended).");
            SampleProcesses();
        }

        async void ToggleBlock(ItemBase item)
        {
            if (item == null || string.IsNullOrEmpty(item.FilePath)) return;
            string name = item is ProcItem ? ((ProcItem)item).Name : item is StartupItem ? ((StartupItem)item).Name : item is AppEntry ? ((AppEntry)item).Name : Path.GetFileName(item.FilePath);
            string path = item.FilePath;
            if (!item.Blocked)
            {
                string refusal = FirewallManager.BlockRefusal(path);
                if (refusal != null) { Info(refusal); return; }
            }
            if (!NeedAdmin("Changing Windows Firewall")) return;
            if (item.Blocked)
            {
                if (!Confirm("Allow \"" + name + "\" to use the network and internet again?")) return;
                if (await Do("Removing firewall block…", () => FirewallManager.Unblock(path), name + " can use the internet again."))
                    item.Blocked = false;
            }
            else
            {
                if (!Confirm("Block \"" + name + "\" from the network and internet?\n\n" + path +
                             "\n\nSysPilot adds Windows Firewall rules for this program. It will still open, but can't connect. You can undo this any time from Network & firewall → Block apps from internet.")) return;
                if (await Do("Adding firewall block…", () => FirewallManager.Block(path, name), name + " is now blocked from the internet."))
                    item.Blocked = true;
            }
            LoadFirewall();
            UpdateProcDetail();
            UpdateStartupDetail();
        }

        void RefreshBlockedFlags()
        {
            foreach (var p in procs) p.Blocked = FirewallManager.IsBlocked(p.FilePath);
            foreach (var s in startupItems) s.Blocked = FirewallManager.IsBlocked(s.FilePath);
            UpdateProcDetail();
            UpdateStartupDetail();
            UpdateOverviewCounts();
        }

        // =============== STARTUP ===============
        readonly ObservableCollection<StartupItem> startupItems = new ObservableCollection<StartupItem>();
        ICollectionView stView;

        void InitStartup()
        {
            var grid = F<DataGrid>("StGrid");
            stView = Bind(grid, startupItems, StFilter);
            grid.SelectionChanged += (s, e) => UpdateStartupDetail();
            F<TextBox>("StSearch").TextChanged += (s, e) => RefreshStView();
            F<ComboBox>("StSource").SelectionChanged += (s, e) => RefreshStView();
            F<ComboBox>("StStatus").SelectionChanged += (s, e) => RefreshStView();
            Click("StBtnRefresh", LoadStartup);
            Click("StBtnToggle", ToggleStartup);
            Click("StBtnBlock", () => ToggleBlock(SelectedStartup));
            Click("StBtnOpen", () => { var s = SelectedStartup; if (s != null) OpenLocation(s.ShortcutPath != null && string.IsNullOrEmpty(s.FilePath) ? s.ShortcutPath : s.FilePath); });
            Click("StBtnSearch", () => { var s = SelectedStartup; if (s != null) SystemTools.SearchOnline(s.Name + " " + Path.GetFileName(s.FilePath ?? "") + " startup"); });
            Click("StBtnRemove", RemoveStartup);
        }

        StartupItem SelectedStartup { get { return F<DataGrid>("StGrid").SelectedItem as StartupItem; } }

        bool StFilter(object o)
        {
            var s = (StartupItem)o;
            string q = F<TextBox>("StSearch").Text.Trim();
            if (q.Length > 0 && !Has(s.Name, q) && !Has(s.Publisher, q) && !Has(s.Command, q) && !Has(s.Description, q)) return false;
            int st = F<ComboBox>("StStatus").SelectedIndex;
            if (st == 1 && !s.Enabled) return false;
            if (st == 2 && s.Enabled) return false;
            return SourceMatch(s.Source, F<ComboBox>("StSource").SelectedIndex);
        }

        void RefreshStView()
        {
            stView.Refresh();
            F<TextBlock>("StCount").Text = "Showing " + Count(stView) + " of " + startupItems.Count + " · " + startupItems.Count(x => x.Enabled) + " enabled";
        }

        async void LoadStartup()
        {
            try
            {
                string selKey = SelectedStartup != null ? SelectedStartup.Command + SelectedStartup.Name : null;
                var list = await Run("Reading startup apps…", () => StartupManager.Load());
                startupItems.Clear();
                foreach (var it in list) { it.Blocked = FirewallManager.IsBlocked(it.FilePath); startupItems.Add(it); }
                RefreshStView();
                if (selKey != null) F<DataGrid>("StGrid").SelectedItem = startupItems.FirstOrDefault(x => x.Command + x.Name == selKey);
                Status("Found " + list.Count + " startup apps.");
                UpdateOverviewCounts();
                VerifySignatures(startupItems, () =>
                {
                    foreach (var it in startupItems) it.Advice = KnownDb.StartupAdvice(it);
                    RefreshStView();
                    UpdateStartupDetail();
                });
            }
            catch (Exception ex) { Status("Couldn't read startup apps: " + ex.Message); }
        }

        void UpdateStartupDetail()
        {
            var s = SelectedStartup;
            var detail = F<FrameworkElement>("StDetail");
            detail.DataContext = null;
            ShowDetail("StEmpty", "StDetail", s);
            if (s == null) return;
            F<TextBlock>("StBtnToggleText").Text = s.Enabled ? "Disable — don't start with Windows" : "Enable — start with Windows";
            F<Button>("StBtnToggle").Style = (Style)Window.FindResource(s.Enabled ? "Primary" : "BtnBase");
            F<Button>("StBtnBlock").IsEnabled = s.Blocked || (s.Meta != null ? s.Meta.Exists : !string.IsNullOrEmpty(s.FilePath)) && s.Source != SourceKind.Windows;
            F<TextBlock>("StBtnBlockText").Text = s.Blocked ? "Allow internet access again" : "Block internet access";
            F<Button>("StBtnRemove").Visibility = s.Kind == StartupKind.Packaged ? Visibility.Collapsed : Visibility.Visible;
        }

        async void ToggleStartup()
        {
            var s = SelectedStartup;
            if (s == null) return;
            bool enable = !s.Enabled;
            if (s.Hive == Microsoft.Win32.RegistryHive.LocalMachine && !NeedAdmin("Changing startup apps for all users")) return;
            if (!enable && s.Source == SourceKind.Windows &&
                !Confirm("\"" + s.Name + "\" is part of Windows. Disable it anyway?", true)) return;
            if (await Do((enable ? "Enabling " : "Disabling ") + s.Name + "…", () => StartupManager.SetEnabled(s, enable),
                s.Name + (enable ? " will start with Windows." : " won't start with Windows any more. You can still open it yourself.")))
            {
                RefreshStView();
                UpdateStartupDetail();
                UpdateOverviewCounts();
            }
        }

        async void RemoveStartup()
        {
            var s = SelectedStartup;
            if (s == null || s.Kind == StartupKind.Packaged) return;
            if (s.Hive == Microsoft.Win32.RegistryHive.LocalMachine && !NeedAdmin("Removing startup apps for all users")) return;
            if (!Confirm("Remove \"" + s.Name + "\" from startup completely?\n\nTip: 'Disable' is usually enough. If you remove it, a backup is saved in:\n" +
                         Path.Combine(AppData.Dir, "RemovedStartup"), true)) return;
            string backup = null;
            if (await Do("Removing " + s.Name + "…", () => { backup = StartupManager.Remove(s); }, null))
            {
                startupItems.Remove(s);
                RefreshStView();
                UpdateOverviewCounts();
                Status("Removed " + s.Name + ". Backup saved to " + backup);
            }
        }

        // =============== SERVICES ===============
        readonly ObservableCollection<ServiceItem> services = new ObservableCollection<ServiceItem>();
        ICollectionView svcView;

        void InitServices()
        {
            var grid = F<DataGrid>("SvcGrid");
            svcView = Bind(grid, services, SvcFilter);
            grid.SelectionChanged += (s, e) => UpdateSvcDetail();
            F<TextBox>("SvcSearch").TextChanged += (s, e) => RefreshSvcView();
            foreach (var n in new[] { "SvcSource", "SvcStatus", "SvcMode", "SvcAdvice" })
                F<ComboBox>(n).SelectionChanged += (s, e) => RefreshSvcView();
            Click("SvcBtnRefresh", LoadServices);
            Click("SvcBtnRestore", CreateRestorePoint);
            Click("SvcBtnUndo", UndoServiceChanges);
            Click("SvcBtnStart", () => ServiceAction("start"));
            Click("SvcBtnStop", () => ServiceAction("stop"));
            Click("SvcBtnRestart", () => ServiceAction("restart"));
            Click("SvcBtnAuto", () => SetServiceMode("auto", "Automatic"));
            Click("SvcBtnDelayed", () => SetServiceMode("delayed-auto", "Automatic (delayed)"));
            Click("SvcBtnManual", () => SetServiceMode("demand", "Manual"));
            Click("SvcBtnDisable", () => SetServiceMode("disabled", "Disabled"));
            Click("SvcBtnOpen", () => { var s = SelectedService; if (s != null) OpenLocation(s.FilePath); });
            Click("SvcBtnSearch", () => { var s = SelectedService; if (s != null) SystemTools.SearchOnline("\"" + s.Name + "\" " + s.DisplayName + " Windows service"); });
            UpdateUndoButton();
        }

        ServiceItem SelectedService { get { return F<DataGrid>("SvcGrid").SelectedItem as ServiceItem; } }

        bool SvcFilter(object o)
        {
            var s = (ServiceItem)o;
            string q = F<TextBox>("SvcSearch").Text.Trim();
            if (q.Length > 0 && !Has(s.DisplayName, q) && !Has(s.Name, q) && !Has(s.Publisher, q) && !Has(s.Description, q)) return false;
            if (!SourceMatch(s.Source, F<ComboBox>("SvcSource").SelectedIndex)) return false;
            int st = F<ComboBox>("SvcStatus").SelectedIndex;
            if (st == 1 && !s.IsRunning) return false;
            if (st == 2 && s.Status != "Stopped") return false;
            int m = F<ComboBox>("SvcMode").SelectedIndex;
            if (m == 1 && !s.StartMode.StartsWith("Automatic")) return false;
            if (m == 2 && s.StartMode != "Manual") return false;
            if (m == 3 && s.StartMode != "Disabled") return false;
            int a = F<ComboBox>("SvcAdvice").SelectedIndex;
            if (a == 1 && s.AdviceLevel != "Optional") return false;
            if (a == 2 && s.AdviceLevel != "Review") return false;
            if (a == 3 && s.AdviceLevel != "Essential") return false;
            return true;
        }

        void RefreshSvcView()
        {
            svcView.Refresh();
            F<TextBlock>("SvcCount").Text = "Showing " + Count(svcView) + " of " + services.Count;
        }

        async void LoadServices()
        {
            try
            {
                string sel = SelectedService != null ? SelectedService.Name : null;
                var list = await Run("Reading services…", () => ServicesManager.Load());
                services.Clear();
                foreach (var s in list) services.Add(s);
                RefreshSvcView();
                if (sel != null) F<DataGrid>("SvcGrid").SelectedItem = services.FirstOrDefault(x => x.Name == sel);
                Status("Found " + list.Count + " services. Checking digital signatures in the background…");
                UpdateOverviewCounts();
                VerifySignatures(services, () =>
                {
                    foreach (var s in services) KnownDb.ApplyServiceAdvice(s);
                    RefreshSvcView();
                    UpdateOverviewCounts();
                    Status("Services ready: " + services.Count(x => x.IsRunning) + " running, " + services.Count(x => x.Source == SourceKind.ThirdParty) + " from third-party software.");
                });
            }
            catch (Exception ex) { Status("Couldn't read services: " + ex.Message); Warn("Couldn't read services:\n" + ex.Message); }
        }

        void UpdateSvcDetail()
        {
            var s = SelectedService;
            ShowDetail("SvcEmpty", "SvcDetail", s);
            if (s == null) return;
            bool boot = s.StartMode == "Boot / System";
            F<Button>("SvcBtnStart").IsEnabled = !s.IsRunning && s.StartMode != "Disabled";
            F<Button>("SvcBtnStop").IsEnabled = s.IsRunning;
            F<Button>("SvcBtnRestart").IsEnabled = s.IsRunning;
            F<Button>("SvcBtnAuto").IsEnabled = !boot && s.StartMode != "Automatic";
            F<Button>("SvcBtnDelayed").IsEnabled = !boot && s.StartMode != "Automatic (delayed)";
            F<Button>("SvcBtnManual").IsEnabled = !boot && s.StartMode != "Manual";
            F<Button>("SvcBtnDisable").IsEnabled = !boot && s.StartMode != "Disabled";
        }

        async void ServiceAction(string act)
        {
            var s = SelectedService;
            if (s == null || !NeedAdmin("Starting and stopping services")) return;
            if (act != "start")
            {
                if (s.AdviceLevel == "Essential" &&
                    !Confirm("\"" + s.DisplayName + "\" is essential to Windows. Stopping it may make Windows or your network stop working until you restart.\n\nStop it anyway?", true)) return;
                var deps = ServicesManager.RunningDependents(s.Name);
                if (deps.Length > 0 &&
                    !Confirm(act == "restart"
                        ? "These services depend on it. They will stop for a moment and SysPilot will start them again:\n\n• " + string.Join("\n• ", deps) + "\n\nContinue?"
                        : "These services depend on it and will stop too. They stay stopped until you start them or restart the PC:\n\n• " + string.Join("\n• ", deps) + "\n\nContinue?", true)) return;
                string caution = KnownDb.StopCaution(s.Name);
                if (caution != null && s.AdviceLevel != "Essential" &&
                    !Confirm(caution + "\n\n" + (act == "restart" ? "Restart" : "Stop") + " \"" + s.DisplayName + "\" anyway?", true)) return;
            }
            string name = s.Name;
            Action work = act == "start" ? (Action)(() => ServicesManager.Start(name))
                : act == "stop" ? (Action)(() => ServicesManager.Stop(name))
                : () =>
                {
                    var failed = ServicesManager.Restart(name);
                    if (failed.Length > 0) throw new Exception("The service restarted, but these services that depend on it didn't start again: " + string.Join(", ", failed) + ". Start them from the list or restart the PC.");
                };
            string verb = act == "start" ? "Started" : act == "stop" ? "Stopped" : "Restarted";
            await Do((act == "start" ? "Starting " : act == "stop" ? "Stopping " : "Restarting ") + s.DisplayName + "…", work, verb + " " + s.DisplayName + ".");
            try { ServicesManager.RefreshItem(s); } catch { }
            UpdateSvcDetail();
            UpdateOverviewCounts();
        }

        async void SetServiceMode(string mode, string label)
        {
            var s = SelectedService;
            if (s == null || !NeedAdmin("Changing services")) return;
            if (mode == "disabled")
            {
                if (s.AdviceLevel == "Essential")
                {
                    if (!Confirm("WARNING: \"" + s.DisplayName + "\" is essential. Disabling it can stop Windows, sound, the network or sign-in from working.\n\nAre you absolutely sure?", true)) return;
                }
                else if (s.Source == SourceKind.Windows && s.AdviceLevel != "Optional")
                {
                    if (!Confirm("\"" + s.DisplayName + "\" is a Windows service. If you're not sure what it does, 'Manual' is safer than 'Disabled'.\n\nDisable it anyway?", true)) return;
                }
            }
            string name = s.Name;
            if (await Do("Changing " + s.DisplayName + "…", () => ServicesManager.SetStartMode(name, mode, true),
                s.DisplayName + " set to " + label + ". Your original setting was saved — use 'Undo my changes' to restore it."))
            {
                try { ServicesManager.RefreshItem(s); } catch { }
                UpdateSvcDetail();
                RefreshSvcView();
                UpdateUndoButton();
            }
        }

        void UpdateUndoButton()
        {
            int n = ServicesManager.LoadBackup().Count;
            F<TextBlock>("SvcBtnUndoText").Text = n > 0 ? "Undo my changes (" + n + ")" : "Undo my changes";
            F<Button>("SvcBtnUndo").IsEnabled = n > 0;
        }

        async void UndoServiceChanges()
        {
            var backup = ServicesManager.LoadBackup();
            if (backup.Count == 0) { Info("There are no saved service changes to undo."); return; }
            if (!NeedAdmin("Undoing service changes")) return;
            var names = backup.Keys.Select(k =>
            {
                var s = services.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase));
                return s != null ? s.DisplayName : k;
            }).Take(25);
            if (!Confirm("Restore the original startup type of these " + backup.Count + " services?\n\n• " + string.Join("\n• ", names))) return;
            int ok = 0, failed = 0;
            string errors = "";
            await Run("Restoring services…", () => { errors = ServicesManager.RestoreBackup(out ok, out failed); return 0; });
            UpdateUndoButton();
            LoadServices();
            if (failed == 0) Info("Restored " + ok + " services to their original settings.");
            else Warn("Restored " + ok + " services. " + failed + " couldn't be restored:\n\n" + errors);
        }
    }
}
