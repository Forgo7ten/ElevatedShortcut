<div align="center">
  <img src="assets/icon.svg" alt="ElevatedShortcut" width="88" height="88">
  <h1>ElevatedShortcut</h1>
  <p>Windows 管理员快捷方式与登录自启管理器</p>
  <p><a href="README.md">English</a> · <strong>简体中文</strong> · <a href="https://github.com/Forgo7ten/ElevatedShortcut/releases">下载</a> · <a href="docs/DESIGN.md">运行机制</a></p>
</div>

把常用程序的启动配置交给 Windows 任务计划程序。首次创建独立授权时确认管理员权限，以后双击快捷方式即可按同一配置启动。系统 UAC 保持开启，原应用和原始快捷方式保留。

**Windows 10/11 x64 · C# / WPF · 单文件便携运行 · 内置命令行**

## 下载与启动

在 [Releases](https://github.com/Forgo7ten/ElevatedShortcut/releases) 下载最新版本的 EXE。两版功能相同，界面为简体中文：

| 版本区分 | 说明 |
| --- | --- |
| 带 `-standalone` 后缀 | 独立版，自带 .NET 10 运行时。没有安装 .NET 或不确定版本时选这个。 |
| 不带 `-standalone` 后缀 | 体积较小，需预先安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)。 |

1. 将下载的 EXE 放在可信的固定目录中。日常 GUI 使用不会生成本地 `data` 目录。
2. 从普通桌面双击下载的 EXE，在「注册管理」点击「注册入口」。工具登记当前 EXE 的路径。
3. 转到「快捷方式」，点击「新建快捷方式」或直接将 EXE / 原始 LNK 拖入应用列表，核对目标、参数和工作目录，按提示确认。
4. 在「开始菜单 → ElevatedShortcut」找到管理器和手动添加的应用。也可选中已有授权，点击「加入开始菜单」。

需要当前账户能批准管理员操作，且 Windows 任务计划程序可用。注册普通菜单入口不需要管理员权限，增删受管任务时会请求 UAC。请只为可信程序授权。[安全说明](SECURITY.md)

## 授权模式

- **独立授权（默认，GUI 与 CLI）**：每个应用配置对应一个独立的计划任务。首次确认管理员授权后，后续运行免 UAC，支持加入开始菜单和开机自启。
- **动态授权（仅 CLI）**：通过单一通用任务按配置动态启动应用，不在 GUI 暴露，由使用者自行评估风险。

程序自行更新、再启动其他要求管理员权限的进程时，仍可能出现 UAC。

## 快捷方式放在哪里

| 操作 | 结果 |
| --- | --- |
| GUI 新建快捷方式或手动加入菜单 | 当前账户的 `Programs\ElevatedShortcut` |
| 右键 EXE / LNK → 发送到 → Create Admin LNK | 优先放在所选文件旁，不可写时直接放桌面 |
| 命令行 `create` | 与「发送到」相同，均不会自动加入开始菜单 |
| 「开机自启」中开启自启 | 在当前账户的 Windows 启动目录创建独立的 `.lnk` |

Windows 11 的「发送到」可能位于「显示更多选项」内。选择 LNK 时会读取原目标、参数、工作目录和图标。默认输出命名为 `应用名 (Admin).lnk`，同名文件冲突时会尝试编号。

## 登录自启

从「开机自启」选中已有独立授权应用点击「开启登录自启」，或直接将 EXE / 原始 LNK 拖入列表 / 点击「添加自启应用」。此处的自启发生在当前用户登录后。无需管理器常驻，也不会新增登录触发器。

- 支持无参数和常见托盘、最小化启动开关。完整范围见[逻辑文档](docs/DESIGN.md#登录自启)。
- 关闭自启只移除该启动快捷方式。移出开始菜单也只影响菜单副本。
- 工具不修改应用自带的开机启动设置。遇到重复启动请检查原应用，未启动时请检查「系统启动设置」。

## 移动、更新和卸载

移动、改名或升级工具时，直接从新位置打开新版 EXE 并点击「重新注册」即可；管理器会直接修复注册表路径、菜单/发送到入口，以及开始菜单和开机自启目录中的受管快捷方式（仅使用 CLI 动态授权时才需要保留同目录的 `data`）。每个账户同时登记一个 EXE。

使用「注册管理 → 卸载」移除当前账户的受管计划任务、注册表路径、菜单/发送到入口、开始菜单与开机自启快捷方式，以及可能存在的 CLI 动态配置。卸载保留原应用、工具 EXE 以及在原文件旁或桌面生成的外部快捷方式。需要彻底移除工具时，退出后再手动删除该 EXE。

## 命令行

GUI 和命令行使用同一个文件。以下示例在普通权限的交互式 CMD 中运行，`start "" /wait` 会等待程序退出。将下方文件名替换为实际下载的 EXE 即可。

```bat
set "ES=.\ElevatedShortcut.exe"
start "" /wait "%ES%" help
start "" /wait "%ES%" status
start "" /wait "%ES%" register
start "" /wait "%ES%" create "D:\Tools\Demo.exe"
start "" /wait "%ES%" list
```

| 命令 | 用途 |
| --- | --- |
| `help`、`--version`、`status` | 查看帮助、版本、注册状态 |
| `gui`、`register`、`uninstall` | 打开 GUI、注册、卸载。卸载时需输入 `UNINSTALL` |
| `create [--dynamic] <路径>`、`dynamic <路径>` | 创建快捷方式，或通过 CLI 动态授权入口启动目标 |
| `list`、`details <ID>`、`run <ID>`、`delete <ID>` | 查看应用列表、详情，运行或撤销授权。删除前先关闭自启并移出开始菜单 |
| `sendto-install`、`sendto-remove` | 恢复或移除「发送到」入口 |

在管理员终端中只允许查询。使用普通终端执行修改操作，管理任务时程序会单独申请管理员授权。

## 从源码构建

安装 x64 .NET 10 SDK 后，在仓库根目录运行以下命令。

```bat
dotnet msbuild build\Release.proj -t:Package
```

`artifacts` 中会生成两个单文件 EXE 和 `SHA256SUMS.txt`。开发环境、`NETSDK1045` 排查、测试和 GitHub Release 流程见[开发指南](docs/development.md)。

[运行逻辑](docs/DESIGN.md) · [参与贡献](CONTRIBUTING.md) · [GPL-3.0 许可证](LICENSE)
