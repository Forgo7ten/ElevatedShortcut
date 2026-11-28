# 开发、构建与发布

在 Windows x64 上使用 .NET 10 SDK。GUI 和命令行共用 `src/ElevatedShortcut.csproj`，测试项目为 `tests/ElevatedShortcut.Tests.csproj`。下列命令从仓库根目录运行。

## 准备环境

安装微软的 [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0)，也可以使用 Windows 包管理器。

```bat
winget install --id Microsoft.DotNet.SDK.10 --exact
```

安装后重新打开终端，检查已安装的版本和项目实际选用的版本。

```bat
where.exe dotnet
dotnet --list-sdks
dotnet --version
dotnet nuget list source
```

- `dotnet --version` 在仓库内应显示 `10.0.xxx`。`global.json` 选择从 `10.0.100` 起的最新已安装稳定版 10.0 SDK。可以同时保留其他 SDK。
- 运行精简版用的 Desktop Runtime 只负责运行程序。编译和发布都需要 SDK。
- `NuGet.Config` 将此仓库的还原源设为 `https://api.nuget.org/v3/index.json`。首次构建需要下载单文件发布工具，首次独立发布还要下载 Windows 运行时包。请允许 NuGet 访问该地址。

## 直接生成两个 EXE

```bat
dotnet msbuild build\Release.proj -t:Package
```

此命令包含依赖还原和 Release 发布，可直接在新克隆的仓库执行。输出位于 `artifacts\`。以下是默认版本 `1.0.0` 的文件名。

| 文件 | 内容 |
| --- | --- |
| `ElevatedShortcut-v1.0.0-win-x64-standalone.exe` | 自带 .NET 10 和 WPF 运行时，单文件压缩发布 |
| `ElevatedShortcut-v1.0.0-win-x64.exe` | 依赖本机 x64 .NET 10 Desktop Runtime 的单文件程序 |
| `SHA256SUMS.txt` | 两个 EXE 的文件校验值 |

每个 EXE 均可独立下载。双击打开 GUI，传入命令调用 CLI。查看版本和注册状态可使用以下命令。在交互式 CMD 中，`start /wait` 会等待图形程序返回。

```bat
start "" /wait "artifacts\ElevatedShortcut-v1.0.0-win-x64.exe" --version
start "" /wait "artifacts\ElevatedShortcut-v1.0.0-win-x64-standalone.exe" status
```

打包任务分别运行 `dotnet publish`，每次使用独立临时目录。它检查输出中只有预期的单个 EXE，运行 `--version`、`help` 和 `status`，再复制两个文件并生成校验清单。它不会注册程序、创建任务或启动已授权应用。

## 日常开发与测试

```bat
dotnet build ElevatedShortcut.sln -c Release
dotnet run --project tests\ElevatedShortcut.Tests.csproj -c Release --no-build
dotnet run --project src\ElevatedShortcut.csproj -c Release --no-build
```

前两条命令用于编译和自动化检查。第三条打开本地 GUI。`dotnet build` 的输出用于开发，`artifacts` 中的单文件 EXE 用于分发。若在开发目录点击「注册入口」，Windows 将登记该构建目录中的 EXE。清理构建输出前应先卸载该入口。

自动化检查在临时目录创建真实 LNK，验证路径修复、重复创建、冲突处理和卸载边界。测试还会读取内存中的任务定义，加载 WPF 主窗口与 Fluent 确认弹窗并检查 CLI 的输出和退出码。测试不写实际启动目录或注册表，也不创建系统任务。

以下操作会修改当前账户的 Windows 集成，建议使用单独的 Windows 测试账户。

| 手工验证 | 预期结果 |
| --- | --- |
| 分别启动两个 EXE | 独立版能在无共享运行时的机器上启动，精简版使用已安装的桌面运行时 |
| 注册后更改文件名或移动目录并重新注册 | 注册路径、菜单入口、发送到以及开始菜单/开机自启快捷方式指向当前 EXE，且不生成多余 `data` 目录 |
| 首次创建时取消管理员确认 | 不生成未授权的快捷方式 |
| 使用发送到和 CLI 创建同一配置 | 复用专用任务，保留源文件旁的链接，不自动加入开始菜单 |
| 在 GUI 加入开始菜单并开启自启，再注销登录 | 登录后启动。关闭自启后，菜单仍可手动运行 |
| 执行「卸载」 | 移除可核实的受管项，保留当前 EXE、原应用和无关文件 |

## 版本与 GitHub Release

`Directory.Build.props` 中的 `Version` 决定程序版本和发布文件名。更新版本时同步检查文档示例。`v` 由构建流程添加，`Version` 中填写 `1.0.0` 这样的数字版本。

1. 分支推送、拉取请求及手动触发会运行 [Windows 构建工作流](../.github/workflows/validate.yml)。工作流编译解决方案、运行测试、发布两个单文件程序，并保存校验清单。
2. 推送 `v*` 标签时，构建会校验标签与项目版本是否一致。默认版本对应 `v1.0.0`。不一致时构建失败。
3. 通过校验后，发布任务在 Linux 上重新验证 SHA-256，创建该标签的 GitHub Release 并附上两个 EXE 和校验清单。普通构建与手工触发只生成工作流产物。

## 常见构建错误

| 现象 | 排查步骤 |
| --- | --- |
| `NETSDK1045`，输出中出现 `sdk\6.0.428` 或旧版 MSBuild | 查看 `dotnet --list-sdks`。安装 x64 SDK 10 后重新打开终端。若仍选中旧版，用 `where.exe dotnet` 检查是否优先使用了 x86 或自定义路径 |
| 提示找不到兼容 SDK | 在仓库根目录执行 `dotnet --version`，核对 `global.json` 和本机 10.0 SDK。仅安装运行时无法满足要求 |
| `NU1100`、`NU1301` 或首次还原失败 | 运行 `dotnet nuget list source`，核对根目录的 `NuGet.Config`、网络及代理。可用 `dotnet restore ElevatedShortcut.sln` 单独验证 |
| `MSB3073` | 这是外部命令失败后的汇总。先查前面第一条 SDK、NuGet、编译或运行错误 |
| 精简版启动提示缺少框架 | 安装 x64 .NET 10 Desktop Runtime，或使用带 `-standalone` 的 EXE |

微软参考资料包括 [Windows 上安装 .NET](https://learn.microsoft.com/dotnet/core/install/windows)、[SDK 版本选择](https://learn.microsoft.com/dotnet/core/tools/global-json)、[NETSDK1045](https://learn.microsoft.com/dotnet/core/tools/sdk-errors/netsdk1045) 和 [单文件部署](https://learn.microsoft.com/dotnet/core/deploying/single-file/overview)。
