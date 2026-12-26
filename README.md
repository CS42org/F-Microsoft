<p align="center"><img src="assets/logo.jpg" alt="Fix MS logo" width="200"></p>

<h1 align="center">F-Microsoft (Fix MS)</h1>

<p align="center">Free Windows apps that give you back control of your PC.<br>
Each app is one file. Nothing to install, and the source code is here to read.</p>

## Apps

| App | What it does | Download |
|---|---|---|
| **[SysPilot](SysPilot/)** 1.1 | Clear temp files and caches, choose what starts with Windows, manage services and running apps, block apps from the internet, see saved Wi-Fi passwords, forget old devices | **[SysPilot.exe](https://github.com/CS42org/F-Microsoft/releases/latest/download/SysPilot.exe)** |
| **[Right Click Menu Manager](RightClickMenuManager/)** 2.0 | Choose what appears in the right click menu, and switch between the Windows 11 menu and the classic one | **[RightClickMenuManager.exe](https://github.com/CS42org/F-Microsoft/releases/latest/download/RightClickMenuManager.exe)** |

Both work on Windows 10 and 11. All versions are on the [Releases page](https://github.com/CS42org/F-Microsoft/releases).

![The Cleanup page of SysPilot](SysPilot/screenshots/cleanup.png)

## How to run an app

1. Download the `.exe` from the table above and double-click it.
2. If Windows shows "Windows protected your PC", choose **More info**, then **Run anyway**. It appears because the apps aren't code-signed yet.
3. Choose **Yes** when Windows asks for administrator rights. The apps need them to change Windows settings.

Only download these apps from this page. To check a file, compare its SHA-256 code with the one on the [Releases page](https://github.com/CS42org/F-Microsoft/releases):

```powershell
Get-FileHash .\SysPilot.exe
```

## Problems and ideas

[Open an issue](https://github.com/CS42org/F-Microsoft/issues) or write to [hello@cs42.org](mailto:hello@cs42.org).

## License

[CC0 1.0](LICENSE): you may use, change and share these apps freely. They come without a warranty.

Made by [CS42.org](https://cs42.org). This project isn't connected to or endorsed by Microsoft. Windows and Microsoft are trademarks of Microsoft Corporation.
