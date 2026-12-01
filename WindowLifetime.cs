using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class WindowLifetime : IDisposable
{
    private readonly Action close;
    private readonly Process parent;
    private readonly Timer monitor;
    private Timer forceExit;
    private long renewedAt;
    private int leaseMilliseconds = 10000;
    private int stopping;

    public bool IsStopping { get { return Interlocked.CompareExchange(ref stopping, 0, 0) != 0; } }

    public WindowLifetime(int parentId, Action close)
    {
        this.close = close;
        Renew();
        try { parent = Process.GetProcessById(parentId); }
        catch (ArgumentException) { RequestShutdown(); return; }
        KeepChildrenInJob();
        monitor = new Timer(Check, null, 1000, 1000);
    }

    public void Renew(bool background = false)
    {
        Interlocked.Exchange(ref leaseMilliseconds, background ? 90000 : 10000);
        Interlocked.Exchange(ref renewedAt, Stopwatch.GetTimestamp());
    }

    private void Check(object state)
    {
        if (IsStopping) return;
        bool exited;
        try { exited = parent.HasExited; }
        catch (InvalidOperationException) { exited = true; }
        long idle = Stopwatch.GetTimestamp() - Interlocked.Read(ref renewedAt);
        if (exited || idle > Stopwatch.Frequency * Interlocked.CompareExchange(ref leaseMilliseconds, 0, 0) / 1000L)
            RequestShutdown();
    }

    public void RequestShutdown()
    {
        if (Interlocked.Exchange(ref stopping, 1) != 0) return;
        // A blocked UI/WebView dispatcher must not keep the host restart waiting.
        forceExit = new Timer(state => Environment.Exit(0), null, 1500, Timeout.Infinite);
        try { close(); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref stopping, 1);
        if (monitor != null) monitor.Dispose();
        if (parent != null) parent.Dispose();
        // Keep the force-exit watchdog alive until the process has really exited.
        GC.KeepAlive(forceExit);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint Priority, Scheduling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass,
        ref ExtendedLimits limits, uint size);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static void KeepChildrenInJob()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return;
        var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = 0x2000 } };
        if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(limits)) ||
            !AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle))
        {
            CloseHandle(job);
            return;
        }
        // Deliberately held until process exit: closing it kills this helper and
        // only its descendants, including any cached WebView2 browser processes.
    }
}
