using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// The job includes this benchmark app and its WebView2 process tree only.
// Job accounting retains CPU and I/O even for children that have already exited.
public sealed class PreviewResources : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Io
    {
        public long Reads, Writes, Other, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        public long User, Kernel, PeriodUser, PeriodKernel;
        public uint Faults, Processes, Active, Terminated;
        public Io Io;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr process, out Io io);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int type, out Accounting data, int size, IntPtr length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int type, [Out] byte[] data, int size, IntPtr length);

    public sealed class Counters
    {
        public double CpuMs;
        public long ReadBytes, WriteBytes, PrivateBytes, PeakPrivateBytes;
        public int Handles, Processes;

        internal void Add(Process process)
        {
            PrivateBytes += process.PrivateMemorySize64;
            Handles += process.HandleCount;
            Processes++;
        }
    }

    public sealed class Sample
    {
        public Counters App = new Counters(), WebView2 = new Counters(), Total = new Counters();
        public double DurationMs;
    }

    private readonly SafeFileHandle job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
    private readonly Process app;
    private readonly byte[] ids = new byte[8 + 128 * 8];
    private readonly Timer timer;
    private readonly object gate = new object();
    private readonly Stopwatch clock = new Stopwatch();
    private Sample start;
    private Exception failure;

    public PreviewResources(Process process)
    {
        app = process;
        if (job.IsInvalid || !AssignProcessToJobObject(job, app.Handle))
            throw new Win32Exception();
        timer = new Timer(_ =>
        {
            lock (gate)
            {
                if (start == null) return;
                try { SampleMemory(); }
                catch (Exception ex) { failure = ex; }
            }
        }, null, -1, -1);
    }

    private Sample SampleMemory()
    {
        var sample = new Sample();
        // JOBOBJECT_BASIC_PROCESS_ID_LIST has two DWORDs followed by pointer-sized IDs.
        if (!QueryInformationJobObject(job, 3, ids, ids.Length, IntPtr.Zero))
            throw new Win32Exception();
        for (int i = 0; i < BitConverter.ToInt32(ids, 4); i++)
        {
            int id = BitConverter.ToInt32(ids, 8 + i * IntPtr.Size);
            try
            {
                using (var p = Process.GetProcessById(id))
                    (id == app.Id ? sample.App : sample.WebView2).Add(p);
            }
            catch (ArgumentException) { } // Child exited between enumeration and sampling.
            catch (InvalidOperationException) { }
        }
        sample.Total.PrivateBytes = sample.App.PrivateBytes + sample.WebView2.PrivateBytes;
        sample.Total.Processes = sample.App.Processes + sample.WebView2.Processes;
        sample.Total.Handles = sample.App.Handles + sample.WebView2.Handles;
        foreach (var pair in new[] { (sample.App, start?.App), (sample.WebView2, start?.WebView2), (sample.Total, start?.Total) })
        {
            var current = pair.Item1;
            current.PeakPrivateBytes = Math.Max(current.PrivateBytes, pair.Item2?.PeakPrivateBytes ?? 0);
            if (pair.Item2 != null) pair.Item2.PeakPrivateBytes = current.PeakPrivateBytes;
        }
        return sample;
    }

    private Sample Snapshot()
    {
        var sample = SampleMemory();
        if (!GetProcessIoCounters(app.Handle, out var io) ||
            !QueryInformationJobObject(job, 8, out var accounting, Marshal.SizeOf<Accounting>(), IntPtr.Zero))
            throw new Win32Exception();
        sample.App.CpuMs = app.TotalProcessorTime.TotalMilliseconds;
        sample.App.ReadBytes = io.ReadBytes;
        sample.App.WriteBytes = io.WriteBytes;
        sample.Total.CpuMs = (accounting.User + accounting.Kernel) / 10000.0;
        sample.Total.ReadBytes = accounting.Io.ReadBytes;
        sample.Total.WriteBytes = accounting.Io.WriteBytes;
        return sample;
    }

    public void Begin()
    {
        lock (gate)
        {
            start = Snapshot();
            clock.Restart();
            timer.Change(50, 50);
        }
    }

    public Sample End()
    {
        lock (gate)
        {
            timer.Change(-1, -1);
            if (failure != null) throw failure;
            var end = Snapshot();
            end.DurationMs = clock.Elapsed.TotalMilliseconds;
            foreach (var pair in new[] { (end.App, start.App), (end.Total, start.Total) })
            {
                pair.Item1.CpuMs -= pair.Item2.CpuMs;
                pair.Item1.ReadBytes -= pair.Item2.ReadBytes;
                pair.Item1.WriteBytes -= pair.Item2.WriteBytes;
            }
            end.WebView2.CpuMs = Math.Max(0, end.Total.CpuMs - end.App.CpuMs);
            end.WebView2.ReadBytes = Math.Max(0, end.Total.ReadBytes - end.App.ReadBytes);
            end.WebView2.WriteBytes = Math.Max(0, end.Total.WriteBytes - end.App.WriteBytes);
            start = null;
            return end;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            start = null;
            timer.Dispose();
            job.Dispose();
        }
    }
}
