using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Presentation only. The PowerShell installer owns maintenance plans and work.
public class KitInstallerButton : Button
{
    bool primary, subtle, disclosure, expanded, hover, pressed, keyboardPressed;
    public bool Primary { get { return primary; } set { primary = value; Invalidate(); } }
    public bool Subtle { get { return subtle; } set { subtle = value; Invalidate(); } }
    public bool Disclosure { get { return disclosure; } set { disclosure = value; Invalidate(); } }
    public bool Expanded { get { return expanded; } set { expanded = value; Invalidate(); } }

    public KitInstallerButton()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        BackColor = Color.FromArgb(36, 36, 36); ForeColor = Color.FromArgb(242, 242, 242);
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) pressed = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { keyboardPressed = e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter; base.OnKeyDown(e); Invalidate(); }
    protected override void OnKeyUp(KeyEventArgs e) { keyboardPressed = false; base.OnKeyUp(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); keyboardPressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); pressed = keyboardPressed = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        float scale = e.Graphics.DpiX / 96f;
        Color parentColor = Parent == null ? Color.FromArgb(21, 21, 21) : Parent.BackColor;
        bool understated = subtle && !primary;
        e.Graphics.Clear(parentColor);
        if (disclosure) {
            Color ink = !Enabled ? Color.FromArgb(136, 136, 136) : hover || pressed || keyboardPressed ? Color.FromArgb(238, 238, 238) : Color.FromArgb(170, 170, 170);
            float x = 3 * scale, y = Height / 2f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(ink, Math.Max(1, scale))) {
                var points = expanded
                    ? new[] { new PointF(x, y - 2 * scale), new PointF(x + 3 * scale, y + scale), new PointF(x + 6 * scale, y - 2 * scale) }
                    : new[] { new PointF(x, y - 3 * scale), new PointF(x + 3 * scale, y), new PointF(x, y + 3 * scale) };
                e.Graphics.DrawLines(pen, points);
            }
            var textRect = new Rectangle((int)Math.Round(17 * scale), 0, Math.Max(1, Width - (int)Math.Round(19 * scale)), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, textRect, ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.HidePrefix);
            if (Focused && Enabled && ShowFocusCues) using (var pen = new Pen(ink, Math.Max(1, scale))) {
                int textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                e.Graphics.DrawLine(pen, textRect.Left, Height - 4 * scale, Math.Min(Width - 2, textRect.Left + textWidth), Height - 4 * scale);
            }
            return;
        }
        Color fill = primary ? Color.FromArgb(18, 135, 187) : understated ? parentColor : BackColor;
        if (Enabled && (pressed || keyboardPressed)) fill = primary ? Color.FromArgb(13, 111, 157) : Color.FromArgb(64, 64, 64);
        else if (Enabled && hover && !primary) fill = Color.FromArgb(53, 53, 53);
        if (!Enabled) fill = understated ? parentColor : Color.FromArgb(35, 35, 35);
        float inset = Math.Max(1, scale);
        var rect = new RectangleF(inset / 2, inset / 2, Math.Max(1, Width - inset - 1), Math.Max(1, Height - inset - 1));
        float radius = Math.Min(3 * scale, Math.Min(rect.Width, rect.Height) / 2);
        using (var path = Rounded(rect, radius)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
            if (!understated || Enabled && Focused)
                using (var pen = new Pen(Enabled && Focused ? (primary ? Color.FromArgb(242, 242, 242) : Color.FromArgb(18, 135, 187)) : Enabled && primary && hover ? Color.FromArgb(171, 171, 171) : Color.FromArgb(85, 85, 85), Enabled && Focused ? 2 * inset : inset))
                    e.Graphics.DrawPath(pen, path);
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        flags |= TextAlign == ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextAlign == ContentAlignment.MiddleRight ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter;
        if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
        else if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
        Rectangle text = Rectangle.Inflate(ClientRectangle, -(int)Math.Ceiling(8 * scale), 0);
        TextRenderer.DrawText(e.Graphics, Text, Font, text, Enabled ? ForeColor : Color.FromArgb(136, 136, 136), flags);
    }
    static GraphicsPath Rounded(RectangleF rect, float radius)
    {
        var path = new GraphicsPath(); float diameter = Math.Max(1, radius * 2);
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90); path.CloseFigure(); return path;
    }
}

