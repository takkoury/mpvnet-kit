using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using static MpvNetKit.Setup.Views;
using static MpvNetKit.Setup.WindowLayout;

namespace MpvNetKit.Setup
{
    internal sealed partial class SetupWindow
    {
        void Inspect(bool choosePackage)
        {
            var request = Request(SetupAction.Repair);
            if (choosePackage)
            {
                request.SourcePath = ChooseSource();
                if (request.SourcePath == null) return;
            }
            CheckPlan(request, plan => {
                Action back = () => Manage();
                bool missing = plan.MissingFiles > 0;
                string title = missing ? "缺少 " + plan.MissingFiles + " 个文件" :
                    plan.HasChanges ? "需要修复这份安装" : "没有发现需要修复的文件";
                string detail = state.Addon ? "已检查套件文件，原播放器不会被替换。" :
                    plan.HasChanges ? "已找到与这份安装匹配的离线安装包。" : "播放器和套件文件已检查。";
                var body = Stack(Subheading("检查与修复", back), Notice(title, detail, missing));
                if (plan.Changes.Length != 0)
                {
                    body.Children.Add(Label("本次将处理").Spaced(16));
                    body.Children.Add(Bullets(plan.Changes));
                }
                if (plan.HasChanges) body.Children.Add(Hint("保留已有文件和个人设置。").Spaced(10));
                if (plan.Warnings.Length != 0) body.Children.Add(Warnings(plan.Warnings));
                ShowPage("RepairPage", body, null, Command("Cancel", plan.HasChanges ? "取消" : "返回", back),
                    plan.HasChanges ? Command("ConfirmRepair", missing ? "修复文件" : "修复安装",
                        () => Apply(plan, "正在修复安装"), "Primary") : null);
                escape = back;
            });
        }

        void UndoUpdate()
        {
            CheckPlan(Request(SetupAction.Rollback), plan => {
                var versions = state.PreviousVersion == state.InstalledVersion ?
                    "还原套件 " + state.InstalledVersion + " 上次更新前的内容" :
                    "套件 " + state.InstalledVersion + "　→　" + state.PreviousVersion;
                var body = Stack(Heading("撤回上次更新", versions), Target(),
                    Label("本次将更改").Spaced(14), Bullets(plan.Changes),
                    WithIcon(Glyph.Settings, Stack(Label("保留当前选择和个人数据"),
                        Hint("保留已选组件、快捷键和播放记录。" + (state.Addon ?
                            "原播放器和首次加装前的备份会保留。" : "")).Spaced(4)), gap: 14).Spaced(10, 12),
                    Hint("撤回后如需再次更新，请运行新版完整安装包。"),
                    Warnings(plan.Warnings));
                Action back = () => Manage();
                var cancel = Command("Cancel", "取消", back);
                ShowPage("RollbackPage", body, null, cancel,
                    Command("ConfirmRollback", "确认撤回", () => Apply(plan, "正在撤回上次更新"), "Caution"));
                escape = back;
                GiveFocus(cancel);
            });
        }

        void UpdatePage()
        {
            // The existing installation must remain reachable when preflight
            // rejects an update, e.g. a locally edited configuration file.
            if (screen.Content == null) Manage();
            CheckPlan(Request(SetupAction.Update), plan => {
                if (!plan.HasChanges) { Manage(); return; }
                string versions = state.Version == state.InstalledVersion
                    ? "套件 " + state.InstalledVersion + "　·　安装包内容有变化"
                    : "套件 " + state.InstalledVersion + "　→　" + state.Version;
                var title = state.Addon ? "更新增强套件" : state.Portable ? "更新 mpv.net 便携版" : "更新 mpvnet-kit";
                var body = Stack(WithTargets(Heading(title, versions)), Target(),
                    state.Portable && !string.IsNullOrWhiteSpace(state.Notice) ? Hint(state.Notice).Spaced(2, 6) : null,
                    Label("本次将更新").Spaced(12), Bullets(plan.Changes),
                    state.SavesPreviousVersion ? Hint(state.PreviousVersion == null ?
                        "更新后可在管理页撤回本次更新。" : "只保留最近一次更新的备份。更新后可撤回到当前版本。").Spaced(3) : null,
                    Rule().Spaced(12, 14),
                    WithIcon(Glyph.Settings, Stack(Label(state.Addon ? "保留原播放器和个人设置" : "保留个人设置"),
                        Hint("已选组件、快捷键和播放记录不变。").Spaced(4)), gap: 14).Spaced(bottom: 15),
                    WithIcon(Glyph.Package, KeepsPackage(state.Options) ? Stack(Label("更新安装包缓存"),
                        Hint("更新成功后再替换缓存，用于离线维护。").Spaced(4)) :
                        Stack(Label("不保留安装包缓存"),
                            Hint("请保留这份安装包，用于以后的修复和组件添加。").Spaced(4)), gap: 14),
                    Warnings(plan.Warnings));
                ShowPage("UpdatePage", body, Command("Manage", "管理当前安装", () => Manage()),
                    Command("Cancel", "取消", Close),
                    Command("ConfirmUpdate", "更新套件", () => Apply(plan, "正在更新 mpvnet-kit"), "Primary"));
                escape = () => Manage();
            });
        }

