# ElevatedShortcut 运行逻辑

这份文档用于核对 Windows 上的实际行为。修改入口、任务、数据文件、权限或清理流程时，请在同一个变更中更新本文。

## 一次完整使用

假设将 EXE 保存到 `D:\Tools\ElevatedShortcut`，要使用的程序为 `D:\Apps\Demo.exe`。

1. 双击管理器后只读检查当前目录、注册表位置和两个系统入口。
2. 点击「注册入口」，记录当前 EXE 的完整路径，创建管理器和「发送到」快捷方式。此时还没有为 Demo 授权。
3. 用「快捷方式 → 新建快捷方式」或直接将 Demo 拖入应用列表。确认后，Windows 在当前管理员账户下创建一个按需执行的独立授权任务。管理器在开始菜单生成 `Demo (Admin).lnk`。
4. 在「开机自启」选择 Demo 并开启自启。启动目录增加另一个 `Demo (Admin).lnk`，复用同一任务。
5. 关闭自启只删除启动目录中的副本。移出开始菜单只删除菜单副本。撤销授权后，其他位置引用该任务的快捷方式失效。
6. 「卸载」清理本账户的受管任务、入口和可验证的数据。便携 EXE 仍留在原位。

## 注册和文件位置

### 程序目录

请在普通用户权限下启动管理器或 CLI。管理员终端仅支持只读的 `help`、`--help`、`--version`、`status`、`list` 和 `details`。涉及计划任务的管理操作会单独按需请求管理员权限。

两个版本各自只有一个 EXE。双击启动 WPF 管理器，传入命令使用 CLI。程序通过 `Environment.ProcessPath` 获取当前 EXE 的完整路径。日常 GUI 使用不会自动创建 `data` 目录；仅在使用 CLI 动态授权时按需写入同目录的 `data`。启动时的工作目录可以不同。注册不会复制工具，也不会把运行时安装进系统。