// The full package uses the same frame, native keyboard handling and selectable paths.
public sealed class KitComponentInstallerPage : Panel
{
    readonly float scale;
    readonly Font bodyFont = new Font("Microsoft YaHei UI", 9.75f);
    readonly Font smallFont = new Font("Microsoft YaHei UI", 9f);
    readonly Font headingFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
    readonly Font titleFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold);
    readonly Panel viewport, footer;
    readonly TableLayoutPanel body, home, conflict, result, sites, browser;
    readonly RowStyle hintHeight, sitesHeight, warningHeight, retainedHeight, detailsHeight, browserHeight, summaryHeight, directoryHeight, launcherHeight;
    readonly Dictionary<string, Label> statuses = new Dictionary<string, Label>();
    readonly List<TableLayoutPanel> columns = new List<TableLayoutPanel>();
    string page;
    static readonly Color Muted = Color.FromArgb(177, 180, 182);
    static readonly Color Accent = Color.FromArgb(145, 205, 229);
    static readonly Color Line = Color.FromArgb(48, 49, 51);
    public readonly KitInstallerButton Browse, Details, Restore, Back, Guide, Primary;
    public readonly KitInstallerTextBox DirectoryPath, CurrentMapping, TargetMapping, ResultPath, LauncherPath, BrowserPath, DetailText;
    public readonly Label Hint, PreviousSelection, CoreName, CoreStatus, Warning, Retained, ResultTitle, ResultSummary, BrowserHint;
    public readonly RadioButton KeepMapping, SwitchMapping;
    public readonly Dictionary<string, CheckBox> Options = new Dictionary<string, CheckBox>();
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string application, string idList);

    public KitComponentInstallerPage(float scale)
    {
        this.scale = scale;
        Dock = DockStyle.Fill; BackColor = Color.FromArgb(22, 22, 22); ForeColor = Color.FromArgb(240, 240, 240);
        Font = bodyFont;
        viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 0 };
        viewport.HandleCreated += delegate { SetWindowTheme(viewport.Handle, "DarkMode_Explorer", null); };
        footer = new Panel { Dock = DockStyle.Bottom, Height = Px(63), BackColor = Color.FromArgb(27, 27, 27), TabIndex = 1 };
        Controls.Add(viewport);
        Controls.Add(footer);
        var footerRule = new Panel { Dock = DockStyle.Top, Height = Px(1), BackColor = Line };
        footer.Controls.Add(footerRule);
        Details = Button("查看详情", 86); Details.Subtle = true; Details.Disclosure = true;
        Restore = Button("还原上次操作", 132); Restore.Subtle = true;
        Back = Button("返回", 70); Back.Subtle = true;
        Guide = Button("设置网页播放按钮…", 174); Guide.Subtle = true; Guide.ForeColor = Accent;
        Primary = Button("安装", 148); Primary.Primary = true;
        footer.Controls.AddRange(new Control[] { Back, Details, Restore, Guide, Primary });
        for (int i = 0; i < footer.Controls.Count; i++) footer.Controls[i].TabIndex = i;
        footer.Layout += delegate { LayoutFooter(); };

        body = Section();
        body.Dock = DockStyle.Top; body.AutoSize = true; body.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        body.Padding = new Padding(Px(24), Px(18), Px(24), Px(12));
        viewport.Controls.Add(body);

        home = Section();
        home.Controls.Add(Label("安装目录", titleFont), 0, AddRow(home, 30));
        var destination = Section(2);
        destination.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, Px(95));
        destination.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
        DirectoryPath = PathBox("安装目录", true);
        Browse = Button("浏览…(&B)", 95); Browse.Dock = DockStyle.Fill;
        var directoryBox = PathSurface(DirectoryPath);
        directoryBox.Margin = new Padding(0, Px(3), Px(9), Px(3));
        destination.Controls.Add(directoryBox, 0, AddRow(destination, 39));
        destination.Controls.Add(Browse, 1, 0);
        home.Controls.Add(destination, 0, AddRow(home, 39));
        Hint = Label("", smallFont, Muted);
        home.Controls.Add(Hint, 0, AddRow(home, 22));
        hintHeight = home.RowStyles[home.RowCount - 1];
        Hint.TextChanged += delegate {
            hintHeight.Height = Px(Hint.Text.Length == 0 ? 22 : 41);
            if (page == "home") ArrangeBody();
        };
        AddRule(home);

        var componentHeading = Section(2);
        componentHeading.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
        componentHeading.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, Px(130));
        componentHeading.Controls.Add(Label("安装组件", headingFont), 0, AddRow(componentHeading, 43));
        PreviousSelection = Label("", smallFont, Muted, ContentAlignment.MiddleRight);
        componentHeading.Controls.Add(PreviousSelection, 1, 0);
        home.Controls.Add(componentHeading, 0, AddRow(home, 43));

        var core = ComponentRow(40);
        core.Controls.Add(Label("✓", bodyFont, Muted, ContentAlignment.MiddleCenter), 0, 0);
        CoreName = Label("mpv.net 与 kit 本体", bodyFont);
        CoreStatus = Label("必需", smallFont, Muted, ContentAlignment.MiddleRight);
        core.Controls.Add(CoreName, 1, 0);
        core.Controls.Add(CoreStatus, 2, 0);
        AddRule(home); home.Controls.Add(core, 0, AddRow(home, 40));
        AddOption("ffmpeg", "FFmpeg", "导出视频片段、提取字幕行", 54);
        AddOption("python", "Python", "转换 B 站弹幕", 54);
        AddOption("ytdlp", "yt-dlp", "解析网站视频链接", 54);
        AddOption("web", "从网页打开 mpv.net",
            "本机安装 URL Scheme Handler。在 Chrome、Edge 等 Chromium 浏览器中确认安装 Tampermonkey 扩展和预配置版 External Player 脚本。", 83);

        sites = Section(3);
        sites.AccessibleName = "启用网页按钮的网站";
        sites.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, Px(36));
        sites.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, Px(80));
        sites.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);
        Options.Add("bilibili", Check("B 站"));
        Options.Add("youtube", Check("YouTube"));
        sites.Controls.Add(Options["bilibili"], 1, AddRow(sites, 28));
        sites.Controls.Add(Options["youtube"], 2, 0);
        home.Controls.Add(sites, 0, AddRow(home, 34));
        sitesHeight = home.RowStyles[home.RowCount - 1];
        Warning = Label("播放所选站点的视频需要 yt-dlp。可在此勾选，也可稍后安装。", smallFont,
            Color.FromArgb(225, 210, 185));
        Warning.BackColor = Color.FromArgb(39, 35, 29);
        Warning.Padding = new Padding(Px(10), 0, Px(10), 0);
        home.Controls.Add(Warning, 0, AddRow(home, 40));
        warningHeight = home.RowStyles[home.RowCount - 1];
        Retained = Label("", smallFont, Muted);
        home.Controls.Add(Retained, 0, AddRow(home, 0));
        retainedHeight = home.RowStyles[home.RowCount - 1];
        Retained.TextChanged += delegate {
            SetRowVisible(Retained, retainedHeight, Retained.Text.Length > 0, 30);
            if (page == "home") ArrangeBody();
        };
        body.Controls.Add(home, 0, AddRow(body, HeightOf(home)));

        conflict = Section();
        conflict.Controls.Add(Label("网页按钮已关联其他播放器", titleFont), 0, AddRow(conflict, 40));
        conflict.Controls.Add(Label("请选择今后从网页打开的播放器。", bodyFont, Muted), 0, AddRow(conflict, 42));
        var choices = Section();
        choices.AccessibleName = "网页按钮关联的播放器";
        KeepMapping = Radio("保留现有关联");
        SwitchMapping = Radio("改用此安装目录中的播放器");
        choices.Controls.Add(KeepMapping, 0, AddRow(choices, 30));
        CurrentMapping = PathBox("现有关联播放器", false);
        choices.Controls.Add(CurrentMapping, 0, AddRow(choices, 49));
        AddRule(choices);
        choices.Controls.Add(SwitchMapping, 0, AddRow(choices, 34));
        TargetMapping = PathBox("此安装目录中的播放器", false);
        choices.Controls.Add(TargetMapping, 0, AddRow(choices, 49));
        conflict.Controls.Add(choices, 0, AddRow(conflict, HeightOf(choices)));
        body.Controls.Add(conflict, 0, AddRow(body, HeightOf(conflict)));

        result = Section();
        ResultTitle = Label("", titleFont);
        result.Controls.Add(ResultTitle, 0, AddRow(result, 42));
        ResultPath = PathBox("安装目录", false);
        directoryHeight = AddResultPath(result, "安装目录", ResultPath);
        LauncherPath = PathBox("启动入口", false);
        launcherHeight = AddResultPath(result, "启动入口", LauncherPath);
        ResultSummary = Label("", bodyFont, Muted, ContentAlignment.TopLeft);
        ResultSummary.Padding = new Padding(0, Px(7), 0, Px(3));
        result.Controls.Add(ResultSummary, 0, AddRow(result, 35));
        summaryHeight = result.RowStyles[result.RowCount - 1];

        browser = Section();
        browser.Padding = new Padding(Px(12), Px(7), Px(12), Px(7));
        browser.BackColor = Color.FromArgb(27, 30, 32);
        browser.Controls.Add(Label("从网页打开 mpv.net", headingFont), 0, AddRow(browser, 30));
        browser.Controls.Add(Label("网页按钮将打开以下播放器。", bodyFont, Muted), 0, AddRow(browser, 27));
        BrowserPath = PathBox("网页按钮关联的播放器", false);
        browser.Controls.Add(BrowserPath, 0, AddRow(browser, 43));
        BrowserHint = Label("", smallFont, Muted);
        browser.Controls.Add(BrowserHint, 0, AddRow(browser, 42));
        result.Controls.Add(browser, 0, AddRow(result, HeightOf(browser)));
        browserHeight = result.RowStyles[result.RowCount - 1];
        body.Controls.Add(result, 0, AddRow(body, HeightOf(result)));

        DetailText = PathBox("完整检查详情", false);
        DetailText.Margin = new Padding(0, Px(10), 0, 0);
        body.Controls.Add(DetailText, 0, AddRow(body, 0));
        detailsHeight = body.RowStyles[body.RowCount - 1];
        foreach (var layout in columns) layout.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        SetHomeNotices(false, false);
        SetPage("home");
    }

    public void SetPage(string value)
    {
        if (page == value) return;
        page = value;
        body.SuspendLayout();
        try {
            home.Visible = value == "home"; conflict.Visible = value == "conflict"; result.Visible = value == "result";
            Back.Visible = value == "conflict"; Details.Visible = value != "conflict";
            SetDetails(false);
            ArrangeBody();
        } finally { body.ResumeLayout(true); }
        viewport.AutoScrollPosition = Point.Empty;
    }
    public void SetHomeNotices(bool showSites, bool showWarning)
    {
        SetRowVisible(sites, sitesHeight, showSites, 34);
        SetRowVisible(Warning, warningHeight, showWarning, 40);
        if (page == "home") ArrangeBody();
    }
    public void SetComponentStatus(string id, string value, bool willInstall)
    {
        statuses[id].Text = value;
        statuses[id].ForeColor = willInstall ? Accent : Muted;
    }
    public void SetResult(string summary, bool showDirectory, bool showLauncher, bool showBrowser)
    {
        ResultSummary.Text = summary;
        SetRowVisible(ResultSummary, summaryHeight, summary.Length > 0, Math.Max(34, 14 + 22 * summary.Split('\n').Length));
        SetRowVisible(ResultPath.Parent.Parent, directoryHeight, showDirectory, 47);
        SetRowVisible(LauncherPath.Parent.Parent, launcherHeight, showLauncher, 47);
        SetRowVisible(browser, browserHeight, showBrowser, HeightOf(browser));
        if (page == "result") ArrangeBody();
    }
    public void SetDetails(bool expanded)
    {
        SetRowVisible(DetailText, detailsHeight, expanded, 185);
        Details.Expanded = expanded;
        Details.AccessibleName = expanded ? "收起详情" : "查看详情";
        if (expanded && Visible) viewport.ScrollControlIntoView(DetailText);
    }

    void ArrangeBody()
    {
        body.RowStyles[0].Height = page == "home" ? Px(HeightOf(home)) : 0;
        body.RowStyles[1].Height = page == "conflict" ? Px(HeightOf(conflict)) : 0;
        body.RowStyles[2].Height = page == "result" ? Px(HeightOf(result)) : 0;
        body.PerformLayout();
    }
    void LayoutFooter()
    {
        int left = Px(24), center = Px(14);
        Primary.Location = new Point(footer.ClientSize.Width - Px(24) - Primary.Width, center);
        foreach (var button in new[] { Back, Guide, Details, Restore }) {
            button.Location = new Point(left, center);
            if (button.Visible) left += button.Width + Px(4);
        }
    }
    void SetRowVisible(Control child, RowStyle height, bool visible, int points)
    {
        child.Visible = visible; height.Height = visible ? Px(points) : 0;
    }
    int Px(int value) { return (int)Math.Round(scale * value); }
    int HeightOf(TableLayoutPanel layout)
    {
        float height = layout.Padding.Vertical;
        foreach (RowStyle style in layout.RowStyles) height += style.Height;
        return (int)Math.Round(height / scale);
    }
    TableLayoutPanel Section(int count = 1)
    {
        var layout = new TableLayoutPanel { ColumnCount = count, RowCount = 0, Dock = DockStyle.Fill,
            Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false };
        for (int i = 0; i < count; i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / count));
        columns.Add(layout);
        return layout;
    }
    int AddRow(TableLayoutPanel panel, int points)
    {
        int row = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, Px(points)));
        return row;
    }
    void AddRule(TableLayoutPanel layout)
    {
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Line }, 0, AddRow(layout, 1));
    }
    Label Label(string text, Font font, Color? color = null, ContentAlignment alignment = ContentAlignment.MiddleLeft)
    {
        return new Label { Text = text, Font = font, ForeColor = color ?? ForeColor, TextAlign = alignment,
            Dock = DockStyle.Fill, Margin = Padding.Empty, UseMnemonic = false };
    }
    KitInstallerButton Button(string text, int width)
    {
        return new KitInstallerButton { Text = text, Font = bodyFont, Size = new Size(Px(width), Px(36)), Margin = Padding.Empty };
    }
    KitInstallerTextBox PathBox(string accessibleName, bool directory)
    {
        return new KitInstallerTextBox { AccessibleName = accessibleName, ReadOnly = true,
            Font = directory ? bodyFont : smallFont, Multiline = !directory, WordWrap = !directory,
            ScrollBars = directory ? ScrollBars.None : ScrollBars.Vertical,
            Dock = DockStyle.Fill, Margin = Padding.Empty, BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(32, 32, 32), ForeColor = ForeColor };
    }
    Panel PathSurface(KitInstallerTextBox path)
    {
        var surface = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            Padding = new Padding(Px(8), Px(6), Px(5), Px(3)), BackColor = path.BackColor };
        surface.Controls.Add(path);
        return surface;
    }
    CheckBox Check(string name)
    {
        return new KitInstallerCheckBox { Text = name, AccessibleName = name, Font = bodyFont, ForeColor = ForeColor,
            Dock = DockStyle.Fill, Margin = Padding.Empty };
    }
    RadioButton Radio(string name)
    {
        return new RadioButton { Text = name, AccessibleName = name, Font = bodyFont, ForeColor = ForeColor,
            FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill, Margin = Padding.Empty };
    }
    TableLayoutPanel ComponentRow(int height)
    {
        var layout = Section(3);
        layout.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, Px(32));
        layout.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
        layout.ColumnStyles[2] = new ColumnStyle(SizeType.Absolute, Px(147));
        AddRow(layout, height);
        return layout;
    }
    void AddOption(string id, string name, string description, int height)
    {
        AddRule(home);
        var row = ComponentRow(height);
        var check = Check(name);
        ((KitInstallerCheckBox)check).ShowText = false;
        Options[id] = check;
        row.Controls.Add(check, 0, 0);
        var copy = Section();
        var title = Label(name, bodyFont, null, ContentAlignment.BottomLeft);
        var subtitle = Label(description, smallFont, Muted, ContentAlignment.TopLeft);
        subtitle.Padding = new Padding(0, Px(2), 0, 0);
        copy.Controls.Add(title, 0, AddRow(copy, 25));
        copy.Controls.Add(subtitle, 0, AddRow(copy, height - 25));
        row.Controls.Add(copy, 1, 0);
        var status = Label("", smallFont, Muted, ContentAlignment.MiddleRight);
        statuses[id] = status;
        row.Controls.Add(status, 2, 0);
        foreach (var control in new Control[] { title, subtitle, status }) {
            control.Click += delegate { if (check.Enabled) { check.Focus(); check.Checked = !check.Checked; } };
            control.Cursor = Cursors.Hand;
        }
        home.Controls.Add(row, 0, AddRow(home, height));
    }
    RowStyle AddResultPath(TableLayoutPanel layout, string title, KitInstallerTextBox value)
    {
        var line = Section(2);
        line.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, Px(78));
        line.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
        line.Controls.Add(Label(title, smallFont, Muted), 0, AddRow(line, 47));
        var surface = PathSurface(value);
        surface.Margin = new Padding(0, Px(3), 0, Px(4));
        line.Controls.Add(surface, 1, 0);
        layout.Controls.Add(line, 0, AddRow(layout, 47));
        return layout.RowStyles[layout.RowCount - 1];
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { bodyFont.Dispose(); smallFont.Dispose(); headingFont.Dispose(); titleFont.Dispose(); }
    }
}

