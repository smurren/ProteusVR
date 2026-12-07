using System;
using System.Collections.Generic;
using System.Linq;
using ProteusVR.OpenVrProbe;
using Valve.VR;

namespace ProteusVR
{
    internal sealed class TurnBenchmark
    {
        private const int ExtraLimit = 12, ExtraGap = 30, HistoryDepth = 10, HistoryDelay = 3;
        private readonly Sample[] samples = new Sample[VrBenchmark.Capacity];
        private readonly Compositor_FrameTiming[][] history = Enumerable.Range(0, ExtraLimit)
            .Select(i => new Compositor_FrameTiming[HistoryDepth]).ToArray();
        private readonly int[] historySize = new int[ExtraLimit], historyEvent = new int[ExtraLimit], historyTick = new int[ExtraLimit];
        private int pendingHistory, historyCount;
        private int count, extraCount, lastExtra, lateRun;
        private float previousBody, previousView;
        private bool havePrevious;
        private Sample frame;

        private struct Sample
        {
            internal bool HasView, HasRuntime, YawAdvanced;
            internal int Index, ActiveTiles, Quads, RotationCalls, LateRun;
            internal float Body, View, Yaw, ViewDelta, StickX, StockCamera, RotationMs;
            internal double At, Interval, Wait, Left, Right, Update, Submit, Spacing;
            internal double PadAt, PoseCallAt, PoseAt, SubmitAt, TimingQuery;
            internal int Gen0;
            internal uint RuntimeIndex, Presents, Mispresented, Flags;
            internal float RuntimeWait, RuntimeGap;
        }

        internal void Reset()
        {
            count = extraCount = lateRun = 0;
            pendingHistory = -1;
            historyCount = 0;
            lastExtra = -ExtraGap;
            havePrevious = false;
            BeginTick();
        }

        internal void BeginTick()
        {
            frame = new Sample { Quads = -1, ActiveTiles = -1, PadAt = double.NaN,
                PoseCallAt = double.NaN, PoseAt = double.NaN };
        }

        internal void PadSample(double at) { frame.PadAt = at; }
        internal void PoseCall(double at) { frame.PoseCallAt = at; }
        internal void PoseReady(double at) { frame.PoseAt = at; }

        internal void Rotation(float seconds)
        {
            frame.RotationCalls++;
            frame.RotationMs += seconds * 1000f;
        }

        internal void View(float body, float view, float stickX, float stockCamera, bool yawAdvanced)
        {
            frame.HasView = true;
            frame.Body = body;
            frame.View = view;
            frame.StickX = stickX;
            frame.StockCamera = stockCamera;
            frame.YawAdvanced = yawAdvanced;
            if (havePrevious)
            {
                frame.Yaw = GameTracking.YawDelta(body, previousBody);
                frame.ViewDelta = GameTracking.YawDelta(view, previousView);
            }
            previousBody = body;
            previousView = view;
            havePrevious = true;
        }

        internal void Workload(int tiles, int quads)
        {
            frame.ActiveTiles = tiles;
            frame.Quads = quads;
        }

        internal bool WantsRuntime(int tickIndex, double poseWait, double bothDraws)
        {
            if (!frame.HasView || extraCount == ExtraLimit || tickIndex - lastExtra < ExtraGap ||
                (poseWait < 6 && bothDraws < 10))
                return false;
            extraCount++;
            lastExtra = tickIndex;
            pendingHistory = tickIndex;
            return true;
        }

        internal bool HistoryDue(int tickIndex)
        {
            return pendingHistory >= 0 && tickIndex - pendingHistory >= HistoryDelay && historyCount < history.Length;
        }

        internal void ReadHistory(VrSession session, int tickIndex)
        {
            int slot = historyCount++;
            historySize[slot] = session.ReadRecentTimings(history[slot]);
            historyEvent[slot] = pendingHistory;
            historyTick[slot] = tickIndex;
            pendingHistory = -1;
        }

