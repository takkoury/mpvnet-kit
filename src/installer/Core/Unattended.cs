using System;
using System.Collections.Generic;
using System.IO;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal static class Unattended
    {
        // --dir selects the standard install. --player is always the path of the
        // existing mpvnet.exe, including for repair, recovery and removal.
        internal static object Execute(SetupEngine engine, string[] args)
        {
            bool addon = args.Length >= 3 && args[1] == "--player";
            bool portable = args.Length >= 3 && args[1] == "--portable";
            if (addon) engine = (SetupEngine)engine.SelectPlayer(args[2]);
            if (portable) engine = (SetupEngine)engine.SelectPortable(args[2]);
            var state = engine.Read();
            if ((args.Length == 1 || ((addon || portable) && args.Length == 3)) && args[0] == "status") return state;
            SetupAction action;
            Check(args.Length >= 3 && (addon || portable || (args[1] == "--dir" && !state.Addon && !state.Portable)),
                  "请指定标准安装的 --dir 路径、便携版的 --portable 目录，或加装套件的 --player 播放器路径。");
            Check(Enum.TryParse(args[0], true, out action) && Same(action.ToString(), args[0]) &&
                  Enum.IsDefined(typeof(SetupAction), action), "无法识别此操作。");
            var request = new SetupRequest { Action = action, Root = addon || portable ? state.Root : InstallRoot(args[2]),
                Options = state.Options.Copy() };
            bool preview = false;
            var flags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 3; i < args.Length; i++)
            {
                string option = args[i];
                Check(flags.Add(option), "请勿重复指定参数。");
                if (option == "--preview") preview = true;
                else if (option == "--rebind-web" && portable && action == SetupAction.Modify) request.RebindWeb = true;
                else if (option == "--switch-web" && (action == SetupAction.Modify || action == SetupAction.Install))
                    continue; // Authorization is distinct from the standalone switch operation.
                else if (option == "--purge" && action == SetupAction.Uninstall) request.Purge = true;
                else if (option == "--source" && i + 1 < args.Length &&
                        (action == SetupAction.Modify || action == SetupAction.Repair || action == SetupAction.Rollback))
                {
                    request.SourcePath = Local(args[++i], portable);
                    Check(File.Exists(request.SourcePath), "找不到指定的离线安装包。");
                }
                else if (option == "--features" && i + 1 < args.Length &&
                         (action == SetupAction.Install || action == SetupAction.Modify))
                    request.Options = Features(args[++i]);
                else throw new SetupException("无法识别参数。\n" + option);
            }
            bool switchWeb = flags.Contains("--switch-web");
            if (switchWeb)
            {
                Check(request.Options.Web, "切换网页关联需要选中站点。");
                request.SwitchWeb = action == SetupAction.Modify && !request.RebindWeb && !flags.Contains("--features");
            }
            Check(action != SetupAction.Modify || request.SwitchWeb || request.RebindWeb || flags.Contains("--features"),
                  "修改组件需要指定完整的 --features 选择。");
            var plan = engine.Preview(request);
            if (preview) return plan;
            Check(plan.WebSwitchFrom == null || switchWeb,
                  "网页播放当前指向另一份播放器。请使用 --preview 核对，确认切换后再指定 --switch-web。");
            var result = engine.Execute(plan, null);
            return new { ok = true, result.Message, result.Warnings, result.State };
        }

        static SetupOptions Features(string list)
        {
            var o = new SetupOptions();
            if (list == "none") return o;
            foreach (string name in list.Split(','))
                switch (name)
                {
                    case "ffmpeg": o.Ffmpeg = true; break;
                    case "python": o.Python = true; break;
                    case "online": o.Online = true; break;
                    case "bilibili": o.Bilibili = true; break;
                    case "youtube": o.YouTube = true; break;
                    case "video": o.Video = true; break;
                    case "audio": o.Audio = true; break;
                    case "playlists": o.Playlists = true; break;
                    case "desktop": o.Desktop = true; break;
                    case "start": o.StartMenu = true; break;
                    case "register": o.Register = true; break;
                    default: throw new SetupException("无法识别组件。\n" + name);
                }
            return o;
        }
    }
}
