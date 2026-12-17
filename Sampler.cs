using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace LiteTask;

internal enum Category { App = 0, Background = 1, Windows = 2 }

internal sealed class Proc
{
    public int Pid, ParentPid, Threads;
    public long CreateTime, CpuTime, PrivateWs, WorkingSet, Commit, IoBytes;
    public uint Handles, Session;
    public string Name;
    public double Cpu, DiskBps, Gpu;
    public long CpuTimeTotal;            // for App history
    public bool Suspended, HasWindow;
    public bool? Efficiency;
    public IntPtr MainWindow;
    public string WindowTitle;
    // cached once per process
    public string Path, Description, User, Arch;
    public bool InfoLoaded;
    public Category Cat;
    public bool Seen;
}

internal sealed class DiskInfo
{
    public string Instance, Label;
    public double Active, ReadBps, WriteBps, RespMs;
    public readonly History Hist = new();
    public readonly History HistRead = new(), HistWrite = new();
}

internal sealed class NetInfo
{
    public string Id, Name, Desc, Type, Ipv4, Ipv6;
    public long LastSent, LastRecv, LinkBps;
    public double SendBps, RecvBps;
    public readonly History HistSend = new(), HistRecv = new();
}

internal sealed class GpuInfo
{
    public int Index; public string Name;
    public double Util; public ulong MemUsed, MemTotal; public uint Temp, Enc, Dec;
    public readonly History Hist = new(), MemHist = new();
}

internal sealed class History
{
    public const int N = 60;
    public readonly double[] V = new double[N];
    public int Head; // index of oldest
    public void Push(double v) { V[Head] = v; Head = (Head + 1) % N; }
    public double this[int i] => V[(Head + i) % N]; // 0 = oldest
    public double Max() { double m = 0; foreach (var v in V) if (v > m) m = v; return m; }
}

internal sealed class ServiceRow
{
    public string Name, Display, Group, Status, Description;
    public int Pid;
    public uint State;
}

internal sealed class Sampler
{
    public readonly Dictionary<int, Proc> Procs = new();
    public double CpuTotal, GpuTotal, DiskTotal;
    public double NetTotalBps;
    public long MemUsed, MemTotal, MemAvail, CommitUsed, CommitLimit, Cached, PagedPool, NonPagedPool, InstalledMem;
    public int ProcCount, ThreadCount; public long HandleCount;
    public double CpuMhz, CpuBaseMhz;
    public int Cores, Sockets, Logical;
    public string CpuName = "CPU";
    public readonly List<GpuInfo> Gpus = new();
    public Dictionary<int, double>[] GpuByPidPerCard;
    public readonly History CpuHist = new(), MemHist = new();
    public double NetSendBps, NetRecvBps;
    public readonly History NetSendHist = new(), NetRecvHist = new();
    public readonly List<DiskInfo> Disks = new();
    public readonly List<NetInfo> Nets = new();
    public readonly Dictionary<int, string> SvcByPid = new();
    public List<ServiceRow> Services = new();
    public DateTime AppHistorySince = DateTime.Now;

    readonly Stopwatch _sw = Stopwatch.StartNew();
    long _lastTicks;
    long _sIdle, _sKernel, _sUser;
    IntPtr _buf = IntPtr.Zero; int _bufLen = 0;
    readonly Dictionary<int, double> _gpuByPid = new();
    IntPtr _pdhQuery, _cIdle, _cRead, _cWrite, _cResp;
    readonly Dictionary<IntPtr, string> _winTitle = new();
    readonly Dictionary<int, IntPtr> _winByPid = new();
    static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
    int _tick;