        internal void NearRuntime(Compositor_FrameTiming timing)
        {
            frame.HasRuntime = true;
            frame.RuntimeIndex = timing.m_nFrameIndex;
            frame.Presents = timing.m_nNumFramePresents;
            frame.Mispresented = timing.m_nNumMisPresented;
            frame.Flags = timing.m_nReprojectionFlags;
            frame.RuntimeWait = timing.m_flNewPosesReadyMs - timing.m_flWaitGetPosesCalledMs;
            frame.RuntimeGap = timing.m_flCompositorRenderStartMs - timing.m_flNewFrameReadyMs;
        }

        internal void AddInterval(int index, double at, double elapsed, long[] stages, double toMs, int gen0, double spacing,
            double submitSinceTick)
        {
            lateRun = spacing > VrBenchmark.BudgetMs ? lateRun + 1 : 0;
            if (!frame.HasView)
                return;
            frame.Index = index;
            frame.At = at;
            frame.Interval = elapsed;
            frame.Wait = stages[(int)VrPhase.WaitGetPoses] * toMs;
            frame.Left = stages[(int)VrPhase.LeftOriginalDraw] * toMs;
            frame.Right = stages[(int)VrPhase.RightOriginalDraw] * toMs;
            frame.Update = stages[(int)VrPhase.Update] * toMs;
            frame.Submit = stages[(int)VrPhase.Submit] * toMs;
            frame.Spacing = spacing;
            frame.SubmitAt = submitSinceTick;
            frame.TimingQuery = stages[(int)VrPhase.TimingQuery] * toMs;
            frame.LateRun = lateRun;
            frame.Gen0 = gen0;
            samples[count++] = frame;
        }

        private static int HeadingBin(float heading)
        {
            int center = (int)Math.Floor((heading + 5f) / 10f) * 10;
            return center == 180 ? -180 : center;
        }

        private static double Percentile(IEnumerable<double> values, double rank)
        {
            double[] sorted = values.OrderBy(value => value).ToArray();
            return sorted[(int)Math.Ceiling(sorted.Length * rank) - 1];
        }