sealed class KitInstallerCheckBox : CheckBox
{
    internal bool ShowText = true;
    public KitInstallerCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        float scale = e.Graphics.DpiX / 96f;
        int side = (int)Math.Round(15 * scale), left = (int)Math.Round(3 * scale);
        Rectangle box = new Rectangle(left, (Height - side) / 2, side, side);
        e.Graphics.Clear(BackColor);
        Color outline = !Enabled ? Color.DimGray : Focused ? Color.FromArgb(143, 218, 244) : Color.FromArgb(142, 145, 147);
        using (var fill = new SolidBrush(Checked && Enabled ? Color.FromArgb(8, 121, 167) : Color.FromArgb(37, 37, 37)))
            e.Graphics.FillRectangle(fill, box);
        using (var pen = new Pen(outline, Math.Max(1f, scale))) e.Graphics.DrawRectangle(pen, box);
        if (Checked) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Enabled ? ForeColor : Color.DarkGray, Math.Max(1.5f, 1.6f * scale)))
                e.Graphics.DrawLines(pen, new[] { new PointF(box.Left + 3 * scale, box.Top + 7 * scale),
                    new PointF(box.Left + 6 * scale, box.Top + 10 * scale), new PointF(box.Left + 12 * scale, box.Top + 4 * scale) });
        }
        if (ShowText) {
            int start = box.Right + (int)Math.Round(7 * scale);
            var bounds = new Rectangle(start, 0, Math.Max(0, Width - start), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Enabled ? ForeColor : Color.DarkGray,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}

// Keep the native Edit control for selection, clipboard and keyboard behavior.
// Only the vertical scrollbar is drawn here; scrolling still uses Edit messages.
public sealed class KitInstallerTextBox : TextBox
{
    [StructLayout(LayoutKind.Sequential)] struct FormattingRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr GetFormattingRect(IntPtr window, int message, IntPtr wparam, ref FormattingRect rect);
    readonly ScrollStrip strip;
    ScrollBars logicalBars;
    bool syncing;
    int wheelCarry, appliedMargin = -1;
    public new ScrollBars ScrollBars {
        get { return logicalBars; }
        set {
            if (value != System.Windows.Forms.ScrollBars.None && value != System.Windows.Forms.ScrollBars.Vertical)
                throw new ArgumentOutOfRangeException("value", "安装器文本框仅使用纵向滚动条。");
            logicalBars = value; base.ScrollBars = System.Windows.Forms.ScrollBars.None; SyncScroll();
        }
    }
    public int FirstVisibleLine { get { return IsHandleCreated ? SendMessage(Handle, 0xCE, IntPtr.Zero, IntPtr.Zero).ToInt32() : 0; } }
    public int TotalLines { get { return IsHandleCreated ? Math.Max(1, SendMessage(Handle, 0xBA, IntPtr.Zero, IntPtr.Zero).ToInt32()) : 1; } }
    public int PageLines {
        get {
            int height = ClientSize.Height, lineHeight = Math.Max(1, Font.Height);
            if (IsHandleCreated) {
                var rect = new FormattingRect(); GetFormattingRect(Handle, 0xB2, IntPtr.Zero, ref rect);
                height = Math.Max(0, rect.Bottom - rect.Top);
                // Font.Height can differ from Edit's integer row height at
                // system-aware 150% DPI. Measure adjacent native visual rows,
                // including wrapped rows, rather than round font metrics.
                int line = Math.Min(FirstVisibleLine, Math.Max(0, TotalLines - 2));
                int first = GetFirstCharIndexFromLine(line), next = GetFirstCharIndexFromLine(line + 1);
                if (first >= 0 && next >= 0) {
                    int actual = GetPositionFromCharIndex(next).Y - GetPositionFromCharIndex(first).Y;
                    if (actual > 0) lineHeight = actual;
                }
            }
            return Math.Max(1, height / lineHeight);
        }
    }
    public KitInstallerTextBox()
    {
        base.ScrollBars = System.Windows.Forms.ScrollBars.None;
        strip = new ScrollStrip(this); Controls.Add(strip);
    }
    protected override CreateParams CreateParams {
        get { var value = base.CreateParams; value.Style = (value.Style & ~0x00300000) | 0x02000000; return value; }
    }
    protected override void OnHandleCreated(EventArgs e) { appliedMargin = -1; base.OnHandleCreated(e); strip.BringToFront(); SyncScroll(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); SyncScroll(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); SyncScroll(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); SyncScroll(); }
    protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); if (strip != null) strip.BackColor = BackColor; }
    public void ScrollToLine(int line)
    {
        if (!IsHandleCreated || !Multiline) return;
        int target = Math.Max(0, Math.Min(line, Math.Max(0, TotalLines - PageLines)));
        SendMessage(Handle, 0xB6, IntPtr.Zero, new IntPtr(target - FirstVisibleLine)); SyncScroll();
    }
    void Wheel(int delta)
    {
        wheelCarry += delta; int steps = wheelCarry / 120; wheelCarry %= 120;
        int lines = SystemInformation.MouseWheelScrollLines;
        if (steps != 0 && lines != 0) ScrollToLine(FirstVisibleLine - steps * (lines < 0 ? PageLines : lines));
    }
    void SyncScroll()
    {
        if (syncing || strip == null || IsDisposed || !IsHandleCreated) return;
        syncing = true;
        try {
            int width = Math.Max(8, (int)Math.Round(10 * DeviceDpi / 96.0));
            bool vertical = Multiline && logicalBars == System.Windows.Forms.ScrollBars.Vertical;
            strip.SetBounds(Math.Max(0, ClientSize.Width - width), 0, width, ClientSize.Height);
            // Reserve the strip even when all text fits, avoiding wrap oscillation.
            int margin = vertical ? width + Math.Max(2, (int)Math.Round(3 * DeviceDpi / 96.0)) : 2;
            // EM_SETMARGINS repaints native Edit, even when the value is unchanged.
            // Mouse movement and selection timers must only read scroll state.
            if (appliedMargin != margin) {
                SendMessage(Handle, 0xD3, new IntPtr(2), new IntPtr(margin << 16));
                appliedMargin = margin;
            }
            strip.Sync(TotalLines, PageLines, FirstVisibleLine);
            strip.Visible = vertical && TotalLines > PageLines;
        } finally { syncing = false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x20A && Multiline && logicalBars == System.Windows.Forms.ScrollBars.Vertical) {
            Wheel((short)(m.WParam.ToInt64() >> 16)); m.Result = IntPtr.Zero; return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x30) appliedMargin = -1; // Native font changes can reset margins.
        if (m.Msg == 0x100 || m.Msg == 0x101 || m.Msg == 0x200 || m.Msg == 0x202 || m.Msg == 0x113 ||
            m.Msg == 0x115 || m.Msg == 0xB6 || m.Msg == 0xB7 || m.Msg == 0xC || m.Msg == 0xC2 || m.Msg == 0x30)
            SyncScroll();
    }
    sealed class ScrollStrip : Control
    {
        readonly KitInstallerTextBox editor;
        int count, page, first, dragOffset;
        Rectangle thumb;
        bool hover, dragging;
        public ScrollStrip(KitInstallerTextBox editor)
        {
            this.editor = editor; TabStop = false; BackColor = editor.BackColor;
            AccessibleName = "垂直滚动条"; AccessibleRole = AccessibleRole.ScrollBar;
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        public void Sync(int count, int page, int first)
        {
            if (this.count == count && this.page == page && this.first == first) return;
            this.count = count; this.page = page; this.first = first; LayoutThumb(); Invalidate();
        }
        void LayoutThumb()
        {
            if (count <= page || Height < 1) { thumb = Rectangle.Empty; return; }
            int pad = Math.Max(1, (int)Math.Round(2 * DeviceDpi / 96.0));
            int track = Math.Max(1, Height - pad * 2);
            int height = Math.Min(track, Math.Max((int)Math.Round(24 * DeviceDpi / 96.0), (int)Math.Round(track * page / (double)count)));
            int top = pad + (int)Math.Round((track - height) * Math.Min(first, count - page) / (double)(count - page));
            int width = Math.Min(Width, Math.Max(4, (int)Math.Round(6 * DeviceDpi / 96.0)));
            thumb = new Rectangle((Width - width) / 2, top, width, height);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutThumb(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(editor.BackColor); if (thumb.IsEmpty) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = new GraphicsPath()) {
                float diameter = Math.Min(thumb.Width, thumb.Height);
                path.AddArc(thumb.Left, thumb.Top, diameter, diameter, 180, 180);
                path.AddArc(thumb.Left, thumb.Bottom - diameter, diameter, diameter, 0, 180); path.CloseFigure();
                using (var brush = new SolidBrush(dragging ? Color.FromArgb(18, 135, 187) : hover ? Color.FromArgb(153, 153, 153) : Color.FromArgb(112, 112, 112))) e.Graphics.FillPath(brush, path);
            }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left || thumb.IsEmpty) return;
            if (thumb.Contains(e.Location)) { dragging = true; dragOffset = e.Y - thumb.Top; Capture = true; Invalidate(); }
            else editor.ScrollToLine(first + (e.Y < thumb.Top ? -page : page));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) {
                int pad = Math.Max(1, (int)Math.Round(2 * DeviceDpi / 96.0));
                int track = Math.Max(1, Height - pad * 2 - thumb.Height);
                int offset = Math.Max(0, Math.Min(track, e.Y - dragOffset - pad));
                editor.ScrollToLine((int)Math.Round(offset * Math.Max(0, count - page) / (double)track));
            } else { bool next = thumb.Contains(e.Location); if (hover != next) { hover = next; Invalidate(); } }
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; Capture = false; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) dragging = false; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { dragging = false; Capture = false; } }
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            var handled = e as HandledMouseEventArgs; if (handled != null) handled.Handled = true;
            editor.Wheel(e.Delta);
        }
    }
}

