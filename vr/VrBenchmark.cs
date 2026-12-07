using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using ProteusVR.OpenVrProbe;
using Valve.VR;

namespace ProteusVR
{
    internal enum VrDrawPass { Terrain, Objects, ObjectTraversal, StratusAndPrecipitation, Celestial, Count }

    internal sealed class VrBenchmark : IDisposable
    {
        internal const int Seconds = 20;
        internal const int Capacity = 4096;
        private const int SampleEvery = 16;
        internal const double BudgetMs = 1000.0 / 120;
        private static readonly double Milliseconds = 1000.0 / Stopwatch.Frequency;
        private readonly ProbeLog log;
        private readonly AutoResetEvent reportReady = new AutoResetEvent(false);
        private readonly Thread reporter;
        private volatile bool reportPending, stopping;
        private string reportStatus, abortReason;
        private Exception reportError;
        private readonly Func<long> allocatedBytes = FindAllocationCounter();
        private readonly long[] intervals = new long[Capacity], excludingWait = new long[Capacity];
        private readonly long[] frame = new long[(int)VrPhase.Count], totals = new long[(int)VrPhase.Count];
        private readonly long[] worst = new long[(int)VrPhase.Count];
        private readonly long[,] drawPasses = new long[2, (int)VrDrawPass.Count];
        private readonly int[] flushCalls = new int[2], collections = new int[3];
        private readonly long[] drawBoth = new long[Capacity];
        private readonly long[] submitSpacing = new long[Capacity], beforeSubmit = new long[Capacity];
        private readonly Compositor_FrameTiming[] timing = new Compositor_FrameTiming[Capacity / SampleEvery];
        private readonly TurnBenchmark turns = new TurnBenchmark();
        private long firstTick, tick, worstTicks, worstAt, allocatedStart, totalTicks;
        private long submittedAt, previousSubmit;
        private int id, count, overBudget, timingCount, detailedCount;
        private int submitCount, spacingCount, overBudgetRun, longestRun;
        private int previousGen0;
        private int timingQueries;
        private long slowestQuery, traceQueryTicks;
        private Compositor_CumulativeStats statsStart, statsEnd;
        private DateTimeOffset armedAt;
        private long armTicks, finishTicks, startCounterTicks, endCounterTicks, allocatedInWindow;
        private int gen0InWindow, gen1InWindow, gen2InWindow;

        internal bool Active { get; private set; }
        internal bool Detailed { get { return Active && count % SampleEvery == 0; } }
        internal bool PairSubmitted { get; set; }

        internal VrBenchmark(ProbeLog log)
        {
            this.log = log;
            reporter = new Thread(ReportLoop) { IsBackground = true, Name = "ProteusVR benchmark report",
                Priority = ThreadPriority.BelowNormal };
            reporter.Start();
        }