        void Recovery()
        {
            var body = Stack(Heading("上次操作未完成", "请先恢复这份安装，再决定下一步。"),
                state.Addon ? AddonPaths().Spaced(16) : Surface(WithIcon(Glyph.Folder, Text(state.Root, 13))).Spaced(16),
                Hint(state.Notice).Spaced(12), Hint("恢复后会重新检查安装状态，不会直接开始新的操作。").Spaced(12));
            var cancel = Command("Cancel", "取消", Close);
            var recover = Command("Recover", "核对恢复范围…", () =>
                CheckPlan(Request(SetupAction.Recover), plan => {
                    if (Ask(this, "恢复上次中断的操作？",
                        Stack(state.Addon ? AddonPaths() : Hint(state.Root), Bullets(plan.Changes), Warnings(plan.Warnings)),
                        "恢复安装", "取消")) Apply(plan, "正在恢复安装");
                }), "Primary");
            ShowPage("RecoveryPage", body, null, cancel, recover);
            GiveFocus(cancel);
        }

        void Removal(bool fromSystem)
        {
            if (screen.Content == null) Manage();
            CheckPlan(Request(SetupAction.Uninstall), plan => {
                Action cancel = () => { if (fromSystem) Close(); else Manage(); };
                var cancelButton = Command("Cancel", "取消", cancel);
                if (state.Addon)
                {
                    RemoveAddon(plan, fromSystem, cancelButton);
                    escape = cancel;
                    GiveFocus(cancelButton);
                    return;
                }
                var keep = new List<string> { "自行添加的文件、截图及导出内容", "你自行安装的工具" };
                if (state.Options.Web) keep.Add("浏览器中的扩展和用户脚本");
                keep.AddRange(plan.Warnings);
                var scope = Pair(Stack(Label("将移除"), Bullets(plan.Changes)),
                    Stack(Label("将保留"), Bullets(keep)), 465, 24, true);
                var purgeNote = Hint("").Spaced(4, left: 25);
                bool purge = false;
                string action = state.Portable ? "移除便携版" : "卸载";
                var remove = Command("ConfirmUninstall", action, () => {
                    if (purge) ConfirmPurge();
                    else Apply(plan, state.Portable ? "正在移除便携版" : "正在卸载 mpv.net");
                }, "Caution");
                var choice = Choice("Purge", "同时清除个人设置、快捷键和播放记录", false, value => {
                    purge = value;
                    purgeNote.Text = purge ? "仅清理这份安装的个人数据，清理后无法还原。" :
                        "默认保留这些数据，方便以后重新安装。";
                    purgeNote.SetResourceReference(TextBlock.ForegroundProperty, purge ? "Warn" : "Soft");
                    remove.Content = purge ? (state.Portable ? "移除并清理…" : "卸载并清理…") : action;
                });
                purgeNote.Text = "默认保留这些数据，方便以后重新安装。";
                var heading = state.Portable ? Heading("移除 mpv.net 便携版", "仅移除下方目录中的便携版，无需原安装包。") :
                    Heading("卸载 mpv.net 和套件", "请核对安装位置和清理范围。");
                var body = Stack(heading,
                    Target(), state.Portable || state.CacheAvailable ? null : Text("安装包缓存不可用，仍可正常卸载。", 13, "Warn")
                        .Identified("CacheNotice").Spaced(bottom: 10), Rule().Spaced(2), scope.Spaced(16, 12),
                    Rule().Spaced(bottom: 14), choice, purgeNote);
                ShowPage("UninstallPage", body, fromSystem ? Command("Manage", "管理此安装", () => Manage()) : null,
                    cancelButton, remove);
                escape = cancel;
                GiveFocus(cancelButton);
            });
        }

        void RemoveAddon(SetupPlan plan, bool fromSystem, Button cancel)
        {
            var keep = new List<string> {
                "原播放器和你自行安装的工具",
                "个人设置、快捷键和播放记录",
                "自行添加的文件、截图及导出内容"
            };
            if (state.Options.Web) keep.Add("浏览器里的扩展和用户脚本");
            var body = Stack(Heading("移除增强套件", "撤销从首次加装到现在的套件改动，恢复加装前的原件。"),
                Target(), Rule(), Pair(Stack(Label("本次将处理"), Bullets(plan.Changes)),
                    Stack(Label("将保留"), Bullets(keep)), 465, 24, true).Spaced(14, 8), Warnings(plan.Warnings));
            ShowPage("UninstallPage", body, fromSystem ? Command("Manage", "管理套件", () => Manage()) : null,
                cancel, Command("ConfirmUninstall", "移除套件", () => Apply(plan, "正在移除套件"), "Caution"));
        }

        void ConfirmPurge()
        {
            var request = Request(SetupAction.Uninstall);
            request.Purge = true;
            CheckPlan(request, plan => {
                var detail = Stack(Hint(Location.Config),
                    Text("仅清理这份安装可确认的个人设置、快捷键和播放记录。截图、导出内容和自行添加的文件会保留。").Spaced(12),
                    Warnings(plan.Warnings),
                    Text("删除后无法通过安装器恢复这些个人数据。", 13, "Warn").Spaced(10));
                if (Ask(this, "同时清理个人数据？", detail, state.Portable ? "移除并清理" : "卸载并清理", danger: true))
                    Apply(plan, state.Portable ? "正在移除便携版并清理个人数据" : "正在卸载并清理个人数据");
            });
        }

        void Removed(SetupResult result, SetupSnapshot previous)
        {
            string title = previous.Addon ? "已移除套件" : previous.Portable ? "已移除便携版" : "已卸载 mpv.net 和套件";
            var body = Stack(WithIcon(Glyph.Success, Text(title, 23, strong: true)
                .Identified("PageTitle"), 26, "Accent", 13).Spaced(15), Text(result.Message).Spaced(18),
                previous.Portable ? Hint(previous.Root).Spaced(8) : null,
                Warnings(result.Warnings), Hint("自行添加的文件、截图及导出内容会保留。").Spaced(12, 24));
            ShowPage("RemovedPage", body, null, Command("CloseSetup", "完成", Close, "Primary"));
        }
    }
}
