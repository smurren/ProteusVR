using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ProteusVR.OpenVrProbe;
using Valve.VR;

namespace ProteusVR
{
    internal sealed class VrStallTrace
    {
        internal const string EnvironmentVariable = "PROTEUSVR_TRACE_STALLS";
        private const int Before = 8, After = 3, LimitPerMode = 8, EventSpacing = 30, NativeHistory = 20;
        private const int ExtendedHistory = 128;
        private const uint PredictionMask = 0xF0;
        private static readonly double ToMs = 1000.0 / Stopwatch.Frequency;
        private readonly long start = Stopwatch.GetTimestamp();
        private readonly Frame[] recent = new Frame[ExtendedHistory];
        private readonly Event[] events = new Event[2 * LimitPerMode + 1];
        private readonly Event walkHistory = new Event(ExtendedHistory, ExtendedHistory);
        private readonly Event entryHistory = new Event(ExtendedHistory, ExtendedHistory);
        private Frame frame;
        private Event pending;
        private int recentCount, next, eventCount, inside, outside, lastEvent = -EventSpacing;
        private int pairs, totalLong, totalWaiting, totalDrawing;
        private bool ready;
        private bool havePredictionSample, previousExtra, savedEntry, savedWalkHistory;
        private long lastSubmit, cycleTicks, queryTicks, maxQuery;
        private ulong waitStart;

        private struct Frame
        {
            internal int Pair, Gen0, Tiles, Quads;
            internal bool Benchmark, PredictionEntry;
            internal long Start, PoseAt, SubmitAt, Interval, Spacing, Pose, Update, Draw, Submit, Diagnostics;
            internal ulong CycleStart, Cycles, PoseCycles;
            internal float View, Body, StickX;
            internal uint RenderId, GameId;
            internal EVRCompositorError? Prediction;
        }

        private sealed class Event
        {
            internal readonly Frame[] Context;
            internal readonly Compositor_FrameTiming[] History;
            internal int Count, Center, NativeCount;

            internal Event(int before = Before, int history = NativeHistory)
            {
                Context = new Frame[before + 1 + After];
                History = new Compositor_FrameTiming[history];
            }
        }

        internal VrStallTrace()
        {
            for (int i = 0; i < events.Length; i++)
                events[i] = new Event();
        }

        internal bool Collecting { get { return frame.Start != 0; } }
        internal bool InBenchmark { get { return frame.Benchmark; } }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

        private readonly IntPtr thread = GetCurrentThread();

        private ulong Cycles()
        {
            long started = Stopwatch.GetTimestamp();
            ulong value;
            bool available = QueryThreadCycleTime(thread, out value);
            cycleTicks += Stopwatch.GetTimestamp() - started;
            return available ? value : 0;
        }

        private static ulong Delta(ulong start, ulong end) { return start != 0 && end >= start ? end - start : 0; }

        internal void Begin(long now, bool island, bool benchmark)
        {
            ulong cycles = ready || island ? Cycles() : 0;
            if (ready)
            {
                frame.Interval = now - frame.Start;
                frame.Cycles = Delta(frame.CycleStart, cycles);
                Commit();
            }
            if (!benchmark)
                havePredictionSample = false;
            frame = island ? new Frame { Start = now, CycleStart = cycles, Benchmark = benchmark, Tiles = -1, Quads = -1 } : default(Frame);
            ready = false;
        }

        internal void PoseStart() { waitStart = Cycles(); }
        internal void PoseEnd(long called)
        {
            frame.PoseAt = called - frame.Start;
            frame.PoseCycles = Delta(waitStart, Cycles());
        }

        internal void View(float body, float view, float stickX)
        {
            frame.Body = body;
            frame.View = view;
            frame.StickX = stickX;
        }

        internal void Workload(int tiles, int quads) { frame.Tiles = tiles; frame.Quads = quads; }