        internal void Report(ProbeLog log, int window)
        {
            if (count == 0)
                return;
            var indices = Enumerable.Range(0, count);
            var ranked = indices.OrderByDescending(i => samples[i].Interval).Take(3)
                .Concat(indices.OrderByDescending(i => samples[i].Wait).Take(2))
                .Concat(indices.OrderByDescending(i => samples[i].Left + samples[i].Right).Take(2))
                .Concat(indices.Where(i => samples[i].HasRuntime)).Distinct().OrderBy(i => i);
            foreach (int i in ranked)
            {
                Sample sample = samples[i];
                log.Write("Benchmark turn event | id={0} | tick={1} at={2:F3} s | interval={3:F3} ms | pose={4:F3} update={5:F3} left={6:F3} right={7:F3} submit={8:F3} ms | body={9:F1} view={10:F1} yaw delta={11:F3} deg stick X={12:F2} | active tiles={13} reused quads={14} | gen0 changes={15} | view delta={16:F3} deg",
                    window, sample.Index, sample.At, sample.Interval, sample.Wait, sample.Update, sample.Left, sample.Right,
                    sample.Submit, sample.Body, sample.View, sample.Yaw, sample.StickX, sample.ActiveTiles, sample.Quads,
                    sample.Gen0, sample.ViewDelta);
                if (sample.HasRuntime)
                    log.Write("Benchmark nearby compositor record | id={0} | queried on tick={1} | runtime index={2} | presents={3} mispresented={4} flags=0x{5:X} | pose-call to ready={6:F3} ms | second submit to render start={7:F3} ms",
                        window, sample.Index, sample.RuntimeIndex, sample.Presents, sample.Mispresented, sample.Flags,
                        sample.RuntimeWait, sample.RuntimeGap);
            }
            var spikeCenters = indices.OrderByDescending(i => samples[i].Interval).Take(3)
                .Concat(indices.OrderByDescending(i => samples[i].Left + samples[i].Right).Take(2))
                .Concat(indices.OrderByDescending(i => samples[i].Spacing).Take(2));
            var context = spikeCenters.SelectMany(center => Context(center, 2, 2))
                .Concat(indices.OrderByDescending(i => samples[i].Wait).Take(3)
                    .Concat(indices.Where(i => samples[i].HasRuntime)).SelectMany(center => Context(center, 8, 3)))
                .Distinct().OrderBy(i => i);
            foreach (int i in context)
            {
                Sample sample = samples[i];
                log.Write("Benchmark turn context | id={0} | tick={1} at={2:F3} | interval={3:F3} submit spacing={4:F3} ms | pose={5:F3} both draws={6:F3} update={7:F3} ms | rotation dt={8:F3} ms calls={9} | body={10:F2} stock camera={11:F2} view={12:F2} | body step={13:F3} view step={14:F3} stick X={15:F3} | tiles={16} quads={17} gen0={18} | current yaw={19} | from tick start: pad sample={20:F3} pose ready={21:F3} app submit complete={22:F3} ms | pose call={23:F3} timing queries={24:F3} ms",
                    window, sample.Index, sample.At, sample.Interval, sample.Spacing, sample.Wait, sample.Left + sample.Right,
                    sample.Update, sample.RotationMs, sample.RotationCalls, sample.Body, sample.StockCamera, sample.View,
                    sample.Yaw, sample.ViewDelta, sample.StickX, sample.ActiveTiles, sample.Quads, sample.Gen0, sample.YawAdvanced,
                    sample.PadAt, sample.PoseAt, sample.SubmitAt, sample.PoseCallAt, sample.TimingQuery);
            }
            ReportHistory(log, window);
            var turning = samples.Take(count).Where(sample => Math.Abs(sample.Yaw) >= 0.03f)
                .GroupBy(sample => new { Sector = HeadingBin(sample.View), Sign = Math.Sign(sample.Yaw) })
                .OrderBy(group => group.Key.Sector).ThenBy(group => group.Key.Sign);
            foreach (var group in turning)
                log.Write("Benchmark turn bin | id={0} | view bin center={1} deg | yaw sign={2:+0;-0} | n={3} | interval p95={4:F3} p99={5:F3} max={6:F3} ms | draw p95={7:F3} ms | pose >=6 ms={8} submit spacing >=12.5 ms={9} | app submit run over 8.33 ms reaching bin={10} | mean reused quads={11:F0} | current yaw pairs={12} | stick opposing yaw={13}",
                    window, group.Key.Sector, group.Key.Sign, group.Count(), Percentile(group.Select(s => s.Interval), 0.95),
                    Percentile(group.Select(s => s.Interval), 0.99), group.Max(s => s.Interval), Percentile(group.Select(s => s.Left + s.Right), 0.95),
                    group.Count(s => s.Wait >= 6), group.Count(s => s.Spacing >= 12.5), group.Max(s => s.LateRun), group.Average(s => s.Quads),
                    group.Count(s => s.YawAdvanced), group.Count(s => s.Yaw * s.StickX > 0f));
        }

        private IEnumerable<int> Context(int center, int before, int after)
        {
            int first = Math.Max(0, center - before);
            return Enumerable.Range(first, Math.Min(count - 1, center + after) - first + 1);
        }

        private void ReportHistory(ProbeLog log, int window)
        {
            for (int block = 0; block < historyCount; block++)
            {
                log.Write("Benchmark compositor history | id={0} | event tick={1} queried on tick={2} | records={3}",
                    window, historyEvent[block], historyTick[block], historySize[block]);
                for (int i = 0; i < historySize[block]; i++)
                {
                    Compositor_FrameTiming timing = history[block][i];
                    log.Write("Benchmark compositor history record | id={0} | event tick={1} | runtime index={2} runtime time={3:F6} s | presents={4} mispresented={5} dropped={6} flags=0x{7:X} | runtime offsets: pose call={8:F3} pose ready={9:F3} second submit={10:F3} render start={11:F3} ms | pre-submit GPU={12:F3} ms",
                        window, historyEvent[block], timing.m_nFrameIndex, timing.m_flSystemTimeInSeconds, timing.m_nNumFramePresents,
                        timing.m_nNumMisPresented, timing.m_nNumDroppedFrames, timing.m_nReprojectionFlags, timing.m_flWaitGetPosesCalledMs,
                        timing.m_flNewPosesReadyMs, timing.m_flNewFrameReadyMs, timing.m_flCompositorRenderStartMs, timing.m_flPreSubmitGpuMs);
                }
            }
        }
    }
}
