using System.Windows.Controls;
using System.Windows.Threading;
using KitContextMenu;
using MpvNet;
using MpvNet.Windows.WinForms;
using Forms = System.Windows.Forms;

// The real 7.1.2 host loads extensions asynchronously. It destroys the player
// between FormClosing and Disposed without clearing the native handle.
internal static class MenuLifetime
{
    private static void Drain() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    internal static void Check(Dictionary<string, bool> evidence)
    {
        var commands = GuiCommand.Current;
        using (var main = new MainForm())
        {
            _ = new ContextMenuExtension();
            Global.Player.IsQuitNeeded = false;
            Drain();
            evidence["queuedAttachAfterShutdownSkipsHost"] = Global.Player.Calls == 0 && !commands.Attached;
        }
        using (var main = new MainForm())
            _ = new ContextMenuExtension();
        Drain();
        evidence["queuedAttachAfterDisposeSkipsHost"] = Global.Player.Calls == 0 && !commands.Attached;

        using (var main = new MainForm())
        {
            var player = Global.Player;
            _ = new ContextMenuExtension();
            Drain();
            commands.Open();
            evidence["liveHostReceivesStatusAndRefresh"] = player.Ready && player.Reads > 1 && commands.Attached;
            int calls = player.Calls;
            // Queue a refresh from a worker, close on the UI thread, then
            // consume the pending callback while all other guards still pass.
            var worker = new Thread(commands.Open) { IsBackground = true };
            worker.Start();
            if (!worker.Join(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("ShowMenu blocked the worker while waiting for the UI thread.");
            main.BeginClosing();
            Drain();
            commands.Open();
            evidence["closingSuppressesQueuedAndNewRefresh"] = player.Calls == calls;
        }
        evidence["disposeDetachesMenu"] = !commands.Attached;

        foreach (bool fail in new[] { false, true })
        {
            using var main = new MainForm();
            var player = Global.Player;
            _ = new ContextMenuExtension();
            Drain();
            int calls = player.Calls;
            player.BeforeRead = () => {
                main.BeginClosing();
                if (fail) throw new InvalidOperationException("Interrupted refresh");
            };
            commands.Open();
            string key = fail ? "closingSuppressesFailureReport" : "closingStopsMidRefresh";
            evidence[key] = player.Ready && player.Calls == calls + 1;
        }
    }
}

namespace MpvNet
{
    public interface IExtension { }
    internal static class Global
    {
        internal static TestPlayer Player = new();
        internal static readonly TestBindings App = new();
        internal static string _(string name) => name;
    }
    internal sealed class TestBindings
    {
        internal TestBindings InputConf => this;
        internal TestBindings GetBindings() => this;
        internal (bool IsMenu, string Comment, string Command)[] menuBindings => [(true, "Pause", "cycle pause")];
    }
    internal sealed class TestPlayer
    {
        internal bool IsQuitNeeded = true;
        internal nint Handle => 1;
        internal int Calls, Reads;
        internal bool Ready;
        internal Action? BeforeRead;
        internal string GetPropertyString(string name)
        {
            Calls++;
            Reads++;
            BeforeRead?.Invoke();
            return "";
        }
        internal void SetPropertyInt(string name, int value) => Calls++;
        internal void SetPropertyString(string name, string value)
        {
            Calls++;
            if (name == "user-data/mpvnet/context-menu/status" && value == "ready") Ready = true;
        }
    }
    internal sealed class GuiCommand
    {
        internal static readonly GuiCommand Current = new();
        internal event Action? ShowMenu;
        internal bool Attached => ShowMenu != null;
        internal void Open() => ShowMenu?.Invoke();
    }
    internal static class Terminal
    {
        internal static void WriteError(string message, string source) { }
    }
}

namespace MpvNet.Windows.WinForms
{
    internal sealed class MainForm : Forms.Form
    {
        internal static MainForm? Instance { get; private set; }
        private readonly ContextMenu _menu = new();
        internal MainForm()
        {
            Instance = this;
            Global.Player = new TestPlayer();
            _ = Handle;
            _menu.Items.Add(new MenuItem { Header = "Pause" });
        }
        internal MenuItem? FindMenuItem(string name, string fallback = "") =>
            name == "Pause" ? (MenuItem)_menu.Items[0] : null;
        internal void BeginClosing() => OnFormClosing(new(Forms.CloseReason.UserClosing, false));
    }
}