        // Use the existing decimated benchmark query. The returned runtime record is
        // delayed, so the observed edge identifies a neighborhood, not an app tick.
        internal void ObservePrediction(Compositor_FrameTiming sample)
        {
            if (!Collecting || !frame.Benchmark || savedEntry)
                return;
            bool extra = (sample.m_nReprojectionFlags & PredictionMask) != 0;
            frame.PredictionEntry = havePredictionSample && !previousExtra && extra;
            previousExtra = extra;
            havePredictionSample = true;
        }

        internal void Stage(VrPhase phase, long duration)
        {
            switch (phase)
            {
                case VrPhase.Update: frame.Update += duration; break;
                case VrPhase.WaitGetPoses: frame.Pose += duration; break;
                case VrPhase.LeftOriginalDraw:
                case VrPhase.RightOriginalDraw: frame.Draw += duration; break;
                case VrPhase.Submit: frame.Submit += duration; break;
                case VrPhase.TimingQuery: frame.Diagnostics += duration; break;
            }
        }

        internal long End(VrSession session, bool eligible, long submitAt)
        {
            if (!eligible || !Collecting)
            {
                lastSubmit = 0;
                recentCount = next = 0;
                pending = null;
                return 0;
            }

            ready = true;
            frame.Pair = ++pairs;
            frame.Gen0 = GC.CollectionCount(0);
            frame.SubmitAt = submitAt;
            frame.Spacing = lastSubmit == 0 ? 0 : submitAt - lastSubmit;
            lastSubmit = submitAt;
            long earlierQueries = queryTicks;

            // Query after submission and companion presentation, only around retained stalls.
            // An interval first discovered at the next tick cannot recover its earlier pose IDs.
            bool samplePose = pending != null && pending.Count - pending.Center <= After;
            if (samplePose || (CanSave() && LongStage(frame)) || (pending == null && frame.PredictionEntry))
            {
                long started = Stopwatch.GetTimestamp();
                frame.Prediction = session.ReadPosePredictionIds(out frame.RenderId, out frame.GameId);
                RecordQuery(started);
            }
            if (pending != null && pending.Count - pending.Center == After)
            {
                long started = Stopwatch.GetTimestamp();
                pending.NativeCount = session.ReadRecentTimings(pending.History);
                RecordQuery(started);
            }
            return queryTicks - earlierQueries;
        }

        private void RecordQuery(long started)
        {
            long elapsed = Stopwatch.GetTimestamp() - started;
            frame.Diagnostics += elapsed;
            queryTicks += elapsed;
            maxQuery = Math.Max(maxQuery, elapsed);
        }

        private bool CanSave()
        {
            return pending == null && frame.Pair - lastEvent >= EventSpacing &&
                (frame.Benchmark ? inside : outside) < LimitPerMode;
        }

        private static bool LongStage(Frame value)
        {
            return value.Pose * ToMs >= 6 || value.Draw * ToMs >= 9 || value.Spacing * ToMs >= 12.5;
        }

        private void Commit()
        {
            bool slow = frame.Interval * ToMs >= 12.5 || LongStage(frame);
            if (slow)
            {
                totalLong++;
                if (frame.Pose * ToMs >= 6) totalWaiting++;
                if (frame.Draw * ToMs >= 9) totalDrawing++;
            }
            if (pending != null)
            {
                pending.Context[pending.Count++] = frame;
                if (pending.Count - pending.Center > After)
                    pending = null;
            }
            if (pending == null && frame.PredictionEntry && !savedEntry)
            {
                savedEntry = true;
                Save(entryHistory);
            }
            else if (slow && CanSave())
            {
                lastEvent = frame.Pair;
                if (frame.Benchmark) inside++;
                else outside++;
                bool longer = !frame.Benchmark && !savedWalkHistory && frame.Pose * ToMs >= 6;
                if (longer) savedWalkHistory = true;
                Save(longer ? walkHistory : events[eventCount]);
            }
            recent[next] = frame;
            next = (next + 1) % recent.Length;
            recentCount = Math.Min(recentCount + 1, recent.Length);
        }