- `ElevatedShortcut-v1.0.0-win-x64.exe` 加载已安装的 x64 .NET 10 Desktop Runtime。
- `ElevatedShortcut-v1.0.0-win-x64-standalone.exe` 自带运行时。首次启动时，.NET 单文件宿主默认在 `%TEMP%\.net` 下释放所需的原生组件。如果设置了 `DOTNET_BUNDLE_EXTRACT_BASE_DIR`，会使用指定的缓存位置。该缓存由 .NET 管理，不存储应用授权。详见微软的[单文件部署说明](https://learn.microsoft.com/dotnet/core/deploying/single-file/overview)。

使用本地可写、可信的目录。同一账户只需保留一份正在使用的 EXE。工具不会在不可写时悄悄改用另一个数据目录。

### Windows 集成

下表中的目录由 `Environment.GetFolderPath` 查询当前账户的 Windows 特殊文件夹。系统重定向过目录时，以 Windows 实际返回的位置为准。

| 对象 | 默认路径或名称 | 创建时机与内容 |
| --- | --- | --- |
| 注册表值 | `HKEY_CURRENT_USER\Software\ElevatedShortcut\ExecutablePath` | `REG_SZ`。保存当前 EXE 的完整路径，例如 `D:\Tools\ElevatedShortcut\ElevatedShortcut-v1.0.0-win-x64.exe`。注册和重新注册写入，卸载移除。 |
| 管理器入口 | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\ElevatedShortcut\ElevatedShortcut 管理器.lnk` | 注册时创建。指向当前目录的管理器，不带参数。 |
| 右键入口 | `%APPDATA%\Microsoft\Windows\SendTo\Create Admin LNK.lnk` | 注册时创建。指向管理器，参数为 `--sendto`，资源管理器在后面追加选中的路径。 |
| 用户添加的菜单链接 | `Programs\ElevatedShortcut\<名称> (Admin).lnk` | 仅在用户通过 GUI 新建或加入时创建。 |
| 登录启动链接 | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\<名称> (Admin).lnk` | 开启登录自启时创建。默认没有任何自启应用。 |
| 源位置链接 | 所选 EXE 或 LNK 的同级目录，失败时使用桌面 | 右键「发送到」和 CLI `create` 创建。 |
| 任务计划程序 | `\ElevatedShortcut\App-<配置 ID>` 和 `\ElevatedShortcut\Shared-<账户 ID>` | 首次使用相应任务类型时创建。均无定时或登录触发器。 |

工具不写 `HKLM`、`Run`、`RunOnce` 或 Windows 的启动项启用状态。不会注册服务、驻留进程或资源管理器扩展。

### 便携数据

`SID` 是当前 Windows 用户的安全标识符。常规注册与 GUI 操作不创建 `data` 目录——独立授权直接读取 Windows 任务计划程序，开始菜单与开机自启状态直接扫描对应系统目录判断，右键「发送到」或 CLI `create` 生成在原目录/桌面的快捷方式不额外落盘记录。

| 相对路径 | 格式与用途 |
| --- | --- |
| `data\<SID>\shared\<配置 ID>.json` | 仅在使用 CLI 动态授权时按需创建，字段为 `Target`、`Arguments`、`Folder`。读取时重算配置 ID。 |

开始菜单与开机自启目录中的快捷方式在扫描、修复、移除和卸载时均严格核对说明标记（`ElevatedShortcut|<Menu|Startup>|<配置 ID>`）、参数（`--run <配置 ID>`）以及目标与工作目录结构；外部文件或已被篡改的快捷方式一律保留。

## 状态检查与重新注册

「注册管理」和 CLI 的 `status` 命令 使用相同的只读检查，分别显示当前程序、注册表、开始菜单、发送到。检查本身不会创建入口、执行目标程序或请求管理员权限。

| 状态 | 判断与操作 |
| --- | --- |
| 未注册 | 程序可用，注册值和两个入口均缺失。点击「注册入口」。 |
| 已注册 | 程序可用，注册路径与当前 EXE 一致，两个入口均匹配。 |
| 需要重新注册 | EXE 已更名或移动、缺少部分入口、目标或参数异常，或同名文件冲突。检查路径后重新注册。 |
| 无法确认 | 权限、文件系统或组件读取异常。排查原因后刷新。 |

注册表只用于检查位置，启动和授权始终使用当前程序目录。一个账户只登记一个 EXE。只缺「发送到」时可单独恢复。删除该入口不会撤销已有授权。

更新版本、切换独立版与精简版、移动目录或给 EXE 改名后，打开需要使用的 EXE 并点击「重新注册」。管理器会更新管理器与「发送到」入口，直接扫描当前用户的开始菜单与启动目录以修复其中的受管快捷方式，随后写入新路径（若使用了 CLI 动态授权，请一并保留 `data` 并在更新通用任务时确认管理员权限）。独立授权任务直接指向目标应用，工具换位置不需要修改它。原应用本身移动或参数变化时，请用新路径重新创建授权。

注册过程有多个独立的系统写入操作。发生权限错误或同名冲突时，已完成的部分可能保留。处理冲突后可以重复注册。开始菜单与开机自启快捷方式若仍指向旧路径会被标为「路径需修复」，重新注册时自动更新。通过「发送到」或 CLI `create` 放在其他目录或桌面的外部快捷方式不纳入追踪，移动 EXE 后可按需重新创建或手动清理。

## 目标解析与快捷方式

输入支持本地 EXE 和目标为本地 EXE 的普通 Windows LNK。管理器通过 `IShellLinkW` 和 `IPersistFile` 读取目标、原始参数、工作目录和图标索引。工作目录为空时取目标程序目录。拒绝递归使用本工具生成的链接、UNC 路径、映射网络盘、缺失目标和任务参数占位符。

- 配置 ID 从当前账户、任务类型、目标、参数和工作目录计算。路径比较忽略大小写，参数保留原文。相同配置可以从不同原始 LNK 复用，参数不同则分开管理。
- 应用快捷方式的目标为运行中的工具 EXE，参数为 `--run <配置 ID>`，工作目录为当前工具目录。图标优先使用原 LNK 的配置。
- 「发送到」和 CLI 优先输出到选中文件的目录。选中 LNK 时优先使用 LNK 所在的目录。原目录不可写时使用当前用户桌面，不建额外子目录。
- 菜单和自启的目标目录固定，不会回退到桌面。有同名外部文件时使用编号，已匹配的链接可重复使用。CLI 动态授权链接使用 `(Admin Dynamic)` 后缀。
- 「立即运行」提交任务后只能确认请求已提交。任务的上次运行时间与结果不代表实际窗口或托盘状态。

## 两种授权模式

### 独立授权（默认）

独立授权是 GUI 与 CLI 的默认选项。第一次创建时，普通进程将原始文件路径、期望的配置 ID 和用户 SID 交给临时提权的同目录管理器。提权进程重新读取源文件，确认 SID 和配置 ID 一致，再向用户展示实际路径、参数与工作目录。拒绝确认就停止创建。

Windows 任务使用交互式登录令牌和最高可用权限，动作直接指向批准的目标 EXE、参数和工作目录。任务描述采用三行格式，续行以 `| ` 起始（支持换行的视图按多行显示，忽略裸 LF 的 `taskschd.msc` 界面自然拼成 ` | ` 分隔）。点击链接时，管理器核对任务名称、作者、描述归属标记、账户、登录类型、权限级别、触发器和唯一的执行动作。验证通过后调用 `IRegisteredTask.Run`。相同配置可复用已有任务。

### 动态授权（仅 CLI）

动态授权不在 GUI 界面中提供，仅保留 CLI 入口（`create --dynamic` / `dynamic`），由单一高权限通用任务按 `data\<SID>\shared` 中的配置 ID 直接拉起目标应用。该模式不额外做二次确认防护，仅在主动使用 CLI 时按需启用，不支持「开机自启」。

### 任务权限和归属

任务文件夹允许用户读取和遍历。受管任务由管理员组拥有，管理员组和 SYSTEM 可管理，当前用户可读、可运行。注册时使用 `TASK_DONT_ADD_PRINCIPAL_ACE`。创建任务时不会覆盖无法确认归属的同名任务。卸载只处理身份和动作均可核实的当前用户任务。

## 登录自启

开启时，在 Windows 当前用户的 Startup 文件夹创建一份引用专用任务的快捷方式。已有授权可直接复用。关闭时只删除该链接。无需常驻，不在系统登录前启动，也不改变应用自己的启动设置。

自启接受无参数，或由 `-`、`--`、`/` 引导的下列独立开关，大小写不敏感。

```text
minimized  minimise  minimize  tray  silent  background  autostart  startup
```

自启目标和工作目录的路径链不能包含重解析点。工具显示「已添加自启」表示存在可核实的启动链接。Windows 启动设置可以另外禁用它。验证时注销并重新登录同一账户。遇到重复启动先检查应用自带设置。

## 卸载

GUI 点击「注册管理 → 卸载」，或运行 `ElevatedShortcut-v1.0.0-win-x64.exe uninstall` 并输入 `UNINSTALL`。

1. 检查当前账户的受管任务。存在任务时先请求 UAC 并展示删除数量。取消时不继续清理用户文件。
2. 删除可确认的独立授权与动态授权任务。只有任务文件夹没有其他任务和子目录时才移除它。
3. 回到普通用户权限，清理开始菜单与启动目录中的受管快捷方式、管理器与发送到入口，以及可能存在的 CLI 动态授权配置和空目录。已改动或无法确认的快捷方式以及外部源位置快捷方式会保留。
4. 删除 `HKCU\Software\ElevatedShortcut` 下的 `ExecutablePath` 值。只有该键没有其他值和子键时才删除键本身。

卸载保留便携 EXE、.NET 宿主缓存、原始应用、原始 LNK、其他账户的数据及不相关文件。不会全盘搜索已移动或重命名的链接。权限错误可能导致部分清理，处理原因后可重试。

## 实现入口

| 源码 | 主要职责 |
| --- | --- |
| `src/MainWindow.xaml`、`src/Manager.cs` | 主窗口布局、图标提取、拖放添加、搜索筛选与交互控制 |
| `src/FluentDialog.cs` | 浅/深色主题调色、DWM 标题栏同步与统一 Fluent 确认/提示弹窗 |
| `src/ApplicationService.cs` | GUI 与 CLI 共用的操作和管理器启动分派 |
| `src/Installation.cs` | 注册状态、登记与清理、同账户管理员确认 |
| `src/Launch.cs` | 目录定位、解析 EXE/LNK、配置 ID、自启策略 |
| `src/Links.cs`、`src/ShellLink.cs` | 原生快捷方式读写、系统目录扫描、验证和修复 |
| `src/Approvals.cs` | 任务计划程序 COM、归属核验和 CLI 动态授权配置 |
| `src/CommandLine.cs` | 命令行入口 |
| `build/Release.proj` | 发布两个单文件 EXE 和校验清单，详见[开发指南](development.md) |

相关 Windows 接口见微软的 [Task Scheduler 2.0](https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-2-0-interfaces)、[任务注册](https://learn.microsoft.com/en-us/windows/win32/api/taskschd/nf-taskschd-itaskfolder-registertaskdefinition)、[按需运行](https://learn.microsoft.com/en-us/windows/win32/api/taskschd/nf-taskschd-iregisteredtask-run)、[Shell Link](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ishelllinkw) 与 [Windows 特殊目录](https://learn.microsoft.com/en-us/dotnet/api/system.environment.specialfolder)文档。
