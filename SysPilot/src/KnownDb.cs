using System;
using System.Collections.Generic;
using System.IO;

namespace SysPilot
{
    /// <summary>Built-in plain-English knowledge about common services, startup apps and system processes.</summary>
    public static class KnownDb
    {
        // level codes: E = Essential, R = Recommended (keep), O = Optional
        const string ServicesText = @"
AudioSrv|E|Plays all sound on your PC. Turning it off removes sound.
AudioEndpointBuilder|E|Manages audio devices for the Windows Audio service.
BFE|E|Base Filtering Engine. Needed by Windows Firewall and network security.
BrokerInfrastructure|E|Core Windows background-task infrastructure.
CoreMessagingRegistrar|E|Core messaging between Windows components.
CryptSvc|E|Checks digital signatures and certificates. Needed for updates and installing apps.
DcomLaunch|E|Starts core COM servers. Windows cannot run without it.
DeviceInstall|E|Installs and sets up new hardware.
Dhcp|E|Gets an IP address from your router. Without it the network usually stops working.
Dnscache|E|Looks up and caches website names. Needed for internet access.
EventLog|E|Keeps the Windows event logs used for troubleshooting.
EventSystem|E|COM+ event system used by many Windows features.
gpsvc|E|Applies Group Policy settings.
KeyIso|E|Protects encryption keys.
LSM|E|Local Session Manager. Manages user sessions.
mpssvc|E|Windows Defender Firewall. Protects your PC from network attacks.
nsi|E|Network Store Interface. Needed for network connections.
NlaSvc|E|Network Location Awareness. Detects the network type and internet access.
netprofm|E|Network List Service. Remembers the networks you connect to.
Power|E|Manages power plans and sleep.
PlugPlay|E|Detects and sets up hardware.
ProfSvc|E|User Profile Service. Loads your profile when you sign in.
RpcSs|E|Remote Procedure Call. The backbone of Windows. Never disable it.
RpcEptMapper|E|RPC Endpoint Mapper. Needed by Remote Procedure Call.
SamSs|E|Security Accounts Manager. Stores account security information.
Schedule|E|Task Scheduler. Runs Windows maintenance tasks.
SecurityHealthService|E|Windows Security health reporting.
SENS|E|Tells apps about sign-in, network and power changes.
StateRepository|E|Stores settings and data for Windows and Store apps.
SystemEventsBroker|E|Coordinates background work for Windows apps.
TimeBrokerSvc|E|Coordinates background tasks for Windows apps.
UserManager|E|Manages user accounts and sign-in.
WinDefend|E|Microsoft Defender Antivirus real-time protection.
WdNisSvc|E|Defender network inspection. Protects against network attacks.
Winmgmt|E|Windows Management Instrumentation. Many system tools need it.
wscsvc|E|Security Center. Monitors antivirus and firewall status.
Wcmsvc|E|Windows Connection Manager. Manages network connections.
WlanSvc|E|WLAN AutoConfig. Needed for Wi-Fi.
WaaSMedicSvc|E|Repairs Windows Update. Windows protects this service.
sppsvc|E|Software Protection. Keeps Windows activated.
Appinfo|E|Needed for ""Run as administrator"" (UAC prompts).
AppXSvc|E|Installs and updates Microsoft Store apps.
ClipSVC|E|Licensing for Microsoft Store apps.
camsvc|E|Controls which apps can use your camera, microphone and location.
DispBrokerDesktopSvc|E|Manages display connections and settings.
TokenBroker|E|Sign-in for Microsoft and work accounts in apps.
VaultSvc|E|Credential Manager. Stores saved passwords.
msiserver|E|Windows Installer. Needed to install and remove programs. Runs only when needed.
TrustedInstaller|E|Windows Modules Installer. Installs Windows updates.
SgrmBroker|E|System Guard runtime monitor (security).
Sense|E|Microsoft Defender for Endpoint.
FontCache|R|Speeds up font loading in apps.
Themes|R|Provides themes. Turning it off gives Windows a basic look.
ShellHWDetection|R|AutoPlay for drives and devices.
wuauserv|R|Windows Update. Keeps Windows secure. Not recommended to disable.
UsoSvc|R|Update Orchestrator. Schedules Windows updates.
BITS|R|Background downloads for Windows Update and other apps.
DoSvc|R|Delivery Optimization. Downloads updates efficiently.
W32Time|R|Keeps your clock in sync with internet time.
WpnService|R|Windows push notifications.
WpnUserService|R|Notifications for your user account.
DusmSvc|R|Data Usage. Tracks network data use and metered connections.
InstallService|R|Microsoft Store install service.
LicenseManager|R|License manager for Store apps.
CDPSvc|R|Connected Devices Platform. Used for Bluetooth, Phone Link and Nearby sharing.
CDPUserSvc|R|Connected Devices Platform for your user account.
cbdhsvc|R|Clipboard history and cloud clipboard.
wlidsvc|R|Microsoft account sign-in assistant.
NcbService|R|Network connection broker for Store apps.
LanmanWorkstation|R|Lets this PC open shared folders on other PCs.
TabletInputService|R|Touch keyboard, handwriting and the emoji panel.
DPS|R|Diagnostic Policy Service. Detects and troubleshoots problems.
WdiServiceHost|R|Diagnostic service host.
WdiSystemHost|R|Diagnostic system host.
WManSvc|R|Windows management service.
edgeupdate|R|Keeps Microsoft Edge up to date.
edgeupdatem|R|Keeps Microsoft Edge up to date (on demand).
MicrosoftEdgeElevationService|R|Microsoft Edge helper service.
NVDisplay.ContainerLocalSystem|R|NVIDIA display container. Needed for the NVIDIA Control Panel.
igccservice|R|Intel Graphics Command Center service.
RtkAudioUniversalService|R|Realtek audio service.
EFS|R|Encrypting File System.
BDESVC|R|BitLocker drive encryption. Keep it if you use BitLocker.
VSS|R|Volume Shadow Copy. Needed for restore points and backups.
swprv|R|Shadow copy provider. Needed for restore points.
DsSvc|R|Data Sharing Service.
DeviceAssociationService|R|Pairs wired and wireless devices.
hidserv|R|Hardware hotkeys on keyboards and remotes.
RmSvc|R|Radio Management. Airplane mode.
SstpSvc|R|SSTP VPN support.
RasMan|R|Remote Access Connection Manager. Used by VPNs.
iphlpsvc|O|IP Helper (IPv6 transition). Usually safe to set to Manual.
LanmanServer|O|File and printer sharing from this PC. Disable if you never share files.
Spooler|O|Print Spooler. Only needed if you print. Safe to disable without printers.
PrintNotify|O|Printer notifications. Safe to disable without printers.
Fax|O|Fax service. Safe to disable.
XblAuthManager|O|Xbox Live sign-in. Safe to disable if you don't play Xbox or Game Pass games.
XblGameSave|O|Xbox cloud saves. Safe to disable if you don't play Xbox games.
XboxNetApiSvc|O|Xbox Live networking. Safe to disable if you don't play Xbox games.
XboxGipSvc|O|Xbox accessories such as controllers. Safe to disable if you don't use them.
MapsBroker|O|Offline maps downloads. Safe to disable if you don't use offline maps.
lfsvc|O|Location for apps. Disable if you don't want apps to know your location.
RetailDemo|O|Shop demo mode. Safe to disable.
DiagTrack|O|Telemetry: sends diagnostic data to Microsoft. Safe to disable.
dmwappushservice|O|Device management push messages (telemetry). Usually safe to disable.
WSearch|O|Search indexing. Turning it off saves resources but makes file search much slower.
SysMain|O|Preloads apps you use often. Can be disabled if you see constant disk activity.
WerSvc|O|Windows Error Reporting. Safe to set to Manual.
RemoteRegistry|O|Lets other computers edit your registry. Safe to disable (recommended).
RemoteAccess|O|Routing and Remote Access. Safe to disable on home PCs.
TermService|O|Remote Desktop. Only needed if you connect to this PC remotely.
SessionEnv|O|Remote Desktop configuration. Only needed for Remote Desktop.
UmRdpService|O|Remote Desktop device redirection. Only needed for Remote Desktop.
PhoneSvc|O|Phone state service. Usually safe to set to Manual.
bthserv|O|Bluetooth. Disable only if you never use Bluetooth.
BTAGService|O|Bluetooth hands-free audio. Disable if you don't use Bluetooth headsets.
WbioSrvc|O|Fingerprint and face sign-in (Windows Hello). Keep it if you use them.
stisvc|O|Scanners and cameras (Windows Image Acquisition).
SCardSvr|O|Smart cards. Safe to disable if you don't use smart cards.
ScDeviceEnum|O|Smart card devices. Safe to disable without smart cards.
SCPolicySvc|O|Smart card removal policy. Safe to disable without smart cards.
CertPropSvc|O|Certificates from smart cards. Safe to disable without smart cards.
seclogon|O|""Run as different user"". Safe to set to Manual.
WMPNetworkSvc|O|Windows Media Player network sharing. Safe to disable.
icssvc|O|Mobile hotspot. Disable if you don't share your connection.
SharedAccess|O|Internet Connection Sharing. Safe to disable if you don't use it.
wisvc|O|Windows Insider program. Safe to disable if you're not an Insider.
WpcMonSvc|O|Parental controls. Safe to disable if not used.
PcaSvc|O|Program Compatibility Assistant. Safe to set to Manual.
TrkWks|O|Tracks moved files on networks. Safe to disable at home.
diagnosticshub.standardcollector.service|O|Diagnostics collector for developers. Safe to disable.
MessagingService|O|Text-message sync. Safe to disable.
SmsRouter|O|SMS router for phone messaging. Safe to disable.
upnphost|O|UPnP device host. Safe to disable on most PCs.
SSDPSRV|O|Finds network devices like media servers. Safe to set to Manual.
FDResPub|O|Makes this PC visible on the network. Disable if you don't share on a home network.
fdPHost|O|Network discovery provider.
WalletService|O|Wallet for payments. Safe to disable.
SEMgrSvc|O|Payments and NFC. Safe to disable if not used.
AJRouter|O|AllJoyn router for smart-home devices. Safe to disable.
ALG|O|Application Layer Gateway for connection sharing. Safe to disable.
NetTcpPortSharing|O|Port sharing for some developer apps. Safe to disable.
PeerDistSvc|O|BranchCache for company networks. Safe to disable at home.
CscService|O|Offline Files. Safe to disable at home.
SensorService|O|Sensors (screen rotation, light). Keep it on tablets and laptops with sensors.
SensorDataService|O|Sensor data. Keep it on tablets with sensors.
SensrSvc|O|Adaptive brightness sensor. Keep it on laptops with light sensors.
spectrum|O|Mixed reality. Safe to disable.
SharedRealitySvc|O|Spatial data for mixed reality. Safe to disable.
perceptionsimulation|O|Mixed reality simulation. Safe to disable.
MixedRealityOpenXRSvc|O|Mixed reality OpenXR. Safe to disable.
Wecsvc|O|Event collection for company networks. Safe to disable.
QWAVE|O|Network audio/video quality. Safe to set to Manual.
TapiSrv|O|Telephony API. Safe to set to Manual.
NcdAutoSetup|O|Automatically sets up network devices. Safe to set to Manual.
SNMPTRAP|O|Network management messages. Safe to disable.
workfolderssvc|O|Work Folders sync for company networks. Safe to disable at home.
BcastDVRUserService|O|Game recording and broadcasting. Safe to disable if you don't record games.
OneSyncSvc|O|Syncs mail, contacts and calendar. Disable if you don't use the Mail or Calendar apps.
PimIndexMaintenanceSvc|O|Indexes contacts for fast search. Optional.
UnistoreSvc|O|Stores contacts, calendars and messages for apps. Optional.
UserDataSvc|O|Gives apps access to contacts, calendars and messages. Optional.
gupdate|O|Google Update. Safe to set to Manual; Chrome still updates when you open it.
gupdatem|O|Google Update (on demand).
GoogleUpdaterService|O|Google Updater. Safe to set to Manual.
GoogleUpdaterInternalService|O|Google Updater. Safe to set to Manual.
AdobeARMservice|O|Adobe Acrobat updater. Safe to set to Manual.
MozillaMaintenance|O|Firefox background updater. Safe to set to Manual.
ssh-agent|O|OpenSSH key agent. Only developers using SSH need it.
Netlogon|O|Domain sign-in. Only needed on company (domain) PCs.
HvHost|O|Hyper-V host. Only needed if you use Hyper-V or WSL2.
WinRM|O|Windows Remote Management. Safe to disable at home.
wercplsupport|O|Problem reports control panel. Safe to set to Manual.
LxssManager|O|Windows Subsystem for Linux. Only needed if you use WSL.
fhsvc|O|File History backup. Keep it if you use File History.
SDRSVC|O|Windows Backup. Keep it if you use Windows Backup.
WiaRpc|O|Scanner and camera events.
lmhosts|O|NetBIOS helper for old networks.
WFDSConMgrSvc|O|Wi-Fi Direct (wireless displays and printers).
NaturalAuthentication|O|Dynamic Lock. Optional.
autotimesvc|O|Time from the mobile network. Safe to set to Manual.
tzautoupdate|O|Automatic time zone. Safe to disable if you don't travel.
MSiSCSI|O|iSCSI network storage. Safe to set to Manual.
RasAuto|O|Automatic remote connections. Safe to set to Manual.
";

