using System;
using System.Linq;
using System.Windows;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // The caller may have launched the maintenance program from the directory being removed.
            Environment.CurrentDirectory = Environment.SystemDirectory;
            bool cli = args.Contains("--quiet") || args.Contains("--extract");
            try
            {
                var engine = new SetupEngine();
                if (args.Length == 2 && args[0] == "--extract")
                {
                    Check(PackageBundle.HasPayload, "请使用包含完整离线包的安装程序。");
                    using (var bundle = PackageBundle.Open(PackageBundle.SelfPath)) bundle.Extract(args[1]);
                    return 0;
                }
                if (args.Length > 0 && args[0] == "--quiet")
                {
                    Print(Unattended.Execute(engine, args.Skip(1).ToArray()));
                    return 0;
                }
                Check(args.Length == 0 || (args.Length == 1 && (args[0] == "--uninstall" || args[0] == "--manage")),
                    "无法识别这些参数。请直接运行安装程序。");
                var app = new Application();
                return app.Run(new SetupWindow(engine, args.Contains("--uninstall")));
            }
            catch (Exception failure)
            {
                string message = failure.Message;
                if (cli) Print(new { ok = false, message });
                else MessageBox.Show(message, "mpvnet-kit 安装程序", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        static void Print(object value)
        {
            using (var output = Console.OpenStandardOutput())
            {
                byte[] bytes = Utf8.GetBytes(Json(value) + Environment.NewLine);
                output.Write(bytes, 0, bytes.Length);
            }
        }
    }
}