public class KitInstallerForm : Form
{
    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MinMaxInfo {
        public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int length);

    readonly float scale;
    readonly Font uiFont, captionFont;
    readonly Panel caption;
    readonly Label captionText;
    readonly CaptionButton minimize, maximize, close;
    bool arranging;
    public Panel ContentHost;

    public KitInstallerForm(float scale)
    {
        this.scale = scale > 0 && !Single.IsInfinity(scale) && !Single.IsNaN(scale) ? scale : 1;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(21, 21, 21); ForeColor = Color.FromArgb(242, 242, 242);
        uiFont = new Font("Microsoft YaHei UI", 10.5f); Font = uiFont;
        captionFont = new Font("Microsoft YaHei UI", 9);
        ShowInTaskbar = true; ShowIcon = false; FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ContentHost = new Panel { Dock = DockStyle.Fill, BackColor = BackColor, Margin = Padding.Empty };
        caption = new Panel { Dock = DockStyle.Top, Height = Pixels(36), BackColor = Color.FromArgb(28, 28, 28) };
        captionText = new Label { TextAlign = ContentAlignment.MiddleLeft, Font = captionFont,
            Padding = new Padding(Pixels(16), 0, 0, 0), ForeColor = Color.FromArgb(213, 213, 213), AutoEllipsis = true };
        minimize = new CaptionButton(this.scale, "\uE921", "最小化", false);
        maximize = new CaptionButton(this.scale, "\uE922", "最大化", false);
        close = new CaptionButton(this.scale, "\uE8BB", "关闭", true);
        minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
        maximize.Click += delegate { ToggleMaximize(); };
        close.Click += delegate { Close(); };
        caption.Controls.Add(captionText); caption.Controls.Add(minimize); caption.Controls.Add(maximize); caption.Controls.Add(close);
        caption.SizeChanged += delegate { UpdateCaption(); };
        caption.MouseDown += DragCaption; captionText.MouseDown += DragCaption;
        caption.MouseDoubleClick += CaptionDoubleClick; captionText.MouseDoubleClick += CaptionDoubleClick;
        Controls.Add(ContentHost); Controls.Add(caption);
        ClientSize = new Size(Pixels(800), Pixels(750));
    }
    int Pixels(int value) { return Math.Max(1, (int)Math.Round(value * scale)); }
    void ToggleMaximize() { if (MaximizeBox) WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }
    void DragCaption(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || e.Clicks != 1 || !IsHandleCreated) return;
        ReleaseCapture(); SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
    }
    void CaptionDoubleClick(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ToggleMaximize(); }
    void UpdateCaption()
    {
        if (caption == null || arranging) return;
        arranging = true;
        try {
            minimize.Visible = MinimizeBox; maximize.Visible = MaximizeBox; close.Visible = ControlBox;
            maximize.Glyph = WindowState == FormWindowState.Maximized ? "\uE923" : "\uE922";
            maximize.AccessibleName = WindowState == FormWindowState.Maximized ? "还原" : "最大化";
            maximize.Invalidate(); captionText.Text = Text;
            int right=caption.ClientSize.Width;
            foreach(var button in new[] { close, maximize, minimize }) {
                bool present=button==close ? ControlBox : button==maximize ? MaximizeBox : MinimizeBox;
                if(!present)continue;
                right-=Pixels(44);button.SetBounds(right,0,Pixels(44),caption.ClientSize.Height);
            }
            captionText.SetBounds(0,0,Math.Max(0,right),caption.ClientSize.Height);
        } finally { arranging = false; }
    }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); UpdateCaption(); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); UpdateCaption(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateCaption(); }
    protected override void SetClientSizeCore(int x, int y)
    {
        base.SetClientSizeCore(x, y);
        // WinForms still calculates a standard sizing/caption allowance from
        // FormBorderStyle. Our NCCALCSIZE client occupies the entire window.
        if (IsHandleCreated && (Width != x || Height != y)) Size = new Size(x, y);
    }
    protected override void CreateHandle()
    {
        Size requestedClient = ClientSize;
        base.CreateHandle();
        if (requestedClient.Width > 0 && requestedClient.Height > 0 && ClientSize != requestedClient) Size = requestedClient;
    }
    protected override CreateParams CreateParams { get { var value = base.CreateParams; value.Style &= ~0x00C00000; return value; } }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); UpdateCaption(); ApplyFrame();
    }
    void ApplyFrame()
    {
        if (!IsHandleCreated) return;
        try {
            int dark = 1, border = -2, corner = 2;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            DwmSetWindowAttribute(Handle, 34, ref border, 4);
            DwmSetWindowAttribute(Handle, 33, ref corner, 4);
        } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x85) { m.Result = IntPtr.Zero; return; }
        if (m.Msg == 0x86) { m.Result = new IntPtr(1); return; }
        if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
        if (m.Msg == 0x84) {
            NativeRect rect;
            if (WindowState != FormWindowState.Maximized && FormBorderStyle == FormBorderStyle.Sizable && GetWindowRect(Handle, out rect)) {
                int x = (short)(m.LParam.ToInt64() & 0xffff), y = (short)((m.LParam.ToInt64() >> 16) & 0xffff), edge = Pixels(5);
                bool left = x < rect.Left + edge, right = x >= rect.Right - edge, top = y < rect.Top + edge, bottom = y >= rect.Bottom - edge;
                int hit = top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 1;
                m.Result = new IntPtr(hit); return;
            }
            m.Result = new IntPtr(1); return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x24 && m.LParam != IntPtr.Zero) {
            var info = (MinMaxInfo)Marshal.PtrToStructure(m.LParam, typeof(MinMaxInfo));
            Screen screen = Screen.FromHandle(Handle); Rectangle area = screen.WorkingArea, bounds = screen.Bounds;
            info.MaxPosition.X = area.Left - bounds.Left; info.MaxPosition.Y = area.Top - bounds.Top;
            info.MaxSize.X = area.Width; info.MaxSize.Y = area.Height;
            Marshal.StructureToPtr(info, m.LParam, false);
        }
        if (m.Msg == 0x31E) ApplyFrame();
    }
    protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { if(uiFont != null)uiFont.Dispose(); if(captionFont != null)captionFont.Dispose(); } }

    sealed class CaptionButton : Button
    {
        readonly Font symbolFont; readonly bool close;
        bool hover, pressed;
        public string Glyph;
        public CaptionButton(float scale, string glyph, string name, bool close)
        {
            this.close = close; Glyph = glyph; AccessibleName = name; Text = "";
            Width = Math.Max(1, (int)Math.Round(44 * scale)); Dock = DockStyle.None;
            symbolFont = new Font("Segoe MDL2 Assets", 9); TabStop = true; FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(pressed ? (close ? Color.FromArgb(181, 50, 66) : Color.FromArgb(65, 65, 65)) : hover ? (close ? Color.FromArgb(143, 38, 51) : Color.FromArgb(48, 48, 48)) : Parent.BackColor);
            TextRenderer.DrawText(e.Graphics, Glyph, symbolFont, ClientRectangle, Color.FromArgb(229, 229, 229), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused) using (var pen = new Pen(Color.FromArgb(18, 135, 187), 2)) e.Graphics.DrawRectangle(pen, 1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) symbolFont.Dispose(); }
    }
}

