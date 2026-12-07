using System;
using System.Diagnostics;
using System.Threading;
using ProteusVR.OpenVrProbe;

namespace ProteusVR
{
    internal static class StartupDeadline
    {
        // Native startup runs on the main thread. At the deadline only this process exits,
        // before Proteus starts and before there is a graphics context or game state to save.
        internal static T Run<T>(int milliseconds, ProbeLog log, Func<T> start)
        {
            using (var finished = new ManualResetEvent(false))
            {
                var watchdog = new Thread(() =>
                {
                    if (finished.WaitOne(milliseconds))
                        return;
                    using (Process self = Process.GetCurrentProcess())
                    {
                        try { log.WriteFile("OpenVR startup timed out. Restart SteamVR normally and retry --vr."); }
                        finally { self.Kill(); }
                    }
                });
                watchdog.IsBackground = true;
                watchdog.Start();
                try { return start(); }
                finally
                {
                    finished.Set();
                    watchdog.Join();
                }
            }
        }
    }
}