        const string StartupText = @"
onedrive.exe|Keeps your OneDrive files in sync. Disable it if you don't use OneDrive — you can still open it yourself.
teams.exe|Microsoft Teams. Safe to disable; open Teams when you need it.
ms-teams.exe|Microsoft Teams. Safe to disable; open Teams when you need it.
spotify.exe|Spotify. Safe to disable.
steam.exe|Steam. Safe to disable; your games still work when you open Steam.
epicgameslauncher.exe|Epic Games Launcher. Safe to disable.
securityhealthsystray.exe|Windows Security icon in the taskbar. Recommended to keep it enabled.
rtkauduservice64.exe|Realtek audio helper. Keep it enabled for headphone-jack detection and audio controls.
msedge.exe|Microsoft Edge startup boost. Safe to disable; Edge may open a little slower.
skype.exe|Skype. Safe to disable.
zoom.exe|Zoom. Safe to disable.
slack.exe|Slack. Safe to disable.
discord.exe|Discord. Safe to disable.
update.exe|App updater (often Discord or Teams). Usually safe to disable.
dropbox.exe|Dropbox sync. Disable it if you don't need files synced right after you sign in.
googledrivefs.exe|Google Drive for desktop. Keep it if you need the Google Drive folder available.
jusched.exe|Java update checker. Safe to disable.
adobecollabsync.exe|Adobe Acrobat sync helper. Safe to disable.
acrotray.exe|Adobe Acrobat helper. Safe to disable.
ccleaner64.exe|CCleaner monitor. Safe to disable.
ituneshelper.exe|iTunes helper. Safe to disable.
igfxtray.exe|Intel graphics tray icon. Safe to disable.
logioptionsplus_agent.exe|Logitech Options+ (custom mouse/keyboard buttons). Keep it if you use custom buttons.
lghub.exe|Logitech G HUB. Keep it if you use custom device settings.
lghub_agent.exe|Logitech G HUB. Keep it if you use custom device settings.
whatsapp.exe|WhatsApp. Safe to disable.
telegram.exe|Telegram. Safe to disable.
ctfmon.exe|Keyboard and language input. Keep it enabled.
phoneexperiencehost.exe|Phone Link. Safe to disable.
opera.exe|Opera browser helper. Safe to disable.
amdrsserv.exe|AMD Software. Optional; disable if you don't use its overlay.
radeonsoftware.exe|AMD Software. Optional; disable if you don't use its overlay.
nvcontainer.exe|NVIDIA helper. Optional.
everything.exe|Everything file search. Keep it if you use it often.
";

