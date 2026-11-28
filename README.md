<div align="center">
  <img src="assets/icon.svg" alt="ElevatedShortcut" width="88" height="88">
  <h1>ElevatedShortcut</h1>
  <p>Portable administrator shortcuts and sign-in startup management for Windows.</p>
  <p><strong>English</strong> · <a href="README.zh-CN.md">简体中文</a> · <a href="https://github.com/Forgo7ten/ElevatedShortcut/releases">Downloads</a> · <a href="docs/DESIGN.md">How it works</a></p>
</div>

Approve a trusted application once through Windows Task Scheduler. Its dedicated shortcut can then run the same executable, arguments and working directory with administrator privileges without a new UAC prompt for each launch. Windows UAC stays enabled. The original files stay in place.

**Windows 10/11 x64 · C# and WPF · Simplified Chinese UI · Single EXE with GUI and CLI**

## Choose a download

Download the latest executable from [Releases](https://github.com/Forgo7ten/ElevatedShortcut/releases). Both builds have the same features:

| Variant | Difference |
| --- | --- |
| With `-standalone` suffix | Self-contained build with the .NET 10 runtime bundled. Choose this if you are unsure which runtime is installed. |
| Without `-standalone` suffix | Smaller download. Requires the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). |

## Quick start

1. Save one EXE in a trusted folder. Normal GUI usage does not create a local `data` directory.
2. Double-click the downloaded EXE from your normal desktop. Under **注册管理** select **注册入口** to register that executable.
3. Open **快捷方式**, choose **新建快捷方式**, or drag and drop an EXE or original LNK directly onto the application list. Review the launch settings before approving the task.
4. Open the **ElevatedShortcut** group in Start. For an existing task, select **加入开始菜单** to add a menu shortcut manually.

Use an interactive administrator account that can approve UAC requests and has access to Task Scheduler. Normal shell registration is per-user. Changes to scheduled tasks require administrator approval. Read the [security notes](SECURITY.md) before authorizing software.

## Authorization modes

- **独立授权 · Dedicated (default, GUI & CLI)** — One approved scheduled task per application configuration. Identical configurations reuse the same task and support sign-in startup.
- **动态授权 · Dynamic (CLI-only)** — A single generic elevated task available only via CLI (`create --dynamic` / `dynamic`); not exposed in the GUI, use at your own discretion.

An application that launches another elevated process may still show a separate prompt.

## Where shortcuts go

- **Start menu** — The GUI creates links in the current user's `Programs\ElevatedShortcut` group. Adding or removing a link here affects only that copy.
- **Send to and CLI** — Right-click an EXE or LNK and choose **Send to → Create Admin LNK**. On Windows 11, first select **Show more options** if needed. The link goes beside the selected file, falling back to the desktop. The CLI follows the same rule. Neither adds a menu copy automatically.
- **Sign-in startup** — On **开机自启**, select an authorized app and click **开启登录自启**, drag and drop an EXE/LNK onto the list, or pick an application with **添加自启应用**. This writes a separate shortcut in the current user's Startup folder. Disabling startup removes that link and leaves manual launch intact.

The manager does not need to stay open. Check the application's own startup settings to avoid duplicate launches. Windows may disable a startup entry independently. Unattended launches accept a limited set of startup switches. See the [technical guide](docs/DESIGN.md).

## Move or remove

To move, rename or update the tool, simply open the new EXE and select **重新注册**. The manager updates the registered path, Start menu entry, Send to entry, and managed shortcuts in Start menu and Startup directly (if you use CLI dynamic authorization, keep the adjacent `data` directory as well). Each account registers one EXE.

Select **注册管理 → 卸载** to uninstall Windows integration. This removes verified tasks, the current user's registration, matching shell entries, managed Start menu/Startup shortcuts, and any CLI dynamic profiles. The EXE itself, original applications, external shortcuts created beside source files/Desktop, and unrelated files remain in place. You can delete the EXE after closing it.

## CLI

Use the same EXE in a normal terminal. In an interactive Windows Command Prompt, `start "" /wait` waits for this GUI application to exit. Replace the filename below with your downloaded EXE.

```bat
set "ES=.\ElevatedShortcut.exe"
start "" /wait "%ES%" help
start "" /wait "%ES%" status
start "" /wait "%ES%" register
start "" /wait "%ES%" create "D:\Tools\Demo.exe"
start "" /wait "%ES%" list
```

| Command | Purpose |
| --- | --- |
| `help`, `--version`, `status` | Show help, the program version or registration status |
| `gui`, `register`, `uninstall` | Open the manager, register this EXE or remove Windows integration. Type `UNINSTALL` to confirm removal |
| `create [--dynamic] <path>` | Create a shortcut beside the source, falling back to the desktop |
| `dynamic <path>` | Launch a local EXE or LNK through the CLI-only dynamic authorization task |
| `list`, `details <ID>` | Inspect configurations and their managed locations |
| `run <ID>`, `delete <ID>` | Launch or revoke a configuration. Remove its menu and startup links before revoking |
| `sendto-install`, `sendto-remove` | Restore or remove only the Send to entry |

An elevated terminal supports read-only queries. Start from a normal terminal for changes. The application requests elevation for task management when needed.

## Build from source

Install the x64 .NET 10 SDK and run this command from the repository root on Windows.

```bat
dotnet msbuild build\Release.proj -t:Package
```

Find both single-file executables and `SHA256SUMS.txt` in `artifacts`. See the [development guide](docs/development.md) for SDK setup, tests, troubleshooting and the GitHub Release workflow.

[How it works](docs/DESIGN.md) · [Contributing](CONTRIBUTING.md) · [GPL-3.0 license](LICENSE)
