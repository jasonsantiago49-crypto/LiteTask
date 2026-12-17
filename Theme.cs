using Microsoft.Win32;

namespace LiteTask;

internal static class Theme
{
    public static bool Dark = true;
    public static Color Window, Content, Nav, Text, SubText, Line, Hover, Selected, SelectedText, Accent, Header, HeatLow, HeatHigh, Button, ButtonHover, Search;
    // fonts are built in pixels for the window's own monitor scale (call SetScale on DPI change)
    public static Font Ui, UiBold, Title, Big, BigLight, Small, HeaderPct, Icons, IconsBig, IconsTiny, IconsArrow;
    static string _iconFamily;
    static float _scale = -1;

    public static void SetScale(float s)
    {
        if (Math.Abs(s - _scale) < 0.01f) return;
        _scale = s;
        if (_iconFamily == null)
        {
            using var fams = new System.Drawing.Text.InstalledFontCollection();
            _iconFamily = fams.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        }
        Font F(string fam, float pt) => new(fam, pt * 96f / 72f * s, GraphicsUnit.Pixel);
        Ui = F("Segoe UI", 9f); UiBold = F("Segoe UI Semibold", 9f); Title = F("Segoe UI Semibold", 14f);
        Big = F("Segoe UI", 18f); BigLight = F("Segoe UI Light", 22f); Small = F("Segoe UI", 8f); HeaderPct = F("Segoe UI", 11f);
        Icons = F(_iconFamily, 10f); IconsBig = F(_iconFamily, 12f); IconsTiny = F(_iconFamily, 7f); IconsArrow = F(_iconFamily, 6.5f);
    }
    static Theme() { SetScale(1f); }

    public static string Mode = "system"; // system | light | dark

    public static void Load()
    {
        bool dark = Mode switch
        {
            "dark" => true,
            "light" => false,
            _ => SystemDark()
        };
        Dark = dark;
        Accent = SystemAccent();
        if (dark)
        {
            Window = Color.FromArgb(32, 32, 32);
            Nav = Color.FromArgb(32, 32, 32);
            Content = Color.FromArgb(25, 25, 25);
            Text = Color.FromArgb(255, 255, 255);
            SubText = Color.FromArgb(200, 200, 200);
            Line = Color.FromArgb(55, 55, 55);
            Hover = Color.FromArgb(45, 45, 45);
            Selected = Color.FromArgb(52, 52, 52);
            SelectedText = Text;
            Header = Color.FromArgb(25, 25, 25);
            HeatLow = Color.FromArgb(60, 52, 30);
            HeatHigh = Color.FromArgb(140, 85, 20);
            Button = Color.FromArgb(32, 32, 32);
            ButtonHover = Color.FromArgb(50, 50, 50);
            Search = Color.FromArgb(45, 45, 45);
        }
        else
        {
            Window = Color.FromArgb(243, 243, 243);
            Nav = Color.FromArgb(243, 243, 243);
            Content = Color.FromArgb(249, 249, 249);
            Text = Color.FromArgb(0, 0, 0);
            SubText = Color.FromArgb(90, 90, 90);
            Line = Color.FromArgb(229, 229, 229);
            Hover = Color.FromArgb(234, 234, 234);
            Selected = Color.FromArgb(225, 225, 225);
            SelectedText = Text;
            Header = Color.FromArgb(249, 249, 249);
            HeatLow = Color.FromArgb(255, 244, 196);
            HeatHigh = Color.FromArgb(255, 167, 64);
            Button = Color.FromArgb(243, 243, 243);
            ButtonHover = Color.FromArgb(230, 230, 230);
            Search = Color.FromArgb(255, 255, 255);
        }
    }

    static bool SystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return true; }
    }

    static Color SystemAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
            {
                var c = Color.FromArgb(255, abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                return Dark ? Lighten(c, 0.35) : c;
            }
        }
        catch { }
        return Dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);
    }

    public static Color Lighten(Color c, double t) =>
        Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * t), (int)(c.G + (255 - c.G) * t), (int)(c.B + (255 - c.B) * t));

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Task Manager style heat: blank at 0, warm yellow when busy, orange when very busy.</summary>
    public static Color Heat(double frac)
    {
        if (frac <= 0.001) return Color.Empty;
        return Mix(HeatLow, HeatHigh, Math.Pow(Math.Clamp(frac, 0, 1), 0.7));
    }

    // graph colours (same families Task Manager uses)
    public static readonly Color CpuLine = Color.FromArgb(17, 125, 187);
    public static readonly Color MemLine = Color.FromArgb(139, 18, 174);
    public static readonly Color DiskLine = Color.FromArgb(77, 166, 12);
    public static readonly Color NetLine = Color.FromArgb(167, 79, 1);
    public static readonly Color GpuLine = Color.FromArgb(17, 125, 187);
}

internal static class Fmt
{
    public static string Bytes(double b)
    {
        if (b < 1024) return $"{b:0} B";
        if (b < 1024 * 1024) return $"{b / 1024:0.0} KB";
        if (b < 1024.0 * 1024 * 1024) return $"{b / 1024 / 1024:0.0} MB";
        if (b < 1024.0 * 1024 * 1024 * 1024) return $"{b / 1024 / 1024 / 1024:0.0} GB";
        return $"{b / 1024 / 1024 / 1024 / 1024:0.0} TB";
    }
    public static string Mem(long b) => $"{b / 1024.0 / 1024.0:0.0} MB";
    public static string Gb(double b) => $"{b / 1024 / 1024 / 1024:0.0} GB";
    public static string Rate(double bps) => bps < 1 ? "0 MB/s" : $"{bps / 1024 / 1024:0.0} MB/s";
    public static string DiskRate(double bps)
    {
        if (bps < 1024 * 1024) return $"{bps / 1024:0} KB/s";
        return $"{bps / 1024 / 1024:0.0} MB/s";
    }
    public static string Bits(double bps)
    {
        if (bps < 1000) return $"{bps:0} bps";
        if (bps < 1_000_000) return $"{bps / 1000:0} Kbps";
        if (bps < 1_000_000_000) return $"{bps / 1_000_000:0.0} Mbps";
        return $"{bps / 1_000_000_000:0.0} Gbps";
    }
    public static string Pct(double v) => $"{v:0.0}%";
    public static string Uptime(TimeSpan t) => $"{(int)t.TotalDays}:{t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}";
}