    public Sampler()
    {
        Logical = Environment.ProcessorCount;
        Cores = Native.CountProcessorRelation(0);
        Sockets = Native.CountProcessorRelation(3);
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            CpuName = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "CPU";
            CpuBaseMhz = Convert.ToDouble(k?.GetValue("~MHz") ?? 0);
        }
        catch { }
        if (Native.GetPhysicallyInstalledSystemMemory(out ulong kb)) InstalledMem = (long)kb * 1024;
        Nvml.Init();
        for (int i = 0; i < Nvml.Count; i++) Gpus.Add(new GpuInfo { Index = i, Name = Nvml.Names[i] });
        InitPdh();
        Native.GetSystemTimes(out _sIdle, out _sKernel, out _sUser);
        _lastTicks = _sw.ElapsedTicks;
    }

    void InitPdh()
    {
        if (Native.PdhOpenQuery(null, IntPtr.Zero, out _pdhQuery) != 0) { _pdhQuery = IntPtr.Zero; return; }
        Native.PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(*)\% Idle Time", IntPtr.Zero, out _cIdle);
        Native.PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(*)\Disk Read Bytes/sec", IntPtr.Zero, out _cRead);
        Native.PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(*)\Disk Write Bytes/sec", IntPtr.Zero, out _cWrite);
        Native.PdhAddEnglishCounter(_pdhQuery, @"\PhysicalDisk(*)\Avg. Disk sec/Transfer", IntPtr.Zero, out _cResp);
        Native.PdhCollectQueryData(_pdhQuery);
    }

    /// <param name="needProcs">processes page or anything using per-process numbers is visible</param>
    /// <param name="needGpuProcs">GPU column visible</param>
    public void Sample(bool needProcs, bool needGpuProcs)
    {
        _tick++;
        long now = _sw.ElapsedTicks;
        double elapsed100ns = (now - _lastTicks) * (10_000_000.0 / Stopwatch.Frequency);
        if (elapsed100ns <= 0) elapsed100ns = 1;
        _lastTicks = now;

        // ---- CPU total
        Native.GetSystemTimes(out long idle, out long kernel, out long user);
        long dIdle = idle - _sIdle, dTotal = (kernel - _sKernel) + (user - _sUser);
        _sIdle = idle; _sKernel = kernel; _sUser = user;
        CpuTotal = dTotal > 0 ? Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100) : 0;
        CpuHist.Push(CpuTotal);

        // ---- memory
        var ms = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref ms);
        MemTotal = (long)ms.ullTotalPhys; MemAvail = (long)ms.ullAvailPhys; MemUsed = MemTotal - MemAvail;
        MemHist.Push(MemTotal > 0 ? 100.0 * MemUsed / MemTotal : 0);
        if (Native.GetPerformanceInfo(out var pi, Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>()))
        {
            long pg = (long)pi.PageSize;
            CommitUsed = (long)pi.CommitTotal * pg; CommitLimit = (long)pi.CommitLimit * pg;
            Cached = (long)pi.SystemCache * pg; PagedPool = (long)pi.KernelPaged * pg; NonPagedPool = (long)pi.KernelNonpaged * pg;
            HandleCount = pi.HandleCount; ProcCount = (int)pi.ProcessCount; ThreadCount = (int)pi.ThreadCount;
        }

        // ---- CPU clock (cheap)
        if (_tick % 2 == 1) ReadCpuSpeed();

        // ---- GPU
        double gmax = 0;
        foreach (var gi in Gpus)
        {
            Nvml.Read(gi.Index, out uint gu, out ulong gUsed, out ulong gTot, out uint gt, out uint enc, out uint dec);
            gi.Util = gu; gi.MemUsed = gUsed; gi.MemTotal = gTot; gi.Temp = gt; gi.Enc = enc; gi.Dec = dec;
            gi.Hist.Push(gu); gi.MemHist.Push(gTot > 0 ? 100.0 * gUsed / gTot : 0);
            gmax = Math.Max(gmax, gu);
        }
        GpuTotal = gmax; // like Task Manager: the busiest card

        long a = Stopwatch.GetTimestamp();
        ReadDisks();
        long b2 = Stopwatch.GetTimestamp();
        ReadNet(elapsed100ns / 10_000_000.0);
        long c = Stopwatch.GetTimestamp();
        if (needProcs) ReadProcesses(elapsed100ns, needGpuProcs);
        long d = Stopwatch.GetTimestamp();
        _pDisk += b2 - a; _pNet += c - b2; _pProc += d - c;
    }
    long _pDisk, _pNet, _pProc;
    internal long PNt, PWin, PGpu, PSvc, PInfo;
    public string Prof(double f) => $"disk {_pDisk * f:0.00} net {_pNet * f:0.00} procs {_pProc * f:0.00} (parse {PNt * f:0.00} info {PInfo * f:0.00} win {PWin * f:0.00} gpu {PGpu * f:0.00} svc {PSvc * f:0.00})";
    public void ProfReset() { _pDisk = _pNet = _pProc = PNt = PWin = PGpu = PSvc = PInfo = 0; }

    void ReadCpuSpeed()
    {
        int n = Logical; int sz = Marshal.SizeOf<Native.PROCESSOR_POWER_INFORMATION>();
        IntPtr b = Marshal.AllocHGlobal(sz * n);
        try
        {
            if (Native.CallNtPowerInformation(11, IntPtr.Zero, 0, b, sz * n) == 0)
            {
                double sum = 0; uint max = 0;
                for (int i = 0; i < n; i++)
                {
                    var p = Marshal.PtrToStructure<Native.PROCESSOR_POWER_INFORMATION>(b + i * sz);
                    sum += p.CurrentMhz; if (p.MaxMhz > max) max = p.MaxMhz;
                }
                CpuMhz = sum / n; if (CpuBaseMhz <= 0) CpuBaseMhz = max;
            }
        }
        finally { Marshal.FreeHGlobal(b); }
    }

    unsafe void ReadDisks()
    {
        if (_pdhQuery == IntPtr.Zero) return;
        if (Native.PdhCollectQueryData(_pdhQuery) != 0) return;
        var idle = PdhArray(_cIdle); var rd = PdhArray(_cRead); var wr = PdhArray(_cWrite); var rs = PdhArray(_cResp);
        double maxActive = 0;
        foreach (var kv in idle)
        {
            if (kv.Key == "_Total") continue;
            var d = Disks.FirstOrDefault(x => x.Instance == kv.Key);
            if (d == null)
            {
                var parts = kv.Key.Split(' ', 2);
                d = new DiskInfo { Instance = kv.Key, Label = $"Disk {parts[0]}" + (parts.Length > 1 ? $" ({parts[1]})" : "") };
                Disks.Add(d);
                Disks.Sort((a, b) => string.CompareOrdinal(a.Instance, b.Instance));
            }
            d.Active = Math.Clamp(100 - kv.Value, 0, 100);
            d.ReadBps = rd.GetValueOrDefault(kv.Key); d.WriteBps = wr.GetValueOrDefault(kv.Key);
            d.RespMs = rs.GetValueOrDefault(kv.Key) * 1000;
            d.Hist.Push(d.Active); d.HistRead.Push(d.ReadBps); d.HistWrite.Push(d.WriteBps);
            maxActive = Math.Max(maxActive, d.Active);
        }
        DiskTotal = maxActive;
    }

    unsafe Dictionary<string, double> PdhArray(IntPtr counter)
    {
        var res = new Dictionary<string, double>();
        if (counter == IntPtr.Zero) return res;
        int size = 0;
        Native.PdhGetFormattedCounterArray(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out int count, IntPtr.Zero);
        if (size <= 0) return res;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (Native.PdhGetFormattedCounterArray(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out count, buf) != 0) return res;
            // PDH_FMT_COUNTERVALUE_ITEM_W { LPWSTR szName; PDH_FMT_COUNTERVALUE { DWORD CStatus; double value } } = 8 + 16 = 24 bytes
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buf + i * 24;
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                double v = *(double*)(item + 16);
                if (name != null) res[name] = v;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return res;
    }

    NetworkInterface[] _nics;
    void ReadNet(double seconds)
    {
        // the adapter list is expensive to build; refresh it every 30 samples only
        if (_nics == null || _tick % 30 == 1)
        {
            try
            {
                _nics = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    .ToArray();
            }
            catch { return; }
            Nets.RemoveAll(n => !_nics.Any(x => x.Id == n.Id)); // adapters that went away
        }
        double total = 0, send = 0, recv = 0;
        foreach (var nic in _nics)
        {
            var n = Nets.FirstOrDefault(x => x.Id == nic.Id);
            IPv4InterfaceStatistics st;
            try { st = nic.GetIPv4Statistics(); } catch { continue; }
            if (n == null)
            {
                n = new NetInfo
                {
                    Id = nic.Id, Name = nic.Name, Desc = nic.Description,
                    Type = nic.NetworkInterfaceType switch
                    {
                        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
                        _ => nic.Name // VPNs and virtual adapters keep their own name (e.g. Tailscale)
                    },
                    LastSent = st.BytesSent, LastRecv = st.BytesReceived, LinkBps = nic.Speed
                };
                try
                {
                    foreach (var a in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) n.Ipv4 ??= a.Address.ToString();
                        else if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) n.Ipv6 ??= a.Address.ToString();
                    }
                }
                catch { }
                Nets.Add(n);
                continue;
            }
            n.SendBps = Math.Max(0, (st.BytesSent - n.LastSent) * 8 / seconds);
            n.RecvBps = Math.Max(0, (st.BytesReceived - n.LastRecv) * 8 / seconds);
            n.LastSent = st.BytesSent; n.LastRecv = st.BytesReceived;
            n.HistSend.Push(n.SendBps); n.HistRecv.Push(n.RecvBps);
            total += n.SendBps + n.RecvBps; send += n.SendBps; recv += n.RecvBps;
        }
        NetTotalBps = total; NetSendBps = send; NetRecvBps = recv;
        NetSendHist.Push(send); NetRecvHist.Push(recv);
    }

    // ---------------- processes ----------------
    unsafe void ReadProcesses(double elapsed100ns, bool gpu)
    {
        int ret;
        if (_buf == IntPtr.Zero) { _bufLen = 1 << 20; _buf = Marshal.AllocHGlobal(_bufLen); }
        while (true)
        {
            int st = Native.NtQuerySystemInformation(5, _buf, _bufLen, out ret);
            if (st == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(_buf); _bufLen = Math.Max(ret + 65536, _bufLen * 2); _buf = Marshal.AllocHGlobal(_bufLen); continue; }
            if (st < 0) return;
            break;
        }
        long q0 = Stopwatch.GetTimestamp();
        if (GpuByPidPerCard == null || GpuByPidPerCard.Length != Gpus.Count)
            GpuByPidPerCard = Gpus.Select(_ => new Dictionary<int, double>()).ToArray();
        if (gpu) Nvml.ReadProcesses(_gpuByPid, GpuByPidPerCard); else _gpuByPid.Clear();
        long q1 = Stopwatch.GetTimestamp();
        ScanWindows();
        long q2 = Stopwatch.GetTimestamp();
        PGpu += q1 - q0; PWin += q2 - q1;

        foreach (var p in Procs.Values) p.Seen = false;
        byte* b = (byte*)_buf;
        int offset = 0;
        double cpuDiv = elapsed100ns * Logical;
        double secs = elapsed100ns / 10_000_000.0;
        while (true)
        {
            byte* e = b + offset;
            uint next = *(uint*)e;
            int threads = *(int*)(e + 4);
            long privWs = *(long*)(e + 8);
            long create = *(long*)(e + 32);
            long cpu = *(long*)(e + 40) + *(long*)(e + 48);
            ushort nameLen = *(ushort*)(e + 56);
            IntPtr nameBuf = *(IntPtr*)(e + 64);
            int pid = (int)*(long*)(e + 80);
            int ppid = (int)*(long*)(e + 88);
            uint handles = *(uint*)(e + 96);
            uint session = *(uint*)(e + 100);
            long ws = *(long*)(e + 144);
            long commit = *(long*)(e + 184);
            long io = *(long*)(e + 232) + *(long*)(e + 240);

            if (pid != 0)
            {
                if (!Procs.TryGetValue(pid, out var p) || p.CreateTime != create)
                {
                    string name = nameLen > 0 ? new string((char*)nameBuf, 0, nameLen / 2) : (pid == 4 ? "System" : "?");
                    p = new Proc { Pid = pid, CreateTime = create, Name = name, CpuTime = cpu, IoBytes = io, Session = session, ParentPid = ppid };
                    Procs[pid] = p;
                }
                else
                {
                    long dc = cpu - p.CpuTime;
                    p.Cpu = dc > 0 ? Math.Min(100, 100.0 * dc / cpuDiv) : 0;
                    p.CpuTimeTotal += Math.Max(0, dc);
                    long di = io - p.IoBytes;
                    p.DiskBps = di > 0 ? di / secs : 0;
                    p.CpuTime = cpu; p.IoBytes = io;
                }
                p.Seen = true;
                p.Threads = threads; p.PrivateWs = privWs; p.WorkingSet = ws; p.Commit = commit; p.Handles = handles;
                p.Gpu = _gpuByPid.GetValueOrDefault(pid);
                // suspended = every thread waiting with reason Suspended
                bool allSusp = threads > 0;
                byte* t = e + 256;
                for (int i = 0; i < threads && allSusp; i++, t += 80)
                {
                    uint state = *(uint*)(t + 68), reason = *(uint*)(t + 72);
                    if (!(state == 5 && reason == 5)) allSusp = false;
                }
                p.Suspended = allSusp;
                if (_winByPid.TryGetValue(pid, out var hw)) { p.HasWindow = true; p.MainWindow = hw; p.WindowTitle = _winTitle[hw]; }
                else { p.HasWindow = false; p.MainWindow = IntPtr.Zero; p.WindowTitle = null; }
                if (!p.InfoLoaded) { long li = Stopwatch.GetTimestamp(); LoadInfo(p); PInfo += Stopwatch.GetTimestamp() - li; }
                p.Cat = Classify(p);
            }
            if (next == 0) break;
            offset += (int)next;
        }
        foreach (var dead in Procs.Values.Where(p => !p.Seen).Select(p => p.Pid).ToList()) Procs.Remove(dead);
        long q3 = Stopwatch.GetTimestamp();
        PNt += q3 - q2;

        // services by pid (for "Service Host: ..." names), refreshed every 10 samples
        if (_tick % 10 == 1) RefreshServices();
        PSvc += Stopwatch.GetTimestamp() - q3;
    }

    static readonly HashSet<string> CoreWin = new(StringComparer.OrdinalIgnoreCase)
    { "System", "Registry", "Memory Compression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "svchost.exe", "fontdrvhost.exe", "dwm.exe", "LsaIso.exe", "Secure System", "spoolsv.exe", "WUDFHost.exe", "conhost.exe", "sihost.exe", "taskhostw.exe", "ctfmon.exe", "RuntimeBroker.exe", "dllhost.exe", "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "TextInputHost.exe", "explorer.exe" };

    Category Classify(Proc p)
    {
        if (p.HasWindow) return Category.App;
        if (p.Pid == 4 || CoreWin.Contains(p.Name)) return Category.Windows;
        if (p.Path != null && p.Path.StartsWith(WinDir, StringComparison.OrdinalIgnoreCase)) return Category.Windows;
        return Category.Background;
    }

    void LoadInfo(Proc p)
    {
        p.InfoLoaded = true;
        p.Path = Native.ProcessPath(p.Pid);
        if (p.Path != null)
        {
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(p.Path);
                p.Description = string.IsNullOrWhiteSpace(fvi.FileDescription) ? null : fvi.FileDescription.Trim();
            }
            catch { }
        }
        p.Description ??= p.Pid switch { 4 => "NT Kernel & System", _ => p.Name };
        p.Arch = Native.IsWow64(p.Pid) ? "x86" : "x64";
        p.Efficiency = Native.GetEfficiency(p.Pid);
    }

    public void LoadUser(Proc p)
    {
        if (p.User != null) return;
        p.User = Native.ProcessUser(p.Pid) ?? (p.Session == 0 ? "SYSTEM" : "");
    }

    void ScanWindows()
    {
        _winByPid.Clear(); _winTitle.Clear();
        var sb = new StringBuilder(256);
        Native.EnumWindows((h, l) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            if (Native.GetWindow(h, 4) != IntPtr.Zero) return true; // owned
            int exStyle = Native.GetWindowLong(h, -20);
            if ((exStyle & 0x80) != 0) return true; // toolwindow
            int len = Native.GetWindowTextLength(h);
            if (len == 0) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            Native.GetWindowThreadProcessId(h, out int pid);
            if (pid == Environment.ProcessId) return true;
            if (_winByPid.ContainsKey(pid)) return true;
            sb.Clear(); Native.GetWindowText(h, sb, 256);
            string title = sb.ToString();
            if (title == "Program Manager") return true;
            _winByPid[pid] = h; _winTitle[h] = title;
            return true;
        }, IntPtr.Zero);
    }

    public void RefreshServices()
    {
        IntPtr scm = Native.OpenSCManager(null, null, 0x0004); // ENUMERATE_SERVICE
        if (scm == IntPtr.Zero) return;
        try
        {
            int resume = 0;
            Native.EnumServicesStatusEx(scm, 0, 0x30, 3, IntPtr.Zero, 0, out int needed, out _, ref resume, null);
            if (needed <= 0) return;
            IntPtr buf = Marshal.AllocHGlobal(needed);
            try
            {
                resume = 0;
                if (!Native.EnumServicesStatusEx(scm, 0, 0x30, 3, buf, needed, out _, out int count, ref resume, null)) return;
                var list = new List<ServiceRow>(count);
                SvcByPid.Clear();
                int sz = Marshal.SizeOf<Native.ENUM_SERVICE_STATUS_PROCESS>();
                var old = Services.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    var s = Marshal.PtrToStructure<Native.ENUM_SERVICE_STATUS_PROCESS>(buf + i * sz);
                    string name = Marshal.PtrToStringUni(s.ServiceName), disp = Marshal.PtrToStringUni(s.DisplayName);
                    old.TryGetValue(name, out var prev);
                    var row = new ServiceRow
                    {
                        Name = name, Display = disp, Pid = (int)s.pid, State = s.state,
                        Status = s.state switch { 4 => "Running", 1 => "Stopped", 2 => "Starting", 3 => "Stopping", 7 => "Paused", _ => "Unknown" },
                        Group = prev?.Group, Description = prev?.Description
                    };
                    if (prev == null) LoadServiceExtras(row);
                    list.Add(row);
                    if (s.pid != 0 && !SvcByPid.ContainsKey((int)s.pid)) SvcByPid[(int)s.pid] = disp;
                }
                Services = list;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    static void LoadServiceExtras(ServiceRow r)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + r.Name);
            if (k == null) return;
            var ip = k.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (ip != null)
            {
                int i = ip.IndexOf(" -k ", StringComparison.OrdinalIgnoreCase);
                if (i >= 0) r.Group = ip[(i + 4)..].Split(' ')[0];
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
    }
}
