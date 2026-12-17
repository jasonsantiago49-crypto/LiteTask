using System.Drawing.Drawing2D;

namespace LiteTask;

/// <summary>Performance page: resource list with sparklines on the left, big graph and stats on the right.</summary>
internal sealed class PerfView : Control
{
    readonly Sampler _s;
    int _sel;
    readonly DateTime _boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
    float S => DeviceDpi / 96f;
    int ListW => (int)(240 * S);
    // items shrink to fit the window (like Task Manager); only below the minimum does the list scroll
    int ItemH
    {
        get
        {
            int n = Math.Max(1, _last?.Count ?? 8);
            int fit = (Height - (int)(8 * S)) / n;
            return Math.Clamp(fit, (int)(44 * S), (int)(70 * S));
        }
    }
    int _hover = -1;

    public PerfView(Sampler s)
    {
        _s = s;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    sealed class Res
    {
        public string Title, Sub, Big, Model; public Color Line;
        public History H, H2; public double Max = 100, Max2;
        public string GraphLabel, GraphLabel2; public bool Dual; public bool Rate;
        public List<(string, string)> Left = new(), Right = new();
        public string Key; public int Level; public bool Expandable;
    }
    bool _netExpanded;
    string _selKey = "cpu";

    List<Res> Build()
    {
        var s = _s; var list = new List<Res>();
        var cpu = new Res
        {
            Key = "cpu", Title = "CPU", Sub = $"{s.CpuTotal:0}%  {s.CpuMhz / 1000:0.00} GHz", Model = s.CpuName, Line = Theme.CpuLine, H = s.CpuHist,
            GraphLabel = "% Utilization over 60 seconds"
        };
        cpu.Left.Add(("Utilization", $"{s.CpuTotal:0}%")); cpu.Left.Add(("Speed", $"{s.CpuMhz / 1000:0.00} GHz"));
        cpu.Left.Add(("Processes", s.ProcCount.ToString())); cpu.Left.Add(("Threads", s.ThreadCount.ToString("N0")));
        cpu.Left.Add(("Handles", s.HandleCount.ToString("N0"))); cpu.Left.Add(("Up time", Fmt.Uptime(DateTime.Now - _boot)));
        cpu.Right.Add(("Base speed:", $"{s.CpuBaseMhz / 1000:0.00} GHz")); cpu.Right.Add(("Sockets:", s.Sockets.ToString()));
        cpu.Right.Add(("Cores:", s.Cores.ToString())); cpu.Right.Add(("Logical processors:", s.Logical.ToString()));
        list.Add(cpu);

        double memPct = s.MemTotal > 0 ? 100.0 * s.MemUsed / s.MemTotal : 0;
        var mem = new Res
        {
            Key = "mem", Title = "Memory", Sub = $"{s.MemUsed / 1073741824.0:0.0}/{s.MemTotal / 1073741824.0:0.0} GB ({memPct:0}%)", Model = Fmt.Gb(s.InstalledMem > 0 ? s.InstalledMem : s.MemTotal),
            Line = Theme.MemLine, H = s.MemHist, GraphLabel = "Memory usage"
        };
        mem.Left.Add(("In use", Fmt.Gb(s.MemUsed))); mem.Left.Add(("Available", Fmt.Gb(s.MemAvail)));
        mem.Left.Add(("Committed", $"{s.CommitUsed / 1073741824.0:0.0}/{s.CommitLimit / 1073741824.0:0.0} GB")); mem.Left.Add(("Cached", Fmt.Gb(s.Cached)));
        mem.Left.Add(("Paged pool", Fmt.Bytes(s.PagedPool))); mem.Left.Add(("Non-paged pool", Fmt.Bytes(s.NonPagedPool)));
        if (s.InstalledMem > s.MemTotal) mem.Right.Add(("Hardware reserved:", Fmt.Bytes(s.InstalledMem - s.MemTotal)));
        list.Add(mem);

        foreach (var d in s.Disks)
        {
            var r = new Res
            {
                Key = "disk:" + d.Instance, Title = d.Label, Sub = $"{d.Active:0}%", Model = "", Line = Theme.DiskLine, H = d.Hist, GraphLabel = "Active time",
            };
            r.Left.Add(("Active time", $"{d.Active:0}%")); r.Left.Add(("Average response time", $"{d.RespMs:0.0} ms"));
            r.Left.Add(("Read speed", Fmt.DiskRate(d.ReadBps))); r.Left.Add(("Write speed", Fmt.DiskRate(d.WriteBps)));
            r.H2 = d.HistRead; r.Dual = true; r.GraphLabel2 = "Disk transfer rate"; r.Rate = true;
            list.Add(r);
        }
        if (s.Nets.Count > 0)
        {
            // one combined entry for all adapters; expand it to see each one
            var primary = s.Nets.FirstOrDefault(n => n.Type == "Wi-Fi") ?? s.Nets.FirstOrDefault(n => n.Type == "Ethernet") ?? s.Nets[0];
            var all = new Res
            {
                Key = "net", Expandable = s.Nets.Count > 1,
                Title = primary.Type, Sub = $"S: {Fmt.Bits(s.NetSendBps)} R: {Fmt.Bits(s.NetRecvBps)}", Model = s.Nets.Count > 1 ? $"All adapters ({s.Nets.Count})" : primary.Desc,
                Line = Theme.NetLine, H = s.NetRecvHist, H2 = s.NetSendHist, GraphLabel = "Throughput (all adapters)", Rate = true
            };
            all.Left.Add(("Send", Fmt.Bits(s.NetSendBps))); all.Left.Add(("Receive", Fmt.Bits(s.NetRecvBps)));
            foreach (var n in s.Nets) all.Right.Add((n.Name + ":", $"S {Fmt.Bits(n.SendBps)}  R {Fmt.Bits(n.RecvBps)}"));
            if (primary.Ipv4 != null) all.Right.Add(("IPv4 address:", primary.Ipv4));
            list.Add(all);
            if (_netExpanded && s.Nets.Count > 1)
                foreach (var n in s.Nets)
                {
                    var r = new Res
                    {
                        Key = "net:" + n.Id, Level = 1,
                        Title = n.Name, Sub = $"S: {Fmt.Bits(n.SendBps)} R: {Fmt.Bits(n.RecvBps)}", Model = n.Desc, Line = Theme.NetLine,
                        H = n.HistRecv, H2 = n.HistSend, GraphLabel = "Throughput", Rate = true
                    };
                    r.Left.Add(("Send", Fmt.Bits(n.SendBps))); r.Left.Add(("Receive", Fmt.Bits(n.RecvBps)));
                    r.Right.Add(("Adapter name:", n.Name)); r.Right.Add(("Connection type:", n.Type));
                    if (n.LinkBps > 0) r.Right.Add(("Link speed:", Fmt.Bits(n.LinkBps)));
                    if (n.Ipv4 != null) r.Right.Add(("IPv4 address:", n.Ipv4));
                    if (n.Ipv6 != null) r.Right.Add(("IPv6 address:", n.Ipv6));
                    list.Add(r);
                }
        }
        foreach (var gi in s.Gpus)
        {
            var r = new Res
            {
                Key = "gpu" + gi.Index,
                Title = $"GPU {gi.Index}", Sub = $"{gi.Name.Replace("NVIDIA ", "")}\n{gi.Util:0}%  ({gi.Temp} °C)", Model = gi.Name, Line = Theme.GpuLine,
                H = gi.Hist, GraphLabel = "Utilization", H2 = gi.MemHist, GraphLabel2 = "Dedicated GPU memory usage", Dual = true
            };
            r.Left.Add(("Utilization", $"{gi.Util:0}%")); r.Left.Add(("Dedicated GPU memory", $"{gi.MemUsed / 1073741824.0:0.0}/{gi.MemTotal / 1073741824.0:0.0} GB"));
            r.Left.Add(("GPU temperature", $"{gi.Temp} °C")); r.Left.Add(("Video encode", $"{gi.Enc}%")); r.Left.Add(("Video decode", $"{gi.Dec}%"));
            r.Right.Add(("Driver version:", Nvml.Driver));
            list.Add(r);
        }
        return ApplyOrder(list);
    }

    // ---------- user order (drag and drop), saved in settings ----------
    public List<string> Order = new();
    public event Action OrderChanged;

    // a group = one top-level item plus its children (e.g. Wi-Fi + its adapters)
    static List<List<Res>> Groups(List<Res> list)
    {
        var groups = new List<List<Res>>();
        foreach (var r in list) { if (r.Level == 0 || groups.Count == 0) groups.Add(new List<Res> { r }); else groups[^1].Add(r); }
        return groups;
    }

    List<Res> ApplyOrder(List<Res> list)
    {
        if (Order.Count == 0) return list;
        var groups = Groups(list);
        int Rank(List<Res> g) { int i = Order.IndexOf(g[0].Key); return i < 0 ? 10000 + groups.IndexOf(g) : i; }
        return groups.OrderBy(Rank).SelectMany(g => g).ToList();
    }

    void MoveGroup(string key, int toGroupIndex)
    {
        var groups = Groups(_last);
        var keys = groups.Select(g => g[0].Key).ToList();
        int from = keys.IndexOf(key);
        if (from < 0) return;
        keys.RemoveAt(from);
        if (toGroupIndex > from) toGroupIndex--;
        keys.Insert(Math.Clamp(toGroupIndex, 0, keys.Count), key);
        Order = keys;
        OrderChanged?.Invoke();
    }

    int _downIdx = -1, _downY, _dropGroup = -1;
    bool _dragging;

    // group index to insert before, from a y position in the list
    int DropGroupAt(int y)
    {
        var groups = Groups(_last);
        int row = 0, ih = ItemH;
        for (int gi = 0; gi < groups.Count; gi++)
        {
            int top = row * ih - _listScroll, h = groups[gi].Count * ih;
            if (y < top + h / 2) return gi;
            row += groups[gi].Count;
        }
        return groups.Count;
    }

    int DropLineY()
    {
        var groups = Groups(_last); int row = 0;
        for (int gi = 0; gi < _dropGroup && gi < groups.Count; gi++) row += groups[gi].Count;
        return row * ItemH + (int)(4 * S) - _listScroll - (int)(2 * S);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Content);
        var res = Build();
        _last = res;
        _sel = Math.Max(0, res.FindIndex(r => r.Key == _selKey));
        _listScroll = Math.Clamp(_listScroll, 0, Math.Max(0, res.Count * ItemH + (int)(8 * S) - Height));
        int ih = ItemH, lw = ListW;
        // ---- left list
        for (int i = 0; i < res.Count; i++)
        {
            var r = res[i]; int y = i * ih + (int)(4 * S) - _listScroll;
            if (y + ih < 0 || y > Height) continue;
            int indent = r.Level * (int)(18 * S);
            var box = new Rectangle((int)(6 * S) + indent, y, lw - (int)(12 * S) - indent, ih - (int)(4 * S));
            if (i == _sel || i == _hover)
                using (var b = new SolidBrush(Color.FromArgb(i == _sel ? (Theme.Dark ? 45 : 50) : 22, Theme.Dark ? Color.White : Color.Black))) FillRound(g, b, box, (int)(4 * S));
            if (r.Expandable)
                TextRenderer.DrawText(g, _netExpanded ? "" : "", Theme.IconsTiny, new Rectangle(box.Right - (int)(22 * S), y, (int)(18 * S), ih - (int)(4 * S)), Theme.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            int pad = Math.Max((int)(4 * S), (ih - (int)(4 * S)) / 7);
            var spark = new Rectangle(box.X + (int)(8 * S), y + pad, (int)(Math.Min(70, ih * 1.2 / S) * S), Math.Max(10, box.Height - 2 * pad));
            DrawGraph(g, spark, r.H, r.Rate ? Math.Max(1, Math.Max(r.H.Max(), r.H2?.Max() ?? 0)) : 100, r.Line, false, r.Rate ? r.H2 : null);
            int tx = spark.Right + (int)(12 * S), tw = box.Right - tx - (int)(20 * S);
            bool compact = ih < 62 * S;
            string sub = compact ? r.Sub.Replace('\n', ' ') : r.Sub;
            int lineH = Theme.Ui.Height;
            int ty = y + Math.Max(0, (box.Height - lineH - (compact ? Theme.Small.Height : Theme.Small.Height * 2)) / 2);
            TextRenderer.DrawText(g, r.Title, Theme.Ui, new Rectangle(tx, ty, tw, lineH), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, sub, Theme.Small, new Rectangle(tx, ty + lineH, tw, compact ? Theme.Small.Height : Theme.Small.Height * 2 + 2), Theme.SubText, (compact ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak) | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        if (_dragging && _dropGroup >= 0)
        {
            int ly = DropLineY();
            using var ab = new SolidBrush(Theme.Accent);
            g.FillRectangle(ab, (int)(8 * S), ly - (int)(1 * S), lw - (int)(16 * S), Math.Max(2, (int)(3 * S)));
        }
        using (var lp = new Pen(Theme.Line)) g.DrawLine(lp, lw, 0, lw, Height);

        // ---- right panel
        var sel = res[_sel];
        int x0 = lw + (int)(24 * S), x1 = Width - (int)(24 * S), w = x1 - x0;
        if (w < 100) return;
        int yy = (int)(12 * S);
        TextRenderer.DrawText(g, sel.Title, Theme.BigLight, new Point(x0 - (int)(4 * S), yy), Theme.Text);
        TextRenderer.DrawText(g, sel.Model ?? "", Theme.HeaderPct, new Rectangle(x0, yy, w, (int)(40 * S)), Theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        yy += (int)(50 * S);
        var lay = MeasureStats(sel, x0, x1);
        int statsH = lay.Height + (int)(12 * S);
        int graphsH = Height - yy - statsH - (int)(10 * S);
        if (graphsH < 80 * S) graphsH = (int)(80 * S);
        int gh1 = sel.Dual ? (int)(graphsH * 0.62) - (int)(24 * S) : graphsH - (int)(44 * S);
        double max1 = sel.Rate ? NiceMax(Math.Max(sel.H.Max(), sel.Dual ? 0 : sel.H2?.Max() ?? 0)) : 100;
        if (sel.Rate && sel.Dual) max1 = 100; // disk: first graph is active time %
        TextRenderer.DrawText(g, sel.GraphLabel, Theme.Small, new Point(x0, yy), Theme.SubText);
        TextRenderer.DrawText(g, sel.Rate && !sel.Dual ? Fmt.Bits(max1) : "100%", Theme.Small, new Rectangle(x0, yy, w, (int)(16 * S)), Theme.SubText, TextFormatFlags.Right);
        yy += (int)(18 * S);
        var big = new Rectangle(x0, yy, w, Math.Max(20, gh1));
        DrawGraph(g, big, sel.H, max1, sel.Line, true, sel.Rate && !sel.Dual ? sel.H2 : null);
        yy = big.Bottom + (int)(2 * S);
        TextRenderer.DrawText(g, "60 seconds", Theme.Small, new Point(x0, yy), Theme.SubText);
        TextRenderer.DrawText(g, "0", Theme.Small, new Rectangle(x0, yy, w, (int)(16 * S)), Theme.SubText, TextFormatFlags.Right);
        yy += (int)(20 * S);
        if (sel.Dual && sel.H2 != null)
        {
            double max2 = sel.Rate ? NiceMax(Math.Max(sel.H2.Max(), 1)) : 100;
            // disk: show read (H2) + write overlay from the matching disk
            History overlay = null;
            if (sel.Rate) { var d = _s.Disks.FirstOrDefault(x => x.Label == sel.Title); if (d != null) { overlay = d.HistWrite; max2 = NiceMax(Math.Max(1, Math.Max(d.HistRead.Max(), d.HistWrite.Max()))); } }
            TextRenderer.DrawText(g, sel.GraphLabel2, Theme.Small, new Point(x0, yy), Theme.SubText);
            TextRenderer.DrawText(g, sel.Rate ? Fmt.DiskRate(max2) : "100%", Theme.Small, new Rectangle(x0, yy, w, (int)(16 * S)), Theme.SubText, TextFormatFlags.Right);
            yy += (int)(18 * S);
            var g2 = new Rectangle(x0, yy, w, Math.Max(20, graphsH - gh1 - (int)(64 * S)));
            DrawGraph(g, g2, sel.H2, max2, sel.Line, true, overlay);
            yy = g2.Bottom + (int)(12 * S);
        }

        // ---- stats: big numbers in two columns sized to their text, so long values never overlap
        int sx = x0, sy = yy;
        var colWs = lay.ColWs;
        int rowH = Theme.Small.Height + Theme.Big.Height + (int)(4 * S);
        for (int i = 0; i < sel.Left.Count; i++)
        {
            int cx = sx + (i % 2 == 0 ? 0 : colWs[0]), cy = sy + (i / 2) * rowH;
            TextRenderer.DrawText(g, sel.Left[i].Item1, Theme.Small, new Point(cx, cy), Theme.SubText);
            TextRenderer.DrawText(g, sel.Left[i].Item2, Theme.Big, new Point(cx - (int)(2 * S), cy + Theme.Small.Height), Theme.Text, TextFormatFlags.NoPrefix);
        }
        int leftEnd = lay.LeftEnd;

        // ---- top 5 box: beside the details when there's room, under them when there isn't
        var top = lay.Top;
        int topW = lay.TopW, topX = lay.TopX;
        if (top != null)
        {
            int ry = sy + lay.TopY, lh = Theme.Small.Height + (int)(5 * S);
            var box = new Rectangle(topX, ry, topW, lh * 6 + (int)(10 * S));
            using (var bb = new SolidBrush(Theme.Dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(240, 240, 240))) FillRound(g, bb, box, (int)(4 * S));
            TextRenderer.DrawText(g, top.Value.title, Theme.Small, new Point(box.X + (int)(8 * S), ry + (int)(4 * S)), Theme.SubText);
            double maxV = top.Value.rows.Count > 0 ? Math.Max(1e-9, top.Value.rows.Max(t => t.v)) : 1;
            for (int i = 0; i < top.Value.rows.Count; i++)
            {
                var t = top.Value.rows[i];
                int y = ry + (int)(4 * S) + lh * (i + 1);
                int barW = (int)((box.Width - (int)(16 * S)) * Math.Clamp(t.v / maxV, 0, 1));
                using (var hb = new SolidBrush(Color.FromArgb(Theme.Dark ? 55 : 45, sel.Line))) g.FillRectangle(hb, box.X + (int)(8 * S), y, barW, lh - (int)(2 * S));
                TextRenderer.DrawText(g, t.text, Theme.Small, new Rectangle(box.X + (int)(10 * S), y, box.Width - (int)(90 * S), lh), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, t.val, Theme.Small, new Rectangle(box.Right - (int)(84 * S), y, (int)(76 * S), lh), Theme.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            if (top.Value.rows.Count == 0)
                TextRenderer.DrawText(g, top.Value.empty, Theme.Small, new Rectangle(box.X + (int)(10 * S), ry + lh + (int)(4 * S), box.Width - (int)(20 * S), lh * 4), Theme.SubText, TextFormatFlags.WordBreak);
        }

        // ---- details between the two
        int rx = leftEnd + (int)(8 * S), rEnd = (top != null && !lay.Stacked ? topX : x1) - (int)(12 * S);
        int labW = 0; foreach (var r in sel.Right) labW = Math.Max(labW, TextRenderer.MeasureText(r.Item1, Theme.Small).Width);
        labW += (int)(8 * S);
        if (rEnd - rx > 80 * S)
            for (int i = 0; i < sel.Right.Count; i++)
            {
                int cy = sy + i * (Theme.Small.Height + (int)(6 * S));
                TextRenderer.DrawText(g, sel.Right[i].Item1, Theme.Small, new Rectangle(rx, cy, Math.Min(labW, rEnd - rx), Theme.Small.Height + 2), Theme.SubText, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (rEnd - rx - labW > 30 * S)
                    TextRenderer.DrawText(g, sel.Right[i].Item2, Theme.Small, new Rectangle(rx + labW, cy, rEnd - rx - labW, Theme.Small.Height + 2), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
    }

    sealed class StatsLayout
    {
        public int[] ColWs = new int[2]; public int LeftEnd, TopX, TopY, TopW, Height; public bool Stacked;
        public (string title, string empty, List<(string text, string val, double v)> rows)? Top;
    }

    StatsLayout MeasureStats(Res sel, int x0, int x1)
    {
        var L = new StatsLayout();
        for (int i = 0; i < sel.Left.Count; i++)
        {
            int tw = Math.Max(TextRenderer.MeasureText(sel.Left[i].Item2, Theme.Big).Width, TextRenderer.MeasureText(sel.Left[i].Item1, Theme.Small).Width);
            L.ColWs[i % 2] = Math.Max(L.ColWs[i % 2], Math.Max((int)(90 * S), tw + (int)(18 * S)));
        }
        L.LeftEnd = x0 + L.ColWs[0] + L.ColWs[1] + (int)(12 * S);
        int rowH = Theme.Small.Height + Theme.Big.Height + (int)(4 * S);
        int leftH = ((sel.Left.Count + 1) / 2) * rowH;
        int needLab = 0, needVal = 0;
        foreach (var r in sel.Right) { needLab = Math.Max(needLab, TextRenderer.MeasureText(r.Item1, Theme.Small).Width); needVal = Math.Max(needVal, TextRenderer.MeasureText(r.Item2, Theme.Small).Width); }
        int detailsW = sel.Right.Count == 0 ? 0 : needLab + needVal + (int)(36 * S);
        int detailsH = sel.Right.Count * (Theme.Small.Height + (int)(6 * S));
        L.Top = TopFor(sel.Key);
        int topH = L.Top == null ? 0 : (Theme.Small.Height + (int)(5 * S)) * 6 + (int)(10 * S);
        int avail = x1 - L.LeftEnd;
        int minTop = (int)(170 * S);
        if (L.Top == null) { L.Height = Math.Max(leftH, detailsH); return L; }
        if (avail - detailsW >= minTop || sel.Right.Count == 0)
        {
            L.TopW = (int)Math.Clamp(avail - detailsW, minTop, 270 * S);
            L.TopX = x1 - L.TopW; L.TopY = 0;
            L.Height = Math.Max(leftH, Math.Max(detailsH, topH));
        }
        else
        {
            L.Stacked = true;
            L.TopX = L.LeftEnd + (int)(8 * S); L.TopW = x1 - L.TopX; L.TopY = detailsH + (int)(6 * S);
            L.Height = Math.Max(leftH, L.TopY + topH);
        }
        return L;
    }

    // top 5 processes for the selected resource, grouped by program like the Processes page
    (string title, string empty, List<(string text, string val, double v)> rows)? TopFor(string key)
    {
        if (key == null) return null;
        var groups = _s.Procs.Values.Where(p => p.Pid != 4 || key != "mem").GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        string Label(IGrouping<string, Proc> g) { var head = g.FirstOrDefault(p => p.HasWindow) ?? g.First(); var n = head.Description ?? head.Name; return g.Count() > 1 ? $"{n} ({g.Count()})" : n; }
        List<(string, string, double)> Pick(Func<IGrouping<string, Proc>, double> f, Func<double, string> fmt) =>
            groups.Select(g => (g, v: f(g))).Where(x => x.v > 0).OrderByDescending(x => x.v).Take(5).Select(x => (Label(x.g), fmt(x.v), x.v)).ToList();
        if (key == "cpu") return ("Top 5 by CPU", "Nothing is using the CPU right now.", Pick(g => g.Sum(p => p.Cpu), v => $"{v:0.0}%"));
        if (key == "mem") return ("Top 5 by memory", "", Pick(g => g.Sum(p => p.PrivateWs), v => Fmt.Bytes(v)));
        if (key.StartsWith("disk")) return ("Top 5 by disk (all disks)", "No disk activity right now.", Pick(g => g.Sum(p => p.DiskBps), v => Fmt.DiskRate(v)));
        if (key.StartsWith("gpu") && int.TryParse(key[3..], out int gi) && _s.GpuByPidPerCard != null && gi < _s.GpuByPidPerCard.Length)
        {
            var per = _s.GpuByPidPerCard[gi];
            return ($"Top 5 on GPU {gi}", "Nothing is using this card right now.", Pick(g => g.Max(p => per.GetValueOrDefault(p.Pid)), v => $"{v:0}%"));
        }
        if (key.StartsWith("net")) return ("Top 5 by network", "Per-app network use isn't measured yet (it needs a kernel trace). Totals above are real.", new());
        return null;
    }

    static double NiceMax(double v)
    {
        if (v <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 2, 5, 10 }) if (v <= m * p) return m * p;
        return 10 * p;
    }

    void DrawGraph(Graphics g, Rectangle r, History h, double max, Color line, bool grid, History second)
    {
        using (var bg = new SolidBrush(Theme.Dark ? Color.FromArgb(18, 18, 18) : Color.White)) g.FillRectangle(bg, r);
        var light = Color.FromArgb(Theme.Dark ? 60 : 40, line);
        if (grid)
        {
            using var gp = new Pen(Theme.Dark ? Color.FromArgb(45, line) : Color.FromArgb(35, line));
            for (int i = 1; i < 10; i++) { int y = r.Y + r.Height * i / 10; g.DrawLine(gp, r.X, y, r.Right, y); }
            for (int i = 1; i < 20; i++) { int x = r.X + r.Width * i / 20; g.DrawLine(gp, x, r.Y, x, r.Bottom); }
        }
        if (max <= 0) max = 1;
        var pts = new PointF[History.N + 2];
        for (int i = 0; i < History.N; i++)
        {
            float x = r.X + (float)r.Width * i / (History.N - 1);
            float y = r.Bottom - (float)(Math.Clamp(h[i] / max, 0, 1) * (r.Height - 1)) - 1;
            pts[i] = new PointF(x, y);
        }
        pts[History.N] = new PointF(r.Right, r.Bottom); pts[History.N + 1] = new PointF(r.X, r.Bottom);
        // crisp, non-antialiased lines like Task Manager's graphs (and far cheaper to draw)
        g.SmoothingMode = SmoothingMode.None;
        using (var fb = new SolidBrush(light)) g.FillPolygon(fb, pts);
        using (var lp = new Pen(line, 1f * S)) g.DrawLines(lp, pts.Take(History.N).ToArray());
        if (second != null)
        {
            var p2 = new PointF[History.N];
            for (int i = 0; i < History.N; i++)
                p2[i] = new PointF(r.X + (float)r.Width * i / (History.N - 1), r.Bottom - (float)(Math.Clamp(second[i] / max, 0, 1) * (r.Height - 1)) - 1);
            using var dp = new Pen(line, 1f * S) { DashStyle = DashStyle.Dash };
            g.DrawLines(dp, p2);
        }
        g.SmoothingMode = SmoothingMode.None;
        using (var bp = new Pen(line)) g.DrawRectangle(bp, r.X, r.Y, r.Width - 1, r.Height - 1);
    }

    static void FillRound(Graphics g, Brush b, Rectangle r, int rad)
    {
        using var p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(b, p); g.SmoothingMode = SmoothingMode.None;
    }

    int _listScroll, _count;
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (e.X >= ListW) return;
        _count = Build().Count;
        _listScroll = Math.Clamp(_listScroll - e.Delta / 120 * ItemH, 0, Math.Max(0, _count * ItemH + (int)(8 * S) - Height));
        Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.X >= ListW || _last == null || e.Button != MouseButtons.Left) return;
        int i = (e.Y + _listScroll) / ItemH;
        if (i < 0 || i >= _last.Count) return;
        _downIdx = i; _downY = e.Y; _dragging = false;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_downIdx < 0 || _last == null) return;
        var r = _last[Math.Min(_downIdx, _last.Count - 1)];
        if (_dragging)
        {
            // dragging a child moves its whole group
            var groups = Groups(_last);
            var g = groups.First(gr => gr.Contains(r));
            MoveGroup(g[0].Key, _dropGroup);
        }
        else
        {
            // the chevron (or clicking the already-selected network entry) opens/closes the adapter list
            if (r.Expandable && (e.X > ListW - 30 * S || r.Key == _selKey)) _netExpanded = !_netExpanded;
            _selKey = r.Key;
        }
        _downIdx = -1; _dragging = false; _dropGroup = -1; Cursor = Cursors.Default;
        Invalidate();
    }
    List<Res> _last;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_downIdx >= 0 && e.Button == MouseButtons.Left && _last != null)
        {
            if (!_dragging && Math.Abs(e.Y - _downY) > 6 * S) { _dragging = true; Cursor = Cursors.SizeNS; }
            if (_dragging)
            {
                // auto-scroll near the edges
                if (e.Y < 10 * S) _listScroll = Math.Max(0, _listScroll - ItemH / 3);
                else if (e.Y > Height - 10 * S) _listScroll = Math.Min(Math.Max(0, _last.Count * ItemH + (int)(8 * S) - Height), _listScroll + ItemH / 3);
                _dropGroup = DropGroupAt(e.Y);
                Invalidate(); return;
            }
        }
        int h = e.X < ListW ? (e.Y + _listScroll) / ItemH : -1;
        if (h != _hover) { _hover = h; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }
}
