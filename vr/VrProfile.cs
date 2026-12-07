using System;
using System.Diagnostics;
using ProteusVR.OpenVrProbe;

namespace ProteusVR
{
    internal enum VrPhase
    {
        Update, WaitGetPoses, LeftOriginalDraw, RightOriginalDraw, EyeSetupAndRestore, CameraHook,
        RandomRecord, RandomReplay, MenuCapture, PanelDraw, Mirror, Submit, Present, TimingQuery, EyeResolve, Other, Count
    }

    internal sealed class VrProfile
    {
        internal const int Interval = 32;
        private readonly long[] ticks = new long[(int)VrPhase.Count], peaks = new long[(int)VrPhase.Count];
        private readonly int[] counts = new int[(int)VrPhase.Count];
        private readonly int[] collections = { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
        private readonly Stopwatch lifetime = Stopwatch.StartNew();
        private readonly int[] worldCollections = new int[3];
        private double? firstWorld;

        internal void MarkWorldEntry()
        {
            if (firstWorld.HasValue)
                return;
            firstWorld = lifetime.Elapsed.TotalSeconds;
            for (int i = 0; i < worldCollections.Length; i++)
                worldCollections[i] = GC.CollectionCount(i);
        }

        internal bool Sampling { get; set; }
        internal long Start() { return Sampling ? Stopwatch.GetTimestamp() : 0; }

        internal void End(VrPhase phase, long started)
        {
            if (started == 0)
                return;
            int i = (int)phase;
            long duration = Stopwatch.GetTimestamp() - started;
            ticks[i] += duration;
            peaks[i] = Math.Max(peaks[i], duration);
            counts[i]++;
        }

        internal void Report(ProbeLog log)
        {
            double milliseconds = 1000.0 / Stopwatch.Frequency;
            log.Write("VR CPU profile | one in {0} world updates and render attempts | nested scopes overlap", Interval);
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] != 0)
                    log.Write("Profile {0} | samples={1} mean={2:F4} ms max={3:F4} ms",
                        (VrPhase)i, counts[i], ticks[i] * milliseconds / counts[i], peaks[i] * milliseconds);
            using (Process process = Process.GetCurrentProcess())
                log.Write("Profile GC | collections gen0/1/2={0}/{1}/{2} over {5:F1} s since VR profile creation | managed heap={3:F1} MiB private bytes={4:F1} MiB",
                    GC.CollectionCount(0) - collections[0], GC.CollectionCount(1) - collections[1],
                    GC.CollectionCount(2) - collections[2], GC.GetTotalMemory(false) / 1048576.0,
                    process.PrivateMemorySize64 / 1048576.0, lifetime.Elapsed.TotalSeconds);
            if (firstWorld.HasValue)
                log.Write("Profile GC after first VR island render entry | gen0/1/2={0}/{1}/{2} over {3:F1} s",
                    GC.CollectionCount(0) - worldCollections[0], GC.CollectionCount(1) - worldCollections[1],
                    GC.CollectionCount(2) - worldCollections[2], lifetime.Elapsed.TotalSeconds - firstWorld.Value);
        }
    }
}
