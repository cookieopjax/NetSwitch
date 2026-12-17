using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using NetSwitch;

// Compiled only by the comparison workflow, in a disposable Windows runner.
// Adapter.Scan and Reconcile are instrumented there, metric writes are disabled.
static class IdleProbe {
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
    static extern bool QueryProcessCycleTime(IntPtr handle, out ulong cycles);
    static ulong Cycles(Process p) {
        ulong value;
        if (!QueryProcessCycleTime(p.Handle,out value)) throw new System.ComponentModel.Win32Exception();
        return value;
    }
    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var state = new State { StartupInitialized = true };
        foreach(var a in Adapter.Scan())
            if (a.Ready) state.Order.Add(new Choice {Id=a.Id, Name=a.Name});
        if(state.Order.Count==0) throw new Exception("No connected test adapter");
        state.EnsureColors();
        using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset)) {
            var app = new TrayApp(state, wake, true, false);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TrayApp).GetField("nextUpdateCheck",flags).SetValue(app,DateTime.MaxValue);
            var process = Process.GetCurrentProcess();
            var watch = new Stopwatch();
            var cpu = TimeSpan.Zero;
            ulong startCycles = 0;
            var timer = new System.Windows.Forms.Timer {Interval=6000};
            timer.Tick += (s,e) => {
                if (!watch.IsRunning) {
                    timer.Interval=30000;
                    Adapter.ScanCount = MetricManager.CheckCount = 0;
                    process.Refresh();
                    cpu = process.TotalProcessorTime;
                    startCycles = Cycles(process);
                    watch.Start();
                } else {
                    watch.Stop();
                    ulong cycles = Cycles(process) - startCycles;
                    process.Refresh();
                    double ms = (process.TotalProcessorTime-cpu).TotalMilliseconds;
                    Console.WriteLine("RESULT {0} elapsed_ms={1} cpu_ms={2:F2} cpus={3} scans={4} reconciles={5} active_adapters={6} cycles={7}",
                        args[0],watch.ElapsedMilliseconds,ms,Environment.ProcessorCount,Adapter.ScanCount,MetricManager.CheckCount,state.Order.Count,cycles);
                    timer.Stop();
                    typeof(TrayApp).GetMethod("ExitApp",flags).Invoke(app,null);
                }
            };
            timer.Start();
            Application.Run(app);
        }
    }
}
