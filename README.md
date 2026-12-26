<p align="center">
  <a href="https://cs42.org/apps/windows/"><img src="assets/hero.webp" width="100%" alt="Your PC, your call. SysPilot and Right Click Menu Manager side by side."></a>
</p>

<h1 align="center">Free Windows apps by CS42</h1>

<p align="center">
  Each one is a single file, with nothing to install, no account and no ads.<br>
  For Windows 10 and 11, 64-bit. The source code is here for anyone to read.
</p>

<p align="center">
  <a href="https://cs42.org/apps/windows/"><b>See them on cs42.org</b></a>&nbsp;&nbsp;·&nbsp;
  <a href="https://github.com/CS42org/F-Microsoft/releases">All versions</a>&nbsp;&nbsp;·&nbsp;
  <a href="#opening-one-for-the-first-time">First time?</a>&nbsp;&nbsp;·&nbsp;
  <a href="https://github.com/CS42org/F-Microsoft/issues">Report a problem</a>
</p>

<br>

<h2 align="center">SysPilot 1.1</h2>

<p align="center">
  <a href="https://cs42.org/apps/windows/#syspilot"><img src="assets/syspilot.webp" width="100%" alt="SysPilot. Keep Windows in order. A list of Windows services, each with advice: Keep, Optional or Essential."></a>
</p>

<p align="center">
  Temp files, startup apps, services, running apps and devices in one place,
  explained in plain words, so you know what you are changing before you change it.
</p>

<p align="center">
  <a href="https://github.com/CS42org/F-Microsoft/releases/latest/download/SysPilot.exe"><img src="assets/button-download-syspilot.webp" height="60" alt="Download SysPilot"></a>
  <a href="SysPilot/"><img src="assets/button-guide.webp" height="60" alt="Read the SysPilot guide"></a>
</p>

<details>
<summary><b>What SysPilot does</b></summary>
<br>

| Page | What it is for |
|---|---|
| Cleanup | Measures temp files, caches, crash dumps and the Recycle Bin, then removes only what you tick |
| Startup apps | Turn off what opens by itself when you sign in |
| Services | Advice for each one, from Essential to Optional, and an undo for your changes |
| Processes | Every running app with the CPU and memory it uses |
| Network and firewall | Block an app from the internet, and switch a network between public and private |
| Passwords | See the logins and Wi-Fi passwords saved in Windows, and copy, change or remove a login |
| Devices | Forget the Bluetooth devices, printers and USB drives you no longer use |

It asks first before it deletes or blocks anything, and temp files changed in the last 24 hours are kept.

</details>

<br>

<h2 align="center">Right Click Menu Manager 2.0</h2>

<p align="center">
  <a href="https://cs42.org/apps/windows/#menu-manager"><img src="assets/menu-manager.webp" width="100%" alt="Right Click Menu Manager. Only the items you use. A list of menu items, each with a switch."></a>
</p>

<p align="center">
  Programs keep adding themselves to the right click menu.
  This app lists every item in one place and gives each one a switch.
</p>

<p align="center">
  <a href="https://github.com/CS42org/F-Microsoft/releases/latest/download/RightClickMenuManager.exe"><img src="assets/button-download-menu-manager.webp" height="60" alt="Download Right Click Menu Manager"></a>
  <a href="RightClickMenuManager/source/"><img src="assets/button-source.webp" height="60" alt="See the source code of Right Click Menu Manager"></a>
</p>

<details>
<summary><b>What Right Click Menu Manager does</b></summary>
<br>

- Covers files, folders, the desktop and drives.
- Switches between the Windows 11 menu and the classic one.
- Saves a backup before every change, and restores any of them from Settings.

</details>

<br>

## Opening one for the first time

1. **Download it.** Save the file anywhere and double-click it. There is no installer.
2. **If Windows shows "Windows protected your PC"**, choose **More info**, then **Run anyway**. It appears because the apps aren't code-signed yet.
3. **Choose Yes** when Windows asks for administrator rights. The apps need them to change Windows settings.

Only download these apps from this page or from [cs42.org](https://cs42.org/apps/windows/). To check a file, compare its SHA-256 code with the one on the [releases page](https://github.com/CS42org/F-Microsoft/releases):

```powershell
Get-FileHash .\SysPilot.exe
```

## Problems and ideas

[Open an issue](https://github.com/CS42org/F-Microsoft/issues) or write to [hello@cs42.org](mailto:hello@cs42.org).

## License

[CC0 1.0](LICENSE): you may use, change and share these apps freely. They come without a warranty.

F-Microsoft (Fix MS) is an independent project, not connected to or endorsed by Microsoft. Windows and Microsoft are trademarks of Microsoft Corporation.

<br>

<p align="center">
  <a href="https://cs42.org"><img src="assets/cs42-badge.png" width="44" height="44" alt="CS42"></a><br>
  More free apps and games on <a href="https://cs42.org">cs42.org</a>&nbsp;&nbsp;·&nbsp; <a href="https://www.instagram.com/cs42_org/">Instagram</a>
</p>
