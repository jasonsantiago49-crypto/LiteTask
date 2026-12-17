using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace LiteTask;

internal sealed class Settings
{
    public string Page { get; set; } = "Processes";
    public int Interval { get; set; } = 1000; // 500 / 1000 / 4000 / 0 = paused
    public bool OnTop { get; set; }
    public bool NavExpanded { get; set; } = true;
    public string ThemeMode { get; set; } = "system";
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; }
    public int W { get; set; } = 1100;
    public int H { get; set; } = 760;
    public bool Maximized { get; set; }
    public List<string> PerfOrder { get; set; } = new();
    /// <summary>true = title "Task Manager" and the icon from this PC's own Taskmgr.exe (a drop-in look). Off by default.</summary>
    public bool LookLikeTaskManager { get; set; }
    // portable: settings.json beside the exe; if that folder isn't writable (e.g. Program Files), %LOCALAPPDATA%\LiteTask
    static string LocalPath => Path.Combine(AppContext.BaseDirectory, "settings.json");
    static string AppDataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteTask", "settings.json");
    public static Settings Load()
    {
        foreach (var p in new[] { LocalPath, AppDataPath })
            try { if (File.Exists(p)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(p)) ?? new(); } catch { }
        return new();
    }
    public void Save()
    {
        var json = JsonSerializer.Serialize(this);
        try { File.WriteAllText(LocalPath, json); return; } catch { }
        try { Directory.CreateDirectory(Path.GetDirectoryName(AppDataPath)); File.WriteAllText(AppDataPath, json); } catch { }
    }
}

internal sealed class MainForm : Form
{
    readonly Sampler _s = new();
    readonly Settings _cfg = Settings.Load();
    readonly System.Windows.Forms.Timer _timer = new();
    readonly Grid _grid = new() { Dock = DockStyle.Fill };
    readonly PerfView _perf;
    readonly Panel _body = new() { Dock = DockStyle.Fill };
    readonly Panel _settingsPanel = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly TextBox _search = new() { BorderStyle = BorderStyle.None, PlaceholderText = "Type a name, publisher, or PID to search" };
    readonly HashSet<string> _expanded = new();
    readonly Dictionary<string, Image> _icons = new(StringComparer.OrdinalIgnoreCase);
    Image _defaultIcon, _winIcon, _smallIcon;
    string _page;
    readonly string[] _pages = { "Processes", "Performance", "App history", "Startup apps", "Users", "Details", "Services" };
    readonly string[] _glyphs = { "", "", "", "", "", "", "" };
    // processes sorting
    string _sortKey = "", _detailsSort = "name"; bool _sortDesc = true;
    int _hoverNav = -2, _hoverBtn = -1;
    List<(string text, string glyph, Action act, bool enabled)> _cmds = new();
    List<Rectangle> _cmdRects = new();
    float S => DeviceDpi / 96f;
    int TitleH => (int)(48 * S);
    int NavW => (int)((_cfg.NavExpanded ? 200 : 52) * S);
    int CmdH => (int)(52 * S);

    public MainForm()
    {
        Theme.Mode = _cfg.ThemeMode;
        Theme.Load();
        AppTitle = _cfg.LookLikeTaskManager ? "Task Manager" : "LiteTask";
        Text = AppTitle;
        Icon = _cfg.LookLikeTaskManager ? LoadTaskmgrIcon() : LoadOwnIcon();
        StartPosition = FormStartPosition.Manual;
        // saved bounds are physical screen pixels; applied with SetWindowPos once the window exists
        if (_cfg.X != int.MinValue) PlaceRect = new Rectangle(_cfg.X, _cfg.Y, _cfg.W, _cfg.H);
        else
        {
            float dpi = 96f; using (var sg = Graphics.FromHwnd(IntPtr.Zero)) dpi = sg.DpiX;
            Size = new Size((int)(_cfg.W * dpi / 96), (int)(_cfg.H * dpi / 96)); StartPosition = FormStartPosition.CenterScreen;
        }
        PlaceMax = _cfg.Maximized;
        TopMost = _cfg.OnTop;
        MinimumSize = new Size(600, 400);
        AutoScaleMode = AutoScaleMode.None; // we lay everything out ourselves per monitor
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Window;
        KeyPreview = true;

        _perf = new PerfView(_s) { Dock = DockStyle.Fill, Visible = false, Order = _cfg.PerfOrder ?? new() };
        _perf.OrderChanged += () => { _cfg.PerfOrder = _perf.Order; _cfg.Save(); };
        _body.Controls.Add(_grid); _body.Controls.Add(_perf); _body.Controls.Add(_settingsPanel);
        _settingsPanel.Visible = false;
        Controls.Add(_body);
        Controls.Add(_search);
        _search.TextChanged += (_, _) => RefreshView();
        _search.DpiChangedAfterParent += (_, _) => BeginInvoke(new Action(LayoutChildren));
        _search.BackColor = Theme.Search; _search.ForeColor = Theme.Text; _search.Font = Theme.Ui;

        _grid.ExpandToggled += r => { if (_expanded.Contains(r.Key)) _expanded.Remove(r.Key); else _expanded.Add(r.Key); RefreshView(); };
        _grid.ContextRequested += (r, pt) => ShowContext(r, pt);
        _grid.SortRequested += OnSort;
        _grid.DeletePressed += () => EndSelected(false);
        _grid.SelectionChanged += () => { BuildCommands(); Invalidate(new Rectangle(NavW, TitleH, Width, CmdH)); };
        _grid.RowActivated += r => { if (r.Tag is Proc p && p.MainWindow != IntPtr.Zero) SwitchTo(p.MainWindow); };

        _defaultIcon = SystemIcons.Application.ToBitmap();
        _winIcon = _defaultIcon;
        _timer.Tick += (_, _) => Tick();
        ApplyInterval();
        ShowPage(_pages.Contains(_cfg.Page) ? _cfg.Page : "Processes");
        LayoutChildren();
        // first sample right away so the screen isn't empty
        _s.Sample(true, true);
        _s.RefreshServices();
        RefreshView();
    }

