using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace SysPilot
{
    // ===================== Network List Manager COM =====================
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface INetworkListManager
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        IEnumNetworks GetNetworks(int flags);
    }

    [ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IEnumNetworks
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object get__NewEnum();
        [PreserveSig]
        int Next(int celt, [MarshalAs(UnmanagedType.Interface)] out INetwork rgelt, out int fetched);
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string d);
        Guid GetNetworkId();
        int GetDomainType();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint lowCreated, out uint highCreated, out uint lowConnected, out uint highConnected);
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_IsConnectedToInternet();
        [return: MarshalAs(UnmanagedType.VariantBool)] bool get_IsConnected();
        int GetConnectivity();
        int GetCategory();
        void SetCategory(int category);
    }

    public static class NetworkManager
    {
        const string ProfilesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles";
        const string SignaturesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Signatures";

        // ---------- WLAN API ----------
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr r);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
        [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr h, ref Guid iface, IntPtr r, out IntPtr list);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        static extern int WlanGetProfile(IntPtr h, ref Guid iface, string name, IntPtr r, out IntPtr xml, ref int flags, out int access);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        static extern int WlanDeleteProfile(IntPtr h, ref Guid iface, string name, IntPtr r);

        class WlanProfile { public string Name, Ssid, Auth; public bool Auto; public List<Guid> Ifaces = new List<Guid>(); }

        static IntPtr OpenWlan()
        {
            try
            {
                int neg; IntPtr h;
                if (WlanOpenHandle(2, IntPtr.Zero, out neg, out h) == 0) return h;
            }
            catch { }
            return IntPtr.Zero;
        }

        static List<Guid> Interfaces(IntPtr h)
        {
            var res = new List<Guid>();
            IntPtr list;
            if (WlanEnumInterfaces(h, IntPtr.Zero, out list) != 0) return res;
            try
            {
                int n = Marshal.ReadInt32(list, 0);
                for (int i = 0; i < n; i++)
                {
                    byte[] g = new byte[16];
                    Marshal.Copy(new IntPtr(list.ToInt64() + 8 + i * 532), g, 0, 16);
                    res.Add(new Guid(g));
                }
            }
            finally { WlanFreeMemory(list); }
            return res;
        }

        static string GetProfileXml(IntPtr h, Guid iface, string name, bool plain)
        {
            IntPtr xml; int flags = plain ? 4 : 0, access;
            if (WlanGetProfile(h, ref iface, name, IntPtr.Zero, out xml, ref flags, out access) != 0) return null;
            try { return Marshal.PtrToStringUni(xml); }
            finally { WlanFreeMemory(xml); }
        }

        static XmlDocument LoadXml(string xml)
        {
            var d = new XmlDocument();
            d.LoadXml(xml);
            return d;
        }

        static string Node(XmlDocument d, string localName)
        {
            var n = d.SelectSingleNode("//*[local-name()='" + localName + "']");
            return n == null ? null : n.InnerText;
        }

        static List<WlanProfile> WlanProfiles()
        {
            var map = new Dictionary<string, WlanProfile>(StringComparer.OrdinalIgnoreCase);
            IntPtr h = OpenWlan();
            if (h == IntPtr.Zero) return new List<WlanProfile>();
            try
            {
                foreach (var g in Interfaces(h))
                {
                    Guid iface = g;
                    IntPtr list;
                    if (WlanGetProfileList(h, ref iface, IntPtr.Zero, out list) != 0) continue;
                    try
                    {
                        int n = Marshal.ReadInt32(list, 0);
                        for (int i = 0; i < n; i++)
                        {
                            string name = Marshal.PtrToStringUni(new IntPtr(list.ToInt64() + 8 + i * 516));
                            WlanProfile p;
                            if (!map.TryGetValue(name, out p))
                            {
                                p = new WlanProfile { Name = name, Ssid = name };
                                try
                                {
                                    string xml = GetProfileXml(h, iface, name, false);
                                    if (xml != null)
                                    {
                                        var d = LoadXml(xml);
                                        p.Ssid = Node(d, "name") ?? name;
                                        var ssidNode = d.SelectSingleNode("//*[local-name()='SSID']/*[local-name()='name']");
                                        if (ssidNode != null) p.Ssid = ssidNode.InnerText;
                                        p.Auth = Node(d, "authentication");
                                        p.Auto = (Node(d, "connectionMode") ?? "") == "auto";
                                    }
                                }
                                catch { }
                                map[name] = p;
                            }
                            p.Ifaces.Add(iface);
                        }
                    }
                    finally { WlanFreeMemory(list); }
                }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            return map.Values.ToList();
        }

        static string AuthText(string a)
        {
            if (string.IsNullOrEmpty(a)) return "";
            switch (a.ToUpperInvariant())
            {
                case "OPEN": return "Open (no password)";
                case "WPA2PSK": return "WPA2-Personal";
                case "WPA3SAE": return "WPA3-Personal";
                case "WPAPSK": return "WPA-Personal";
                case "WPA2": return "WPA2-Enterprise";
                case "WPA3ENT192": case "WPA3ENT": return "WPA3-Enterprise";
                case "OWE": return "Enhanced Open";
                default: return a;
            }
        }

        static DateTime FromFileTime(uint low, uint high)
        {
            long ft = ((long)high << 32) | low;
            if (ft <= 0) return DateTime.MinValue;
            try { return DateTime.FromFileTime(ft); } catch { return DateTime.MinValue; }
        }

        public static List<NetItem> Load()
        {
            var list = new List<NetItem>();
            try
            {
                var nlm = (INetworkListManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                var en = nlm.GetNetworks(3); // all networks
                while (true)
                {
                    INetwork n; int fetched;
                    if (en.Next(1, out n, out fetched) != 0 || fetched == 0 || n == null) break;
                    try
                    {
                        var it = new NetItem { HasNlm = true };
                        it.Name = n.GetName();
                        it.ProfileGuid = n.GetNetworkId().ToString("B").ToUpperInvariant();
                        it.Category = n.GetCategory();
                        it.Connected = n.get_IsConnected();
                        uint a, b, c, d;
                        n.GetTimeCreatedAndConnected(out a, out b, out c, out d);
                        it.Created = FromFileTime(a, b);
                        it.LastConnected = FromFileTime(c, d);
                        int nameType = 0;
                        try
                        {
                            using (var k = Registry.LocalMachine.OpenSubKey(ProfilesKey + "\\" + it.ProfileGuid))
                                if (k != null && k.GetValue("NameType") is int) nameType = (int)k.GetValue("NameType");
                        }
                        catch { }
                        SetKind(it, nameType);
                        list.Add(it);
                    }
                    finally { Marshal.ReleaseComObject(n); }
                }
                Marshal.ReleaseComObject(en);
                Marshal.ReleaseComObject(nlm);
            }
            catch { }

            foreach (var p in WlanProfiles())
            {
                var match = list.FirstOrDefault(x => x.WlanProfileName == null && x.Kind != "Wired" &&
                    (string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name, p.Ssid, StringComparison.OrdinalIgnoreCase)));
                if (match == null)
                {
                    match = new NetItem { Name = p.Name, Category = -1 };
                    list.Add(match);
                }
                SetKind(match, 71);
                match.WlanProfileName = p.Name;
                match.WlanInterfaces = p.Ifaces;
                match.Security = AuthText(p.Auth);
                match.AutoConnect = p.Auto;
            }
            foreach (var it in list) if (it.Security == null) it.Security = it.Kind == "Wi-Fi" ? "" : "—";
            return list.OrderByDescending(x => x.Connected).ThenByDescending(x => x.LastConnected).ToList();
        }

        static void SetKind(NetItem it, int nameType)
        {
            switch (nameType)
            {
                case 71: it.Kind = "Wi-Fi"; it.Glyph = ""; break;
                case 6: it.Kind = "Wired"; it.Glyph = ""; break;
                case 23: it.Kind = "VPN"; it.Glyph = ""; break;
                case 243: it.Kind = "Mobile"; it.Glyph = ""; break;
                default: it.Kind = "Wired / other"; it.Glyph = ""; break;
            }
        }

        public static void SetCategory(NetItem it, int category)
        {
            if (!it.HasNlm)
                throw new Exception("Windows sets Public or Private the first time you connect to this network. Connect to it once, then change it here.");
            Exception last = null;
            try
            {
                var nlm = (INetworkListManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                var en = nlm.GetNetworks(3);
                while (true)
                {
                    INetwork n; int fetched;
                    if (en.Next(1, out n, out fetched) != 0 || fetched == 0 || n == null) break;
                    try
                    {
                        if (n.GetNetworkId().ToString("B").ToUpperInvariant() == it.ProfileGuid)
                        {
                            n.SetCategory(category);
                            it.Category = n.GetCategory();
                            if (it.Category == category) return;
                        }
                    }
                    catch (Exception ex) { last = ex; }
                    finally { Marshal.ReleaseComObject(n); }
                }
            }
            catch (Exception ex) { last = ex; }

            // Fallback for saved (not connected) networks: write the profile directly.
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(ProfilesKey + "\\" + it.ProfileGuid, true))
                {
                    if (k == null) throw new Exception("Network profile not found.");
                    k.SetValue("Category", category, RegistryValueKind.DWord);
                }
                it.Category = category;
            }
            catch (UnauthorizedAccessException) { throw new Exception("Administrator rights are needed to change the network profile."); }
            catch (System.Security.SecurityException) { throw new Exception("Administrator rights are needed to change the network profile."); }
            catch (Exception ex) { throw new Exception("Couldn't change the network profile: " + (last != null ? last.Message : ex.Message)); }
        }

        /// <returns>The password, or null if the network has none. Throws if admin rights are needed.</returns>
        public static string GetPassword(NetItem it)
        {
            if (it.WlanProfileName == null) return null;
            IntPtr h = OpenWlan();
            if (h == IntPtr.Zero) throw new Exception("The Wi-Fi service isn't available.");
            try
            {
                foreach (var g in it.WlanInterfaces)
                {
                    string xml = GetProfileXml(h, g, it.WlanProfileName, true);
                    if (xml == null) continue;
                    var d = LoadXml(xml);
                    string key = Node(d, "keyMaterial");
                    string prot = Node(d, "protected");
                    if (key == null) return null;
                    if (string.Equals(prot, "true", StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Administrator rights are needed to show saved Wi-Fi passwords. Use 'Restart as administrator'.");
                    return key;
                }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
            throw new Exception("Couldn't read this Wi-Fi profile.");
        }

        public static void Forget(NetItem it)
        {
            if (it.WlanProfileName != null)
            {
                IntPtr h = OpenWlan();
                if (h == IntPtr.Zero) throw new Exception("The Wi-Fi service isn't available.");
                try
                {
                    int err = 0;
                    foreach (var g in it.WlanInterfaces)
                    {
                        Guid iface = g;
                        int r = WlanDeleteProfile(h, ref iface, it.WlanProfileName, IntPtr.Zero);
                        if (r != 0 && r != 1168) err = r;
                    }
                    if (err == 5) throw new Exception("Administrator rights are needed to forget this network.");
                    if (err != 0) throw new Exception("Windows couldn't forget this network (code " + err + ").");
                }
                finally { WlanCloseHandle(h, IntPtr.Zero); }
            }
            if (it.HasNlm && !it.Connected) RemoveHistory(it.ProfileGuid);
            else if (it.WlanProfileName == null && it.Connected)
                throw new Exception("You're connected to this network right now. Disconnect first, then forget it.");
        }

        static void RemoveHistory(string guid)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(ProfilesKey, true))
                    if (k != null) k.DeleteSubKeyTree(guid, false);
                foreach (var kind in new[] { "Managed", "Unmanaged" })
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(SignaturesKey + "\\" + kind, true))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                        {
                            using (var s = k.OpenSubKey(sub))
                            {
                                if (s == null) continue;
                                if (!string.Equals(s.GetValue("ProfileGuid") as string, guid, StringComparison.OrdinalIgnoreCase)) continue;
                            }
                            k.DeleteSubKeyTree(sub, false);
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException) { throw new Exception("Administrator rights are needed to remove this network from history."); }
            catch (System.Security.SecurityException) { throw new Exception("Administrator rights are needed to remove this network from history."); }
        }
    }

    // ===================== Firewall (block apps) =====================
    public static class FirewallManager
    {
        const string Group = "SysPilot";
        static readonly HashSet<string> blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly object sync = new object();

        static dynamic Policy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")); }

        public static bool IsBlocked(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            lock (sync) return blocked.Contains(path);
        }

        public static int BlockedCount { get { lock (sync) return blocked.Count; } }

        public static List<FwItem> Load()
        {
            var map = new Dictionary<string, FwItem>(StringComparer.OrdinalIgnoreCase);
            dynamic pol = Policy();
            foreach (dynamic r in pol.Rules)
            {
                string g = null;
                try { g = r.Grouping; } catch { }
                if (g != Group) continue;
                string app = null, name = null;
                int dir = 0;
                try { app = r.ApplicationName; name = r.Name; dir = r.Direction; } catch { continue; }
                string key = app ?? name;
                FwItem it;
                if (!map.TryGetValue(key, out it))
                {
                    it = new FwItem();
                    var m = MetaCache.Get(app, true);
                    it.ApplyMeta(m);
                    it.FilePath = app ?? "";
                    it.Name = m != null && m.Description != null ? m.Description : SafeName(app ?? name);
                    map[key] = it;
                }
                it.RuleNames.Add(name);
                it.Tag |= dir == 1 ? 1 : 2;
            }
            foreach (var it in map.Values)
                it.Direction = it.Tag == 3 ? "Internet & network (in + out)" : it.Tag == 2 ? "Outgoing connections" : "Incoming connections";
            lock (sync)
            {
                blocked.Clear();
                foreach (var it in map.Values) if (!string.IsNullOrEmpty(it.FilePath)) blocked.Add(it.FilePath);
            }
            return map.Values.OrderBy(x => x.Name).ToList();
        }

        static string SafeName(string p)
        {
            try { return Path.GetFileNameWithoutExtension(p); } catch { return p; }
        }

        // Returns why a program must not be blocked, or null if blocking it is safe.
        // Windows' own programs (svchost, lsass, Defender, ...) are never blocked:
        // doing so can break DNS, DHCP, Windows Update or virus protection for the whole PC.
        public static string BlockRefusal(string path)
        {
            if (string.IsNullOrEmpty(path)) return "No program file was found for this item.";
            string full;
            try { full = Path.GetFullPath(path); } catch { return "The program path isn't valid."; }
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            if (full.StartsWith(win, StringComparison.OrdinalIgnoreCase))
                return "This is part of Windows itself. Blocking it could cut the internet, updates or security for the whole PC, so SysPilot won't block it.";
            if (full.IndexOf("\\Windows Defender\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                full.IndexOf("\\Microsoft Defender", StringComparison.OrdinalIgnoreCase) >= 0 ||
                full.IndexOf("\\Windows Defender Advanced Threat Protection\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return "This is Microsoft Defender. Blocking it would stop virus protection updates, so SysPilot won't block it.";
            string self = null;
            try { self = System.Reflection.Assembly.GetEntryAssembly().Location; } catch { }
            if (self != null && string.Equals(self, full, StringComparison.OrdinalIgnoreCase)) return "SysPilot doesn't block itself.";
            return null;
        }

        static string RuleTag(string path)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
            {
                var h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
                return BitConverter.ToString(h, 0, 3).Replace("-", "");
            }
        }

        public static void Block(string path, string displayName)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new Exception("Can't find the program file to block.");
            string refusal = BlockRefusal(path);
            if (refusal != null) throw new Exception(refusal);
            if (!SystemTools.IsAdmin()) throw new Exception("Administrator rights are needed to change Windows Firewall. Use 'Restart as administrator'.");
            dynamic pol = Policy();
            string label = string.IsNullOrEmpty(displayName) ? SafeName(path) : displayName;
            foreach (var dir in new[] { 2, 1 })
            {
                dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                rule.Name = "SysPilot - Block " + label + " [" + RuleTag(path) + "]" + (dir == 2 ? " (outgoing)" : " (incoming)");
                rule.Description = "Created by SysPilot to block network access for " + path;
                rule.ApplicationName = path;
                rule.Protocol = 256; // any
                rule.Direction = dir;
                rule.Action = 0;     // block
                rule.Enabled = true;
                rule.Profiles = 0x7FFFFFFF;
                rule.Grouping = Group;
                pol.Rules.Add(rule);
            }
            lock (sync) blocked.Add(path);
        }

        public static void Unblock(string path)
        {
            if (!SystemTools.IsAdmin()) throw new Exception("Administrator rights are needed to change Windows Firewall. Use 'Restart as administrator'.");
            dynamic pol = Policy();
            var names = new List<string>();
            foreach (dynamic r in pol.Rules)
            {
                try
                {
                    string g = r.Grouping;
                    string app = r.ApplicationName;
                    if (g == Group && string.Equals(app, path, StringComparison.OrdinalIgnoreCase)) names.Add((string)r.Name);
                }
                catch { }
            }
            int failed = 0;
            foreach (var n in names) { try { pol.Rules.Remove(n); } catch { failed++; } }
            if (failed > 0) throw new Exception("Windows Firewall didn't allow the block to be removed. Your organisation or another security app may control it.");
            lock (sync) blocked.Remove(path);
        }

        // True if the firewall is off for a network type that is in use right now.
        public static bool FirewallOff()
        {
            try
            {
                dynamic pol = Policy();
                int active = pol.CurrentProfileTypes;
                foreach (var p in new[] { 1, 2, 4 }) // domain, private, public
                    if ((active & p) != 0 && !(bool)pol.FirewallEnabled[p]) return true;
                return false;
            }
            catch { }
            try
            {
                int on = 0;
                foreach (var p in new[] { "StandardProfile", "PublicProfile", "DomainProfile" })
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + p))
                        if (k != null && k.GetValue("EnableFirewall") is int && (int)k.GetValue("EnableFirewall") == 1) on++;
                }
                return on == 0;
            }
            catch { return false; }
        }
    }

    // ===================== Credential Manager =====================
    public static class CredentialManager
    {
        [StructLayout(LayoutKind.Sequential)]
        struct CREDENTIAL
        {
            public int Flags; public int Type; public IntPtr TargetName; public IntPtr Comment; public long LastWritten;
            public int CredentialBlobSize; public IntPtr CredentialBlob; public int Persist; public int AttributeCount;
            public IntPtr Attributes; public IntPtr TargetAlias; public IntPtr UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredEnumerate(string filter, int flags, out int count, out IntPtr creds);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr p);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, int type, int flags, out IntPtr cred);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL cred, int flags);

        public static List<CredItem> Load()
        {
            var list = new List<CredItem>();
            int count; IntPtr creds;
            if (!CredEnumerate(null, 1, out count, out creds)) return list;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = Marshal.ReadIntPtr(creds, i * IntPtr.Size);
                    var c = (CREDENTIAL)Marshal.PtrToStructure(p, typeof(CREDENTIAL));
                    string target = Marshal.PtrToStringUni(c.TargetName) ?? "";
                    string user = c.UserName == IntPtr.Zero ? "" : Marshal.PtrToStringUni(c.UserName);
                    var it = new CredItem
                    {
                        RawTarget = target, Target = Pretty(target), UserName = string.IsNullOrEmpty(user) ? "—" : user,
                        Type = c.Type, TypeText = TypeName(c.Type, target)
                    };
                    try { it.Changed = DateTime.FromFileTime(c.LastWritten); } catch { }
                    it.HasReadablePassword = c.Type == 1 && c.CredentialBlobSize > 0;
                    it.Category = Classify(c.Type, target);
                    it.CanEdit = it.Category == 1 || it.Category == 2;
                    it.TypeText = it.Category == 1 ? "App / website" : it.Category == 2 ? "Network computer"
                        : target.IndexOf("MicrosoftAccount", StringComparison.OrdinalIgnoreCase) >= 0 ? "Microsoft account" : "Windows / system";
                    list.Add(it);
                }
            }
            finally { CredFree(creds); }
            return list.OrderBy(x => x.Target).ToList();
        }

        static readonly string[] SystemMarkers =
        {
            "MicrosoftAccount:", "WindowsLive:", "SSO_POP", "virtualapp/didlogical", "MicrosoftOffice", "OneDrive Cached Credential",
            "XblGrts", "Xbl|", "Domain:interactive=", "Domain:batch=", "Domain:service=", "WindowsHello", "MicrosoftEdge_"
        };

        // 1 = app or website, 2 = network computer / Remote Desktop, 3 = Windows, Microsoft account or system
        static int Classify(int type, string target)
        {
            if (type != 1 && type != 2) return 3;
            if (Pretty(target).StartsWith("*")) return 3; // wildcard entries such as *Session belong to Windows
            foreach (var m in SystemMarkers)
                if (target.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return 3;
            return type;
        }

        // Logins that Windows itself, a Microsoft account or a work network rely on.
        public static bool IsSystemLogin(CredItem it)
        {
            return it != null && it.Category == 3;
        }

        // Adds a login, or changes the user name and password of an existing one.
        // Only "App / website" (type 1) and "Network computer" (type 2) logins can be written.
        public static void Save(string target, int type, string user, string password, bool isNew)
        {
            if (type != 1 && type != 2) throw new Exception("This kind of login can't be changed here.");
            if (string.IsNullOrWhiteSpace(target)) throw new Exception("Type the website, app or computer name.");
            // Windows lists some logins as "LegacyGeneric:target=NAME" or "Domain:target=NAME";
            // the login itself is stored under NAME, so always read and write that.
            foreach (var pre in new[] { "LegacyGeneric:target=", "Domain:target=" })
                if (target.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) { target = target.Substring(pre.Length); break; }
            if (string.IsNullOrWhiteSpace(target)) throw new Exception("Type the website, app or computer name.");
            if (target.Length > 256) throw new Exception("The name is too long.");
            if (password == null) password = "";
            if (password.Length > 1000) throw new Exception("The password is too long.");
            if (type == 2 && string.IsNullOrWhiteSpace(user)) throw new Exception("Network computers need a user name.");
            if (Classify(type, target) == 3) throw new Exception("Windows and Microsoft account logins can't be added or changed here.");

            IntPtr existing = IntPtr.Zero;
            var c = new CREDENTIAL { Type = type, Persist = 2 }; // 2 = saved on this PC only
            if (!isNew)
            {
                if (!CredRead(target, type, 0, out existing))
                    throw new Exception("This login no longer exists. Refresh the list.");
                c = (CREDENTIAL)Marshal.PtrToStructure(existing, typeof(CREDENTIAL));
            }
            // Keep the format the app already uses for this login, so it can still read it.
            bool useUtf16 = true;
            if (!isNew && c.CredentialBlobSize > 0 && c.CredentialBlob != IntPtr.Zero)
            {
                byte[] old = new byte[c.CredentialBlobSize];
                Marshal.Copy(c.CredentialBlob, old, 0, old.Length);
                bool u;
                string decoded = Decode(old, out u);
                Array.Clear(old, 0, old.Length);
                if (decoded == null && type == 1)
                {
                    CredFree(existing);
                    throw new Exception("This login is stored as a token, not a password, so it can't be edited.");
                }
                if (decoded != null) useUtf16 = u;
            }
            byte[] blob = (useUtf16 ? Encoding.Unicode : new UTF8Encoding(false)).GetBytes(password);
            IntPtr pTarget = Marshal.StringToCoTaskMemUni(target);
            IntPtr pUser = Marshal.StringToCoTaskMemUni(user ?? "");
            IntPtr pBlob = Marshal.AllocCoTaskMem(Math.Max(blob.Length, 2));
            try
            {
                Marshal.Copy(blob, 0, pBlob, blob.Length);
                c.TargetName = pTarget;
                c.UserName = pUser;
                c.CredentialBlob = pBlob;
                c.CredentialBlobSize = blob.Length;
                c.LastWritten = 0;
                if (!CredWrite(ref c, 0))
                {
                    int e = Marshal.GetLastWin32Error();
                    throw new Exception("Windows couldn't save this login (error " + e + ").");
                }
            }
            finally
            {
                // wipe the password copies from memory
                Marshal.Copy(new byte[blob.Length], 0, pBlob, blob.Length);
                Array.Clear(blob, 0, blob.Length);
                Marshal.FreeCoTaskMem(pBlob);
                Marshal.FreeCoTaskMem(pTarget);
                Marshal.FreeCoTaskMem(pUser);
                if (existing != IntPtr.Zero) CredFree(existing);
            }
        }

        static string Pretty(string t)
        {
            foreach (var pre in new[] { "LegacyGeneric:target=", "WindowsLive:target=", "Domain:target=", "Domain:batch=", "Domain:interactive=", "MicrosoftAccount:target=", "MicrosoftAccount:user=" })
                if (t.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return t.Substring(pre.Length);
            return t;
        }

        static string TypeName(int type, string target)
        {
            if (target.StartsWith("MicrosoftAccount", StringComparison.OrdinalIgnoreCase)) return "Microsoft account";
            switch (type)
            {
                case 1: return "App / website";
                case 2: return "Windows login";
                case 3: return "Certificate";
                case 4: return "Windows login";
                default: return "Other";
            }
        }

        public static string ReadPassword(CredItem it)
        {
            IntPtr p;
            if (!CredRead(it.RawTarget, it.Type, 0, out p))
                throw new Exception("Windows didn't allow this password to be read.");
            try
            {
                var c = (CREDENTIAL)Marshal.PtrToStructure(p, typeof(CREDENTIAL));
                if (c.CredentialBlobSize == 0 || c.CredentialBlob == IntPtr.Zero) return "";
                byte[] b = new byte[c.CredentialBlobSize];
                Marshal.Copy(c.CredentialBlob, b, 0, b.Length);
                bool utf16;
                string s = Decode(b, out utf16);
                Array.Clear(b, 0, b.Length);
                if (s == null) throw new Exception("This login is stored as a token rather than a readable password.");
                return s;
            }
            finally { CredFree(p); }
        }

        static bool Printable(string s) { return s.All(ch => !char.IsControl(ch) && ch != '\uFFFD'); }

        // Apps store passwords either as UTF-16 (Windows' own format) or as UTF-8 (Git and others).
        // Returns null when the data is not readable text (a token or binary key).
        static string Decode(byte[] b, out bool utf16)
        {
            utf16 = false;
            if (b.Length == 0) return "";
            bool even = b.Length % 2 == 0;
            if (even)
            {
                bool zeroHigh = true;
                for (int i = 1; i < b.Length; i += 2) if (b[i] != 0) { zeroHigh = false; break; }
                if (zeroHigh)
                {
                    string w = Encoding.Unicode.GetString(b).TrimEnd('\0');
                    if (Printable(w)) { utf16 = true; return w; }
                }
            }
            try
            {
                string a = new UTF8Encoding(false, true).GetString(b).TrimEnd('\0');
                if (Printable(a)) return a;
            }
            catch { }
            if (even)
            {
                string w = Encoding.Unicode.GetString(b).TrimEnd('\0');
                if (Printable(w)) { utf16 = true; return w; }
            }
            return null;
        }

        public static void Delete(CredItem it)
        {
            if (!CredDelete(it.RawTarget, it.Type, 0))
                throw new Exception("Windows couldn't remove this login (error " + Marshal.GetLastWin32Error() + ").");
        }
    }

    // ===================== Devices =====================
    public static class DeviceManager
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct DEVPROPKEY { public Guid fmtid; public int pid; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA d);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SP_DEVINFO_DATA d, int prop, out int regType, byte[] buf, int size, out int req);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA d, StringBuilder sb, int size, out int req);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out int type, byte[] buf, int size, out int req, int flags);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiOpenDeviceInfo(IntPtr set, string instanceId, IntPtr hwnd, int flags, ref SP_DEVINFO_DATA d);
        [DllImport("newdev.dll", SetLastError = true)]
        static extern bool DiUninstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA d, int flags, out bool reboot);
        [DllImport("cfgmgr32.dll")]
        static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEMTIME { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Ms; }

        [StructLayout(LayoutKind.Sequential)]
        struct BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            public int dwSize; public bool fReturnAuthenticated; public bool fReturnRemembered; public bool fReturnUnknown;
            public bool fReturnConnected; public bool fIssueInquiry; public byte cTimeoutMultiplier; public IntPtr hRadio;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct BLUETOOTH_DEVICE_INFO
        {
            public int dwSize; public ulong Address; public uint ulClassofDevice; public bool fConnected; public bool fRemembered;
            public bool fAuthenticated; public SYSTEMTIME stLastSeen; public SYSTEMTIME stLastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string szName;
        }

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS p, ref BLUETOOTH_DEVICE_INFO info);
        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        static extern bool BluetoothFindNextDevice(IntPtr h, ref BLUETOOTH_DEVICE_INFO info);
        [DllImport("BluetoothAPIs.dll")]
        static extern bool BluetoothFindDeviceClose(IntPtr h);
        [DllImport("BluetoothAPIs.dll")]
        static extern int BluetoothRemoveDevice(ref ulong address);

        const string GHeadphones = "", GSpeaker = "", GMouse = "", GKeyboard = "", GCamera = "",
            GPrinter = "", GPhone = "", GUsb = "", GDisplay = "", GBluetooth = "", GPc = "", GGame = "";

        static string RegProp(IntPtr set, ref SP_DEVINFO_DATA d, int prop)
        {
            byte[] buf = new byte[2048];
            int type, req;
            if (!SetupDiGetDeviceRegistryProperty(set, ref d, prop, out type, buf, buf.Length, out req)) return null;
            string s = Encoding.Unicode.GetString(buf, 0, Math.Max(0, Math.Min(req, buf.Length)));
            int z = s.IndexOf('\0');
            if (z >= 0) s = s.Substring(0, z);
            return Fmt.Clean(s);
        }

        static DateTime DateProp(IntPtr set, ref SP_DEVINFO_DATA d, int pid)
        {
            var key = new DEVPROPKEY { fmtid = new Guid("83da6326-97a6-4088-9453-a1923f573b29"), pid = pid };
            byte[] buf = new byte[8];
            int type, req;
            try
            {
                if (SetupDiGetDevicePropertyW(set, ref d, ref key, out type, buf, 8, out req, 0) && type == 0x10)
                    return DateTime.FromFileTime(BitConverter.ToInt64(buf, 0));
            }
            catch { }
            return DateTime.MinValue;
        }

        static ulong AddressFromId(string id)
        {
            int i = id.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
            if (i < 0 || id.Length < i + 16) return 0;
            ulong a;
            return ulong.TryParse(id.Substring(i + 4, 12), System.Globalization.NumberStyles.HexNumber, null, out a) ? a : 0;
        }

        static string GlyphFromName(string n)
        {
            string s = (n ?? "").ToLowerInvariant();
            if (s.Contains("mouse") || s.Contains("trackpad") || s.Contains("mx master")) return GMouse;
            if (s.Contains("keyboard") || s.Contains("keys")) return GKeyboard;
            if (s.Contains("bud") || s.Contains("headphone") || s.Contains("headset") || s.Contains("airpod") || s.Contains("wh-") ||
                s.Contains("wf-") || s.Contains("earphone") || s.Contains("jabra") || s.Contains("bose") || s.Contains("beats")) return GHeadphones;
            if (s.Contains("speaker") || s.Contains("soundbar") || s.Contains("jbl")) return GSpeaker;
            if (s.Contains("controller") || s.Contains("gamepad")) return GGame;
            if (s.Contains("phone") || s.Contains("galaxy") || s.Contains("pixel")) return GPhone;
            return GBluetooth;
        }

        static string BtTypeName(string glyph)
        {
            if (glyph == GHeadphones) return "Bluetooth · Headphones";
            if (glyph == GSpeaker) return "Bluetooth · Speaker";
            if (glyph == GMouse) return "Bluetooth · Mouse";
            if (glyph == GKeyboard) return "Bluetooth · Keyboard";
            if (glyph == GPhone) return "Bluetooth · Phone";
            if (glyph == GGame) return "Bluetooth · Controller";
            if (glyph == GPc) return "Bluetooth · Computer";
            return "Bluetooth device";
        }

        public static List<DevItem> Load()
        {
            var list = new List<DevItem>();
            var bt = new Dictionary<ulong, DevItem>();
            IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, 0x4 /*ALLCLASSES*/);
            if (set != new IntPtr(-1))
            {
                try
                {
                    var d = new SP_DEVINFO_DATA();
                    for (int i = 0; ; i++)
                    {
                        d.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                        if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                        string cls = RegProp(set, ref d, 7) ?? "";
                        var sb = new StringBuilder(512);
                        int req;
                        if (!SetupDiGetDeviceInstanceId(set, ref d, sb, sb.Capacity, out req)) continue;
                        string id = sb.ToString();
                        string upper = id.ToUpperInvariant();
                        string name = RegProp(set, ref d, 0xC) ?? RegProp(set, ref d, 0) ?? id;
                        string mfg = RegProp(set, ref d, 0xB) ?? "";
                        int status, problem;
                        bool present = CM_Get_DevNode_Status(out status, out problem, d.DevInst, 0) == 0;
                        DateTime arrival = DateProp(set, ref d, 102), removal = DateProp(set, ref d, 103);
                        DateTime last = !present && removal > arrival ? removal : arrival;

                        if (upper.StartsWith("BTHENUM\\DEV_") || upper.StartsWith("BTHLE\\DEV_"))
                        {
                            ulong addr = AddressFromId(id);
                            if (addr == 0) continue;
                            DevItem b;
                            if (!bt.TryGetValue(addr, out b))
                            {
                                b = new DevItem { BtAddress = addr, Name = name, CategoryIndex = 1, Maker = mfg, InstanceId = id };
                                b.Glyph = GlyphFromName(name);
                                b.Connection = upper.StartsWith("BTHLE") ? "Bluetooth Low Energy" : "Bluetooth";
                                bt[addr] = b;
                                list.Add(b);
                            }
                            b.InstanceIds.Add(id);
                            if (last > b.LastSeen) b.LastSeen = last;
                            continue;
                        }

                        DevItem it = null;
                        switch (cls.ToLowerInvariant())
                        {
                            case "audioendpoint":
                                string ln = name.ToLowerInvariant();
                                it = new DevItem { CategoryIndex = 2, Category = ln.Contains("microphone") ? "Microphone" : "Audio",
                                    Glyph = ln.Contains("microphone") ? "" : ln.Contains("head") ? GHeadphones : GSpeaker };
                                break;
                            case "mouse":
                                it = new DevItem { CategoryIndex = 3, Category = "Mouse / touchpad", Glyph = GMouse };
                                break;
                            case "keyboard":
                                it = new DevItem { CategoryIndex = 3, Category = "Keyboard", Glyph = GKeyboard };
                                break;
                            case "camera":
                                it = new DevItem { CategoryIndex = 4, Category = "Camera", Glyph = GCamera };
                                break;
                            case "image":
                                bool scanner = name.ToLowerInvariant().Contains("scan");
                                it = new DevItem { CategoryIndex = scanner ? 5 : 4, Category = scanner ? "Scanner" : "Camera", Glyph = scanner ? GPrinter : GCamera };
                                break;
                            case "printer":
                                it = new DevItem { CategoryIndex = 5, Category = "Printer", Glyph = GPrinter };
                                break;
                            case "wpd":
                                it = new DevItem { CategoryIndex = 6, Category = "Phone / portable device", Glyph = GPhone };
                                break;
                            case "diskdrive":
                                if (upper.StartsWith("USBSTOR\\") || upper.StartsWith("SCSI\\DISK&VEN_USB") || upper.Contains("UASPSTOR"))
                                    it = new DevItem { CategoryIndex = 6, Category = "USB drive", Glyph = GUsb };
                                break;
                            case "monitor":
                                it = new DevItem { CategoryIndex = 7, Category = "Display", Glyph = GDisplay };
                                break;
                        }
                        if (it == null) continue;
                        it.Name = name;
                        it.Maker = mfg.Trim('(', ')');
                        it.InstanceId = id;
                        it.InstanceIds.Add(id);
                        it.Present = present;
                        it.LastSeen = last;
                        it.Connection = upper.StartsWith("USB") || upper.Contains("USB") ? "USB" : upper.StartsWith("BTH") || upper.Contains("BTHENUM") || upper.Contains("BTHLE") ? "Bluetooth" :
                                        upper.StartsWith("SWD\\MMDEVAPI") ? "Audio endpoint" : upper.StartsWith("HID") ? "HID (USB / Bluetooth / built-in)" :
                                        upper.StartsWith("DISPLAY") ? "Display cable" : upper.StartsWith("ACPI") ? "Built-in" : "Other";
                        list.Add(it);
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(set); }
            }

            // Classic Bluetooth paired devices (gives connection state and device type)
            try
            {
                var p = new BLUETOOTH_DEVICE_SEARCH_PARAMS
                {
                    dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_SEARCH_PARAMS)),
                    fReturnAuthenticated = true, fReturnRemembered = true, fReturnConnected = true
                };
                var info = new BLUETOOTH_DEVICE_INFO { dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO)) };
                IntPtr h = BluetoothFindFirstDevice(ref p, ref info);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        do
                        {
                            if (info.fRemembered || info.fAuthenticated || info.fConnected)
                            {
                                DevItem b;
                                if (!bt.TryGetValue(info.Address, out b))
                                {
                                    b = new DevItem { BtAddress = info.Address, Name = info.szName, CategoryIndex = 1, Connection = "Bluetooth", Maker = "" };
                                    b.InstanceId = "Bluetooth address " + info.Address.ToString("X12");
                                    bt[info.Address] = b;
                                    list.Add(b);
                                }
                                if (!string.IsNullOrEmpty(info.szName)) b.Name = info.szName;
                                b.BtConnected = info.fConnected;
                                uint major = (info.ulClassofDevice >> 8) & 0x1F, minor = (info.ulClassofDevice >> 6) & 0x3;
                                if (major == 4) b.Glyph = GHeadphones;
                                else if (major == 2) b.Glyph = GPhone;
                                else if (major == 1) b.Glyph = GPc;
                                else if (major == 5) b.Glyph = minor == 2 ? GMouse : GKeyboard;
                                var t = info.stLastUsed;
                                try
                                {
                                    if (t.Year > 1990)
                                    {
                                        var dt = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc).ToLocalTime();
                                        if (dt > b.LastSeen) b.LastSeen = dt;
                                    }
                                }
                                catch { }
                            }
                            info.dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO));
                        } while (BluetoothFindNextDevice(h, ref info));
                    }
                    finally { BluetoothFindDeviceClose(h); }
                }
            }
            catch { }

            foreach (var b in bt.Values)
            {
                if (b.Glyph == null) b.Glyph = GlyphFromName(b.Name);
                b.Category = BtTypeName(b.Glyph);
                if (string.IsNullOrEmpty(b.Maker)) b.Maker = "—";
            }
            foreach (var it in list) if (string.IsNullOrEmpty(it.Maker)) it.Maker = "—";
            return list.OrderByDescending(x => x.IsConnectedNow).ThenBy(x => x.CategoryIndex).ThenBy(x => x.Name).ToList();
        }

        public static bool IsInputDevice(DevItem it)
        {
            return it != null && (it.Glyph == GMouse || it.Glyph == GKeyboard || it.Glyph == GGame);
        }

        public static void Forget(DevItem it)
        {
            if (!SystemTools.IsAdmin()) throw new Exception("Administrator rights are needed to forget devices. Use 'Restart as administrator'.");
            string err = null;
            if (it.BtAddress != 0)
            {
                ulong a = it.BtAddress;
                int r = BluetoothRemoveDevice(ref a);
                if (r != 0 && r != 1168 /*not found*/) err = "Bluetooth unpair failed (code " + r + ").";
            }
            foreach (var id in it.InstanceIds)
            {
                try { Uninstall(id, it.BtAddress != 0); }
                catch (Exception ex) { if (it.BtAddress == 0) err = ex.Message; }
            }
            if (err != null) throw new Exception(err);
        }

        static void Uninstall(string instanceId, bool evenIfConnected)
        {
            IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == new IntPtr(-1)) throw new Exception("Couldn't open the device list.");
            try
            {
                var d = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                if (!SetupDiOpenDeviceInfo(set, instanceId, IntPtr.Zero, 0, ref d))
                    throw new Exception("The device couldn't be found (it may already be removed).");
                int status, problem; // the list can be minutes old: check again right before removing
                if (!evenIfConnected && CM_Get_DevNode_Status(out status, out problem, d.DevInst, 0) == 0)
                    throw new Exception("This device is connected again, so SysPilot didn't remove it. Unplug it, refresh the list and try again.");
                bool reboot;
                if (!DiUninstallDevice(IntPtr.Zero, set, ref d, 0, out reboot))
                {
                    int e = Marshal.GetLastWin32Error();
                    throw new Exception(e == 5 ? "Administrator rights are needed." : "Windows couldn't remove the device (error " + e + ").");
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
    }
}