        const string ProcText = @"
system|Windows kernel and drivers.
registry|Keeps the Windows registry in memory.
memory compression|Compresses memory so more fits in RAM.
secure system|Virtualization-based security.
smss.exe|Session Manager. Starts Windows sessions.
csrss.exe|Client/Server Runtime. A core Windows process.
wininit.exe|Windows start-up application.
winlogon.exe|Handles sign-in, sign-out and the lock screen.
services.exe|Starts and controls Windows services.
lsass.exe|Local Security Authority. Handles passwords and sign-in.
lsaiso.exe|Credential Guard. Protects sign-in secrets.
svchost.exe|Service Host. Runs Windows services — manage them on the Services page.
dwm.exe|Desktop Window Manager. Draws everything on your screen.
fontdrvhost.exe|Font driver host.
explorer.exe|Windows Explorer: taskbar, Start menu and File Explorer.
sihost.exe|Shell Infrastructure Host. Part of the Windows desktop.
ctfmon.exe|Keyboard and language input.
runtimebroker.exe|Manages permissions for Store apps.
searchhost.exe|Windows Search in the taskbar.
startmenuexperiencehost.exe|The Start menu.
textinputhost.exe|Touch keyboard and emoji panel.
shellexperiencehost.exe|Windows shell visuals (notifications, quick settings).
msmpeng.exe|Microsoft Defender Antivirus scanning engine.
audiodg.exe|Windows audio engine.
conhost.exe|Console window host for command-line programs.
spoolsv.exe|Print spooler.
taskhostw.exe|Host for Windows background tasks.
dllhost.exe|COM surrogate. Runs helper components.
wmiprvse.exe|WMI provider host. Answers system-information queries.
securityhealthservice.exe|Windows Security health service.
smartscreen.exe|Microsoft Defender SmartScreen. Checks downloads and apps.
wudfhost.exe|Driver host for hardware such as sensors and fingerprint readers.
";

