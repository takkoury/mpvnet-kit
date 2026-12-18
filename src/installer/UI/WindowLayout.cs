using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static MpvNetKit.Setup.Views;

namespace MpvNetKit.Setup
{
    // The scrolling surface and the fixed action bar are shared by the main
    // window and confirmations. Height follows content until the user resizes.
    static class WindowLayout
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RectI { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { internal int Size; internal RectI Bounds, Work; internal uint Flags; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RectI rect);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

        internal static void Prepare(Window window, double width)
        {
            SetupTheme.Apply(window);
            Rect work = SystemParameters.WorkArea;
            window.MinWidth = Math.Min(338, work.Width);
            window.Width = Math.Min(width, Math.Max(window.MinWidth, work.Width - 18));
            window.MinHeight = Math.Min(216, work.Height);
            window.MaxHeight = Math.Max(window.MinHeight, work.Height - 12);
            window.SizeToContent = SizeToContent.Height;
            window.WindowStartupLocation = window.Owner == null
                ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            window.SourceInitialized += delegate { FitHeight(window); };
            window.DpiChanged += delegate { FitHeight(window); };
            window.LocationChanged += delegate { FitHeight(window); };
            window.SizeChanged += delegate {
                if (window.IsLoaded && window.SizeToContent != SizeToContent.Manual)
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => KeepVisible(window)));
            };
            window.ContentRendered += delegate { KeepVisible(window); };
        }

        static bool WorkArea(Window window, out IntPtr hwnd, out RectI area)
        {
            hwnd = new WindowInteropHelper(window).Handle;
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            bool found = hwnd != IntPtr.Zero && GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
            area = info.Work;
            return found;
        }

        static void FitHeight(Window window)
        {
            var source = PresentationSource.FromVisual(window);
            if (source == null || source.CompositionTarget == null || window.WindowState != WindowState.Normal) return;
            IntPtr hwnd;
            RectI work;
            if (!WorkArea(window, out hwnd, out work)) return;
            double scale = source.CompositionTarget.TransformFromDevice.M22;
            window.MaxHeight = Math.Max(window.MinHeight, Math.Floor((work.Bottom - work.Top) * scale) - 12);
        }

        // Do not re-center an open form when options expand. Move only as much
        // as needed to keep the title bar and primary action on this monitor.
        static void KeepVisible(Window window)
        {
            if (!window.IsVisible || window.WindowState != WindowState.Normal) return;
            IntPtr hwnd;
            RectI work, rect;
            if (!WorkArea(window, out hwnd, out work) || !GetWindowRect(hwnd, out rect)) return;
            int x = Math.Max(work.Left, Math.Min(rect.Left, work.Right - (rect.Right - rect.Left)));
            int y = Math.Max(work.Top, Math.Min(rect.Top, work.Bottom - (rect.Bottom - rect.Top)));
            if (x != rect.Left || y != rect.Top)
                SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0015); // no size, no z-order, no activation
        }

        internal static Grid Page(FrameworkElement body, FrameworkElement left, params Button[] buttons)
        {
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var button in buttons)
            {
                if (button == null) continue;
                if (button.MinWidth < 88) button.MinWidth = 88;
                actions.Children.Add(button.Spaced(2, 2, left: 8));
            }
            var footer = new Border {
                Child = left == null ? (FrameworkElement)actions : Pair(left, actions, 400, 6),
                BorderThickness = new Thickness(0, 1, 0, 0)
            };
            footer.SetResourceReference(Border.BackgroundProperty, "Chrome");
            footer.SetResourceReference(Border.BorderBrushProperty, "Line");
            var scroll = new ScrollViewer {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Focusable = false
            }.Identified("PageScroll");
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(footer, 1);
            page.Children.Add(scroll);
            page.Children.Add(footer);
            page.PreviewKeyDown += (s, e) => {
                if (Keyboard.Modifiers != ModifierKeys.None || Keyboard.FocusedElement is TextBox ||
                    scroll.ScrollableHeight <= 0) return;
                switch (e.Key)
                {
                    case Key.PageDown: scroll.PageDown(); break;
                    case Key.PageUp: scroll.PageUp(); break;
                    case Key.Home: scroll.ScrollToHome(); break;
                    case Key.End: scroll.ScrollToEnd(); break;
                    default: return;
                }
                e.Handled = true;
            };
            Action<bool, bool> margins = (narrow, compact) => {
                double h = narrow ? 16 : 28;
                double vertical = compact ? 6 : narrow ? 9 : 13;
                body.Margin = new Thickness(h, compact ? 10 : narrow ? 15 : 22, h, compact ? 6 : narrow ? 12 : 16);
                footer.Padding = new Thickness(h, vertical, h, vertical);
            };
            margins(false, false);
            page.SizeChanged += (s, e) => margins(e.NewSize.Width < 535, e.NewSize.Height < 368);
            return page;
        }

        internal static bool Ask(Window owner, string title, FrameworkElement body, string accept = null,
            string cancel = "取消", bool danger = false)
        {
            var dialog = new Window {
                Owner = owner, Title = "mpvnet-kit", ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.SingleBorderWindow
            }.Identified("SetupDialog", title);
            Prepare(dialog, 476);
            var dismiss = Command("DialogCancel", accept == null ? "关闭" : cancel, () => dialog.DialogResult = false);
            dismiss.IsCancel = true;
            var confirm = accept == null ? null : Command("DialogAccept", accept,
                () => dialog.DialogResult = true, danger ? "Caution" : "Primary");
            dialog.Content = Page(Stack(Text(title, 21, strong: true).Spaced(bottom: 10), body),
                null, dismiss, confirm);
            dialog.ContentRendered += delegate { Keyboard.Focus(dismiss); };
            return dialog.ShowDialog() == true;
        }
    }
}
