namespace LiteTask;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "LiteTask.SingleInstance", out bool first);
        if (!first)
        {
            // already open: bring it forward, like Task Manager does
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("LiteTask"))
                if (p.Id != Environment.ProcessId && p.MainWindowHandle != IntPtr.Zero)
                {
                    if (Native.IsIconic(p.MainWindowHandle)) Native.ShowWindow(p.MainWindowHandle, 9);
                    Native.SetForegroundWindow(p.MainWindowHandle);
                }
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var form = new MainForm();
        // --place x,y,w,h[,max]  : open exactly where another window was
        int i = Array.IndexOf(args, "--place");
        if (i >= 0 && i + 1 < args.Length)
        {
            var v = args[i + 1].Split(',');
            if (v.Length >= 4 && int.TryParse(v[0], out int x) && int.TryParse(v[1], out int y) && int.TryParse(v[2], out int w) && int.TryParse(v[3], out int h))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.PlaceRect = new Rectangle(x, y, w, h);   // physical pixels
                form.PlaceMax = v.Length > 4 && v[4] == "max";
            }
        }
        Application.Run(form);
    }
}