        static readonly Dictionary<string, string[]> services = Parse(ServicesText);
        static readonly Dictionary<string, string[]> startup = Parse(StartupText);
        static readonly Dictionary<string, string[]> procs = Parse(ProcText);

        static Dictionary<string, string[]> Parse(string text)
        {
            var d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                var parts = line.Split('|');
                if (parts.Length == 3) d[parts[0]] = new[] { parts[1], parts[2] };
                else if (parts.Length == 2) d[parts[0]] = new[] { parts[1] };
            }
            return d;
        }

        public static void ApplyServiceAdvice(ServiceItem s)
        {
            string[] e;
            string name = s.Name ?? "";
            if (!services.TryGetValue(name, out e))
            {
                int us = name.LastIndexOf('_');
                if (us > 0) services.TryGetValue(name.Substring(0, us), out e); // per-user service instances
            }
            if (e == null && name.StartsWith("vmic", StringComparison.OrdinalIgnoreCase))
                e = new[] { "O", "Hyper-V guest service. Only needed when Windows runs inside a virtual machine." };

            if (e != null)
            {
                s.AdviceLevel = e[0] == "E" ? "Essential" : e[0] == "O" ? "Optional" : "Keep";
                s.AdviceText = e[1];
                if (string.IsNullOrEmpty(s.Description)) s.Description = e[1];
                return;
            }
            switch (s.Source)
            {
                case SourceKind.Windows:
                    s.AdviceLevel = "Keep";
                    s.AdviceText = "Built-in Windows service. Leave it on its default setting unless you know what it does — use Search online to learn more.";
                    break;
                case SourceKind.Microsoft:
                    s.AdviceLevel = "Keep";
                    s.AdviceText = "Part of a Microsoft app (" + (s.Publisher ?? "") + "). It usually keeps that app working or up to date.";
                    break;
                case SourceKind.Unverified:
                    s.AdviceLevel = "Review";
                    s.AdviceText = "This service says it is from Microsoft but its file isn't signed by Microsoft. Search online for its name; if you don't recognise it, set it to Disabled and run a virus scan.";
                    break;
                case SourceKind.Unknown:
                    s.AdviceLevel = "Review";
                    s.AdviceText = "The program file for this service is missing. It is probably left over from an uninstalled app and can usually be set to Disabled.";
                    break;
                default:
                    s.AdviceLevel = "Review";
                    s.AdviceText = "Installed by " + (string.IsNullOrEmpty(s.Publisher) ? "another app" : s.Publisher) +
                        ". Usually safe to set to Manual if you don't need that software in the background, but some of its features may stop working. Keep drivers, antivirus and backup services on.";
                    break;
            }
        }

