using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static MpvNetKit.Setup.Storage;

namespace MpvNetKit.Setup
{
    internal sealed class FileChange
    {
        public string Name { get; set; }
        public string Before { get; set; }
        public string After { get; set; }
    }

    // One bounded journal with explicit preimages. The atomic pending -> committed rename
    // is the only decision point. Before it a retry restores, afterwards a retry only cleans.
    internal sealed class Transaction
    {
        public string Format { get; set; }
        public string Id { get; set; }
        public Installation Old { get; set; }
        public Installation Next { get; set; }
        public RetainedProfile PriorProfile { get; set; }
        public RetainedProfile NextProfile { get; set; }
        public bool Purge { get; set; }
        public List<FileChange> Files { get; set; } = new List<FileChange>();
        public List<ValueChange> Values { get; set; }
        public string WebDigest { get; set; }
        public string WebSource { get; set; }
        public string WindowsScope { get; set; }
        internal string FormerWebRoot;
        const string Version = "mpvnet-kit/transaction/1";
        internal string Root { get { return (Old ?? Next).PhysicalRoot; } }
        internal InstallStore Store => (Old ?? Next).Store;
        internal bool Done { get; private set; }
        internal string CleanupWarning { get; private set; }

        internal static Transaction Interrupted(InstallStore store = null)
        {
            store = store ?? InstallStore.Standard;
            if (store.Portable)
            {
                PortableFolder.CheckOutside(store.SelectedRoot);
                InstallStore.CheckVacant(store.SelectedRoot);
            }
            Transaction pending = Read<Transaction>(store.PendingPath);
            Transaction complete = Read<Transaction>(store.CommittedPath);
            Check(pending == null || complete == null, "找到多个未完成的操作，请保留安装记录。");
            var transaction = pending ?? complete;
            if (transaction != null)
            {
                transaction.Done = complete != null;
                transaction.Old?.Bind(store);
                transaction.Next?.Bind(store);
                Check(transaction.Old != null || transaction.Next != null, "未完成的操作缺少安装记录。");
                if (store.Portable)
                {
                    Check(transaction.Values != null && transaction.Values.Count == 0,
                          "便携版的操作记录不允许包含外部登记。");
                    PortableWebChange.Load(transaction);
                }
                transaction.Validate();
                store.Match(transaction.Old);
                store.Match(transaction.Next);
            }
            return transaction;
        }

        internal static Transaction Plan(Operation op, Stage stage, string id)
        {
            var previous = op.Old;
            var next = op.Next;
            var saved = Read<RetainedProfile>(op.Store.Retained);
            var journal = new Transaction { Format = Version, Id = id, Old = previous, Next = next,
                WebSource = RegistryPlan.SwitchProof(op.Values),
                Values = op.Values, FormerWebRoot = op.FormerWebRoot, PriorProfile = saved, Purge = op.Plan.Request.Purge };
            journal.NextProfile = !op.Store.Portable && !op.Store.Addon && next == null && !journal.Purge && Personal.Present(previous).Any() ? new RetainedProfile {
                Root = previous.Root, Instance = previous.Instance,
                Directories = previous.Directories.Where(Personal.IsProfileDirectory).ToList()
            } : null;

            // No previous record means the entire root must still be empty or a known retained profile.
            if (previous == null && op.Store.Portable) PortableFolder.CheckNew(op.Store, true);
            else if (previous == null && !op.Store.Addon) Personal.CheckNewRoot(next.Root);
            var names = op.Current.Keys.Union(stage.Sources.Keys, Names).OrderBy(n => n, Names);
            foreach (var name in names)
            {
                bool isPackage = name.StartsWith(Cache, StringComparison.Ordinal);
                string before;
                op.Current.TryGetValue(name, out before);
                string after = isPackage ? (next != null && next.KeepPackage && name == Cache + next.Payload ? next.Payload : null)
                                         : name.StartsWith(UndoUpdate.Prefix, StringComparison.Ordinal) ? UndoUpdate.Expected(next, name)
                                         : Original.Expected(next, previous, name);
                if (before == after) continue;
                if (after != null && !stage.Sources.ContainsKey(name))
                {
                    // This operation intentionally leaves a pre-existing missing asset missing,
                    // or retains a valid shortcut whose shell metadata Windows refreshed.
                    Check(previous?.Find(name)?.Hash == after, "缺少所需安装内容。\n" + name);
                    continue;
                }
                journal.Files.Add(new FileChange { Name = name, Before = before, After = after });
            }
            if (op.Store.Portable && journal.HasSystemChanges())
                journal.WindowsScope = PortableFolder.Stamp(journal.Root);
            journal.Validate();
            return journal;
        }