    public static string AppTitle = "LiteTask";
    static Icon LoadTaskmgrIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe")); } catch { return LoadOwnIcon(); }
    }
    static Icon LoadOwnIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { return SystemIcons.Application; }
    }

    // ================= window chrome (custom title bar like Win11 Task Manager) =================
    const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCACTIVATE = 0x86;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = Theme.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        int corner = 2; Native.DwmSetWindowAttribute(Handle, 33, ref corner, 4);
        var m = new Native.MARGINS { t = 1 };
        Native.DwmExtendFrameIntoClientArea(Handle, ref m);
        // force frame recalculation
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
        if (PlaceRect is Rectangle pr && pr.Width > 100 && pr.Height > 100)
            SetWindowPos(Handle, IntPtr.Zero, pr.X, pr.Y, pr.Width, pr.Height, 0x0014); // NOZORDER | NOACTIVATE, physical px
        LayoutChildren();
    }
    public Rectangle? PlaceRect;
    public bool PlaceMax;
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (PlaceRect is Rectangle pr && pr.Width > 100) SetWindowPos(Handle, IntPtr.Zero, pr.X, pr.Y, pr.Width, pr.Height, 0x0014);
        if (PlaceMax) WindowState = FormWindowState.Maximized;
        LayoutChildren();
    }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            var r = Marshal.PtrToStructure<RECT>(m.LParam);
            int top = r.t;
            base.WndProc(ref m);
            r = Marshal.PtrToStructure<RECT>(m.LParam);
            r.t = top;
            if (WindowState == FormWindowState.Maximized)
                r.t += Native.GetSystemMetrics(33) + Native.GetSystemMetrics(92); // SM_CYFRAME + SM_CXPADDEDBORDER
            Marshal.StructureToPtr(r, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            if ((int)m.Result == 1) // HTCLIENT
            {
                var p = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
                if (WindowState != FormWindowState.Maximized && p.Y < (int)(5 * S)) { m.Result = (IntPtr)12; return; } // HTTOP
                if (p.Y < TitleH && p.X < Width - CaptionButtonsW && !_search.Bounds.Contains(p) && !NavToggleRect.Contains(p)) { m.Result = (IntPtr)2; return; } // HTCAPTION
            }
            return;
        }
        if (m.Msg == WM_NCACTIVATE) { base.WndProc(ref m); Invalidate(new Rectangle(0, 0, Width, TitleH)); return; }
        base.WndProc(ref m);
    }

    int CaptionButtonsW => (int)(46 * 3 * S);
    Rectangle NavToggleRect => new((int)(6 * S), TitleH + (int)(2 * S), (int)(40 * S), (int)(36 * S));
    Rectangle CapBtn(int i) => new(Width - (int)(46 * S) * (3 - i), 0, (int)(46 * S), (int)(32 * S));

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChildren(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e); _smallIcon = null; LayoutChildren();
        BeginInvoke(new Action(() => { _search.Font = null; LayoutChildren(); })); // WinForms rescales child fonts after us; set ours last
    }

    int _layouts, _paints;
    void LayoutChildren()
    {
        if (_body == null) return;
        _layouts++;
        Theme.SetScale(DeviceDpi / 96f);
        int sw = (int)Math.Min(520 * S, Math.Max(160 * S, Width * 0.4));
        _search.Font = Theme.Ui;
        int sh = _search.PreferredHeight;
        _search.SetBounds((Width - sw) / 2 + (int)(34 * S), (TitleH - sh) / 2, sw - (int)(44 * S), sh);
        _body.Dock = DockStyle.None;
        _body.SetBounds(NavW, TitleH + CmdH, Math.Max(0, ClientSize.Width - NavW), Math.Max(0, ClientSize.Height - TitleH - CmdH));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _paints++;
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Window);
        // title: icon + text
        int isz = (int)(16 * S);
        _smallIcon ??= Icon != null ? new Icon(Icon, isz, isz).ToBitmap() : null;
        if (_smallIcon != null) g.DrawImage(_smallIcon, new Rectangle((int)(16 * S), (TitleH - isz) / 2, isz, isz));
        TextRenderer.DrawText(g, AppTitle, Theme.Small, new Point((int)(44 * S), (TitleH - (int)(14 * S)) / 2), Theme.Text);
        // search box frame
        var sb = new Rectangle(_search.Left - (int)(34 * S), _search.Top - (int)(7 * S), _search.Width + (int)(44 * S), _search.Height + (int)(14 * S));
        using (var b = new SolidBrush(Theme.Search)) FillRound(g, b, sb, (int)(4 * S));
        using (var p = new Pen(Theme.Line)) DrawRound(g, p, sb, (int)(4 * S));
        TextRenderer.DrawText(g, "", Theme.Icons, new Rectangle(sb.X + (int)(8 * S), sb.Y, (int)(20 * S), sb.Height), Theme.SubText, TextFormatFlags.VerticalCenter);
        // caption buttons
        string[] cap = { "", WindowState == FormWindowState.Maximized ? "" : "", "" };
        for (int i = 0; i < 3; i++)
        {
            var r = CapBtn(i);
            if (_hoverBtn == 100 + i) using (var hb = new SolidBrush(i == 2 ? Color.FromArgb(196, 43, 28) : Theme.ButtonHover)) g.FillRectangle(hb, r);
            TextRenderer.DrawText(g, cap[i], Theme.IconsTiny, r, _hoverBtn == 102 && i == 2 ? Color.White : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // nav rail
        var nt = NavToggleRect;
        if (_hoverNav == -1) using (var hb = new SolidBrush(Theme.Hover)) FillRound(g, hb, nt, (int)(4 * S));
        TextRenderer.DrawText(g, "", Theme.IconsBig, nt, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        for (int i = 0; i <= _pages.Length; i++)
        {
            var r = NavRect(i);
            string name = i == _pages.Length ? "Settings" : _pages[i];
            string glyph = i == _pages.Length ? "" : _glyphs[i];
            bool sel = name == _page;
            if (sel || _hoverNav == i)
                using (var hb = new SolidBrush(sel ? Theme.Selected : Theme.Hover)) FillRound(g, hb, r, (int)(4 * S));
            if (sel) using (var ab = new SolidBrush(Theme.Accent)) FillRound(g, ab, new Rectangle(r.X, r.Y + r.Height / 2 - (int)(8 * S), (int)(3 * S), (int)(16 * S)), (int)(2 * S));
            TextRenderer.DrawText(g, glyph, Theme.IconsBig, new Rectangle(r.X + (int)(2 * S), r.Y, (int)(40 * S), r.Height), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (_cfg.NavExpanded)
                TextRenderer.DrawText(g, name, Theme.Ui, new Rectangle(r.X + (int)(48 * S), r.Y, r.Width - (int)(50 * S), r.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        // content card + command bar
        var card = new Rectangle(NavW, TitleH, Width - NavW, Height - TitleH);
        using (var cb = new SolidBrush(Theme.Content)) g.FillRectangle(cb, card);
        using (var lp = new Pen(Theme.Line)) { g.DrawLine(lp, NavW, TitleH, Width, TitleH); g.DrawLine(lp, NavW, TitleH, NavW, Height); }
        TextRenderer.DrawText(g, _page, Theme.Title, new Point(NavW + (int)(20 * S), TitleH + (CmdH - (int)(26 * S)) / 2), Theme.Text);
        _cmdRects.Clear();
        int x = Width - (int)(16 * S);
        int titleRight = NavW + (int)(20 * S) + TextRenderer.MeasureText(_page, Theme.Title).Width + (int)(24 * S);
        int fullW = _cmds.Sum(c => TextRenderer.MeasureText(c.text, Theme.Ui).Width + (int)(44 * S));
        bool iconsOnly = x - fullW < titleRight;
        for (int i = _cmds.Count - 1; i >= 0; i--)
        {
            var c = _cmds[i];
            int tw = iconsOnly ? (int)(36 * S) : TextRenderer.MeasureText(c.text, Theme.Ui).Width + (int)(40 * S);
            var r = new Rectangle(x - tw, TitleH + (int)(10 * S), tw, (int)(32 * S));
            _cmdRects.Insert(0, r);
            x -= tw + (int)(4 * S);
        }
        for (int i = 0; i < _cmds.Count; i++)
        {
            var c = _cmds[i]; var r = _cmdRects[i];
            if (_hoverBtn == i && c.enabled) using (var hb = new SolidBrush(Theme.Hover)) FillRound(g, hb, r, (int)(4 * S));
            var col = c.enabled ? Theme.Text : Color.FromArgb(110, Theme.Text);
            TextRenderer.DrawText(g, c.glyph, Theme.Icons, new Rectangle(r.X + (int)(8 * S), r.Y, (int)(20 * S), r.Height), col, TextFormatFlags.VerticalCenter);
            if (r.Width > 40 * S)
                TextRenderer.DrawText(g, c.text, Theme.Ui, new Rectangle(r.X + (int)(30 * S), r.Y, r.Width - (int)(32 * S), r.Height), col, TextFormatFlags.VerticalCenter);
        }
    }

    Rectangle NavRect(int i)
    {
        int h = (int)(38 * S), w = NavW - (int)(10 * S);
        if (i == _pages.Length) return new Rectangle((int)(5 * S), ClientSize.Height - h - (int)(8 * S), w, h);
        return new Rectangle((int)(5 * S), TitleH + (int)(44 * S) + i * (h + (int)(4 * S)), w, h);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int nav = -2, btn = -1;
        if (NavToggleRect.Contains(e.Location)) nav = -1;
        for (int i = 0; i <= _pages.Length; i++) if (NavRect(i).Contains(e.Location)) nav = i;
        for (int i = 0; i < 3; i++) if (CapBtn(i).Contains(e.Location)) btn = 100 + i;
        for (int i = 0; i < _cmdRects.Count; i++) if (_cmdRects[i].Contains(e.Location)) btn = i;
        if (nav != _hoverNav || btn != _hoverBtn) { _hoverNav = nav; _hoverBtn = btn; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { _hoverNav = -2; _hoverBtn = -1; Invalidate(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (CapBtn(0).Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
        if (CapBtn(1).Contains(e.Location)) { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; return; }
        if (CapBtn(2).Contains(e.Location)) { Close(); return; }
        if (NavToggleRect.Contains(e.Location)) { _cfg.NavExpanded = !_cfg.NavExpanded; LayoutChildren(); return; }
        for (int i = 0; i <= _pages.Length; i++) if (NavRect(i).Contains(e.Location)) { ShowPage(i == _pages.Length ? "Settings" : _pages[i]); return; }
        for (int i = 0; i < _cmdRects.Count; i++) if (_cmdRects[i].Contains(e.Location) && _cmds[i].enabled) { _cmds[i].act(); return; }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Y < TitleH && e.X < Width - CaptionButtonsW) WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    static void FillRound(Graphics g, Brush b, Rectangle r, int rad)
    {
        using var p = RoundPath(r, rad);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.FillPath(b, p); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
    }
    static void DrawRound(Graphics g, Pen pen, Rectangle r, int rad)
    {
        using var p = RoundPath(r, rad);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.DrawPath(pen, p); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
    }
    static System.Drawing.Drawing2D.GraphicsPath RoundPath(Rectangle r, int rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath(); int d = Math.Max(1, rad * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }

    // ================= pages =================
    void ShowPage(string page)
    {
        _page = page; _cfg.Page = page == "Settings" ? _cfg.Page : page;
        _grid.Visible = page is not ("Performance" or "Settings");
        _perf.Visible = page == "Performance";
        _settingsPanel.Visible = page == "Settings";
        _search.Visible = true;
        _grid.SelectedKey = null;
        if (page == "Settings") BuildSettings();
        SetupColumns();
        BuildCommands();
        if (page == "Services") _s.RefreshServices();
        RefreshView();
        Invalidate();
    }

    void SetupColumns()
    {
        _grid.TwoLineHeader = _page is "Processes" or "Users";
        var c = new List<Col>();
        switch (_page)
        {
            case "Processes":
                c.Add(new Col { Key = "name", Title = "Name", Width = 260 });
                c.Add(new Col { Key = "status", Title = "Status", Width = 120 });
                c.Add(new Col { Key = "cpu", Title = "CPU", Width = 78, Right = true });
                c.Add(new Col { Key = "mem", Title = "Memory", Width = 96, Right = true });
                c.Add(new Col { Key = "disk", Title = "Disk", Width = 86, Right = true });
                c.Add(new Col { Key = "net", Title = "Network", Width = 86, Right = true });
                c.Add(new Col { Key = "gpu", Title = "GPU", Width = 70, Right = true });
                break;
            case "Users":
                c.Add(new Col { Key = "name", Title = "User", Width = 260 });
                c.Add(new Col { Key = "status", Title = "Status", Width = 110 });
                c.Add(new Col { Key = "cpu", Title = "CPU", Width = 78, Right = true });
                c.Add(new Col { Key = "mem", Title = "Memory", Width = 96, Right = true });
                c.Add(new Col { Key = "disk", Title = "Disk", Width = 86, Right = true });
                c.Add(new Col { Key = "gpu", Title = "GPU", Width = 70, Right = true });
                break;
            case "Details":
                c.Add(new Col { Key = "name", Title = "Name", Width = 230 });
                c.Add(new Col { Key = "pid", Title = "PID", Width = 70, Right = true });
                c.Add(new Col { Key = "status", Title = "Status", Width = 90 });
                c.Add(new Col { Key = "user", Title = "User name", Width = 110 });
                c.Add(new Col { Key = "cpu", Title = "CPU", Width = 50, Right = true });
                c.Add(new Col { Key = "mem", Title = "Memory (active private working set)", Width = 130, Right = true });
                c.Add(new Col { Key = "arch", Title = "Architecture", Width = 90 });
                c.Add(new Col { Key = "desc", Title = "Description", Width = 220 });
                break;
            case "Services":
                c.Add(new Col { Key = "name", Title = "Name", Width = 220 });
                c.Add(new Col { Key = "pid", Title = "PID", Width = 70, Right = true });
                c.Add(new Col { Key = "desc", Title = "Description", Width = 320 });
                c.Add(new Col { Key = "status", Title = "Status", Width = 90 });
                c.Add(new Col { Key = "group", Title = "Group", Width = 150 });
                break;
            case "Startup apps":
                c.Add(new Col { Key = "name", Title = "Name", Width = 260 });
                c.Add(new Col { Key = "pub", Title = "Publisher", Width = 200 });
                c.Add(new Col { Key = "status", Title = "Status", Width = 100 });
                c.Add(new Col { Key = "impact", Title = "Startup impact", Width = 120 });
                break;
            case "App history":
                c.Add(new Col { Key = "name", Title = "Name", Width = 300 });
                c.Add(new Col { Key = "cputime", Title = "CPU time", Width = 110, Right = true });
                c.Add(new Col { Key = "net", Title = "Network", Width = 100, Right = true });
                c.Add(new Col { Key = "metered", Title = "Metered network", Width = 120, Right = true });
                c.Add(new Col { Key = "tile", Title = "Tile updates", Width = 100, Right = true });
                break;
        }
        _grid.Columns = c;
        _grid.SortCol = -1;
    }

    void BuildCommands()
    {
        _cmds = new();
        var sel = _grid.Selected;
        var p = sel?.Tag as Proc; var group = sel?.Tag as List<Proc>;
        bool hasProc = p != null || group != null;
        switch (_page)
        {
            case "Processes":
                _cmds.Add(("Run new task", "", RunNewTask, true));
                _cmds.Add(("End task", "", () => EndSelected(false), hasProc));
                _cmds.Add(("Efficiency mode", "", ToggleEfficiency, hasProc));
                _cmds.Add(("View", "", ShowViewMenu, true));
                break;
            case "Details":
                _cmds.Add(("Run new task", "", RunNewTask, true));
                _cmds.Add(("End task", "", () => EndSelected(false), hasProc));
                _cmds.Add(("Efficiency mode", "", ToggleEfficiency, hasProc));
                break;
            case "Services":
                var sv = sel?.Tag as ServiceRow;
                _cmds.Add(("Run new task", "", RunNewTask, true));
                _cmds.Add(("Start", "", () => ServiceCtl(sv, "start"), sv != null && sv.State == 1));
                _cmds.Add(("Stop", "", () => ServiceCtl(sv, "stop"), sv != null && sv.State == 4));
                _cmds.Add(("Restart", "", () => ServiceCtl(sv, "restart"), sv != null && sv.State == 4));
                break;
            case "Startup apps":
                var st = sel?.Tag as StartupItem;
                _cmds.Add(("Run new task", "", RunNewTask, true));
                _cmds.Add(("Enable", "", () => SetStartup(st, true), st != null && !st.Enabled));
                _cmds.Add(("Disable", "", () => SetStartup(st, false), st != null && st.Enabled));
                break;
            default:
                _cmds.Add(("Run new task", "", RunNewTask, true));
                break;
        }
        Invalidate(new Rectangle(NavW, TitleH, Math.Max(1, Width - NavW), CmdH));
    }

    // ================= refresh loop =================
    void ApplyInterval()
    {
        _timer.Stop();
        if (_cfg.Interval > 0) { _timer.Interval = _cfg.Interval; _timer.Start(); }
    }

    void Tick()
    {
        if (WindowState == FormWindowState.Minimized || !Visible) return; // costs nothing while hidden
        bool needProcs = _page is "Processes" or "Users" or "Details" or "App history" or "Performance"; // Performance shows top 5
        long t0 = Stopwatch.GetTimestamp();
        _tickCount++;
        _s.Sample(needProcs || _tickCount % 5 == 0, _page is "Processes" or "Users" or "Performance");
        long t1 = Stopwatch.GetTimestamp();
        if (_page == "Services" && _tickCount % 3 == 0) _s.RefreshServices();
        RefreshView();
        long t2 = Stopwatch.GetTimestamp();
        if (Prof != null)
        {
            _profSample += t1 - t0; _profView += t2 - t1;
            if (_tickCount % 20 == 0)
            {
                double f = 1000.0 / Stopwatch.Frequency / 20;
                File.AppendAllText(Prof, $"sample {_profSample * f:0.00} ms  view {_profView * f:0.00} ms  paint {_grid.PaintTicks * f:0.00} ms  layouts {_layouts} formPaints {_paints} | {_s.Prof(f)}\n");
                _layouts = _paints = 0;
                _profSample = _profView = 0; _grid.PaintTicks = 0; _s.ProfReset();
            }
        }
    }
    static readonly string Prof = Environment.GetEnvironmentVariable("LITETASK_PROFILE");
    long _profSample, _profView;
    int _tickCount;

    void RefreshView()
    {
        if (_page == "Performance") { _perf.Invalidate(); return; }
        if (_page == "Settings") return;
        string q = _search.Text.Trim();
        List<Row> rows = _page switch
        {
            "Processes" => ProcessRows(q),
            "Users" => UserRows(q),
            "Details" => DetailRows(q),
            "Services" => ServiceRows(q),
            "Startup apps" => StartupRows(q),
            "App history" => HistoryRows(q),
            _ => new()
        };
        _grid.SetRows(rows);
        BuildCommands();
    }

    Image IconFor(Proc p)
    {
        if (p.Path == null) return _defaultIcon;
        if (_icons.TryGetValue(p.Path, out var img)) return img;
        try { using var ic = Icon.ExtractAssociatedIcon(p.Path); img = ic?.ToBitmap() ?? _defaultIcon; } catch { img = _defaultIcon; }
        _icons[p.Path] = img;
        return img;
    }

    static bool Match(Proc p, string q) => q.Length == 0
        || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
        || (p.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
        || p.Pid.ToString() == q;

    string DisplayName(Proc p)
    {
        if (p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) && _s.SvcByPid.TryGetValue(p.Pid, out var svc)) return "Service Host: " + svc;
        if (p.Pid == 4) return "System";
        return p.Description ?? p.Name;
    }

    // ---------- Processes ----------
    List<Row> ProcessRows(string q)
    {
        var all = _s.Procs.Values.Where(p => Match(p, q)).ToList();
        _appNames.Clear();
        foreach (var p in _s.Procs.Values) if (p.HasWindow) _appNames.Add(p.Name);
        double cpuT = _s.CpuTotal, memPct = _s.MemTotal > 0 ? 100.0 * _s.MemUsed / _s.MemTotal : 0;
        var cols = _grid.Columns;
        cols[2].Top = $"{cpuT:0}%"; cols[3].Top = $"{memPct:0}%"; cols[4].Top = $"{_s.DiskTotal:0}%"; cols[5].Top = "0%"; cols[6].Top = $"{_s.GpuTotal:0}%";
        var rows = new List<Row>();
        foreach (var cat in new[] { Category.App, Category.Background, Category.Windows })
        {
            // an app group = every process with that exe name, when any of them owns a window
            var inCat = all.Where(p => CatOf(p) == cat);
            var groups = inCat.GroupBy(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? "svchost:" + p.Pid : p.Name, StringComparer.OrdinalIgnoreCase)
                              .Select(gp => gp.OrderBy(x => x.Pid).ToList()).ToList();
            if (groups.Count == 0) continue;
            string title = cat switch { Category.App => "Apps", Category.Background => "Background processes", _ => "Windows processes" };
            rows.Add(new Row { Key = "cat:" + cat, Group = true, Cells = new[] { $"{title} ({groups.Count})", "", "", "", "", "", "" } });
            var sorted = SortGroups(groups);
            foreach (var gp in sorted)
            {
                var head = gp.FirstOrDefault(x => x.HasWindow) ?? gp[0];
                string key = "g:" + cat + ":" + (gp.Count > 1 ? head.Name : head.Pid.ToString());
                bool multi = gp.Count > 1;
                string name = DisplayName(head) + (multi ? $" ({gp.Count})" : "");
                double cpu = gp.Sum(x => x.Cpu), disk = gp.Sum(x => x.DiskBps), gpu = gp.Max(x => x.Gpu); long mem = gp.Sum(x => x.PrivateWs);
                bool eff = gp.All(x => x.Efficiency == true); bool susp = gp.All(x => x.Suspended);
                var row = new Row
                {
                    Key = key, Tag = multi ? gp : head, Icon = IconFor(head), Expandable = multi, Expanded = _expanded.Contains(key),
                    Cells = new[] { name, susp ? "Suspended" : (eff ? "Efficiency mode" : ""), Fmt.Pct(cpu), Fmt.Mem(mem), Fmt.Rate(disk), "0 Mbps", $"{gpu:0}%" },
                    Heat = new[] { 0, 0, cpu / 100, HeatMem(mem), Math.Min(1, disk / (50.0 * 1048576)), 0, gpu / 100 },
                    Glyph = eff ? "" : null
                };
                rows.Add(row);
                if (multi && row.Expanded)
                {
                    foreach (var p in gp)
                    {
                        string child = p.HasWindow && p.WindowTitle != null ? p.WindowTitle : DisplayName(p);
                        rows.Add(new Row
                        {
                            Key = "p:" + p.Pid, Tag = p, Level = 1, Icon = IconFor(p),
                            Cells = new[] { child, p.Suspended ? "Suspended" : (p.Efficiency == true ? "Efficiency mode" : ""), Fmt.Pct(p.Cpu), Fmt.Mem(p.PrivateWs), Fmt.Rate(p.DiskBps), "0 Mbps", $"{p.Gpu:0}%" },
                            Heat = new[] { 0, 0, p.Cpu / 100, HeatMem(p.PrivateWs), Math.Min(1, p.DiskBps / (50.0 * 1048576)), 0, p.Gpu / 100 },
                            Glyph = p.Efficiency == true ? "" : null
                        });
                    }
                }
            }
        }
        return rows;
    }

    readonly HashSet<string> _appNames = new(StringComparer.OrdinalIgnoreCase);
    Category CatOf(Proc p)
    {
        if (p.Cat == Category.App) return Category.App;
        // siblings with the same exe that own a window pull the whole group into Apps
        return _appNames.Contains(p.Name) && !p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? Category.App : p.Cat;
    }

    double HeatMem(long bytes) => _s.MemTotal > 0 ? Math.Min(1, bytes / (_s.MemTotal * 0.08)) : 0;

    List<List<Proc>> SortGroups(List<List<Proc>> groups)
    {
        Func<List<Proc>, double> num = _sortKey switch
        {
            "cpu" => g => g.Sum(x => x.Cpu),
            "mem" => g => g.Sum(x => x.PrivateWs),
            "disk" => g => g.Sum(x => x.DiskBps),
            "gpu" => g => g.Max(x => x.Gpu),
            _ => null
        };
        if (num != null) return (_sortDesc ? groups.OrderByDescending(num) : groups.OrderBy(num)).ThenBy(g => DisplayName(g[0]), StringComparer.OrdinalIgnoreCase).ToList();
        var byName = groups.OrderBy(g => DisplayName(g.FirstOrDefault(x => x.HasWindow) ?? g[0]), StringComparer.OrdinalIgnoreCase);
        return (_sortKey == "name" && _sortDesc ? byName.Reverse() : byName).ToList();
    }

    void OnSort(int col)
    {
        string key = _grid.Columns[col].Key;
        if (_page is "Processes" or "Users")
        {
            if (_sortKey == key) _sortDesc = !_sortDesc; else { _sortKey = key; _sortDesc = key != "name"; }
        }
        else
        {
            if (_detailsSort == key) _sortDesc = !_sortDesc; else { _detailsSort = key; _sortDesc = false; }
        }
        _grid.SortCol = col; _grid.SortDesc = _sortDesc;
        RefreshView();
    }

    // ---------- Users ----------
    List<Row> UserRows(string q)
    {
        var cols = _grid.Columns;
        cols[2].Top = $"{_s.CpuTotal:0}%"; cols[3].Top = $"{(_s.MemTotal > 0 ? 100.0 * _s.MemUsed / _s.MemTotal : 0):0}%"; cols[4].Top = $"{_s.DiskTotal:0}%"; cols[5].Top = $"{_s.GpuTotal:0}%";
        var rows = new List<Row>();
        foreach (var gs in _s.Procs.Values.Where(p => p.Session != 0).GroupBy(p => p.Session).OrderBy(g => g.Key))
        {
            string user = Native.SessionUser((int)gs.Key);
            if (string.IsNullOrEmpty(user)) continue;
            var list = gs.Where(p => Match(p, q)).ToList();
            string key = "u:" + gs.Key;
            var r = new Row
            {
                Key = key, Expandable = true, Expanded = _expanded.Contains(key), Icon = _defaultIcon, Tag = list,
                Cells = new[] { $"{user} ({list.Count})", "", Fmt.Pct(list.Sum(p => p.Cpu)), Fmt.Mem(list.Sum(p => p.PrivateWs)), Fmt.Rate(list.Sum(p => p.DiskBps)), $"{(list.Count > 0 ? list.Max(p => p.Gpu) : 0):0}%" },
                Heat = new[] { 0, 0, list.Sum(p => p.Cpu) / 100, 0, 0, 0.0 }
            };
            rows.Add(r);
            if (r.Expanded)
                foreach (var p in list.OrderByDescending(p => p.Cpu))
                    rows.Add(new Row
                    {
                        Key = "p:" + p.Pid, Tag = p, Level = 1, Icon = IconFor(p),
                        Cells = new[] { DisplayName(p), p.Suspended ? "Suspended" : "", Fmt.Pct(p.Cpu), Fmt.Mem(p.PrivateWs), Fmt.Rate(p.DiskBps), $"{p.Gpu:0}%" },
                        Heat = new[] { 0, 0, p.Cpu / 100, HeatMem(p.PrivateWs), 0, p.Gpu / 100 }
                    });
        }
        return rows;
    }

    // ---------- Details ----------
    List<Row> DetailRows(string q)
    {
        var list = _s.Procs.Values.Where(p => Match(p, q)).ToList();
        foreach (var p in list) _s.LoadUser(p);
        Func<Proc, object> key = _detailsSort switch
        {
            "pid" => p => p.Pid, "status" => p => p.Suspended, "user" => p => p.User ?? "", "cpu" => p => p.Cpu,
            "mem" => p => p.PrivateWs, "arch" => p => p.Arch ?? "", "desc" => p => p.Description ?? "", _ => p => p.Name.ToLowerInvariant()
        };
        var ordered = _sortDesc ? list.OrderByDescending(key) : list.OrderBy(key);
        return ordered.Select(p => new Row
        {
            Key = "p:" + p.Pid, Tag = p, Icon = IconFor(p),
            Cells = new[] { p.Name, p.Pid.ToString(), p.Suspended ? "Suspended" : "Running", p.User ?? "", $"{Math.Round(p.Cpu):00}", $"{p.PrivateWs / 1024:N0} K", p.Arch ?? "", p.Description ?? "" }
        }).ToList();
    }

    // ---------- Services ----------
    List<Row> ServiceRows(string q)
    {
        var list = _s.Services.Where(s => q.Length == 0 || s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (s.Display?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) || s.Pid.ToString() == q);
        Func<ServiceRow, object> key = _detailsSort switch
        {
            "pid" => s => s.Pid, "desc" => s => s.Display ?? "", "status" => s => s.Status, "group" => s => s.Group ?? "", _ => s => s.Name.ToLowerInvariant()
        };
        var ordered = _sortDesc ? list.OrderByDescending(key) : list.OrderBy(key);
        return ordered.Select(s => new Row
        {
            Key = "s:" + s.Name, Tag = s, Icon = null,
            Cells = new[] { s.Name, s.Pid == 0 ? "" : s.Pid.ToString(), s.Display ?? "", s.Status, s.Group ?? "" }
        }).ToList();
    }

    void ServiceCtl(ServiceRow s, string what)
    {
        if (s == null) return;
        IntPtr scm = Native.OpenSCManager(null, null, 0x0001);
        if (scm == IntPtr.Zero) { Fail("Couldn't open the service manager."); return; }
        try
        {
            IntPtr h = Native.OpenService(scm, s.Name, 0x0010 | 0x0020 | 0x0004); // START | STOP | QUERY
            if (h == IntPtr.Zero) { Fail("Access denied. Changing services needs " + AppTitle + " to run as administrator (Settings → Restart as administrator)."); return; }
            try
            {
                if (what is "stop" or "restart") Native.ControlService(h, 1, out _);
                if (what == "restart") Thread.Sleep(1500);
                if (what is "start" or "restart") Native.StartService(h, 0, IntPtr.Zero);
            }
            finally { Native.CloseServiceHandle(h); }
        }
        finally { Native.CloseServiceHandle(scm); }
        _s.RefreshServices(); RefreshView();
    }

    // ---------- Startup apps ----------
    sealed class StartupItem { public string Name, Command, Publisher, ApprovedKey, ValueName; public RegistryKey Hive; public bool Enabled; public Image Icon; }
    List<StartupItem> _startup;
    DateTime _startupAt;

    List<StartupItem> LoadStartup()
    {
        var list = new List<StartupItem>();
        void FromRun(RegistryKey hive, string run, string approved)
        {
            try
            {
                using var k = hive.OpenSubKey(run);
                if (k == null) return;
                foreach (var v in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(v)) continue;
                    string cmd = k.GetValue(v)?.ToString() ?? "";
                    list.Add(MakeItem(hive, v, cmd, approved));
                }
            }
            catch { }
        }
        void FromFolder(string folder, RegistryKey hive)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (var f in Directory.GetFiles(folder))
                {
                    if (Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var it = MakeItem(hive, Path.GetFileName(f), f, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");
                    it.Name = Path.GetFileNameWithoutExtension(f);
                    list.Add(it);
                }
            }
            catch { }
        }
        const string ap = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        FromRun(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", ap + "Run");
        FromRun(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", ap + "Run");
        FromRun(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", ap + "Run32");
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Registry.CurrentUser);
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine);
        return list;
    }

    StartupItem MakeItem(RegistryKey hive, string valueName, string cmd, string approvedKey)
    {
        var it = new StartupItem { Name = valueName, Command = cmd, Hive = hive, ApprovedKey = approvedKey, ValueName = valueName, Enabled = true };
        string exe = ExeFromCommand(cmd);
        if (exe != null && File.Exists(exe))
        {
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrWhiteSpace(fvi.FileDescription)) it.Name = fvi.FileDescription.Trim();
                it.Publisher = fvi.CompanyName;
                using var ic = Icon.ExtractAssociatedIcon(exe); it.Icon = ic?.ToBitmap();
            }
            catch { }
        }
        try
        {
            using var k = hive.OpenSubKey(approvedKey);
            if (k?.GetValue(valueName) is byte[] b && b.Length > 0) it.Enabled = (b[0] & 1) == 0;
        }
        catch { }
        return it;
    }

    static string ExeFromCommand(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd ?? "").Trim();
        if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); return e > 1 ? cmd[1..e] : null; }
        int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (i > 0) return cmd[..(i + 4)];
        return cmd.Length > 0 && File.Exists(cmd) ? cmd : null;
    }

    List<Row> StartupRows(string q)
    {
        if (_startup == null || (DateTime.Now - _startupAt).TotalSeconds > 10) { _startup = LoadStartup(); _startupAt = DateTime.Now; }
        Func<StartupItem, object> key = _detailsSort switch { "pub" => s => s.Publisher ?? "", "status" => s => s.Enabled, _ => s => s.Name.ToLowerInvariant() };
        var list = _startup.Where(s => q.Length == 0 || s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (s.Publisher?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        return (_sortDesc ? list.OrderByDescending(key) : list.OrderBy(key)).Select(s => new Row
        {
            Key = "st:" + s.Hive.Name + s.ValueName, Tag = s, Icon = s.Icon ?? _defaultIcon,
            Cells = new[] { s.Name, s.Publisher ?? "", s.Enabled ? "Enabled" : "Disabled", "Not measured" }
        }).ToList();
    }

    void SetStartup(StartupItem s, bool enable)
    {
        if (s == null) return;
        try
        {
            using var k = s.Hive.CreateSubKey(s.ApprovedKey, true);
            var data = new byte[12];
            data[0] = enable ? (byte)2 : (byte)3;
            if (!enable) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            k.SetValue(s.ValueName, data, RegistryValueKind.Binary);
            s.Enabled = enable;
        }
        catch { Fail("Access denied. Changing this one needs " + AppTitle + " to run as administrator (Settings → Restart as administrator)."); }
        _startup = null; RefreshView();
    }

    // ---------- App history ----------
    List<Row> HistoryRows(string q)
    {
        var groups = _s.Procs.Values.Where(p => p.Session != 0 && Match(p, q)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (head: g.First(), cpu: g.Sum(x => x.CpuTimeTotal)))
            .Where(x => x.cpu > 0).OrderByDescending(x => x.cpu);
        return groups.Select(x => new Row
        {
            Key = "h:" + x.head.Name, Tag = x.head, Icon = IconFor(x.head),
            Cells = new[] { DisplayName(x.head), TimeSpan.FromTicks(x.cpu).ToString(@"h\:mm\:ss"), "0 MB", "0 MB", "0 MB" }
        }).ToList();
    }

    // ================= actions =================
    List<Proc> SelectedProcs()
    {
        var sel = _grid.Selected;
        return sel?.Tag switch { Proc p => new List<Proc> { p }, List<Proc> l => l, _ => new List<Proc>() };
    }

    void EndSelected(bool tree)
    {
        var procs = SelectedProcs();
        if (procs.Count == 0) return;
        var head = procs.FirstOrDefault(x => x.HasWindow);
        // apps: close politely first like Task Manager, then force
        var targets = new List<int>();
        foreach (var p in procs)
        {
            targets.Add(p.Pid);
            if (tree) targets.AddRange(Descendants(p.Pid));
        }
        bool failed = false;
        foreach (var pid in targets.Distinct()) if (!Native.Kill(pid)) failed = true;
        if (failed) Fail("Some processes couldn't be ended (access denied). Run as administrator to end system processes.");
        _grid.SelectedKey = null;
        Tick();
    }

    IEnumerable<int> Descendants(int pid)
    {
        foreach (var c in _s.Procs.Values.Where(x => x.ParentPid == pid && x.Pid != pid).ToList())
        {
            yield return c.Pid;
            foreach (var d in Descendants(c.Pid)) yield return d;
        }
    }

    void ToggleEfficiency()
    {
        var procs = SelectedProcs();
        if (procs.Count == 0) return;
        bool on = !procs.All(p => p.Efficiency == true);
        foreach (var p in procs) { if (Native.SetEfficiency(p.Pid, on)) p.Efficiency = on; }
        RefreshView();
    }

    void RunNewTask()
    {
        using var f = new Form
        {
            Text = "Create new task", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(420 * S), (int)(150 * S)), BackColor = Theme.Content, ForeColor = Theme.Text, Font = Theme.Ui, ShowInTaskbar = false
        };
        var lbl = new Label { Text = "Type the name of a program, folder, document, or Internet resource, and Windows will open it for you.", AutoSize = false, Bounds = new Rectangle((int)(14 * S), (int)(12 * S), (int)(392 * S), (int)(36 * S)) };
        var tb = new TextBox { Bounds = new Rectangle((int)(14 * S), (int)(56 * S), (int)(392 * S), (int)(24 * S)), BackColor = Theme.Search, ForeColor = Theme.Text };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Bounds = new Rectangle((int)(230 * S), (int)(104 * S), (int)(84 * S), (int)(30 * S)), FlatStyle = FlatStyle.System };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle((int)(322 * S), (int)(104 * S), (int)(84 * S), (int)(30 * S)), FlatStyle = FlatStyle.System };
        f.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.HandleCreated += (_, _) => { int d = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(f.Handle, 20, ref d, 4); };
        if (f.ShowDialog(this) == DialogResult.OK && tb.Text.Trim().Length > 0)
        {
            try { Process.Start(new ProcessStartInfo(tb.Text.Trim()) { UseShellExecute = true }); }
            catch (Exception ex) { Fail(ex.Message); }
        }
    }

    void ShowViewMenu()
    {
        var m = NewMenu();
        Add(m, "Refresh now", () => Tick());
        m.Items.Add(new ToolStripSeparator());
        foreach (var (label, ms) in new[] { ("Update speed: High", 500), ("Update speed: Normal", 1000), ("Update speed: Low", 4000), ("Update speed: Paused", 0) })
        {
            var it = Add(m, label, () => { _cfg.Interval = ms; ApplyInterval(); });
            it.Checked = _cfg.Interval == ms;
        }
        m.Items.Add(new ToolStripSeparator());
        Add(m, "Expand all", () => { foreach (var r in _grid.Rows.Where(r => r.Expandable)) _expanded.Add(r.Key); RefreshView(); });
        Add(m, "Collapse all", () => { _expanded.Clear(); RefreshView(); });
        var r0 = _cmdRects.Count > 0 ? _cmdRects[^1] : Rectangle.Empty;
        m.Show(this, new Point(r0.X, r0.Bottom));
    }

    void ShowContext(Row r, Point pt)
    {
        var m = NewMenu();
        var procs = SelectedProcs();
        if (procs.Count > 0)
        {
            var p = procs.FirstOrDefault(x => x.HasWindow) ?? procs[0];
            if (p.HasWindow) Add(m, "Switch to", () => SwitchTo(p.MainWindow));
            if (r.Expandable) Add(m, r.Expanded ? "Collapse" : "Expand", () => { if (!_expanded.Remove(r.Key)) _expanded.Add(r.Key); RefreshView(); });
            Add(m, "End task", () => EndSelected(false));
            if (_page == "Details") Add(m, "End process tree", () => EndSelected(true));
            var eff = Add(m, "Efficiency mode", ToggleEfficiency); eff.Checked = procs.All(x => x.Efficiency == true);
            if (_page == "Details")
            {
                var pr = new ToolStripMenuItem("Set priority");
                foreach (var (n, c) in new[] { ("Realtime", 0x100u), ("High", 0x80u), ("Above normal", 0x8000u), ("Normal", 0x20u), ("Below normal", 0x4000u), ("Low", 0x40u) })
                    pr.DropDownItems.Add(n, null, (_, _) => { if (!Native.SetPriority(p.Pid, c)) Fail("Access denied."); });
                m.Items.Add(pr);
                Add(m, p.Suspended ? "Resume process" : "Suspend process", () => { Native.SuspendResume(p.Pid, !p.Suspended); Tick(); });
            }
            m.Items.Add(new ToolStripSeparator());
            if (p.Path != null) Add(m, "Open file location", () => Process.Start("explorer.exe", $"/select,\"{p.Path}\""));
            Add(m, "Search online", () => Process.Start(new ProcessStartInfo("https://www.bing.com/search?q=" + Uri.EscapeDataString(p.Name + " " + (p.Description ?? ""))) { UseShellExecute = true }));
            if (p.Path != null) Add(m, "Properties", () => ShowProperties(p.Path));
            if (_page != "Details") Add(m, "Go to details", () => { ShowPage("Details"); _grid.SelectedKey = "p:" + p.Pid; RefreshView(); });
            if (_s.SvcByPid.ContainsKey(p.Pid) && _page != "Services") Add(m, "Go to services", () => ShowPage("Services"));
        }
        else if (r.Tag is ServiceRow sv)
        {
            Add(m, "Start", () => ServiceCtl(sv, "start")).Enabled = sv.State == 1;
            Add(m, "Stop", () => ServiceCtl(sv, "stop")).Enabled = sv.State == 4;
            Add(m, "Restart", () => ServiceCtl(sv, "restart")).Enabled = sv.State == 4;
            m.Items.Add(new ToolStripSeparator());
            Add(m, "Open Services", () => Process.Start(new ProcessStartInfo("services.msc") { UseShellExecute = true }));
            if (sv.Pid != 0) Add(m, "Go to details", () => { ShowPage("Details"); _grid.SelectedKey = "p:" + sv.Pid; RefreshView(); });
        }
        else if (r.Tag is StartupItem st)
        {
            Add(m, st.Enabled ? "Disable" : "Enable", () => SetStartup(st, !st.Enabled));
            string exe = ExeFromCommand(st.Command);
            if (exe != null) Add(m, "Open file location", () => Process.Start("explorer.exe", $"/select,\"{exe}\""));
        }
        if (m.Items.Count > 0) m.Show(_grid, pt);
    }

    ContextMenuStrip NewMenu()
    {
        var m = new ContextMenuStrip { ShowImageMargin = false, Font = Theme.Ui };
        m.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
        m.BackColor = Theme.Dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
        m.ForeColor = Theme.Text;
        m.ShowCheckMargin = true;
        return m;
    }
    static ToolStripMenuItem Add(ContextMenuStrip m, string text, Action a)
    {
        var it = new ToolStripMenuItem(text) { ForeColor = Theme.Text };
        it.Click += (_, _) => a();
        m.Items.Add(it);
        return it;
    }

    sealed class MenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Theme.Dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(230, 230, 230);
        public override Color MenuItemBorder => MenuItemSelected;
        public override Color ToolStripDropDownBackground => Theme.Dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
        public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
        public override Color MenuBorder => Theme.Dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(210, 210, 210);
        public override Color SeparatorDark => MenuBorder;
        public override Color SeparatorLight => MenuBorder;
        public override Color CheckBackground => MenuItemSelected;
        public override Color CheckSelectedBackground => MenuItemSelected;
        public override Color CheckPressedBackground => MenuItemSelected;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO i);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHELLEXECUTEINFO
    {
        public int cbSize; public uint fMask; public IntPtr hwnd; public string lpVerb, lpFile, lpParameters, lpDirectory; public int nShow;
        public IntPtr hInstApp, lpIDList; public string lpClass; public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess;
    }
    void ShowProperties(string path)
    {
        var i = new SHELLEXECUTEINFO { cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0x0C, hwnd = Handle, lpVerb = "properties", lpFile = path, nShow = 5 };
        ShellExecuteEx(ref i);
    }

    static void SwitchTo(IntPtr h)
    {
        if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
        Native.SetForegroundWindow(h);
    }

    void Fail(string msg) => MessageBox.Show(this, msg, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    // ================= settings page =================
    void BuildSettings()
    {
        _settingsPanel.Controls.Clear();
        _settingsPanel.BackColor = Theme.Content;
        int y = (int)(16 * S);
        Label H(string t) { var l = new Label { Text = t, Font = Theme.UiBold, ForeColor = Theme.Text, AutoSize = true, Location = new Point((int)(24 * S), y) }; _settingsPanel.Controls.Add(l); y += (int)(30 * S); return l; }
        void Radio(string t, bool chk, Action a)
        {
            var r = new RadioButton { Text = t, Checked = chk, ForeColor = Theme.Text, AutoSize = true, Location = new Point((int)(32 * S), y), Font = Theme.Ui };
            r.CheckedChanged += (_, _) => { if (r.Checked) a(); };
            _settingsPanel.Controls.Add(r); y += (int)(28 * S);
        }
        void Check(string t, bool chk, Action<bool> a)
        {
            var c = new CheckBox { Text = t, Checked = chk, ForeColor = Theme.Text, AutoSize = true, Location = new Point((int)(32 * S), y), Font = Theme.Ui };
            c.CheckedChanged += (_, _) => a(c.Checked);
            _settingsPanel.Controls.Add(c); y += (int)(30 * S);
        }
        H("App theme");
        Radio("Use system setting", _cfg.ThemeMode == "system", () => SetTheme("system"));
        Radio("Light", _cfg.ThemeMode == "light", () => SetTheme("light"));
        Radio("Dark", _cfg.ThemeMode == "dark", () => SetTheme("dark"));
        y += (int)(12 * S);
        H("Real time update speed");
        Radio("High (twice a second)", _cfg.Interval == 500, () => { _cfg.Interval = 500; ApplyInterval(); });
        Radio("Normal (once a second)", _cfg.Interval == 1000, () => { _cfg.Interval = 1000; ApplyInterval(); });
        Radio("Low (every 4 seconds)", _cfg.Interval == 4000, () => { _cfg.Interval = 4000; ApplyInterval(); });
        Radio("Paused", _cfg.Interval == 0, () => { _cfg.Interval = 0; ApplyInterval(); });
        y += (int)(12 * S);
        H("Window management");
        Check("Always on top", _cfg.OnTop, v => { _cfg.OnTop = v; TopMost = v; });
        Check("Look like Windows Task Manager (title and icon)", _cfg.LookLikeTaskManager, v =>
        {
            _cfg.LookLikeTaskManager = v; _cfg.Save();
            AppTitle = v ? "Task Manager" : "LiteTask"; Text = AppTitle;
            Icon = v ? LoadTaskmgrIcon() : LoadOwnIcon();
            Invalidate();
        });
        y += (int)(12 * S);
        H("Other options");
        bool admin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        var b = new Button { Text = admin ? "Running as administrator" : "Restart as administrator", Enabled = !admin, AutoSize = true, Location = new Point((int)(32 * S), y), FlatStyle = FlatStyle.System };
        b.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" }); _cfg.Save(); Environment.Exit(0); } catch { }
        };
        _settingsPanel.Controls.Add(b);
        y += (int)(44 * S);
        var note = new Label { Text = "LiteTask " + Application.ProductVersion.Split('+')[0] + ": no Direct3D, GPU numbers come straight from the NVIDIA driver, and nothing is measured while the window is minimized. Free and open source (MIT).", ForeColor = Theme.SubText, AutoSize = false, Size = new Size((int)(560 * S), (int)(40 * S)), Location = new Point((int)(24 * S), y), Font = Theme.Small };
        _settingsPanel.Controls.Add(note);
    }

    void SetTheme(string mode)
    {
        _cfg.ThemeMode = mode; Theme.Mode = mode; Theme.Load();
        BackColor = Theme.Window; _search.BackColor = Theme.Search; _search.ForeColor = Theme.Text;
        int dark = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        BuildSettings(); Invalidate(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F) || keyData == (Keys.Control | Keys.E)) { _search.Focus(); return true; }
        if (keyData == Keys.Escape && _search.Focused) { _search.Clear(); _grid.Focus(); return true; }
        if (keyData == Keys.F5) { Tick(); return true; }
        if (keyData == (Keys.Control | Keys.Tab)) { int i = Array.IndexOf(_pages, _page); ShowPage(_pages[(i + 1) % _pages.Length]); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cfg.Maximized = WindowState == FormWindowState.Maximized;
        if (WindowState == FormWindowState.Normal && GetWindowRect(Handle, out var wr))
        { _cfg.X = wr.l; _cfg.Y = wr.t; _cfg.W = wr.r - wr.l; _cfg.H = wr.b - wr.t; }
        _cfg.Save();
        base.OnFormClosing(e);
    }

    protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); Invalidate(); }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (WindowState != FormWindowState.Minimized && _s != null && _timer.Enabled == false && _cfg.Interval > 0) ApplyInterval();
    }
}