public sealed class KitInstallerConfirmation : KitInstallerForm
{
    readonly float factor;
    readonly string messageContents, detailsContents, detailsTitle;
    readonly Font detailsFont;
    readonly Panel body;
    bool detailsExpanded;
    public KitInstallerButton ConfirmButton, CancelAction, DetailsButton;
    public TextBox MessageText, DetailsText;
    public bool DetailsExpanded { get { return detailsExpanded; } }
    public KitInstallerConfirmation(float scale, string message, string caption, string confirmLabel)
        : this(scale, message, caption, confirmLabel, "", "") { }
    public KitInstallerConfirmation(float scale, string summary, string caption, string confirmLabel, string detailsTitle, string details) : base(scale)
    {
        factor = scale > 0 && !Single.IsInfinity(scale) && !Single.IsNaN(scale) ? scale : 1;
        messageContents = NormalizeLines(summary);
        detailsContents = NormalizeLines(details);
        this.detailsTitle = String.IsNullOrEmpty(detailsTitle) ? "查看详情" : detailsTitle;
        detailsFont = new Font("Microsoft YaHei UI", 9);
        Text = caption ?? "确认操作"; MinimizeBox = false; MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        FitWorkingArea(Screen.FromPoint(Cursor.Position).WorkingArea);
        int pad = (int)Math.Round(24 * factor), gap = (int)Math.Round(8 * factor);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = (int)Math.Round(68 * factor),
            FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(pad, (int)Math.Round(12 * factor), pad, (int)Math.Round(16 * factor)), BackColor = BackColor };
        ConfirmButton = new KitInstallerButton { Text = confirmLabel ?? "继续", Primary = true,
            Width = (int)Math.Round(132 * factor), Height = (int)Math.Round(36 * factor), Margin = Padding.Empty,
            DialogResult = DialogResult.OK, AccessibleName = confirmLabel ?? "继续", TabIndex = 1 };
        CancelAction = new KitInstallerButton { Text = "取消", Width = (int)Math.Round(104 * factor), Height = (int)Math.Round(36 * factor),
            Margin = new Padding(0, 0, gap, 0), DialogResult = DialogResult.Cancel, AccessibleName = "取消", TabIndex = 0 };
        actions.Controls.Add(ConfirmButton); actions.Controls.Add(CancelAction);
        actions.SizeChanged += delegate {
            int usable = Math.Max(2, actions.ClientSize.Width - actions.Padding.Horizontal - gap);
            CancelAction.Width = Math.Min((int)Math.Round(104 * factor), Math.Max(1, usable / 2));
            ConfirmButton.Width = Math.Min((int)Math.Round(132 * factor), Math.Max(1, usable - CancelAction.Width));
        };
        body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(pad, (int)Math.Round(16 * factor), pad, gap), BackColor = BackColor };
        MessageText = new KitInstallerTextBox { Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None, Text = messageContents, BackColor = BackColor,
            ForeColor = ForeColor, AccessibleName = "操作确认内容", ShortcutsEnabled = true, TabIndex = 0 };
        DetailsButton = new KitInstallerButton { Text = this.detailsTitle, AccessibleName = this.detailsTitle,
            Subtle = true, Disclosure = true, Font = detailsFont, Visible = detailsContents.Length > 0, Margin = Padding.Empty, TabIndex = 1 };
        DetailsText = new KitInstallerTextBox { Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None, Text = detailsContents, BackColor = BackColor, Visible = false,
            ForeColor = Color.FromArgb(190, 190, 190), AccessibleName = this.detailsTitle, ShortcutsEnabled = true, TabIndex = 2 };
        DetailsButton.Click += delegate { ToggleDetails(); };
        body.Controls.Add(MessageText); body.Controls.Add(DetailsButton); body.Controls.Add(DetailsText);
        body.SizeChanged += delegate { LayoutBody(); };
        ContentHost.Controls.Add(body); ContentHost.Controls.Add(actions);
        AcceptButton = CancelAction; CancelButton = CancelAction; ActiveControl = CancelAction;
        LayoutBody();
    }
    static string NormalizeLines(string text) { return (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine); }
    int MeasureContent(string text, int width)
    {
        return TextRenderer.MeasureText(text, Font, new Size(Math.Max(1, width), Int32.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding).Height;
    }
    void ToggleDetails()
    {
        if (detailsContents.Length == 0) return;
        detailsExpanded = !detailsExpanded;
        DetailsText.Visible = detailsExpanded;
        DetailsButton.Expanded = detailsExpanded;
        DetailsButton.AccessibleName = (detailsExpanded ? "收起 " : "展开 ") + detailsTitle;
        Rectangle area = Screen.FromControl(Owner ?? this).WorkingArea;
        FitWorkingArea(area); LayoutBody();
        Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
    }
    void LayoutBody()
    {
        if (body == null || MessageText == null || DetailsText == null || DetailsButton == null) return;
        int width = Math.Max(1, body.ClientSize.Width - body.Padding.Horizontal);
        int available = Math.Max(1, body.ClientSize.Height - body.Padding.Vertical);
        int toggleHeight = detailsContents.Length > 0 ? (int)Math.Round(32 * factor) : 0;
        int gap = detailsContents.Length > 0 ? (int)Math.Round(8 * factor) : 0;
        int textSpace = Math.Max(1, available - toggleHeight - gap);
        int summaryHeight = textSpace;
        if (detailsExpanded) {
            int natural = MeasureContent(messageContents, width - (int)Math.Round(14 * factor)) + (int)Math.Round(8 * factor);
            summaryHeight = Math.Max(1, Math.Min(natural, (int)Math.Round(textSpace * 0.55)));
        }
        MessageText.SetBounds(body.Padding.Left, body.Padding.Top, width, summaryHeight);
        int y = MessageText.Bottom + gap;
        int toggleWidth = Math.Min(width, TextRenderer.MeasureText(DetailsButton.Text, DetailsButton.Font).Width + (int)Math.Round(26 * factor));
        DetailsButton.SetBounds(body.Padding.Left + width - toggleWidth, y, toggleWidth, toggleHeight);
        int detailsTop = y + toggleHeight;
        DetailsText.SetBounds(body.Padding.Left, detailsTop, width, Math.Max(1, body.ClientSize.Height - body.Padding.Bottom - detailsTop));
    }
    void FitWorkingArea(Rectangle area)
    {
        int width = Math.Max(1, Math.Min((int)Math.Round(600 * factor), area.Width - (int)Math.Round(24 * factor)));
        int textWidth = Math.Max(1, width - (int)Math.Round(62 * factor));
        int wantedHeight = MeasureContent(messageContents, textWidth) + (int)Math.Round(136 * factor);
        if (detailsContents.Length > 0) wantedHeight += (int)Math.Round(40 * factor);
        if (detailsExpanded) wantedHeight += Math.Min(MeasureContent(detailsContents, textWidth), (int)Math.Round(240 * factor));
        wantedHeight = Math.Max((int)Math.Round(220 * factor), wantedHeight);
        int height = Math.Max(1, Math.Min(wantedHeight, Math.Min((int)Math.Round(560 * factor), area.Height - (int)Math.Round(24 * factor))));
        MinimumSize = Size.Empty; ClientSize = new Size(width, height);
        MinimumSize = new Size(Math.Min(width, (int)Math.Round(320 * factor)), Math.Min(height, (int)Math.Round(220 * factor)));
    }
    protected override void OnLoad(EventArgs e)
    {
        // ShowDialog(owner) can target a different monitor from the pointer.
        Rectangle area = Screen.FromControl(Owner ?? this).WorkingArea;
        FitWorkingArea(area);
        if (Owner != null) {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(Math.Max(area.Left, Math.Min(Owner.Left + (Owner.Width - Width) / 2, area.Right - Width)),
                Math.Max(area.Top, Math.Min(Owner.Top + (Owner.Height - Height) / 2, area.Bottom - Height)));
        }
        base.OnLoad(e);
    }
    protected override void OnShown(EventArgs e) { base.OnShown(e); ActiveControl = CancelAction; CancelAction.Focus(); }
    protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing && detailsFont != null) detailsFont.Dispose(); }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; base.OnFormClosing(e); }
}
