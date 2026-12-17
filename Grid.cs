namespace LiteTask;

internal sealed class Col
{
    public string Key, Title, Top;     // Top = big header line (e.g. "12%")
    public int Width;                  // logical px (96 dpi); first column flexes
    public bool Right;
    public string Tip;
}

internal sealed class Row
{
    public string Key;
    public object Tag;
    public int Level;
    public bool Group;          // "Apps (5)" section line
    public bool Expandable, Expanded;
    public Image Icon;
    public string[] Cells;
    public double[] Heat;       // 0..1 per column, or null
    public string Glyph;        // status glyph (efficiency leaf etc.)
}

/// <summary>Owner-drawn list that looks like the Windows 11 Task Manager grid. GDI only, paints visible rows only.</summary>
internal sealed class Grid : Control
{
    static Font ChevFont => Theme.IconsTiny;
    static Font ArrowFont => Theme.IconsArrow;
    public List<Col> Columns = new();
    List<Row> _rows = new();
    public IReadOnlyList<Row> Rows => _rows;
    public int SortCol = -1; public bool SortDesc = true;
    public bool TwoLineHeader = true;
    public string SelectedKey;
    int _scroll;           // in px
    int _hoverRow = -1;
    int _resizeCol = -1, _resizeStartX, _resizeStartW;
    bool _dragThumb; int _dragStartY, _dragStartScroll;
    float S => DeviceDpi / 96f;
    int RowH => (int)(28 * S);
    int HeadH => (int)((TwoLineHeader ? 58 : 34) * S);
    int ScrollW => (int)(10 * S);

    public event Action<Row> ExpandToggled;
    public event Action<Row, Point> ContextRequested;
    public event Action<int> SortRequested;
    public event Action<Row> RowActivated;
    public event Action DeletePressed;
    public event Action SelectionChanged;