        private static Func<long> FindAllocationCounter()
        {
            MethodInfo getter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            return getter == null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), getter);
        }

        internal bool Arm(VrSession session)
        {
            if (Active || reportPending || stopping)
                return false;
            long started = Stopwatch.GetTimestamp();
            id++;
            Array.Clear(totals, 0, totals.Length);
            Array.Clear(drawPasses, 0, drawPasses.Length);
            Array.Clear(flushCalls, 0, flushCalls.Length);
            firstTick = tick = worstTicks = worstAt = totalTicks = 0;
            count = overBudget = timingCount = detailedCount = 0;
            submittedAt = previousSubmit = 0;
            submitCount = spacingCount = overBudgetRun = longestRun = 0;
            timingQueries = 0;
            slowestQuery = 0;
            traceQueryTicks = 0;
            armedAt = DateTimeOffset.UtcNow;
            statsStart = ReadCounters(session, out startCounterTicks);
            for (int i = 0; i < collections.Length; i++)
                collections[i] = GC.CollectionCount(i);
            previousGen0 = collections[0];
            turns.Reset();
            allocatedStart = allocatedBytes == null ? 0 : allocatedBytes();
            Active = true;
            armTicks = Stopwatch.GetTimestamp() - started;
            return true;
        }

        private static Compositor_CumulativeStats ReadCounters(VrSession session, out long elapsed)
        {
            long started = Stopwatch.GetTimestamp();
            var stats = session == null ? default(Compositor_CumulativeStats) : session.ReadCumulativeStats();
            elapsed = Stopwatch.GetTimestamp() - started;
            return stats;
        }

        // Called at OnTick entry. The preceding tick has already passed the gameplay
        // and successful-pair checks in the postfix, so include the loop gap too.
        internal void BeginTick(long now, VrSession session)
        {
            if (tick != 0)
            {
                AddInterval(now);
                if (now - firstTick >= Seconds * Stopwatch.Frequency || count == Capacity)
                {
                    Finish(session, count == Capacity ? "capacity" : "complete");
                    return;
                }
            }
            else
                firstTick = now;
            tick = now;
            Array.Clear(frame, 0, frame.Length);
            turns.BeginTick();
        }

        private void AddInterval(long now)
        {
            long elapsed = now - tick;
            long measured = 0;
            for (int i = 0; i < (int)VrPhase.Count; i++)
            {
                totals[i] += frame[i];
                measured += frame[i];
            }
            frame[(int)VrPhase.Other] = elapsed - measured;
            totals[(int)VrPhase.Other] += frame[(int)VrPhase.Other];
            if (elapsed > worstTicks)
            {
                Array.Copy(frame, worst, frame.Length);
                worstTicks = elapsed;
                worstAt = tick - firstTick;
            }
            if (elapsed * Milliseconds > BudgetMs)
            {
                overBudget++;
                longestRun = Math.Max(longestRun, ++overBudgetRun);
            }
            else
                overBudgetRun = 0;
            long spacing = 0;
            double submitSinceTick = double.NaN;
            if (submittedAt >= tick && submittedAt <= now)
            {
                beforeSubmit[submitCount++] = submittedAt - tick;
                submitSinceTick = (submittedAt - tick) * Milliseconds;
                if (previousSubmit != 0)
                    submitSpacing[spacingCount++] = spacing = submittedAt - previousSubmit;
                previousSubmit = submittedAt;
            }
            intervals[count] = elapsed;
            excludingWait[count] = elapsed - frame[(int)VrPhase.WaitGetPoses];
            drawBoth[count] = frame[(int)VrPhase.LeftOriginalDraw] + frame[(int)VrPhase.RightOriginalDraw];
            int gen0 = GC.CollectionCount(0);
            turns.AddInterval(count, (tick - firstTick) * Milliseconds / 1000.0, elapsed * Milliseconds,
                frame, Milliseconds, gen0 - previousGen0, spacing * Milliseconds, submitSinceTick);
            previousGen0 = gen0;
            totalTicks += elapsed;
            count++;
        }

        internal void AddStage(VrPhase phase, long duration) { frame[(int)phase] += duration; }

        internal void AddTraceQueryTime(long duration)
        {
            traceQueryTicks += duration;
            AddStage(VrPhase.TimingQuery, duration);
        }

        internal void AddDrawPass(int eye, VrDrawPass pass, long duration) { drawPasses[eye, (int)pass] += duration; }

        internal void CountFlush(int eye) { flushCalls[eye]++; }

        internal void MarkView(float body, float view, float stickX, float stockCamera = 0, bool yawAdvanced = false)
        {
            turns.View(body, view, stickX, stockCamera, yawAdvanced);
        }

        internal void MarkRotation(float seconds) { turns.Rotation(seconds); }
        internal void MarkWorkload(int tiles, int quads) { turns.Workload(tiles, quads); }
        internal void MarkPadSample(long timestamp) { turns.PadSample((timestamp - tick) * Milliseconds); }
        internal void MarkPoseCall(long timestamp) { turns.PoseCall((timestamp - tick) * Milliseconds); }
        internal void MarkPoseReady(long timestamp) { turns.PoseReady((timestamp - tick) * Milliseconds); }

        internal void MarkSubmitted(long timestamp)
        {
            PairSubmitted = true;
            if (Active)
                submittedAt = timestamp;
        }

        internal long EndTick(VrSession session, VrStallTrace stallTrace = null)
        {
            bool detailed = Detailed;
            if (detailed)
                detailedCount++;
            if (count == 0 || session == null)
                return 0;
            bool historyDue = stallTrace == null && turns.HistoryDue(count);
            bool eventSample = stallTrace == null && turns.WantsRuntime(count,
                frame[(int)VrPhase.WaitGetPoses] * Milliseconds,
                (frame[(int)VrPhase.LeftOriginalDraw] + frame[(int)VrPhase.RightOriginalDraw]) * Milliseconds);
            if (!detailed && !eventSample && !historyDue)
                return 0;
            long started = Stopwatch.GetTimestamp();
            // Allow the compositor's delayed record to settle and skip the capture boundary.
            Compositor_FrameTiming sample;
            if ((detailed || eventSample) && session.TryGetTiming(out sample, 2))
            {
                if (detailed && (timingCount == 0 || sample.m_nFrameIndex != timing[timingCount - 1].m_nFrameIndex))
                {
                    timing[timingCount++] = sample;
                    if (stallTrace != null)
                        stallTrace.ObservePrediction(sample);
                }
                if (eventSample)
                    turns.NearRuntime(sample);
            }
            if (historyDue)
                turns.ReadHistory(session, count);
            long elapsed = Stopwatch.GetTimestamp() - started;
            timingQueries++;
            slowestQuery = Math.Max(slowestQuery, elapsed);
            AddStage(VrPhase.TimingQuery, elapsed);
            return elapsed;
        }

        internal void Abort(string reason)
        {
            if (!Active)
                return;
            Active = false;
            QueueReport(null, reason);
        }

        private void Finish(VrSession session, string status)
        {
            long started = Stopwatch.GetTimestamp();
            Active = false;
            allocatedInWindow = allocatedBytes == null ? -1 : allocatedBytes() - allocatedStart;
            gen0InWindow = GC.CollectionCount(0) - collections[0];
            gen1InWindow = GC.CollectionCount(1) - collections[1];
            gen2InWindow = GC.CollectionCount(2) - collections[2];
            statsEnd = ReadCounters(session, out endCounterTicks);
            finishTicks = Stopwatch.GetTimestamp() - started;
            QueueReport(status, null);
        }

        private void QueueReport(string status, string reason)
        {
            reportStatus = status;
            abortReason = reason;
            // The stopped capture stays immutable until the worker releases it.
            reportPending = true;
            reportReady.Set();
        }

        private void ReportLoop()
        {
            while (true)
            {
                reportReady.WaitOne();
                if (reportPending)
                {
                    try
                    {
                        log.Write("Benchmark start | id={0} | target={1} s | armed UTC={2:O}", id, Seconds, armedAt);
                        if (abortReason != null)
                            log.Write("Benchmark aborted | id={0} | completed intervals={1} | reason={2}", id, count, abortReason);
                        else
                            Report();
                    }
                    catch (Exception error) { reportError = error; }
                    finally { reportPending = false; }
                }
                if (stopping && !reportPending)
                    return;
            }
        }

        public void Dispose()
        {
            if (stopping)
                return;
            stopping = true;
            reportReady.Set();
            reporter.Join();
            reportReady.Dispose();
            if (reportError != null)
                Console.Error.WriteLine("ProteusVR benchmark report failed: " + reportError.Message);
        }

        private void Report()
        {
            double seconds = (double)totalTicks / Stopwatch.Frequency;
            string allocationRate = allocatedInWindow < 0 ? "unavailable" :
                (allocatedInWindow / (1048576.0 * seconds)).ToString("F3", CultureInfo.InvariantCulture);

            Array.Sort(intervals, 0, count);
            Array.Sort(excludingWait, 0, count);
            Array.Sort(drawBoth, 0, count);
            log.Write("Benchmark result | id={0} | status={1} | seconds={2:F3} | pairs={3} | pairsHz={4:F3} | p50Ms={5:F3} | p95Ms={6:F3} | p99Ms={7:F3} | maxMs={8:F3} | over8.33Ms={9} | withoutPoseWaitP95Ms={10:F3} | bothDrawsP95Ms={11:F3}",
                id, reportStatus, seconds, count, count / seconds, Percentile(intervals, 0.50), Percentile(intervals, 0.95),
                Percentile(intervals, 0.99), worstTicks * Milliseconds, overBudget, Percentile(excludingWait, 0.95),
                Percentile(drawBoth, 0.95));
            log.Write("Benchmark GC | id={0} | gen0/1/2={1}/{2}/{3} | main-thread allocated MiB/s={4}",
                id, gen0InWindow, gen1InWindow, gen2InWindow, allocationRate);
            log.Write("Benchmark boundary work | id={0} | arm={1:F3} ms (counter={2:F3}) | finish snapshot before signalling reporter={3:F3} ms (counter={4:F3})",
                id, armTicks * Milliseconds, startCounterTicks * Milliseconds, finishTicks * Milliseconds, endCounterTicks * Milliseconds);
            log.Write("Benchmark worst interval | id={0} | tick start at {1:F3} s", id, (double)worstAt / Stopwatch.Frequency);
            if (spacingCount > 0)
            {
                Array.Sort(submitSpacing, 0, spacingCount);
                Array.Sort(beforeSubmit, 0, submitCount);
                log.Write("Benchmark app pacing | id={0} | n={1} | submit spacing p50={2:F3} p95={3:F3} p99={4:F3} max={5:F3} ms | tick through submit p95={6:F3} ms | longest run over 8.33 ms={7}",
                    id, spacingCount, Percentile(submitSpacing, 0.50, spacingCount), Percentile(submitSpacing, 0.95, spacingCount),
                    Percentile(submitSpacing, 0.99, spacingCount), submitSpacing[spacingCount - 1] * Milliseconds,
                    Percentile(beforeSubmit, 0.95, submitCount), longestRun);
            }
            for (int i = 0; i < totals.Length; i++)
                if (totals[i] != 0)
                    log.Write("Benchmark CPU stage | id={0} | {1} | mean={2:F3} ms | in worst interval={3:F3} ms",
                        id, (VrPhase)i, totals[i] * Milliseconds / count, worst[i] * Milliseconds);
            if (timingQueries != 0 || traceQueryTicks != 0)
                log.Write("Benchmark timing query overhead | id={0} | query ticks={1} | aggregate={2:F3} ms | max per query tick={3:F3} ms | extra session trace queries={4:F3} ms",
                    id, timingQueries, (totals[(int)VrPhase.TimingQuery] - traceQueryTicks) * Milliseconds,
                    slowestQuery * Milliseconds, traceQueryTicks * Milliseconds);
            for (int eye = 0; eye < 2 && detailedCount > 0; eye++)
            {
                for (int pass = 0; pass < (int)VrDrawPass.Count; pass++)
                    log.Write("Benchmark sampled draw pass | id={0} | eye={1} | {2} | sampled ticks={3} | inclusive mean={4:F3} ms",
                        id, eye, (VrDrawPass)pass, detailedCount, drawPasses[eye, pass] * Milliseconds / detailedCount);
                log.Write("Benchmark sampled Batcher.Flush() calls | id={0} | eye={1} | mean={2:F2}",
                    id, eye, (double)flushCalls[eye] / detailedCount);
            }
            ReportCompositor(statsEnd);
            turns.Report(log, id);
        }

        private double Percentile(long[] sorted, double fraction, int sampleCount = 0)
        {
            return sorted[(int)Math.Ceiling((sampleCount == 0 ? count : sampleCount) * fraction) - 1] * Milliseconds;
        }

        private void ReportCompositor(Compositor_CumulativeStats end)
        {
            if (end.m_nPid != 0 && end.m_nPid == statsStart.m_nPid &&
                end.m_nNumFrameSubmits >= statsStart.m_nNumFrameSubmits &&
                end.m_nNumFramePresents >= statsStart.m_nNumFramePresents &&
                end.m_nNumDroppedFrames >= statsStart.m_nNumDroppedFrames &&
                end.m_nNumReprojectedFrames >= statsStart.m_nNumReprojectedFrames)
                log.Write("Benchmark compositor delta | id={0} | pid={1} | submits={2} | presents={3} | dropped={4} | reprojected={5}",
                    id, end.m_nPid, end.m_nNumFrameSubmits - statsStart.m_nNumFrameSubmits,
                    end.m_nNumFramePresents - statsStart.m_nNumFramePresents, end.m_nNumDroppedFrames - statsStart.m_nNumDroppedFrames,
                    end.m_nNumReprojectedFrames - statsStart.m_nNumReprojectedFrames);
            else
                log.Write("Benchmark compositor delta | id={0} | unavailable", id);
            if (statsStart.m_nPid != 0 || end.m_nPid != 0)
            {
                ReportCounterSnapshot("start", statsStart);
                ReportCounterSnapshot("end", end);
            }

            double pre = 0, post = 0, compositor = 0, total = 0, maxPre = 0;
            int repeated = 0, cpuReason = 0, gpuReason = 0, smoothed = 0, mispresented = 0;
            int noPresent = 0, async = 0, extraPrediction = 0, throttled = 0, scheduleSamples = 0, afterRenderStart = 0;
            ulong extraPresents = 0;
            double poseToReady = 0, readyToRenderStart = 0, clientInterval = 0;
            for (int i = 0; i < timingCount; i++)
            {
                var sample = timing[i];
                pre += sample.m_flPreSubmitGpuMs;
                post += sample.m_flPostSubmitGpuMs;
                compositor += sample.m_flCompositorRenderGpuMs;
                total += sample.m_flTotalRenderGpuMs;
                maxPre = Math.Max(maxPre, sample.m_flPreSubmitGpuMs);
                if (sample.m_nNumFramePresents > 1)
                {
                    repeated++;
                    extraPresents += sample.m_nNumFramePresents - 1;
                }
                if (sample.m_nNumMisPresented > 0) mispresented++;
                if ((sample.m_nReprojectionFlags & 0x01) != 0) cpuReason++;
                if ((sample.m_nReprojectionFlags & 0x02) != 0) gpuReason++;
                if ((sample.m_nReprojectionFlags & 0x08) != 0) smoothed++;
                if ((sample.m_nReprojectionFlags & 0x04) != 0) async++;
                if (sample.m_nNumFramePresents == 0) noPresent++;
                if ((sample.m_nReprojectionFlags & 0xF0) != 0) extraPrediction++;
                if ((sample.m_nReprojectionFlags & 0xF00) != 0) throttled++;
                float work = sample.m_flNewFrameReadyMs - sample.m_flNewPosesReadyMs;
                float gap = sample.m_flCompositorRenderStartMs - sample.m_flNewFrameReadyMs;
                if (work > 0 && !float.IsInfinity(work) && !float.IsNaN(gap) && !float.IsInfinity(gap) &&
                    sample.m_flCompositorRenderStartMs != 0 && sample.m_flClientFrameIntervalMs > 0 &&
                    !float.IsInfinity(sample.m_flClientFrameIntervalMs))
                {
                    scheduleSamples++;
                    poseToReady += work;
                    readyToRenderStart += gap;
                    clientInterval += sample.m_flClientFrameIntervalMs;
                    if (gap < 0) afterRenderStart++;
                }
            }
            if (timingCount == 0)
                log.Write("Benchmark compositor samples | id={0} | unavailable", id);
            else
                log.Write("Benchmark compositor samples | id={0} | n={1} | pre-submit GPU mean={2:F3} max={3:F3} ms | post-submit GPU mean={4:F3} ms | compositor GPU mean={5:F3} ms | total render GPU interval mean={6:F3} ms | repeated={7} mispresented={8} CPU reason={9} GPU reason={10} motion smoothing={11}",
                    id, timingCount, pre / timingCount, maxPre, post / timingCount, compositor / timingCount,
                    total / timingCount, repeated, mispresented, cpuReason, gpuReason, smoothed);
            if (timingCount != 0)
                log.Write("Benchmark compositor frame flags | id={0} | no presents={1} | extra prediction={2} | throttled={3} | async mode={4} | extra presents in sampled records={5}",
                    id, noPresent, extraPrediction, throttled, async, extraPresents);
            if (scheduleSamples > 0)
                log.Write("Benchmark compositor schedule | id={0} | n={1} | client interval mean={2:F3} ms | poses ready to second submit mean={3:F3} ms | second submit to compositor render start mean={4:F3} ms | second submit after render start={5}",
                    id, scheduleSamples, clientInterval / scheduleSamples, poseToReady / scheduleSamples,
                    readyToRenderStart / scheduleSamples, afterRenderStart);
        }

        private void ReportCounterSnapshot(string endpoint, Compositor_CumulativeStats stats)
        {
            log.Write("Benchmark compositor counters | id={0} | {1} pid={2} submits={3} presents={4} dropped={5} reprojected={6} | startup presents/dropped/reprojected={7}/{8}/{9} | loading={10}/{11}/{12} | timed out={13}/{14}/{15}",
                id, endpoint, stats.m_nPid, stats.m_nNumFrameSubmits, stats.m_nNumFramePresents, stats.m_nNumDroppedFrames, stats.m_nNumReprojectedFrames,
                stats.m_nNumFramePresentsOnStartup, stats.m_nNumDroppedFramesOnStartup, stats.m_nNumReprojectedFramesOnStartup,
                stats.m_nNumFramePresentsLoading, stats.m_nNumDroppedFramesLoading, stats.m_nNumReprojectedFramesLoading,
                stats.m_nNumFramePresentsTimedOut, stats.m_nNumDroppedFramesTimedOut, stats.m_nNumReprojectedFramesTimedOut);
        }
    }
}
