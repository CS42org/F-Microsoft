# SysPilot: Windows control center

**[Download SysPilot.exe](https://github.com/CS42org/F-Microsoft/releases/latest/download/SysPilot.exe)** for Windows 10 and 11 (64-bit)

![The Cleanup page of SysPilot, showing how much space each kind of junk file takes](screenshots/cleanup.png)

One portable file, nothing to install. Save it anywhere, double-click it and accept the Windows administrator prompt.

If Windows shows "Windows protected your PC", choose **More info**, then **Run anyway**. It appears because the app isn't code-signed yet.

SysPilot uses .NET Framework 4.8, which is already part of Windows 11 and Windows 10 (version 1903 or newer).

## What it does

| Page | What you can do |
|---|---|
| **Overview** | Live CPU and RAM charts, cached memory, disk space, the apps using the most CPU and memory, and quick actions |
| **Processes** | Every running app with live CPU and memory, grouped by app. End task. Block an app from the internet. Open its file location or search for it online |
| **Startup apps** | Apps that start when you sign in (registry, Startup folders, Store apps). Enable or disable them the same way Task Manager does. Remove an entry (a backup is kept). Block internet access |
| **Services** | All background services with plain-English advice (**Essential / Keep / Optional / Review**). Start, stop and restart them, and change their startup type. **Every change is saved, and *Undo my changes* restores them** |
| **Network & firewall** | Saved Wi-Fi and wired networks: switch between **Public and Private**, **show the saved Wi-Fi password**, or forget a network. **Block apps from the internet**: a searchable list of your installed and running apps (type a name, select it, Block). Filter by Blocked, Allowed or Running now, or **Browse for a program…** to pick any .exe |
| **Passwords** | **Windows & apps**: every login saved in Windows Credential Manager (apps, Git, network drives, Remote Desktop). Search and filter them, reveal or copy a password, **change the user name or password**, **add a login** or remove one. **Wi-Fi passwords**: every saved Wi-Fi network with **Show all passwords** and copy. **Web browsers**: one-click buttons that open the password manager of Edge, Chrome, Brave, Firefox, Opera or Vivaldi |
| **Devices** | Paired Bluetooth devices, headphones and audio, mice and keyboards, cameras, printers, phones and USB drives, whether connected or only remembered. **Forget** them |
| **Cleanup** | User and Windows temp files, prefetch, Windows Update cache, Delivery Optimization files, crash dumps, thumbnail cache, shader cache, browser caches (logins and history are never touched) and the Recycle Bin. Also free cached RAM, trim app memory, flush DNS and create a restore point |

### Where each app comes from
Every service, startup app and process gets a tag:
- **Windows**: built into Windows
- **Microsoft**: other Microsoft software (Office, Edge, OneDrive, Teams)
- **Third-party**: software you installed
- **Unverified**: claims to be from Microsoft but isn't signed by Microsoft, or the file is missing (worth checking)

The tag comes from the file's **digital signature**, not just the name the file gives itself.

## Safety features
- **Core Windows processes can't be ended** (csrss, lsass, winlogon, services, svchost, dwm and others). A program that only borrows such a name but isn't in a Windows folder is listed separately, marked, and can be ended.
- **Essential services** show strong warnings before you stop or disable them, and any services that depend on them are listed first.
- **Service changes are backed up** (`%LOCALAPPDATA%\SysPilot\service-backup.txt`). Use **Undo my changes** to restore them.
- Removed startup entries are saved as `.reg` files or shortcuts in `%LOCALAPPDATA%\SysPilot\RemovedStartup`.
- Cleanup only deletes inside known temp and cache folders. It never follows folder links, never touches a drive root, Windows, Program Files or your profile, and skips files that are in use. By default it **keeps temp files changed in the last 24 hours**. The Windows Update cache is left alone while an update is waiting for a restart.
- Devices that are **connected and in use** (for example your current keyboard, mouse or screen) are never removed. Bluetooth devices can always be unpaired.
- Firewall blocks are ordinary Windows Firewall rules grouped as "SysPilot". You can remove them in the app or in Windows Defender Firewall.
- **Passwords**:
  - Logins that Windows, your Microsoft account or a work network depend on can't be edited, and removing one shows a strong warning.
  - When you edit a login, the app that uses it can still read it.
  - Passwords on screen are hidden when you leave the page. Copied passwords stay out of clipboard history and are cleared after 30 seconds.
  - Browser passwords are never read directly: each browser's own password manager opens instead, and it asks for your Windows PIN first. Browsers always open with normal rights, never as administrator.
- Anything that deletes, blocks or could break something asks for confirmation first. Simple switches you can flip straight back (startup apps on or off, starting or stopping a non-essential service, a service's startup type) happen at once. You can also create a **System Restore point** from the Overview, Services or Cleanup page; Windows makes at most one every 24 hours, and SysPilot tells you if it skipped yours.
- If something unexpected happens, the app keeps running and writes the details to `%LOCALAPPDATA%\SysPilot\error-log.txt`.

## Rebuilding from source
```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```
This uses the C# compiler included with Windows (`csc.exe`, .NET Framework 4.8). The source code is in `src\`.

Developed by [CS42.org](https://cs42.org).