    public Grid()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
    }

    public Row Selected => _rows.FirstOrDefault(r => r.Key == SelectedKey);

    public void SetRows(List<Row> rows)
    {
        _rows = rows;
        ClampScroll();
        Invalidate();
    }

    int ContentH => _rows.Count * RowH;
    int ViewH => Math.Max(0, Height - HeadH);
    void ClampScroll() => _scroll = Math.Clamp(_scroll, 0, Math.Max(0, ContentH - ViewH));

    int[] ColWidths()
    {
        int w = Width - ScrollW;
        var ws = new int[Columns.Count];
        int fixedW = 0;
        for (int i = 1; i < Columns.Count; i++) { ws[i] = (int)(Columns[i].Width * S); fixedW += ws[i]; }
        if (Columns.Count == 0) return ws;
        int nameMin = (int)(Math.Min(Columns[0].Width, 170) * S);
        if (fixedW + nameMin > w && fixedW > 0)
        {
            // squeeze the number columns (never below 60%) before the name column gives up space
            double f = Math.Max(0.6, (double)(w - nameMin) / fixedW);
            fixedW = 0;
            for (int i = 1; i < ws.Length; i++) { ws[i] = (int)(ws[i] * f); fixedW += ws[i]; }
        }
        ws[0] = Math.Max(nameMin, w - fixedW);
        return ws;
    }

    public long PaintTicks;
    protected override void OnPaint(PaintEventArgs e)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { PaintInner(e); } finally { PaintTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; }
    }
    void PaintInner(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Content);
        var ws = ColWidths();
        int rh = RowH, hh = HeadH;
        // ---- rows
        int first = _scroll / rh;
        int last = Math.Min(_rows.Count - 1, (_scroll + ViewH) / rh + 1);
        g.SetClip(new Rectangle(0, hh, Width, ViewH));
        var fmtL = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var fmtR = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int pad = (int)(8 * S);
        for (int i = first; i <= last; i++)
        {
            var r = _rows[i];
            int y = hh + i * rh - _scroll;
            bool sel = r.Key == SelectedKey;
            int x = 0;
            for (int c = 0; c < Columns.Count && c < r.Cells.Length; c++)
            {
                var cell = new Rectangle(x, y, ws[c], rh);
                if (!r.Group && r.Heat != null && c < r.Heat.Length)
                {
                    var hc = Theme.Heat(r.Heat[c]);
                    if (!hc.IsEmpty) using (var hb = new SolidBrush(hc)) g.FillRectangle(hb, cell);
                }
                x += ws[c];
            }
            if (sel || i == _hoverRow)
            {
                using var sb = new SolidBrush(Color.FromArgb(sel ? (Theme.Dark ? 60 : 70) : (Theme.Dark ? 25 : 35), Theme.Dark ? Color.White : Color.Black));
                g.FillRectangle(sb, 0, y, Width - ScrollW, rh);
            }
            x = 0;
            for (int c = 0; c < Columns.Count && c < r.Cells.Length; c++)
            {
                var col = Columns[c];
                string txt = r.Cells[c] ?? "";
                if (c == 0)
                {
                    int ix = pad + r.Level * (int)(22 * S);
                    if (r.Group)
                    {
                        TextRenderer.DrawText(g, txt, Theme.UiBold, new Rectangle(ix, y, ws[0] - ix, rh), Theme.Accent, fmtL);
                    }
                    else
                    {
                        if (r.Expandable)
                        {
                            string chev = r.Expanded ? "" : "";
                            TextRenderer.DrawText(g, chev, ChevFont,new Rectangle(ix, y, (int)(14 * S), rh), Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                        }
                        ix += (int)(18 * S);
                        if (r.Icon != null)
                        {
                            int isz = (int)(16 * S);
                            g.DrawImage(r.Icon, ix, y + (rh - isz) / 2, isz, isz);
                        }
                        ix += (int)(24 * S);
                        TextRenderer.DrawText(g, txt, Theme.Ui, new Rectangle(ix, y, ws[0] - ix - pad, rh), Theme.Text, fmtL);
                    }
                }
                else if (!r.Group)
                {
                    var rect = new Rectangle(x + pad, y, ws[c] - 2 * pad, rh);
                    if (col.Key == "status" && r.Glyph != null)
                    {
                        TextRenderer.DrawText(g, r.Glyph, Theme.Icons, new Rectangle(x + pad, y, (int)(16 * S), rh), Color.FromArgb(108, 203, 95), TextFormatFlags.VerticalCenter);
                        rect = new Rectangle(x + pad + (int)(20 * S), y, ws[c] - 2 * pad - (int)(20 * S), rh);
                    }
                    TextRenderer.DrawText(g, txt, Theme.Ui, rect, Theme.Text, col.Right ? fmtR : fmtL);
                }
                x += ws[c];
            }
        }
        g.ResetClip();

        // ---- header
        using (var hb = new SolidBrush(Theme.Header)) g.FillRectangle(hb, 0, 0, Width, hh);
        int hx = 0;
        using (var lp = new Pen(Theme.Line))
        {
            for (int c = 0; c < Columns.Count; c++)
            {
                var col = Columns[c];
                var rect = new Rectangle(hx + pad, 0, ws[c] - 2 * pad, hh - (int)(4 * S));
                if (TwoLineHeader)
                {
                    if (!string.IsNullOrEmpty(col.Top))
                        TextRenderer.DrawText(g, col.Top, Theme.HeaderPct, new Rectangle(rect.X, (int)(6 * S), rect.Width, (int)(26 * S)), Theme.Text, (col.Right ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.Bottom | TextFormatFlags.SingleLine);
                    TextRenderer.DrawText(g, col.Title, Theme.Ui, new Rectangle(rect.X, (int)(32 * S), rect.Width, (int)(20 * S)), Theme.SubText, (col.Right ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, col.Title, Theme.Ui, new Rectangle(rect.X, 0, rect.Width, hh), Theme.SubText, (col.Right ? TextFormatFlags.Right : TextFormatFlags.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                if (c == SortCol)
                {
                    string arrow = SortDesc ? "" : "";
                    TextRenderer.DrawText(g, arrow, ArrowFont,new Rectangle(hx, 0, ws[c], (int)(12 * S)), Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
                }
                hx += ws[c];
                if (c < Columns.Count - 1) g.DrawLine(lp, hx - 1, (int)(8 * S), hx - 1, hh - (int)(8 * S));
            }
            g.DrawLine(lp, 0, hh - 1, Width, hh - 1);
        }

        // ---- scrollbar (thin, like WinUI)
        if (ContentH > ViewH && ViewH > 0)
        {
            var t = ThumbRect();
            using var tb = new SolidBrush(Color.FromArgb(Theme.Dark ? 120 : 110, Theme.Dark ? Color.White : Color.Black));
            g.FillRectangle(tb, t);
        }
    }

    Rectangle ThumbRect()
    {
        int track = ViewH;
        int th = Math.Max((int)(30 * S), (int)((long)track * ViewH / Math.Max(1, ContentH)));
        int maxScroll = Math.Max(1, ContentH - ViewH);
        int ty = HeadH + (int)((long)(track - th) * _scroll / maxScroll);
        return new Rectangle(Width - ScrollW + (int)(3 * S), ty, (int)(4 * S), th);
    }

    int RowAt(int y) { if (y < HeadH) return -1; int i = (y - HeadH + _scroll) / RowH; return i < _rows.Count ? i : -1; }
    int ColAt(int x, out int colX) { var ws = ColWidths(); int cx = 0; for (int c = 0; c < ws.Length; c++) { if (x < cx + ws[c]) { colX = cx; return c; } cx += ws[c]; } colX = 0; return -1; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.X >= Width - ScrollW && e.Y > HeadH && ContentH > ViewH)
        {
            var t = ThumbRect();
            if (t.Contains(e.X - 0, e.Y) || (e.Y >= t.Y && e.Y <= t.Bottom)) { _dragThumb = true; _dragStartY = e.Y; _dragStartScroll = _scroll; }
            else { _scroll += e.Y < t.Y ? -ViewH : ViewH; ClampScroll(); Invalidate(); }
            return;
        }
        if (e.Y < HeadH)
        {
            // resize?
            var ws = ColWidths(); int cx = 0;
            for (int c = 0; c < ws.Length; c++)
            {
                cx += ws[c];
                if (c > 0 && Math.Abs(e.X - (cx - ws[c])) < 5 * S) { _resizeCol = c; _resizeStartX = e.X; _resizeStartW = Columns[c].Width; return; }
            }
            if (e.Button == MouseButtons.Left) { int col = ColAt(e.X, out _); if (col >= 0) SortRequested?.Invoke(col); }
            return;
        }
        int i = RowAt(e.Y);
        if (i < 0) return;
        var r = _rows[i];
        if (r.Group) { return; }
        if (SelectedKey != r.Key) { SelectedKey = r.Key; SelectionChanged?.Invoke(); }
        int chevX = (int)(8 * S) + r.Level * (int)(22 * S);
        if (e.Button == MouseButtons.Left && r.Expandable && e.X >= chevX - 4 && e.X <= chevX + 20 * S) ExpandToggled?.Invoke(r);
        Invalidate();
        if (e.Button == MouseButtons.Right) ContextRequested?.Invoke(r, e.Location);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        int i = RowAt(e.Y);
        if (i < 0) return;
        var r = _rows[i];
        if (r.Expandable) ExpandToggled?.Invoke(r); else RowActivated?.Invoke(r);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragThumb)
        {
            int track = ViewH; var t = ThumbRect();
            int dy = e.Y - _dragStartY;
            _scroll = _dragStartScroll + (int)((long)dy * Math.Max(1, ContentH - ViewH) / Math.Max(1, track - t.Height));
            ClampScroll(); Invalidate(); return;
        }
        if (_resizeCol > 0)
        {
            Columns[_resizeCol].Width = Math.Max(40, _resizeStartW - (int)((e.X - _resizeStartX) / S));
            Invalidate(); return;
        }
        if (e.Y < HeadH)
        {
            var ws = ColWidths(); int cx = 0; bool edge = false;
            for (int c = 0; c < ws.Length; c++) { if (c > 0 && Math.Abs(e.X - cx) < 5 * S) edge = true; cx += ws[c]; }
            Cursor = edge ? Cursors.SizeWE : Cursors.Default;
        }
        else Cursor = Cursors.Default;
        int h = RowAt(e.Y);
        if (h != _hoverRow) { _hoverRow = h; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { _dragThumb = false; _resizeCol = -1; }
    protected override void OnMouseLeave(EventArgs e) { if (_hoverRow != -1) { _hoverRow = -1; Invalidate(); } }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        _scroll -= e.Delta / 120 * RowH * 3;
        ClampScroll(); Invalidate();
    }

    protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or Keys.Left or Keys.Right || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int i = _rows.FindIndex(r => r.Key == SelectedKey);
        int ni = i;
        switch (e.KeyCode)
        {
            case Keys.Down: ni = Next(i, 1); break;
            case Keys.Up: ni = Next(i, -1); break;
            case Keys.PageDown: ni = Math.Min(_rows.Count - 1, i + ViewH / RowH); break;
            case Keys.PageUp: ni = Math.Max(0, i - ViewH / RowH); break;
            case Keys.Home: ni = 0; break;
            case Keys.End: ni = _rows.Count - 1; break;
            case Keys.Right: if (i >= 0 && _rows[i].Expandable && !_rows[i].Expanded) ExpandToggled?.Invoke(_rows[i]); return;
            case Keys.Left: if (i >= 0 && _rows[i].Expandable && _rows[i].Expanded) ExpandToggled?.Invoke(_rows[i]); return;
            case Keys.Delete: DeletePressed?.Invoke(); return;
            case Keys.Enter: if (i >= 0) RowActivated?.Invoke(_rows[i]); return;
            case Keys.Apps: if (i >= 0) ContextRequested?.Invoke(_rows[i], new Point(40, HeadH + (i * RowH) - _scroll + RowH)); return;
            default: return;
        }
        if (ni >= 0 && ni < _rows.Count && !_rows[ni].Group)
        {
            SelectedKey = _rows[ni].Key; SelectionChanged?.Invoke();
            int y = ni * RowH;
            if (y < _scroll) _scroll = y; else if (y + RowH > _scroll + ViewH) _scroll = y + RowH - ViewH;
            ClampScroll(); Invalidate();
        }
        e.Handled = true;
    }

    int Next(int i, int d)
    {
        int j = i;
        do { j += d; } while (j >= 0 && j < _rows.Count && _rows[j].Group);
        return Math.Clamp(j, 0, _rows.Count - 1);
    }
}