        internal string FilePath(string name)
        {
            if (name.StartsWith(Cache, StringComparison.Ordinal)) return Store.Package(name.Substring(Cache.Length));
            if (name.StartsWith(UndoUpdate.Prefix, StringComparison.Ordinal)) return UndoUpdate.PathFor(Store, name);
            if (name.StartsWith(Original.Prefix, StringComparison.Ordinal))
                return Original.PathFor(Store, name.Substring(Original.Prefix.Length));
            return (Next?.Find(name) == null ? Old : Next).PathFor(name);
        }

        bool HasSystemChanges()
        {
            return Values.Count != 0 || Files.Any(f => f != null && (f.Name == Desktop || f.Name == Menu));
        }

        private void Validate()
        {
            const string invalid = "无法核实待恢复操作的文件范围，已保留现场。";
            Check(Format == Version && Id != null && Storage.Id.IsMatch(Id) &&
                  (Next != null || Old != null) && Files != null && Values != null &&
                  (Old == null || Next == null || (Old.Instance == Next.Instance && Same(Old.Root, Next.Root) &&
                   Old.FlatPortable == Next.FlatPortable)) &&
                  (!Purge || Next == null), invalid);
            Old?.Validate();
            Next?.Validate();
            Store.Match(Next);
            if (Store.Portable)
            {
                Check(PriorProfile == null && NextProfile == null, invalid);
                Check(!HasSystemChanges() || WindowsScope == PortableFolder.Stamp(Root),
                    "上次操作涉及本机入口，请回到原电脑的原目录先完成恢复。");
            }
            else Check(WebDigest == null && WindowsScope == null, invalid);
            if (Store.Addon)
            {
                Check(!Purge && PriorProfile == null && NextProfile == null &&
                    (Old == null || Next == null || Same(Old.ConfigPath, Next.ConfigPath)), invalid);
                if (Old != null && Next != null)
                    foreach (var original in Old.Originals)
                        Check(Token(Original.Find(Next, original.Name)) == Token(original), invalid);
            }
            Check(NextProfile == null || (Next == null && !Purge && Same(NextProfile.Root, Old.Root) &&
                  NextProfile.Instance == Old.Instance), invalid);
            var seen = new HashSet<string>(Names);
            foreach (var f in Files)
            {
                Check(f != null && !string.IsNullOrEmpty(f.Name) && seen.Add(f.Name) && f.Before != f.After &&
                      (f.Before == null || Digest.IsMatch(f.Before)) &&
                      (f.After == null || Digest.IsMatch(f.After)), invalid);
                if (f.Name.StartsWith(Cache, StringComparison.Ordinal))
                {
                    Check((f.Before == null || (Old != null && Old.KeepPackage && f.Name == Cache + Old.Payload && f.Before == Old.Payload)) &&
                          (f.After == null || (Next != null && Next.KeepPackage && f.Name == Cache + Next.Payload && f.After == Next.Payload)), invalid);
                }
                else if (f.Name.StartsWith(UndoUpdate.Prefix, StringComparison.Ordinal))
                    Check((f.Before == null || f.Before == UndoUpdate.Expected(Old, f.Name)) &&
                          f.After == UndoUpdate.Expected(Next, f.Name), invalid);
                else if (f.Name.StartsWith(Original.Prefix, StringComparison.Ordinal))
                    Check(Store.Addon && f.Before == Original.Expected(Old, Next, f.Name) &&
                          f.After == Original.Expected(Next, Old, f.Name), invalid);
                else if (Personal.IsPersonal(f.Name))
                    Check(Purge && Next == null && Old != null && f.After == null, invalid);
                else
                {
                    Asset before = Old?.Find(f.Name);
                    bool link = before != null && (before.Part == Part.Desktop || before.Part == Part.StartMenu);
                    Check((f.Before == null || Original.Expected(Old, Next, f.Name) == f.Before || link) &&
                          f.After == Original.Expected(Next, Old, f.Name), invalid);
                }
                FilePath(f.Name);
            }
            RegistryPlan.ValidateChanges(Old, Next, Values, FormerWebRoot, Done, WebSource);
        }

