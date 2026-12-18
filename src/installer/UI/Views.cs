using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MpvNetKit.Setup
{
    static class Views
    {
        internal static T Identified<T>(this T element, string id, string name = null) where T : FrameworkElement
        {
            AutomationProperties.SetAutomationId(element, id);
            if (name != null) AutomationProperties.SetName(element, name);
            return element;
        }

        internal static T Spaced<T>(this T element, double top = 0, double bottom = 0,
            double left = 0, double right = 0) where T : FrameworkElement
        {
            element.Margin = new Thickness(left, top, right, bottom);
            return element;
        }

        internal static void Visible(this UIElement item, bool show)
        {
            item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        internal static TextBlock Text(string value, double size = 14, string color = "Ink", bool strong = false)
        {
            var label = new TextBlock {
                Text = value ?? "", FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                LineHeight = Math.Ceiling(size * (size > 19 ? 1.36 : 1.5)),
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, color);
            return label;
        }

        internal static TextBlock Hint(string value)
        {
            return Text(value, 13, "Soft");
        }

        internal static TextBlock Label(string title, string extra = null)
        {
            var label = Text(title, strong: true);
            if (!string.IsNullOrEmpty(extra))
            {
                var note = new Run("   " + extra) { FontSize = 12, FontWeight = FontWeights.Normal };
                note.SetResourceReference(TextElement.ForegroundProperty, "Soft");
                label.Inlines.Add(note);
            }
            return label;
        }

        internal static Button Command(string id, string label, Action action, string style = "Action")
        {
            var button = new Button {
                Content = label, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center
            }.Identified(id);
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            if (style == "Primary") button.MinWidth = 116;
            button.Click += delegate { action(); };
            return button;
        }

        // Automation's Toggle pattern raises Checked / Unchecked without Click.
        // Synchronizing dependent boxes must not invoke the user's change twice.
        internal sealed class OptionBox : CheckBox
        {
            bool reflecting;
            internal Action<bool> Changed { get; set; }

            internal void Reflect(bool selected)
            {
                if (IsChecked == selected) return;
                reflecting = true;
                try { IsChecked = selected; }
                finally { reflecting = false; }
            }

            protected override void OnChecked(RoutedEventArgs e)
            {
                base.OnChecked(e);
                if (!reflecting) Changed?.Invoke(true);
            }

            protected override void OnUnchecked(RoutedEventArgs e)
            {
                base.OnUnchecked(e);
                if (!reflecting) Changed?.Invoke(false);
            }
        }

        internal static OptionBox Choice(string id, string title, bool initial, Action<bool> change, string tool = null)
        {
            var caption = Text(title);
            if (tool != null)
            {
                var note = new Run("   " + tool) { FontSize = 12 };
                note.SetResourceReference(TextElement.ForegroundProperty, "Soft");
                caption.Inlines.Add(note);
            }
            var box = new OptionBox {
                Content = caption, IsChecked = initial, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            }.Identified(id, title);
            if (tool != null) AutomationProperties.SetHelpText(box, tool);
            box.SetResourceReference(FrameworkElement.StyleProperty, "Option");
            box.Changed = change;
            return box;
        }

        internal static StackPanel Stack(params FrameworkElement[] items)
        {
            var stack = new StackPanel();
            foreach (var item in items) if (item != null) stack.Children.Add(item);
            return stack;
        }

        internal static WrapPanel Flow(params FrameworkElement[] items)
        {
            var row = new WrapPanel();
            foreach (var item in items)
                if (item != null) row.Children.Add(item.Spaced(2, 2, right: 16));
            return row;
        }

        internal static DockPanel WithIcon(string data, FrameworkElement content, double size = 18,
            string color = "Soft", double gap = 10)
        {
            var pair = new DockPanel();
            pair.Children.Add(Icon(data, size, color).Spaced(right: gap));
            pair.Children.Add(content);
            return pair;
        }

        // A site choice, long path or footer must not disappear when text wraps.
        // Only the layout changes at the breakpoint. The focus and automation
        // elements in both groups survive a resize, including across monitors.
        internal static Grid Pair(FrameworkElement first, FrameworkElement second, double breakAt = 0,
            double gap = 10, bool columns = false)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columns ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            first.VerticalAlignment = second.VerticalAlignment = columns ? VerticalAlignment.Top : VerticalAlignment.Center;
            grid.Children.Add(first);
            grid.Children.Add(second);
            Thickness original = second.Margin;
            Action<bool> arrange = stacked => {
                Grid.SetColumn(second, stacked ? 0 : 1);
                Grid.SetRow(second, stacked ? 1 : 0);
                Grid.SetColumnSpan(first, stacked ? 2 : 1);
                Grid.SetColumnSpan(second, stacked ? 2 : 1);
                second.Margin = new Thickness(original.Left + (stacked ? 0 : gap),
                    original.Top + (stacked ? 10 : 0), original.Right, original.Bottom);
            };
            arrange(false);
            if (breakAt > 0)
                grid.SizeChanged += (s, e) => {
                    bool stack = e.NewSize.Width < breakAt;
                    if (stack != (Grid.GetRow(second) == 1)) arrange(stack);
                };
            return grid;
        }

        internal static Border Rule()
        {
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "Line");
            return line;
        }

        internal static Border Surface(FrameworkElement child)
        {
            var panel = new Border { Padding = new Thickness(11, 8, 10, 8), CornerRadius = new CornerRadius(5), Child = child };
            panel.SetResourceReference(Border.BackgroundProperty, "Raised");
            return panel;
        }

        internal static FrameworkElement Notice(string title, string note, bool warning, Button action = null)
        {
            var group = Stack(Label(title), string.IsNullOrWhiteSpace(note) ? null : Hint(note).Spaced(3));
            var summary = WithIcon(warning ? Glyph.Alert : Glyph.Success, group, 18, warning ? "Warn" : "Accent");
            return Surface(action == null ? (FrameworkElement)summary : Pair(summary, action, 385)).Spaced(12, 4);
        }

        internal static Button TaskButton(string id, string icon, string title, string detail, Action action)
        {
            var label = Stack(Text(title, 15), Hint(detail).Spaced(3));
            var button = Command(id, title, action, "Plain");
            button.Content = Pair(WithIcon(icon, label, 20, gap: 13), Icon(Glyph.Next, 15));
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetHelpText(button, detail);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(2, 13, 5, 13);
            return button;
        }

        internal static FrameworkElement Bullets(IEnumerable<string> lines)
        {
            // Use a single text control for long repair lists instead of creating a
            // separate visual tree for every missing file.
            return Text(string.Join("\n", lines.Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => "•   " + t)), 13).Spaced(5, 6);
        }

        internal static Viewbox Icon(string data, double size = 18, string color = "Soft")
        {
            var path = new Path {
                Data = Geometry.Parse(data), StrokeThickness = 1.65, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            path.SetResourceReference(Shape.StrokeProperty, color);
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(path);
            return new Viewbox {
                Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
        }

        internal static class Glyph
        {
            internal const string Next = "M9,5 L16,12 9,19";
            internal const string Back = "M15,5 L8,12 15,19";
            internal const string Down = "M4,9 L12,17 20,9";
            internal const string Up = "M4,15 L12,7 20,15";
            internal const string Folder = "M2,6 Q2,4 4,4 H9 L11,6 H20 Q22,6 22,8 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,9 H22";
            internal const string Package = "M3,6.5 L12,2 21,6.5 V17.5 L12,22 3,17.5 Z M3,6.5 L12,11.5 21,6.5 M12,11.5 V22 M7.5,4.25 L16.5,9";
            internal const string Web = "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M3,12 H21 M12,3 C18,8 18,16 12,21 C6,16 6,8 12,3";
            internal const string Success = "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M7,12 L10,15 17,8";
            internal const string Alert = "M10.3,4 A2,2 0 0 1 13.7,4 L22,18 A2,2 0 0 1 20,21 H4 A2,2 0 0 1 2,18 Z M12,9 V13 M12,16 V16.3";
            internal const string Settings = "M3,7 H8 M12,7 H21 M3,17 H13 M17,17 H21 M8,7 A2,2 0 1 1 12,7 A2,2 0 1 1 8,7 M13,17 A2,2 0 1 1 17,17 A2,2 0 1 1 13,17";
            internal const string Undo = "M4,4 V10 H10 M4,10 A9,9 0 1 1 6,18 M12,7 V12 L16,14";
            internal const string Repair = "M20,5 L16,9 13,6 17,2 Q8,1 10,10 L3,17 Q1,19 3,21 Q5,23 7,21 L14,14 Q23,16 20,5 Z";
            internal const string Video = "M5,3 H14 L19,8 V21 H5 Z M10,9 L15,12 10,15 Z";
        }
    }
}