        public static string StartupAdvice(StartupItem it)
        {
            string exe = "";
            try { exe = Path.GetFileName(it.ExePath ?? "") ?? ""; } catch { }
            string[] e;
            if (exe.Length > 0 && startup.TryGetValue(exe, out e)) return e[0];
            if (it.Source == SourceKind.Unknown)
                return "The program for this entry no longer exists. It's safe to disable or remove this entry.";
            if (it.Source == SourceKind.Unverified)
                return "This file claims to be from Microsoft but isn't signed by Microsoft. If you don't recognise it, disable it and run a virus scan.";
            if (it.Source == SourceKind.Windows)
                return "Part of Windows. Keep it enabled unless you know you don't need it.";
            if (it.Source == SourceKind.Microsoft)
                return "Microsoft app. Disabling only stops it starting automatically; you can still open it yourself.";
            return "Disabling only stops this app starting automatically — you can still open it yourself. Keep it enabled if it's a driver helper (audio, touchpad, graphics), antivirus or backup software.";
        }

        public static string ProcessDescription(string exeName)
        {
            string[] e;
            if (exeName != null && procs.TryGetValue(exeName, out e)) return e[0];
            return null;
        }

        static readonly HashSet<string> critical = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system", "registry", "memory compression", "secure system", "smss.exe", "csrss.exe", "wininit.exe",
            "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe", "svchost.exe", "fontdrvhost.exe", "dwm.exe",
            "msmpeng.exe", "securityhealthservice.exe", "sgrmbroker.exe", "wudfhost.exe", "system idle process"
        };

        // Services that are safe to disable in general, but stopping them right now
        // can cut off something the user is actively using.
        public static string StopCaution(string serviceName)
        {
            if (string.IsNullOrEmpty(serviceName)) return null;
            string n = serviceName.ToLowerInvariant();
            int us = n.IndexOf('_');
            if (us > 0) n = n.Substring(0, us);
            switch (n)
            {
                case "termservice":
                case "sessionenv":
                case "umrdpservice":
                    return "If you are connected to this PC with Remote Desktop, stopping this will disconnect you.";
                case "bthserv":
                case "bthavctpsvc":
                case "btagservice":
                case "bluetoothuserservice":
                    return "Bluetooth keyboards, mice and headphones stop working until this service runs again.";
                case "wbiosrvc":
                    return "Fingerprint and face sign-in (Windows Hello) won't work while this is stopped.";
                case "audiosrv":
                case "audioendpointbuilder":
                    return "All sound stops while this is stopped.";
                case "wlansvc":
                case "dhcp":
                case "dnscache":
                case "nlasvc":
                case "netprofm":
                case "wcmsvc":
                    return "This can drop your Wi-Fi or internet connection until it runs again.";
                case "spooler":
                    return "Printing stops while this is stopped. Anything waiting to print may be lost.";
                case "wuauserv":
                case "bits":
                case "usosvc":
                    return "If Windows is downloading or installing an update right now, stopping this interrupts it.";
            }
            return null;
        }

        // A program that uses the name of a Windows process but is stored outside the Windows folders.
        // Malware does this to hide, so it must not get the protection the real process has.
        public static bool IsImpostor(string exeName, string path)
        {
            if (path == null || path.Length < 3 || path[1] != ':') return false; // path hidden by Windows: assume it's real
            return (IsCritical(exeName) || ProcessDescription(exeName) != null) && !MetaCache.InWindows(path);
        }

        public static bool IsCritical(string exeName)
        {
            return exeName != null && critical.Contains(exeName);
        }
    }
}