        internal void Apply(Stage stage, Action<int, string> progress, Action<string> checkpoint = null)
        {
            using (new StandardLock((Old ?? Next).Location().Config))
                Publish(stage, progress, checkpoint);
        }

        void Publish(Stage stage, Action<int, string> progress, Action<string> checkpoint)
        {
            AddonTarget.CheckLegacy((Old ?? Next).Location().Config);
            Check(!File.Exists(Store.PendingPath) && !File.Exists(Store.CommittedPath), "请先恢复上次未完成的操作。");
            Check(Token(Installation.Load(Store)) == Token(Old) && Token(Read<RetainedProfile>(Store.Retained)) == Token(PriorProfile),
                  "安装状态已改变，请重新检查。");
            using (var held = new DirectoryGuard())
            {
                held.Prepare(Store.Data);
                held.Hold(Root);
                if (Store.Addon)
                {
                    var item = Next ?? Old;
                    held.Hold(item.ConfigPath);
                    if (Next != null)
                    {
                        AddonTarget.CheckTarget(Root, item.ConfigPath, Old == null);
                        Expect(item.Location().Player, item.HostHash);
                        item.RequireIdle();
                    }
                    if (Old != null)
                        foreach (var original in Old.Originals.Where(o => o.Hash != null))
                            Expect(Original.PathFor(Store, original.Name), original.Hash);
                }
                Old?.VerifyIdentity();
                Old?.RequireIdle();
                for (int i = 0; i < Files.Count; i++) FileStep(i).VerifyFresh();
                foreach (var value in Values) RegistryPlan.Verify(value, false);
                if (Store.Portable && Old == null) PortableFolder.CheckNew(Store, true);
                PortableWebChange.Save(this);
                checkpoint?.Invoke("journal");
                for (int i = 0; i < Files.Count; i++)
                {
                    string action = Next == null ? (Old.Addon ? "正在恢复加装前的文件…" : "正在移除已安装的文件…") : "正在写入文件…";
                    if (i % 5 == 0) progress(50 + 35 * i / Math.Max(Files.Count, 1), action);
                    FileStep(i).Publish(stage, held);
                    if (i == 0) checkpoint?.Invoke("first-file");
                }
                progress(86, Values.Count == 0 ? "正在更新安装记录…" :
                    Store.Portable ? "正在更新网页关联…" : "正在更新 Windows 登记…");
                checkpoint?.Invoke("files");
                RegistryPlan.VerifyWeb(Values, false, WebSource);
                foreach (var item in Values)
                    if (Next != null || !RegistryPlan.MaintenanceEntry(item, Old)) RegistryPlan.Write(item, false);
                checkpoint?.Invoke("registered");
                Rewrite(Store.Record, Old, Next);
                Rewrite(Store.Retained, PriorProfile, NextProfile);
                checkpoint?.Invoke("record");
                File.Move(Store.PendingPath, Store.CommittedPath);
                Done = true;
                checkpoint?.Invoke("committed");
            }
            Finish();
        }

        FileStep FileStep(int index)
        {
            return new FileStep(Files[index], FilePath(Files[index].Name), Id, index);
        }

        static void Rewrite<T>(string path, T before, T after) where T : class
        {
            var actual = Read<T>(path);
            if (Token(actual) == Token(after)) return;
            Check(Token(actual) == Token(before), "安装记录已变化，已停止操作。");
            if (after == null) File.Delete(path);
            else Write(path, after, before != null);
        }

        static void CheckState<T>(string path, T before, T after) where T : class
        {
            string actual = Token(Read<T>(path));
            Check(actual == Token(before) || actual == Token(after), "恢复资料与实际记录不一致，请保留现场。");
        }

        internal void Recover(Action<int, string> progress, Action<string> checkpoint = null)
        {
            using (new StandardLock((Old ?? Next).Location().Config))
                Resume(progress, checkpoint);
        }