        private void Save(Event entry)
        {
            pending = events[eventCount++] = entry;
            int count = Math.Min(recentCount, entry.Context.Length - 1 - After);
            for (int i = 0; i < count; i++)
                entry.Context[i] = recent[(next + recent.Length - count + i) % recent.Length];
            entry.Center = count;
            entry.Count = count + 1;
            entry.Context[count] = frame;
        }

        internal void Report(ProbeLog log)
        {
            log.Write("Session stall summary | eligible pairs={0} | completed intervals with stalls={1} (pose={2} draw={3}) | saved outside benchmark={4} inside={5} | cycle queries total={6:F3} ms | event OpenVR queries total={7:F3} ms max call={8:F3} ms | saved prediction entry={9}",
                pairs, totalLong, totalWaiting, totalDrawing, outside, inside, cycleTicks * ToMs, queryTicks * ToMs, maxQuery * ToMs, savedEntry);
            for (int i = 0; i < eventCount; i++)
            {
                Event entry = events[i];
                Frame center = entry.Context[entry.Center];
                log.Write("Session stall event | pair={0} | at={1:F3} s since trace start | in benchmark={2} | nearby runtime records={3} | kind={4}",
                    center.Pair, (center.Start - start) * ToMs / 1000.0, center.Benchmark, entry.NativeCount,
                    entry == entryHistory ? "observed prediction entry" : "stall");
                for (int j = 0; j < entry.Count; j++)
                {
                    Frame sample = entry.Context[j];
                    string prediction = !sample.Prediction.HasValue ? "unsampled" :
                        sample.Prediction.Value == EVRCompositorError.None ? sample.RenderId + "/" + sample.GameId : sample.Prediction.Value.ToString();
                    log.WriteFile("Session stall context | event pair={0} pair={1} | interval={2:F3} submit spacing={3:F3} pose={4:F3} update={5:F3} both draws={6:F3} submit={7:F3} diagnostics={8:F3} ms | thread cycles interval={9} pose={10} | body={11:F2} view={12:F2} stick X={13:F3} | tiles={14} quads={15} gen0 count={16} | target pose IDs render/game={17} | from tick start: pose call={18:F3} submit complete={19:F3} ms | tick start relative to event={20:F3} ms",
                        center.Pair, sample.Pair, sample.Interval * ToMs, sample.Spacing * ToMs, sample.Pose * ToMs, sample.Update * ToMs,
                        sample.Draw * ToMs, sample.Submit * ToMs, sample.Diagnostics * ToMs, sample.Cycles, sample.PoseCycles,
                        sample.Body, sample.View, sample.StickX, sample.Tiles, sample.Quads, sample.Gen0, prediction,
                        sample.PoseAt * ToMs, (sample.SubmitAt - sample.Start) * ToMs, (sample.Start - center.Start) * ToMs);
                }
                for (int j = 0; j < entry.NativeCount; j++)
                {
                    Compositor_FrameTiming native = entry.History[j];
                    log.WriteFile("Session stall runtime | event pair={0} | index={1} time={2:F6} s presents={3} mispresented={4} dropped={5} flags=0x{6:X} | pose call={7:F3} pose ready={8:F3} second submit={9:F3} render start={10:F3} ms | pre-submit GPU={11:F3} ms | submit call={12:F3} present call={13:F3} wait for present={14:F3} compositor idle={15:F3} ms | ready-for-use vsyncs={16} vsyncs to first view={17}",
                        center.Pair, native.m_nFrameIndex, native.m_flSystemTimeInSeconds, native.m_nNumFramePresents, native.m_nNumMisPresented,
                        native.m_nNumDroppedFrames, native.m_nReprojectionFlags, native.m_flWaitGetPosesCalledMs, native.m_flNewPosesReadyMs,
                        native.m_flNewFrameReadyMs, native.m_flCompositorRenderStartMs, native.m_flPreSubmitGpuMs, native.m_flSubmitFrameMs,
                        native.m_flPresentCallCpuMs, native.m_flWaitForPresentCpuMs, native.m_flCompositorIdleCpuMs,
                        native.m_nNumVSyncsReadyForUse, native.m_nNumVSyncsToFirstView);
                }
            }
        }
    }
}
