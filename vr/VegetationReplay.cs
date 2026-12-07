using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Maths;

namespace ProteusVR
{
    // Capture the audited bottom-anchored draws after the stock Batcher selects
    // its destination. Replay into that same Blitter in the matching draw slot.
    internal sealed class VegetationReplay
    {
        internal const string EnvironmentVariable = "PROTEUSVR_REUSE_VEGETATION";
        internal const int MaxDraws = 16384, MaxQuads = 16384;
        private const int Corners = 4;
        [ThreadStatic] internal static VegetationReplay Current;

        private struct Draw
        {
            internal WorldObject Object;
            internal Vector3f Position;
            internal float CutoffIn, CutoffOut;
            internal int StartQuad, EndQuad;
        }

        private struct Quad
        {
            internal Vector3f A, B, C, D;
            internal Vector2f UvA, UvB, UvC, UvD;
            internal ColorF Color;
        }

        private readonly Draw[] draws = new Draw[MaxDraws];
        private readonly Blitter[] blitters = new Blitter[MaxQuads];
        private readonly Quad[] quads = new Quad[MaxQuads];
        private readonly Vector3f[] drawPositions = new Vector3f[Corners];
        private readonly Vector2f[] drawUvs = new Vector2f[Corners];
        private readonly ColorF[] drawColors = new ColorF[Corners];
        private int drawCount, quadCount, nextDraw;
        private bool rightEye, recording, fallback;
        private long pairs, fallbackPairs, replayedDraws, replayedQuads;

        internal void BeginEye(int eye)
        {
            rightEye = eye == 1;
            Current = this;
        }

        // A different draw order or input falls back to the original methods for the
        // remainder of the pair. Stock CPU visibility uses the shared gameplay camera.
        internal bool BeginDraw(WorldObject owner, ref float cutoff, out bool capture)
        {
            capture = false;
            if (fallback)
                return true;

            Vector3f position = owner.Position;
            if (!rightEye)
            {
                if (drawCount == draws.Length || recording)
                {
                    fallback = true;
                    return true;
                }
                draws[drawCount] = new Draw {
                    Object = owner, Position = position, CutoffIn = cutoff, StartQuad = quadCount
                };
                capture = recording = true;
                return true;
            }

            Draw draw = nextDraw == drawCount ? default(Draw) : draws[nextDraw];
            if (draw.Object != owner || draw.CutoffIn != cutoff ||
                draw.Position.X != position.X || draw.Position.Y != position.Y || draw.Position.Z != position.Z)
            {
                fallback = true;
                return true;
            }

            nextDraw++;
            cutoff = draw.CutoffOut;
            replayedDraws++;
            replayedQuads += draw.EndQuad - draw.StartQuad;
            for (int i = draw.StartQuad; i < draw.EndQuad; i++)
                ReplayQuad(blitters[i], ref quads[i]);
            return false;
        }

        internal void EndDraw(float cutoff)
        {
            draws[drawCount].CutoffOut = cutoff;
            draws[drawCount].EndQuad = quadCount;
            drawCount++;
            recording = false;
        }

        private void ReplayQuad(Blitter blitter, ref Quad quad)
        {
            drawPositions[0] = quad.A;
            drawPositions[1] = quad.B;
            drawPositions[2] = quad.C;
            drawPositions[3] = quad.D;
            drawUvs[0] = quad.UvA;
            drawUvs[1] = quad.UvB;
            drawUvs[2] = quad.UvC;
            drawUvs[3] = quad.UvD;
            drawColors[0] = drawColors[1] = drawColors[2] = drawColors[3] = quad.Color;
            blitter.Draw(drawPositions, drawUvs, drawColors);
        }

        private void CaptureQuad(Blitter blitter, Vector3f[] verts, Vector2f[] texcoords, ColorF[] tint)
        {
            if (quadCount == quads.Length)
            {
                fallback = true;
                return;
            }
            // Both audited paths reach SimpleBB.DrawBottomAnchor. It writes
            // the same tint to each of its four corners.
            blitters[quadCount] = blitter;
            quads[quadCount++] = new Quad {
                A = verts[0], B = verts[1], C = verts[2], D = verts[3],
                UvA = texcoords[0], UvB = texcoords[1], UvC = texcoords[2], UvD = texcoords[3], Color = tint[0]
            };
        }

        private static void DrawAndCapture(Blitter blitter, Vector3f[] verts, Vector2f[] texcoords, ColorF[] tint)
        {
            VegetationReplay current = Current;
            if (current != null && current.recording && !current.fallback)
                current.CaptureQuad(blitter, verts, texcoords, tint);
            blitter.Draw(verts, texcoords, tint);
        }

        internal static IEnumerable<CodeInstruction> CaptureBlitter(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(Blitter), "Draw",
                new[] { typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) });
            var capture = AccessTools.Method(typeof(VegetationReplay), "DrawAndCapture");
            int calls = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = capture;
                    calls++;
                }
                yield return instruction;
            }
            if (calls != 1)
                throw new InvalidOperationException("Unexpected vegetation batch append.");
        }

        internal void EndPair()
        {
            Current = null;
            if (rightEye)
            {
                pairs++;
                if (fallback || nextDraw != drawCount)
                    fallbackPairs++;
            }
            // In an exceptional left draw, the current entry can be uncommitted.
            Array.Clear(draws, 0, drawCount + (recording ? 1 : 0));
            Array.Clear(blitters, 0, quadCount);
            drawCount = quadCount = nextDraw = 0;
            rightEye = recording = fallback = false;
        }

        internal void Report(ProbeLog log)
        {
            log.Write("Vegetation reuse totals | rendered pairs={0} | fallback pairs={1} | replayed draws={2} | replayed quads={3}",
                pairs, fallbackPairs, replayedDraws, replayedQuads);
        }
    }
}