        void Resume(Action<int, string> progress, Action<string> checkpoint)
        {
            AddonTarget.CheckLegacy((Old ?? Next).Location().Config);
            (Old ?? Next).RequireIdle();
            CheckState(Store.Record, Done ? Next : Old, Next);
            CheckState(Store.Retained, Done ? NextProfile : PriorProfile, NextProfile);
            if (Done) { Finish(); return; }
            Check(!Files.Any(f => f.Name == Maintenance && f.After != null && f.Before != null &&
                  Same(typeof(Transaction).Assembly.Location, FilePath(Maintenance)) && FileHash(FilePath(Maintenance)) != f.Before),
                  "恢复时需要还原正在使用的维护程序。请关闭此窗口，从完整安装包选择原来的安装并恢复。");

            using (var held = new DirectoryGuard())
            {
                held.Hold(Root);
                held.Hold(Store.Data);
                if (Store.Addon) held.Hold((Next ?? Old).ConfigPath);
                for (int i = 0; i < Files.Count; i++) FileStep(i).VerifyRecovery();
                foreach (var item in Values) RegistryPlan.Verify(item, true);
                RegistryPlan.VerifyWeb(Values, true, WebSource);
                // Reverse publication order, so a second interruption is safe to replay.
                Rewrite(Store.Retained, NextProfile, PriorProfile);
                Rewrite(Store.Record, Next, Old);
                checkpoint?.Invoke("reverted-record");
                foreach (var item in Values.AsEnumerable().Reverse()) RegistryPlan.Write(item, true);
                checkpoint?.Invoke("reverted-registration");
                for (int i = Files.Count - 1; i >= 0; i--)
                {
                    if (i % 5 == 0) progress(90 - 80 * i / Math.Max(1, Files.Count), "正在恢复操作前的文件…");
                    var change = Files[i];
                    if (change.Name == Maintenance && change.Before == null &&
                        Same(typeof(Transaction).Assembly.Location, FilePath(Maintenance)))
                        CleanupWarning = ExitCleanup.Retire(FilePath(Maintenance), change.After, Id,
                            Next != null && Next.Directories.Contains(""));
                    else FileStep(i).Restore(held);
                }
            }
            Stage.Clean(Id, Store);
            RegistryPlan.Release(Next, Old, Values);
            RemoveDirectories(Next, Old);
            File.Delete(Store.PendingPath);
            PortableWebChange.Clear(this);
            RemoveIfEmpty(Store.Data);
            WindowsShell.Refresh();
        }

        void Finish()
        {
            for (int i = 0; i < Files.Count; i++)
                if (Files[i].Name != Maintenance) FileStep(i).Clean();
            Stage.Clean(Id, Store);
            // Keep Add/Remove Programs and its target usable throughout rollback.
            int helper = Files.FindIndex(f => f.Name == Maintenance);
            if (helper >= 0)
            {
                string exe = FilePath(Maintenance);
                if (Next == null && Same(typeof(Transaction).Assembly.Location, exe))
                    CleanupWarning = ExitCleanup.Retire(exe, Files[helper].Before, Id, Old.Directories.Contains(""));
                else FileStep(helper).Clean();
            }
            if (Next == null)
                foreach (var item in Values)
                    if (RegistryPlan.MaintenanceEntry(item, Old)) RegistryPlan.Withdraw(item);
            RegistryPlan.Release(Old, Next, Values);
            RemoveDirectories(Old, Next);
            File.Delete(Store.CommittedPath);
            PortableWebChange.Clear(this);
            RemoveIfEmpty(Store.Data);
            WindowsShell.Refresh();
        }

        static void RemoveDirectories(Installation old, Installation kept)
        {
            if (old == null) return;
            var keep = new HashSet<string>(kept == null ? new string[0] : kept.Directories.ToArray(), Names);
            foreach (var dir in old.Directories.Where(d => !keep.Contains(d)).OrderByDescending(d => d.Length))
                RemoveIfEmpty(old.DirectoryPath(dir));
            if (!old.Portable) RemoveIfEmpty(Child(old.Store.Data, "packages"));
            if (old.Addon) RemoveIfEmpty(Child(old.Store.Data, "originals"));
            if (old.Previous != null) RemoveIfEmpty(Child(old.Store.Data, "undo"));
        }
    }
}
