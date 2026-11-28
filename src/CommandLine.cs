using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ElevatedShortcut;

internal static class CommandLine
{
    private const string Help = """
          help | --version               查看命令帮助或版本
          gui                            打开管理器
          status                         查看注册状态
          register | uninstall           注册当前程序或卸载系统入口和授权
          create [--dynamic] <路径>      在原文件旁创建快捷方式，不可写则保存到桌面
          dynamic <路径>                 通过动态授权入口直接启动本地 EXE 或原始 LNK
          list                           列出本账户的应用授权
          details | run | delete <ID>    查看、运行或撤销一项授权
          sendto-install                 恢复发送到入口
          sendto-remove                  移除发送到入口
        默认使用独立授权模式。--dynamic / dynamic 为 CLI 专用的动态授权入口。
        """;

    // A GUI launch has no console. Keep redirected pipes intact when invoked by scripts.
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int handle);

    public static int Execute(string[] args)
    {
        nint stdout = GetStdHandle(-11);
        if (stdout == 0 || stdout == -1) AttachConsole(uint.MaxValue);
        if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            var service = new ApplicationService();
            string command = args[0].ToLowerInvariant();
            if (command is not ("help" or "--help" or "--version" or "status" or "list" or "details") && Privileges.IsAdmin)
                throw new InvalidOperationException("请使用普通权限的终端，管理任务时会单独请求管理员确认。");
            switch (command)
            {
                case "--version":
                    Console.WriteLine(typeof(CommandLine).Assembly.GetName().Version.ToString(3));
                    break;
                case "help" or "--help":
                    Console.WriteLine("用法  " + System.IO.Path.GetFileName(Paths.System.Exe) + " <命令>\n" + Help);
                    break;
                case "gui": Process.Start(Paths.System.Exe); break;
                case "status":
                    foreach (var item in service.Installation.Check().Items)
                        Console.WriteLine($"{item.Title}  {item.StatusLabel}  {item.Path}\n  {item.Detail}");
                    break;
                case "register" when args.Length == 1:
                    service.Installation.Register();
                    Console.WriteLine("注册完成 " + Paths.System.Exe);
                    break;
                case "uninstall" when args.Length == 1:
                    Console.Write("将移除本账户授权、系统入口和可核实的快捷方式，保留便携 EXE。输入 UNINSTALL 确认  ");
                    if (Console.ReadLine() != "UNINSTALL") return 2;
                    service.Installation.Uninstall();
                    Console.WriteLine("卸载完成，已保留便携 EXE。");
                    break;
                case "sendto-install" when args.Length == 1:
                    Installation.RequireRegistered();
                    service.Links.InstallEntry(false);
                    break;
                case "sendto-remove" when args.Length == 1: service.Links.RemoveEntry(false); break;
                // 保留 CLI 专用的「动态授权」入口（--dynamic / dynamic，不在 GUI 暴露，切勿误删）。
                case "create" when args.Length >= 2:
                    bool dynamicMode = args[1] == "--dynamic";
                    if (dynamicMode && args.Length < 3) throw new ArgumentException("请指定 EXE 或原始 LNK。");
                    foreach (string source in args.Skip(dynamicMode ? 2 : 1))
                        Console.WriteLine(service.Create(Launch.Resolve(source, dynamicMode), Destination.Original));
                    break;
                case "dynamic" when args.Length == 2:
                    var app = Launch.Resolve(args[1], true);
                    service.Ensure(app);
                    service.Run(app.Id);
                    break;
                case "list":
                    foreach (var row in service.List())
                        Console.WriteLine($"{row.Id}  {(row.Shared ? "动态授权" : "独立授权")}  {row.App}  {row.Label}");
                    break;
                case "details" when args.Length == 2:
                    var entry = service.List().SingleOrDefault(x => x.Id == args[1]) ?? throw new ArgumentException("找不到该授权。");
                    Console.WriteLine(entry.Info + "\n菜单　" + entry.MenuPath + "\n自启　" + entry.StartupPath);
                    break;
                case "run" when args.Length == 2: service.Run(args[1]); break;
                case "delete" when args.Length == 2: service.Revoke(args[1]); break;
                default: throw new ArgumentException("命令或参数有误，请使用 help 查看命令。");
            }
            return 0;
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("已取消。"); return 2; }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
    }
}
