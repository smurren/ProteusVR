using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MonoSource;
using Wuwei.Core;

namespace ProteusVR
{
    // Each audited draw consumes the original RNG on the left and replays those samples
    // on the right. Gameplay and background threads keep using the original RNG methods.
    internal sealed class RenderRandom
    {
        [ThreadStatic] internal static RenderRandom Current;

        private struct Sample
        {
            internal MonoRandom Source;
            internal bool Integer;
            internal float Min, Max;
            internal double Value;
        }

        private readonly List<Sample> samples = new List<Sample>(256);
        private int next;
        private bool replay;
        internal VrProfile Profile { get; set; }

        private long ProfileStart() { return Profile == null ? 0 : Profile.Start(); }
        private void ProfileEnd(long started)
        {
            if (started != 0)
                Profile.End(replay ? VrPhase.RandomReplay : VrPhase.RandomRecord, started);
        }

        internal void Begin(bool rightEye)
        {
            replay = rightEye;
            next = 0;
            if (!replay)
                samples.Clear();
        }

        internal void Finish()
        {
            if (replay && next != samples.Count)
                throw new InvalidOperationException("Eye draws diverged in the number of render RNG calls.");
        }

        private double Replay(MonoRandom source, bool integer, float min, float max)
        {
            if (next == samples.Count)
                throw new InvalidOperationException("The right eye requested an extra render RNG sample.");
            Sample sample = samples[next++];
            if (sample.Source != source || sample.Integer != integer || sample.Min != min || sample.Max != max)
                throw new InvalidOperationException("Eye draws diverged in the sequence of render RNG calls.");
            return sample.Value;
        }

        internal static int Next(MonoRandom source, int max)
        {
            if (Current == null)
                return source.Next(max);
            long started = Current.ProfileStart();
            if (Current.replay)
            {
                int sample = (int)Current.Replay(source, true, 0, max);
                Current.ProfileEnd(started);
                return sample;
            }
            int value = source.Next(max);
            Current.samples.Add(new Sample { Source = source, Integer = true, Max = max, Value = value });
            Current.ProfileEnd(started);
            return value;
        }

        internal static int NextBetween(MonoRandom source, int min, int max)
        {
            if (Current == null)
                return source.Next(min, max);
            long started = Current.ProfileStart();
            if (Current.replay)
            {
                int sample = (int)Current.Replay(source, true, min, max);
                Current.ProfileEnd(started);
                return sample;
            }
            int value = source.Next(min, max);
            Current.samples.Add(new Sample { Source = source, Integer = true, Min = min, Max = max, Value = value });
            Current.ProfileEnd(started);
            return value;
        }

        internal static float Range(WwRandom source, float min, float max)
        {
            if (Current == null)
                return source.RandomInRange(min, max);
            long started = Current.ProfileStart();
            if (Current.replay)
            {
                float sample = (float)Current.Replay(source, false, min, max);
                Current.ProfileEnd(started);
                return sample;
            }
            float value = source.RandomInRange(min, max);
            Current.samples.Add(new Sample { Source = source, Min = min, Max = max, Value = value });
            Current.ProfileEnd(started);
            return value;
        }

        internal static IEnumerable<CodeInstruction> ReplaceCalls(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            bool blackout = original.Name == "DrawBlackout";
            bool sparks = original.Name == "DrawSparks";
            MethodInfo from = blackout
                ? AccessTools.Method(typeof(WwRandom), "RandomInRange", new[] { typeof(float), typeof(float) })
                : AccessTools.Method(typeof(MonoRandom), "Next", sparks
                    ? new[] { typeof(int), typeof(int) } : new[] { typeof(int) });
            MethodInfo to = AccessTools.Method(typeof(RenderRandom), blackout ? "Range" : sparks ? "NextBetween" : "Next");
            int expected = sparks ? 4 : original.Name == "DrawTail" ? 2 : 1;
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(from))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = to;
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced != expected)
                throw new InvalidOperationException("Unexpected render RNG call count in " + original);
        }
    }
}
