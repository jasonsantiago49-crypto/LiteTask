using System.Runtime.InteropServices;
using System.Text;

namespace LiteTask;

internal static unsafe class Native
{
    // ---------- ntdll ----------
    [DllImport("ntdll.dll")]
    public static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returnLength);

    // ---------- kernel32 ----------
    [DllImport("kernel32.dll")]
    public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    [DllImport("kernel32.dll")]
    public static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);

    [StructLayout(LayoutKind.Sequential)]
    public struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }
    [DllImport("psapi.dll")]
    public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pi, int size);

    public const uint PROCESS_TERMINATE = 0x0001, PROCESS_SET_INFORMATION = 0x0200, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, PROCESS_SUSPEND_RESUME = 0x0800;
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
    [DllImport("kernel32.dll")]
    public static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")]
    public static extern bool SetPriorityClass(IntPtr h, uint cls);
    [DllImport("kernel32.dll")]
    public static extern uint GetPriorityClass(IntPtr h);
    [DllImport("kernel32.dll")]
    public static extern bool IsWow64Process(IntPtr h, out bool wow);

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")]
    public static extern bool SetProcessInformation(IntPtr h, int cls, ref PROCESS_POWER_THROTTLING_STATE s, int size);
    [DllImport("kernel32.dll")]
    public static extern bool GetProcessInformation(IntPtr h, int cls, ref PROCESS_POWER_THROTTLING_STATE s, int size);

    [DllImport("kernel32.dll")]
    public static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref int length);

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESSOR_POWER_INFORMATION { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
    [DllImport("powrprof.dll")]
    public static extern uint CallNtPowerInformation(int level, IntPtr inBuf, int inLen, IntPtr outBuf, int outLen);

    [DllImport("ntdll.dll")]
    public static extern int NtSuspendProcess(IntPtr h);
    [DllImport("ntdll.dll")]
    public static extern int NtResumeProcess(IntPtr h);

    // ---------- token / user ----------
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr buf, int len, out int ret);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool LookupAccountSid(string sys, IntPtr sid, StringBuilder name, ref int nameLen, StringBuilder dom, ref int domLen, out int use);

    // ---------- wtsapi ----------
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
    public static extern bool WTSQuerySessionInformation(IntPtr server, int session, int cls, out IntPtr buf, out int bytes);
    [DllImport("wtsapi32.dll")]
    public static extern void WTSFreeMemory(IntPtr p);

    // ---------- user32 ----------
    public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr h);

    // ---------- dwm / theme ----------
    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS { public int l, r, t, b; }
    [DllImport("dwmapi.dll")]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    public static extern int SetWindowTheme(IntPtr h, string app, string id);

    // ---------- shell ----------
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    public static extern int SHLoadIndirectString(string src, StringBuilder outBuf, int cch, IntPtr reserved);

    // ---------- services ----------
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern IntPtr OpenSCManager(string machine, string db, uint access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr OpenService(IntPtr scm, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool CloseServiceHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool EnumServicesStatusEx(IntPtr scm, int level, uint type, uint state, IntPtr buf, int size, out int needed, out int count, ref int resume, string group);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool StartService(IntPtr svc, int n, IntPtr args);
    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS { public uint type, state, accepted, exitCode, svcExit, checkPoint, waitHint; }
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool ControlService(IntPtr svc, uint ctrl, out SERVICE_STATUS st);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ENUM_SERVICE_STATUS_PROCESS
    {
        public IntPtr ServiceName, DisplayName;
        public uint type, state, accepted, exitCode, svcExit, checkPoint, waitHint, pid, flags;
    }

    // ---------- pdh ----------
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    public static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    public static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")]
    public static extern int PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    public static extern int PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref int bufSize, out int count, IntPtr buf);
    public const uint PDH_FMT_DOUBLE = 0x200, PDH_FMT_NOCAP100 = 0x8000;

    // ---------- helpers ----------
    public static string ProcessPath(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    public static string ProcessUser(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(h, 0x0008, out var tok)) return null;
            try
            {
                GetTokenInformation(tok, 1, IntPtr.Zero, 0, out int len);
                if (len <= 0) return null;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetTokenInformation(tok, 1, buf, len, out len)) return null;
                    IntPtr sid = Marshal.ReadIntPtr(buf);
                    var name = new StringBuilder(256); var dom = new StringBuilder(256); int nl = 256, dl = 256;
                    return LookupAccountSid(null, sid, name, ref nl, dom, ref dl, out _) ? name.ToString() : null;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(h); }
    }

    public static string SessionUser(int session)
    {
        if (WTSQuerySessionInformation(IntPtr.Zero, session, 5, out var p, out _))
        {
            try { return Marshal.PtrToStringUni(p); } finally { WTSFreeMemory(p); }
        }
        return null;
    }

    public static bool Kill(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_TERMINATE, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return TerminateProcess(h, 1); } finally { CloseHandle(h); }
    }

    public static bool SetEfficiency(int pid, bool on)
    {
        IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return false;
        try
        {
            var s = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
            bool ok = SetProcessInformation(h, 4, ref s, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
            SetPriorityClass(h, on ? 0x40u : 0x20u); // IDLE : NORMAL
            return ok;
        }
        finally { CloseHandle(h); }
    }

    public static bool? GetEfficiency(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var s = new PROCESS_POWER_THROTTLING_STATE { Version = 1 };
            if (!GetProcessInformation(h, 4, ref s, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>())) return null;
            return (s.ControlMask & 1) != 0 && (s.StateMask & 1) != 0 && GetPriorityClass(h) == 0x40;
        }
        finally { CloseHandle(h); }
    }

    public static bool IsWow64(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return IsWow64Process(h, out bool w) && w; } finally { CloseHandle(h); }
    }

    public static bool SetPriority(int pid, uint cls)
    {
        IntPtr h = OpenProcess(PROCESS_SET_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return SetPriorityClass(h, cls); } finally { CloseHandle(h); }
    }

    public static bool SuspendResume(int pid, bool suspend)
    {
        IntPtr h = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return (suspend ? NtSuspendProcess(h) : NtResumeProcess(h)) >= 0; } finally { CloseHandle(h); }
    }

    public static int CountProcessorRelation(int relation)
    {
        int len = 0;
        GetLogicalProcessorInformationEx(relation, IntPtr.Zero, ref len);
        if (len <= 0) return 0;
        IntPtr buf = Marshal.AllocHGlobal(len);
        try
        {
            if (!GetLogicalProcessorInformationEx(relation, buf, ref len)) return 0;
            int n = 0, off = 0;
            while (off < len) { int size = Marshal.ReadInt32(buf, off + 4); if (size <= 0) break; n++; off += size; }
            return n;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}

/// <summary>NVIDIA management library: cheap GPU numbers straight from the driver, no Direct3D.</summary>
internal static unsafe class Nvml
{
    const string Dll = "nvml.dll";
    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] static extern int nvmlDeviceGetCount_v2(out uint n);
    [DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
    [DllImport(Dll)] static extern int nvmlDeviceGetName(IntPtr dev, byte* name, uint len);
    [StructLayout(LayoutKind.Sequential)] public struct Util { public uint gpu, memory; }
    [DllImport(Dll)] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out Util u);
    [StructLayout(LayoutKind.Sequential)] public struct Mem { public ulong total, free, used; }
    [DllImport(Dll)] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out Mem m);
    [DllImport(Dll)] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
    [DllImport(Dll)] static extern int nvmlDeviceGetDecoderUtilization(IntPtr dev, out uint u, out uint period);
    [DllImport(Dll)] static extern int nvmlDeviceGetEncoderUtilization(IntPtr dev, out uint u, out uint period);
    [StructLayout(LayoutKind.Sequential)] public struct ProcSample { public uint pid; public ulong ts; public uint sm, mem, enc, dec; }
    [DllImport(Dll)] static extern int nvmlDeviceGetProcessUtilization(IntPtr dev, ProcSample* samples, ref uint count, ulong lastSeen);
    [DllImport(Dll)] static extern int nvmlSystemGetDriverVersion(byte* buf, uint len);

    static IntPtr[] _devs = Array.Empty<IntPtr>(); static ulong[] _lastTs = Array.Empty<ulong>();
    public static int Count => _devs.Length;
    public static bool Available => _devs.Length > 0;
    public static string[] Names { get; private set; } = Array.Empty<string>();
    public static string Driver { get; private set; } = "";

    public static void Init()
    {
        try
        {
            if (nvmlInit_v2() != 0) return;
            if (nvmlDeviceGetCount_v2(out uint n) != 0 || n == 0) return;
            var devs = new List<IntPtr>(); var names = new List<string>();
            byte* b = stackalloc byte[96];
            for (uint i = 0; i < n; i++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(i, out var d) != 0) continue;
                devs.Add(d);
                names.Add(nvmlDeviceGetName(d, b, 96) == 0 ? new string((sbyte*)b) : $"GPU {i}");
            }
            if (nvmlSystemGetDriverVersion(b, 96) == 0) Driver = new string((sbyte*)b);
            _devs = devs.ToArray(); Names = names.ToArray(); _lastTs = new ulong[_devs.Length];
        }
        catch { _devs = Array.Empty<IntPtr>(); }
    }

    public static void Read(int i, out uint util, out ulong used, out ulong total, out uint temp, out uint enc, out uint dec)
    {
        util = 0; used = total = 0; temp = enc = dec = 0;
        var dev = _devs[i];
        if (nvmlDeviceGetUtilizationRates(dev, out var u) == 0) util = u.gpu;
        if (nvmlDeviceGetMemoryInfo(dev, out var m) == 0) { used = m.used; total = m.total; }
        nvmlDeviceGetTemperature(dev, 0, out temp);
        nvmlDeviceGetEncoderUtilization(dev, out enc, out _);
        nvmlDeviceGetDecoderUtilization(dev, out dec, out _);
    }

    /// <summary>Per-process GPU % (max of 3D/compute, encode, decode, over every card) since the last call.</summary>
    public static void ReadProcesses(Dictionary<int, double> into, Dictionary<int, double>[] perDevice = null)
    {
        into.Clear();
        if (perDevice != null) foreach (var pd in perDevice) pd.Clear();
        for (int d = 0; d < _devs.Length; d++)
        {
            uint count = 0;
            nvmlDeviceGetProcessUtilization(_devs[d], null, ref count, _lastTs[d]);
            if (count == 0) continue;
            count += 8;
            var arr = new ProcSample[count];
            fixed (ProcSample* p = arr)
            {
                if (nvmlDeviceGetProcessUtilization(_devs[d], p, ref count, _lastTs[d]) != 0) continue;
            }
            ulong maxTs = _lastTs[d];
            for (int i = 0; i < count; i++)
            {
                var s = arr[i];
                double v = Math.Max(s.sm, Math.Max(s.enc, s.dec));
                if (perDevice != null && d < perDevice.Length)
                    perDevice[d][(int)s.pid] = Math.Max(perDevice[d].GetValueOrDefault((int)s.pid), v);
                if (into.TryGetValue((int)s.pid, out var old)) v = Math.Max(old, v);
                into[(int)s.pid] = v;
                if (s.ts > maxTs) maxTs = s.ts;
            }
            _lastTs[d] = maxTs;
        }
    }
}
