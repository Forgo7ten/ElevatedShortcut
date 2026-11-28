using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace ElevatedShortcut
{
    internal static class ShellIcon
    {
        private const uint ShgfiIcon = 0x000000100;
        private const uint ShgfiLargeIcon = 0x000000000;
        private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileInfo
        {
            public nint hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern nint SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(nint hIcon);

        public static ImageSource Get(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            lock (Cache)
            {
                if (Cache.TryGetValue(path, out var cached)) return cached;
            }
            ImageSource result = null;
            try
            {
                if (File.Exists(path))
                {
                    var info = new ShFileInfo();
                    if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon) != 0 && info.hIcon != 0)
                    {
                        try
                        {
                            var bitmap = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            bitmap.Freeze();
                            result = bitmap;
                        }
                        finally { DestroyIcon(info.hIcon); }
                    }
                }
            }
            catch { }
            lock (Cache) Cache[path] = result;
            return result;
        }
    }

    public sealed class Entry
    {
        public string Id { get; set; }
        public string App { get; set; }
        public string Target { get; set; }
        public string Args { get; set; }
        public string Directory { get; set; }
        public string MenuPath { get; set; }
        public string StartupPath { get; set; }
        public bool MenuStale { get; set; }
        public bool StartupStale { get; set; }
        public string LastRun { get; set; }
        public string Result { get; set; }
        public bool Enabled { get; set; }
        public bool Authorized { get; set; }
        public bool Shared { get; set; }
        public bool LoginView { get; set; }
        public bool HasMenu => !string.IsNullOrEmpty(MenuPath);
        public bool HasStartup => !string.IsNullOrEmpty(StartupPath);
        public ImageSource AppIcon => ShellIcon.Get(Target);
        public string ModeLabel => Shared ? "动态授权" : "独立授权";

        public string Subtitle => Authorized ? Target : (LoginView ? StartupPath : MenuPath);

        public string StatusTone
        {
            get
            {
                if (!Authorized) return "Danger";
                if (!Enabled) return "Warn";
                if (LoginView) return !HasStartup ? "Muted" : StartupStale ? "Warn" : "Good";
                return !HasMenu ? "Muted" : MenuStale ? "Warn" : "Good";
            }
        }

        public string Label
        {
            get
            {
                if (!Authorized) return "授权缺失";
                if (!Enabled) return "任务已停用";
                if (LoginView) return !HasStartup ? "未开启自启" : StartupStale ? "路径需修复" : "已开启自启";
                return !HasMenu ? "未加入菜单" : MenuStale ? "路径需修复" : "已加入菜单";
            }
        }

        public string Info =>
            "目标　" + Target + "\n参数　" + (string.IsNullOrEmpty(Args) ? "无" : Args) + "\n目录　" + Directory;
    }

    public sealed class Report
    {
        public string State { get; set; }
        public InstallItem[] Items { get; set; }
        public bool Healthy(string id) => Items.Any(i => i.Id == id && i.State == "Healthy");
        public bool Usable => Healthy("Core") && Healthy("Registry");
    }

    public sealed class InstallItem
    {
        public string Id { get; set; }
        public string State { get; set; }
        public string Detail { get; set; }
        public string Path { get; set; }

        public string Glyph => Id switch
        {
            "SendTo" => "\uE724",
            "StartMenu" => "\uE8A9",
            "Registry" => "\uE74C",
            _ => "\uE756"
        };

        public string Title => Id switch
        {
            "SendTo" => "右键发送到",
            "StartMenu" => "开始菜单入口",
            "Registry" => "注册表路径",
            _ => "当前程序"
        };

        public string StatusLabel => State switch
        {
            "Healthy" => "正常",
            "Missing" => "未注册",
            "Issue" => "需检查",
            _ => "无法读取"
        };
    }

    internal enum Page { Shortcuts, Login, Install, About }

    internal sealed class Manager
    {
        private const string RepoUrl = "https://github.com/Forgo7ten/ElevatedShortcut";
        private const string ReleasesUrl = "https://github.com/Forgo7ten/ElevatedShortcut/releases";

        private readonly Window window;
        private readonly ListBox list;
        private readonly TextBox searchBox;
        private readonly ApplicationService service;
        private Report report;
        private Entry[] entries = Array.Empty<Entry>();
        private Page page;
        private bool busy;
        private bool isDark;

        private bool Login => page == Page.Login;
        private bool Registered => report != null && report.Usable;
        private Entry Selected => list.SelectedItem as Entry;

        private T Find<T>(string name) where T : class => (T)window.FindName(name);
        private Button Button(string name) => Find<Button>(name);
        private TextBlock Text(string name) => Find<TextBlock>(name);

        public Manager(Window view, ApplicationService application)
        {
            window = view;
            service = application;
            list = Find<ListBox>("Items");
            searchBox = Find<TextBox>("SearchBox");

            using (var current = WindowsIdentity.GetCurrent())
            {
                Text("Account").Text = current.Name;
                Text("Account").ToolTip = current.Name;
            }
            var version = typeof(Manager).Assembly.GetName().Version;
            string versionText = version != null ? "v" + version.ToString(3) : "v1.0.0";
            Text("VersionLabel").Text = versionText;
            Text("AboutVersion").Text = versionText;
            Text("AboutRuntime").Text = $".NET {Environment.Version.Major}.{Environment.Version.Minor} · Windows x64";
            Text("AboutExePath").Text = Paths.System.Exe;

            using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico"))
            {
                var decoder = new IconBitmapDecoder(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var logo = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 32)).First();
                var largeLogo = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                Find<Image>("Logo").Source = logo;
                Find<Image>("AboutLogo").Source = largeLogo;
                window.Icon = logo;
            }

            ApplyTheme();
            window.SourceInitialized += (s, e) => ApplyWindowChrome();

            Button("NavFixed").Click += (s, e) => Navigate(Page.Shortcuts);
            Button("NavLogin").Click += (s, e) => Navigate(Page.Login);
            Button("NavInstall").Click += async (s, e) =>
            {
                Navigate(Page.Install);
                await Operation(Refresh);
            };
            Button("NavAbout").Click += (s, e) => Navigate(Page.About);
            Button("BadgeButton").Click += async (s, e) =>
            {
                Navigate(Page.Install);
                await Operation(Refresh);
            };

            Button("Refresh").Click += async (s, e) => await Operation(Refresh);
            Button("Add").Click += async (s, e) => await Operation(Add);
            Button("MenuLink").Click += async (s, e) => await Operation(ToggleLink);
            Button("Primary").Click += async (s, e) => await Operation(Primary);
            Button("Revoke").Click += async (s, e) => await Operation(Revoke);
            Button("Install").Click += async (s, e) => await Operation(() => Maintain("Install"));
            Button("Restore").Click += async (s, e) => await Operation(() => Maintain("RestoreSendTo"));
            Button("Uninstall").Click += async (s, e) => await Operation(() => Maintain("Uninstall"));
            Button("OpenFolder").Click += (s, e) => Open(Login ? Paths.System.Startup : Paths.System.Menu);
            Button("SystemStartup").Click += (s, e) => Open("ms-settings:startupapps");
            Button("CopyTarget").Click += (s, e) => CopySelectedTarget();
            Button("OpenTargetDir").Click += (s, e) => RevealSelectedTarget();
            Button("OpenAppDir").Click += (s, e) => Open(Paths.System.Root);
            Button("OpenGitHub").Click += (s, e) => Open(RepoUrl);
            Button("OpenReleases").Click += (s, e) => Open(ReleasesUrl);

            var dropTarget = Find<Border>("TaskListPanel");
            dropTarget.PreviewDragEnter += OnListDragOver;
            dropTarget.PreviewDragOver += OnListDragOver;
            dropTarget.DragLeave += (s, e) => Show(false, "DropOverlay");
            dropTarget.PreviewDrop += OnListDrop;

            searchBox.TextChanged += (s, e) =>
            {
                bool hasText = !string.IsNullOrEmpty(searchBox.Text);
                Show(!hasText, "SearchPlaceholder");
                Show(hasText, "ClearSearch");
                if (page != Page.Install) Render(Selected?.Id);
            };
            Button("ClearSearch").Click += (s, e) =>
            {
                searchBox.Text = "";
                searchBox.Focus();
            };

            list.SelectionChanged += (s, e) => Selection();

            window.Loaded += async (s, e) =>
            {
                Navigate(Page.Install);
                await Operation(async () =>
                {
                    await CheckInstallation();
                    if (Registered) await Reload();
                    if (report.State != "Ready") return "已检查便携目录和当前账户。";
                    Navigate(Page.Shortcuts);
                    return "仅显示当前账户的授权应用与快捷方式。";
                });
            };
        }

        private void ApplyWindowChrome() => AppTheme.ApplyChrome(window, isDark);

        private void ApplyTheme() => isDark = AppTheme.Apply(window);

        private void Show(bool visible, params string[] names)
        {
            foreach (string name in names)
                Find<FrameworkElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Navigate(Page target)
        {
            page = target;
            bool install = page == Page.Install;
            bool about = page == Page.About;
            bool taskPage = !install && !about;

            Text("PageTitle").Text = about ? "关于 ElevatedShortcut"
                : install ? "注册管理"
                : Login ? "开机自启" : "管理员快捷方式";
            Text("PageHint").Text = about
                ? "基于 Windows 任务计划程序预授权机制，保持系统 UAC 开启的同时便捷运行常用管理员程序。"
                : install
                    ? "直接使用当前 EXE，日常使用不生成本地 data 目录。移动或改名后从新位置重新注册即可修复系统入口与快捷方式。"
                    : Login
                        ? "在当前账户的 Windows「启动」目录管理自启快捷方式，支持直接拖入 EXE 或 LNK 添加。"
                        : "以独立授权方式为可信应用创建免 UAC 管理员快捷方式，支持直接拖入 EXE 或 LNK 到列表添加。";

            Button("Add").Content = Login ? "＋ 添加自启应用" : "＋ 新建快捷方式";
            Button("OpenFolder").Content = Login ? "打开启动目录" : "打开菜单目录";
            Text("DropTitle").Text = Login ? "松开鼠标以添加开机自启" : "松开鼠标以创建快捷方式";
            Text("DropHint").Text = Login
                ? "支持拖入本地 .exe 或原始 .lnk 文件（仅独立授权）"
                : "支持拖入本地 .exe 或原始 .lnk 文件并加入开始菜单";

            Show(install, "InstallPanel", "Install");
            Show(about, "AboutPanel");
            Show(taskPage, "TaskToolbar", "TaskWorkspace", "Add");
            Show(!about, "Refresh");
            Show(Login, "SystemStartup");
            Show(!Login, "SecondaryActionsGrid");
            Show(false, "DropOverlay");

            string selectedNav = about ? "NavAbout" : install ? "NavInstall" : Login ? "NavLogin" : "NavFixed";
            foreach (string nav in new[] { "NavFixed", "NavLogin", "NavInstall", "NavAbout" })
                Button(nav).Tag = nav == selectedNav ? "Active" : null;

            if (!taskPage)
            {
                Show(false, "CountPill");
            }
            else
            {
                Render(Selected?.Id);
            }
            UpdateButtons();
        }

        private void UpdateNavCounts()
        {
            int shortcutCount = entries.Count(x => x.Target != null || x.HasMenu);
            int loginCount = entries.Count(x => !x.Shared && x.HasStartup);
            Text("NavFixedCount").Text = shortcutCount.ToString();
            Show(shortcutCount > 0, "NavFixedBadge");
            Text("NavLoginCount").Text = loginCount.ToString();
            Show(loginCount > 0, "NavLoginBadge");
        }

        private void UpdateButtons()
        {
            bool install = page == Page.Install;
            Button("Install").Content = report == null || report.State == "Missing" ? "注册入口" : "重新注册";
            Show(install && Registered && !report.Healthy("SendTo"), "Restore");
            Button("Install").IsEnabled = !busy && report != null && report.State != "Unknown";
            Button("Uninstall").IsEnabled = !busy && report != null && report.State != "Unknown";
            foreach (string name in new[] { "NavFixed", "NavLogin", "NavInstall", "NavAbout", "BadgeButton", "Refresh", "Add", "Restore", "OpenFolder", "SystemStartup" })
                Button(name).IsEnabled = !busy;
            Selection();
        }

        private void Render(string keep)
        {
            UpdateNavCounts();
            var allRows = entries
                .Where(x => (!Login || !x.Shared) && (x.Target != null || (Login ? x.HasStartup : x.HasMenu)))
                .OrderByDescending(x => Login ? x.HasStartup : x.HasMenu)
                .ThenBy(x => x.App, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            string query = searchBox.Text?.Trim() ?? "";
            var rows = string.IsNullOrEmpty(query)
                ? allRows
                : allRows.Where(x =>
                    (x.App?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.Target?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.Directory?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.Args?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).ToArray();

            foreach (var item in rows) item.LoginView = Login;

            list.ItemsSource = rows;
            list.SelectedItem = rows.FirstOrDefault(x => x.Id == keep) ?? rows.FirstOrDefault();

            if (allRows.Length > 0)
            {
                Text("CountText").Text = string.IsNullOrEmpty(query)
                    ? $"{allRows.Length} 项"
                    : $"筛选 {rows.Length} / {allRows.Length} 项";
                Show(true, "CountPill");
            }
            else
            {
                Show(false, "CountPill");
            }

            if (rows.Length == 0)
            {
                if (!Registered)
                {
                    Text("EmptyGlyph").Text = "\uE713";
                    Text("EmptyTitle").Text = "尚未注册当前程序";
                    Text("Empty").Text = "请先前往「注册管理」点击「注册入口」，完成后即可在此添加应用。";
                }
                else if (!string.IsNullOrEmpty(query))
                {
                    Text("EmptyGlyph").Text = "\uE721";
                    Text("EmptyTitle").Text = "没有匹配的应用";
                    Text("Empty").Text = "尝试更换关键词，或清空搜索框查看全部条目。";
                }
                else if (Login)
                {
                    Text("EmptyGlyph").Text = "\uE7E8";
                    Text("EmptyTitle").Text = "暂无开机自启应用";
                    Text("Empty").Text = "将 .exe 或原始 .lnk 拖入此处，或点击右上角「添加自启应用」。";
                }
                else
                {
                    Text("EmptyGlyph").Text = "\uE71B";
                    Text("EmptyTitle").Text = "还没有授权应用";
                    Text("Empty").Text = "将 .exe 或原始 .lnk 拖入此处、点击「新建快捷方式」，或右键选择「发送到 → Create Admin LNK」。";
                }
            }
            Show(rows.Length == 0, "EmptyPanel");
            Selection();
        }

        private void ApplyTone(Border pill, TextBlock label, string tone)
        {
            string bg = tone switch { "Good" => "GoodSoft", "Warn" => "WarnSoft", "Danger" => "DangerSoft", "Accent" => "AccentSoft", _ => "SurfaceAlt" };
            string fg = tone switch { "Good" => "Good", "Warn" => "Warn", "Danger" => "Danger", "Accent" => "Accent", _ => "Muted" };
            pill.SetResourceReference(Border.BackgroundProperty, bg);
            label.SetResourceReference(TextBlock.ForegroundProperty, fg);
        }

        private void Selection()
        {
            var item = Selected;
            bool available = !busy && Registered && item != null;
            bool valid = available && item.Authorized && item.Enabled;
            Button("Add").IsEnabled = !busy && Registered;

            if (item == null)
            {
                Show(false, "InspectorContent");
                Show(true, "InspectorEmpty");
                Text("InspectorEmptyHint").Text = Login
                    ? "选中应用可开启或关闭登录自启。Windows 启动设置也会影响实际启动。"
                    : "从左侧选择应用以查看启动配置、快捷方式位置，或立即以管理员权限运行。";
                return;
            }

            Show(true, "InspectorContent");
            Show(false, "InspectorEmpty");

            var appIcon = item.AppIcon;
            Find<Image>("DetailIcon").Source = appIcon;
            Show(appIcon == null, "DetailFallbackGlyph");
            Text("DetailTitle").Text = item.App;
            Text("DetailModeText").Text = item.ModeLabel;
            ApplyTone(Find<Border>("DetailModePill"), Text("DetailModeText"), item.Shared ? "Warn" : "Accent");

            Text("DetailStatusText").Text = item.Label;
            ApplyTone(Find<Border>("DetailStatusPill"), Text("DetailStatusText"), item.StatusTone);

            bool hasTarget = !string.IsNullOrEmpty(item.Target);
            Show(hasTarget, "DetailTargetBlock", "DetailArgsBlock", "DetailDirBlock");
            if (hasTarget)
            {
                Text("DetailTarget").Text = item.Target;
                Text("DetailArgs").Text = string.IsNullOrEmpty(item.Args) ? "无" : item.Args;
                Text("DetailDir").Text = item.Directory;
            }
            Button("CopyTarget").IsEnabled = hasTarget;
            Button("OpenTargetDir").IsEnabled = hasTarget;

            string linkPath = Login ? item.StartupPath : item.MenuPath;
            Show(!string.IsNullOrEmpty(linkPath), "DetailLinkBlock");
            if (!string.IsNullOrEmpty(linkPath))
            {
                Text("DetailLinkLabel").Text = Login ? "启动目录快捷方式" : "开始菜单快捷方式";
                Text("DetailLink").Text = linkPath;
            }

            bool staleLink = Login ? item.StartupStale : item.MenuStale;
            bool showAlert = !item.Authorized || !item.Enabled || staleLink;
            Show(showAlert, "DetailAlertBox");
            if (!item.Authorized)
                Text("DetailAlertText").Text = "对应的计划任务授权已失效或被删除，可以移除残留的快捷方式。";
            else if (!item.Enabled)
                Text("DetailAlertText").Text = "该应用的计划任务已在系统任务计划程序中被停用，请先启用或重新添加。";
            else if (staleLink)
                Text("DetailAlertText").Text = "该快捷方式仍指向旧程序路径，请前往「注册管理」点击「重新注册」修复。";

            Text("Details").Text = !item.Authorized
                ? "可通过下方按钮清理失效的快捷方式链接。"
                : Login
                    ? "自启通过当前账户的 Windows 启动目录触发；若未按预期启动，请检查「系统启动设置」。"
                    : item.Shared
                        ? "此条目为 CLI 创建的动态授权配置，通过单一高权限任务按配置 ID 启动。"
                        : $"上次运行：{item.LastRun}   ·   任务结果：{item.Result}";

            Button("Primary").Content = !Login ? "▶  立即以管理员运行" : item.HasStartup ? "关闭登录自启" : "开启登录自启";
            Button("Primary").IsEnabled = valid || (Login && available && item.HasStartup);
            Button("MenuLink").Content = item.HasMenu ? "移出开始菜单" : "加入开始菜单";
            Button("MenuLink").IsEnabled = valid || (available && item.HasMenu);
            Button("Revoke").Content = item.Shared ? "移除动态配置" : "撤销授权";
            Button("Revoke").IsEnabled = available && item.Target != null;
        }

        private void CopySelectedTarget()
        {
            if (string.IsNullOrEmpty(Selected?.Target)) return;
            try
            {
                Clipboard.SetText(Selected.Target);
                Text("Status").Text = "已复制目标程序路径。";
            }
            catch (Exception ex) { Text("Status").Text = ex.Message; }
        }

        private void RevealSelectedTarget()
        {
            string target = Selected?.Target;
            if (string.IsNullOrEmpty(target)) return;
            try
            {
                if (File.Exists(target))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + target + "\"") { UseShellExecute = true });
                else if (Directory.Exists(Selected.Directory))
                    Open(Selected.Directory);
                else
                    Text("Status").Text = "目标文件或目录不存在。";
            }
            catch (Exception ex) { Text("Status").Text = ex.Message; }
        }

        private void UpdateInstallBanner(Report result)
        {
            var banner = Find<Border>("InstallBanner");
            var iconBox = Find<Border>("BannerIconBox");
            var glyph = Text("BannerGlyph");
            var title = Text("BannerTitle");
            var desc = Text("BannerDesc");
            var dot = Find<Ellipse>("BadgeDot");
            var badge = Text("Badge");

            if (result.State == "Ready")
            {
                badge.Text = "已注册 · 正常";
                badge.SetResourceReference(TextBlock.ForegroundProperty, "Good");
                dot.SetResourceReference(Shape.FillProperty, "Good");
                banner.SetResourceReference(Border.BorderBrushProperty, "GoodLine");
                iconBox.SetResourceReference(Border.BackgroundProperty, "GoodSoft");
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Good");
                glyph.Text = "\uE73E";
                title.Text = "当前便携环境已就绪";
                desc.Text = "注册路径、开始菜单与「发送到」入口均与当前程序一致。";
            }
            else if (result.State == "Missing")
            {
                badge.Text = "尚未注册";
                badge.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                dot.SetResourceReference(Shape.FillProperty, "Muted");
                banner.SetResourceReference(Border.BorderBrushProperty, "Line");
                iconBox.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                glyph.Text = "\uE946";
                title.Text = "当前账户尚未注册入口";
                desc.Text = "点击右上角「注册入口」，将当前程序路径写入当前账户并创建快捷入口。";
            }
            else if (result.State == "Partial")
            {
                badge.Text = "需要重新注册";
                badge.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
                dot.SetResourceReference(Shape.FillProperty, "Warn");
                banner.SetResourceReference(Border.BorderBrushProperty, "WarnLine");
                iconBox.SetResourceReference(Border.BackgroundProperty, "WarnSoft");
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
                glyph.Text = "\uE7BA";
                title.Text = "检测到路径变更或入口缺失";
                desc.Text = "程序可能已移动、改名或缺少部分入口。点击右上角「重新注册」即可自动修复。";
            }
            else
            {
                badge.Text = "无法确认";
                badge.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
                dot.SetResourceReference(Shape.FillProperty, "Danger");
                banner.SetResourceReference(Border.BorderBrushProperty, "DangerLine");
                iconBox.SetResourceReference(Border.BackgroundProperty, "DangerSoft");
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
                glyph.Text = "\uE783";
                title.Text = "无法确认当前注册状态";
                desc.Text = "读取系统位置时遇到异常，请检查下方各项详情后刷新重试。";
            }
        }

        private async Task CheckInstallation()
        {
            var view = Find<ItemsControl>("InstallItems");
            report = null;
            view.ItemsSource = null;
            Text("Badge").Text = "正在检测状态…";
            try
            {
                var result = await Task.Run(service.Installation.Check);
                report = result;
                view.ItemsSource = result.Items;
                UpdateInstallBanner(result);
                if (!Registered)
                {
                    entries = Array.Empty<Entry>();
                    UpdateNavCounts();
                }
            }
            catch
            {
                Text("Badge").Text = "无法确认";
                throw;
            }
        }

        private async Task Reload(string keep = null)
        {
            if (keep == null && Selected != null) keep = Selected.Id;
            entries = await Task.Run(service.List);
            UpdateNavCounts();
            if (page is Page.Shortcuts or Page.Login) Render(keep);
        }

        private async Task<string> Refresh()
        {
            await CheckInstallation();
            if (Registered) await Reload();
            else if (page != Page.Install) Navigate(Page.Install);
            return "已刷新状态与应用列表。";
        }

        private async Task Operation(Func<Task<string>> job)
        {
            if (busy) return;
            busy = true;
            UpdateButtons();
            Text("Status").Text = "正在处理…";
            try { Text("Status").Text = await job(); }
            catch (OperationCanceledException) { Text("Status").Text = "已取消。"; }
            catch (Exception ex) { Text("Status").Text = ex.GetBaseException().Message; }
            finally
            {
                Text("Status").ToolTip = Text("Status").Text;
                busy = false;
                UpdateButtons();
            }
        }

        private bool Confirm(DialogSpec spec) => FluentDialog.Confirm(window, spec);

        private static DialogField[] AppFields(string target, string args, string dir, string extraLabel = null, string extraValue = null)
        {
            var list = new List<DialogField>
            {
                new() { Label = "目标程序", Value = target },
                new() { Label = "启动参数", Value = string.IsNullOrEmpty(args) ? "无" : args },
                new() { Label = "工作目录", Value = dir }
            };
            if (!string.IsNullOrEmpty(extraLabel) && !string.IsNullOrEmpty(extraValue))
                list.Add(new DialogField { Label = extraLabel, Value = extraValue });
            return list.ToArray();
        }

        private void Open(string path)
        {
            try
            {
                bool isUri = path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path == "ms-settings:startupapps";
                if (!isUri && !Directory.Exists(path))
                {
                    Text("Status").Text = "此目录尚未创建。";
                    return;
                }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception e) { Text("Status").Text = e.Message; }
        }

        private async Task<string> Maintain(string action)
        {
            bool remove = action == "Uninstall";
            if (remove && !Confirm(new DialogSpec
            {
                Title = "卸载 ElevatedShortcut？",
                Subtitle = "将清理当前账户的全部受管计划任务、注册表路径、动态配置，以及可核实的快捷方式、自启项与菜单入口。",
                Glyph = "\uE74D",
                Tone = DialogTone.Danger,
                Callout = "当前便携 EXE、原应用程序与不相关文件都会保留。若需彻底删除工具，请在退出后手动删除 EXE 文件。",
                CalloutTone = DialogTone.Warn,
                ConfirmText = "确认卸载",
                DefaultCancel = true
            }))
                return "已取消卸载。";
            try
            {
                await Task.Run(() =>
                {
                    if (remove) service.Installation.Uninstall();
                    else if (action == "RestoreSendTo") service.Links.InstallEntry(false);
                    else service.Installation.Register();
                });
            }
            finally { await CheckInstallation(); }
            if (remove)
                return report.State == "Missing" ? "已卸载，程序文件已保留。" : "已处理当前账户，请核对剩余入口。";
            if (Registered) await Reload();
            return report.State == "Ready" ? "已注册。现在可以在「快捷方式」添加应用。" : "请检查上方各项状态。";
        }

        private static string[] ExtractDroppedFiles(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return Array.Empty<string>();
            if (data.GetData(DataFormats.FileDrop) is not string[] files) return Array.Empty<string>();
            return files.Where(f => !string.IsNullOrWhiteSpace(f) &&
                (Paths.Same(System.IO.Path.GetExtension(f), ".exe") || Paths.Same(System.IO.Path.GetExtension(f), ".lnk")))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private void OnListDragOver(object sender, DragEventArgs e)
        {
            bool accepted = !busy && Registered && (page is Page.Shortcuts or Page.Login) && ExtractDroppedFiles(e.Data).Length > 0;
            e.Effects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
            Show(accepted, "DropOverlay");
            e.Handled = true;
        }

        private async void OnListDrop(object sender, DragEventArgs e)
        {
            Show(false, "DropOverlay");
            e.Handled = true;
            if (busy || page is not (Page.Shortcuts or Page.Login)) return;
            if (!Registered)
            {
                Text("Status").Text = "请先在「注册管理」中注册当前程序。";
                return;
            }
            var files = ExtractDroppedFiles(e.Data);
            if (files.Length == 0)
            {
                Text("Status").Text = "请拖入本地 .exe 或原始 .lnk 文件。";
                return;
            }
            await Operation(() => AddFiles(files));
        }

        private async Task<string> Add()
        {
            var picker = new OpenFileDialog
            {
                Title = Login ? "选择登录后启动的可信应用" : "选择要加入开始菜单的可信应用",
                Filter = "应用或原始快捷方式|*.exe;*.lnk",
                DereferenceLinks = false,
                CheckFileExists = true
            };
            if (picker.ShowDialog(window) != true) return "未添加。";
            return await AddFiles(new[] { picker.FileName });
        }

        private async Task<string> AddFiles(string[] files)
        {
            // GUI 创建入口固定使用「独立授权」模式；「动态授权」仅通过 CLI 保留。
            var specs = new List<Launch>();
            var errors = new List<string>();
            foreach (string file in files)
            {
                try
                {
                    var spec = Launch.Resolve(file, shared: false);
                    if (Login) spec.ValidateStartup();
                    if (specs.All(x => x.Id != spec.Id)) specs.Add(spec);
                }
                catch (Exception ex)
                {
                    errors.Add(System.IO.Path.GetFileName(file) + "：" + ex.GetBaseException().Message);
                }
            }
            if (specs.Count == 0) throw new ArgumentException(string.Join("\n", errors));

            DialogSpec dialogSpec = specs.Count == 1
                ? new DialogSpec
                {
                    Title = Login ? "添加开机自启应用" : "新建管理员快捷方式",
                    Subtitle = Login
                        ? "确认后将为该应用注册独立授权，并在当前账户的启动目录创建自启快捷方式。"
                        : "确认后将为该应用注册独立授权，并在开始菜单创建管理员快捷方式。",
                    Glyph = Login ? "\uE7E8" : "\uE71B",
                    Tone = DialogTone.Accent,
                    App = new DialogAppPreview { Name = specs[0].Name, Target = specs[0].Target, ModeLabel = specs[0].Mode },
                    Fields = AppFields(specs[0].Target, specs[0].Args, specs[0].Folder),
                    Callout = errors.Count > 0 ? "已跳过不支持的项目：\n" + string.Join("\n", errors) : null,
                    CalloutTone = DialogTone.Warn,
                    Note = "首次创建该应用授权时会请求一次管理员 UAC 确认，原程序文件保持不变。",
                    ConfirmText = Login ? "确认添加自启" : "确认创建",
                    DefaultCancel = false
                }
                : new DialogSpec
                {
                    Title = Login ? $"批量添加 {specs.Count} 个开机自启应用" : $"批量新建 {specs.Count} 个管理员快捷方式",
                    Subtitle = Login
                        ? "将为以下应用依次注册独立授权并添加到当前账户的启动目录。"
                        : "将为以下应用依次注册独立授权并添加到开始菜单。",
                    Glyph = Login ? "\uE7E8" : "\uE71B",
                    Tone = DialogTone.Accent,
                    Apps = specs.Select(s => new DialogAppPreview { Name = s.Name, Target = s.Target, ModeLabel = s.Mode }).ToArray(),
                    Callout = errors.Count > 0 ? "已跳过不支持的项目：\n" + string.Join("\n", errors) : null,
                    CalloutTone = DialogTone.Warn,
                    Note = "尚未授权的应用将依次请求管理员 UAC 确认。",
                    ConfirmText = $"确认添加 ({specs.Count})",
                    DefaultCancel = false
                };
            if (!Confirm(dialogSpec)) return "未添加。";

            var kind = Login ? Destination.Startup : Destination.Menu;
            string lastId = null;
            string lastPath = null;
            int created = 0;
            try
            {
                foreach (var spec in specs)
                {
                    lastPath = await Task.Run(() => service.Create(spec, kind));
                    lastId = spec.Id;
                    created++;
                }
                return specs.Count == 1 && errors.Count == 0
                    ? "已保存到 " + lastPath
                    : $"已添加 {created} 项" + (errors.Count > 0 ? $"，跳过 {errors.Count} 项。" : "。");
            }
            finally { await Reload(lastId); }
        }

        private async Task<string> ToggleLink()
        {
            var item = Selected;
            bool remove = Login ? item.HasStartup : item.HasMenu;
            if (!remove)
            {
                if (Login && !Confirm(new DialogSpec
                {
                    Title = "开启登录自启",
                    Subtitle = "下次登录当前 Windows 账户时将以管理员身份自动启动此应用。",
                    Glyph = "\uE7E8",
                    Tone = DialogTone.Accent,
                    App = new DialogAppPreview { Name = item.App, Target = item.Target, ModeLabel = item.ModeLabel },
                    Fields = AppFields(item.Target, item.Args, item.Directory),
                    ConfirmText = "开启自启",
                    DefaultCancel = false
                })) return "未添加。";
                var destination = Login ? Destination.Startup : Destination.Menu;
                var path = await Task.Run(() => service.Add(item.Id, destination));
                await Reload(item.Id);
                return "已保存到 " + path;
            }
            if (!Confirm(new DialogSpec
            {
                Title = Login ? "关闭登录自启？" : "移出开始菜单？",
                Subtitle = Login
                    ? "仅删除 Windows 启动目录中的自启快捷方式，应用授权与其他快捷方式会保留。"
                    : "仅删除开始菜单中的快捷方式副本，应用授权与其他快捷方式会保留。",
                Glyph = "\uE74D",
                Tone = DialogTone.Danger,
                App = new DialogAppPreview { Name = item.App, Target = item.Target, ModeLabel = item.ModeLabel },
                Fields = new[] { new DialogField { Label = "快捷方式", Value = Login ? item.StartupPath : item.MenuPath } },
                ConfirmText = Login ? "关闭自启" : "移出菜单",
                DefaultCancel = true
            }))
                return "未移除。";
            await Task.Run(() => service.Links.Remove(item.Id, Login ? Destination.Startup : Destination.Menu));
            await Reload(item.Id);
            return Login ? "已移除启动目录中的快捷方式。" : "已移出开始菜单。";
        }

        private async Task<string> Primary()
        {
            if (Login) return await ToggleLink();
            var id = Selected.Id;
            await Task.Run(() => service.Run(id));
            await Reload();
            return "已提交管理员启动请求。";
        }

        private async Task<string> Revoke()
        {
            var item = Selected;
            if (item.HasStartup || item.HasMenu) return "请先关闭该应用的自启并移出开始菜单，再撤销授权。";
            if (!Confirm(new DialogSpec
            {
                Title = item.Shared ? "移除动态授权配置？" : "撤销应用授权？",
                Subtitle = "移除此启动配置后，其他位置指向该授权的快捷方式将同步失效。",
                Glyph = "\uE74D",
                Tone = DialogTone.Danger,
                App = new DialogAppPreview { Name = item.App, Target = item.Target, ModeLabel = item.ModeLabel, HighlightWarn = item.Shared },
                Fields = AppFields(item.Target, item.Args, item.Directory),
                ConfirmText = item.Shared ? "确认移除" : "确认撤销",
                DefaultCancel = true
            })) return "已取消。";
            await Task.Run(() => service.Revoke(item.Id));
            await Reload();
            return "已移除该配置。";
        }
    }
}
