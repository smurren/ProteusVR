using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Proteus.Game;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Filing;
using Wuwei.Maths;

namespace ProteusVR
{
    internal sealed class TileBatchReplay
    {
        internal const string EnvironmentVariable = "PROTEUSVR_REUSE_TILE_BATCHES";
        private const int Capacity = 16384;
        internal static readonly Type Herb = typeof(GameWorld).Assembly.GetType("Proteus.World.Herb", true);
        internal static readonly Func<MapTile, WorldObject> Major =
            ReadField<MapTile, WorldObject>(AccessTools.Field(typeof(MapTile), "mMajorObjectInstance"));
        internal static readonly Func<MapTile, List<WorldObject>> Minor =
            ReadField<MapTile, List<WorldObject>>(AccessTools.Field(typeof(MapTile), "mMinorObjectInstantances"));
        private static readonly Func<WorldObject, float> Tweak = ReadField<WorldObject, float>(AccessTools.Field(Herb, "mTweakTime"));
        private static readonly FieldInfo LegacyHerb = AccessTools.Field(Herb, "oldStyleRender");
        private static readonly Action<MapTile> StockDrawTile = (Action<MapTile>)Delegate.CreateDelegate(
            typeof(Action<MapTile>), AccessTools.Method(typeof(MapTile), "DrawObjects"));
        [ThreadStatic] internal static TileBatchReplay Current;

        private struct Boundary
        {
            internal int End;
            internal MapTile StockTile;
        }

        private struct Quad
        {
            internal Vector3f A, B, C, D;
            internal Vector2f UvA, UvB, UvC, UvD;
            internal ColorF Color;
            internal bool UniformOverload;
        }

        private readonly Boundary[] boundaries = new Boundary[Capacity];
        private readonly Blitter[] blitters;
        private readonly Quad[] quads;
        private readonly PackedTileBatches packed;
        private readonly VegetationTileCatalog catalog;
        private readonly Vector3f[] positions = new Vector3f[4];
        private readonly Vector2f[] uvs = new Vector2f[4];
        private readonly ColorF[] colors = new ColorF[4];
        private GameWorld world;
        private bool rightEye, capturingTile, fallback;
        private bool replayed;
        private int season;
        private int boundaryCount, quadCount, reusableTiles;
        private long replayedPasses, fallbackPasses, replayedTiles, replayedQuads, stockTiles;
        private long replayedRuns;
        internal bool UsesPacked { get { return packed != null; } }
        internal bool UsesFastBillboards { get { return packed != null && packed.UsesFastBillboards; } }
        internal bool UsesCatalog { get { return catalog != null; } }
        internal VegetationTileCatalog Catalog { get { return catalog; } }

        internal TileBatchReplay(bool usePacked = false, bool fastBillboards = false, bool useCatalog = false)
        {
            if (usePacked)
            {
                packed = new PackedTileBatches(Capacity, fastBillboards);
                if (useCatalog)
                    catalog = new VegetationTileCatalog();
            }
            else
            {
                blitters = new Blitter[Capacity];
                quads = new Quad[Capacity];
            }
        }

        internal void PrepareCatalog(GameWorld current)
        {
            if (catalog != null)
                catalog.Prepare(current);
        }

        internal void ResetCatalog()
        {
            if (catalog != null)
                catalog.Reset();
        }

        internal static Func<T, TValue> ReadField<T, TValue>(FieldInfo field)
        {
            var read = new DynamicMethod("Read_" + field.Name, typeof(TValue), new[] { typeof(T) }, true);
            ILGenerator il = read.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            if (field.DeclaringType != typeof(T))
                il.Emit(OpCodes.Castclass, field.DeclaringType);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<T, TValue>)read.CreateDelegate(typeof(Func<T, TValue>));
        }

        internal void BeginEye(int eye)
        {
            rightEye = eye == 1;
            Current = this;
        }

        internal void EndPair()
        {
            Current = null;
            world = null;
            Array.Clear(boundaries, 0, boundaryCount);
            if (packed != null)
                packed.Clear();
            else
                Array.Clear(blitters, 0, quadCount);
            boundaryCount = quadCount = reusableTiles = 0;
            rightEye = capturingTile = fallback = replayed = false;
        }

        internal bool TryGetWorkload(out int tiles, out int quads)
        {
            tiles = reusableTiles + boundaryCount;
            quads = packed == null ? quadCount : packed.QuadCount;
            return replayed;
        }

        internal void Report(ProbeLog log)
        {
            log.Write("Tile batch reuse totals | replayed passes={0} | fallback passes={1} | reused tiles={2} | stock tiles={3} | replayed quads={4}",
                replayedPasses, fallbackPasses, replayedTiles, stockTiles, replayedQuads);
            if (packed != null)
                log.Write("Packed tile batch reuse totals | replayed runs={0} | fast batch lookups={1}",
                    replayedRuns, packed.FastAppends);
            if (UsesFastBillboards)
                log.Write("Fast tile billboards totals | optimized bottom anchors={0}", packed.FastBillboards);
            if (catalog != null)
                log.Write("Vegetation tile catalog totals | builds={0} | passes={1}", catalog.Builds, catalog.Passes);
        }

        private static bool Eligible(WorldObject item)
        {
            Type type = item.GetType();
            return type == TreeCanopyFacing.TreeType || (type == Herb && !(Tweak(item) > 0f));
        }

        private static bool Eligible(WorldObject major, List<WorldObject> minor)
        {
            if (major != null && !Eligible(major))
                return false;
            for (int i = 0; i < minor.Count; i++)
                if (!Eligible(minor[i]))
                    return false;
            return true;
        }

        // Runs at the entry to the stock active-tile loop, after the independent
        // critter draws. The stock update prepared the grid and tile lists.
        private static bool ReplayOrBegin(RealtimeObjectManager manager, GameWorld gameWorld)
        {
            TileBatchReplay replay = Current;
            if (replay == null || OcculusRift.OcculusMode != 0 || (bool)LegacyHerb.GetValue(null))
                return false;
            if (!replay.rightEye)
            {
                replay.fallback |= replay.world != null;
                replay.world = gameWorld;
                if (replay.packed != null)
                {
                    replay.season = gameWorld.CurrentSeason;
                    replay.packed.PrepareHerbs(gameWorld);
                    int activeTiles;
                    if (!replay.fallback && replay.catalog != null && replay.catalog.TryDraw(manager, gameWorld, replay, out activeTiles))
                    {
                        replay.reusableTiles = activeTiles - replay.boundaryCount;
                        replay.packed.Seal();
                        return true;
                    }
                }
                return false;
            }
            if (replay.world != gameWorld || replay.fallback || (replay.packed != null && !replay.packed.CanReplay()))
            {
                replay.fallbackPasses++;
                return false;
            }

            // The original loop still runs if capture was unavailable. Mixed
            // tiles retain their original draw at exactly the same boundary.
            replay.world = null;
            replay.ReplayTiles();
            replay.replayed = true;
            return true;
        }

        private static void DrawTile(MapTile tile)
        {
            TileBatchReplay replay = Current;
            if (replay == null || replay.rightEye || replay.world == null || replay.fallback)
            {
                StockDrawTile(tile);
                return;
            }
            WorldObject major = Major(tile);
            List<WorldObject> minor = Minor(tile);
            if (!Eligible(major, minor))
            {
                replay.DrawMixedTile(tile);
                return;
            }
            replay.reusableTiles++;
            if (major == null && minor.Count == 0)
                return;
            replay.capturingTile = true;
            try
            {
                if (replay.packed == null)
                    StockDrawTile(tile);
                else
                    replay.DrawEligibleTile(major, minor);
            }
            finally { replay.capturingTile = false; }
        }

        private void DrawMixedTile(MapTile tile)
        {
            if (!fallback)
            {
                if (packed != null)
                    packed.Seal();
                if (boundaryCount == boundaries.Length)
                    fallback = true;
                else
                    boundaries[boundaryCount++] = new Boundary {
                        End = packed == null ? quadCount : packed.RunCount, StockTile = tile
                    };
            }
            StockDrawTile(tile);
        }

        internal void DrawCatalogTile(MapTile tile, bool stock, WorldObject tree, List<VegetationTileCatalog.HerbDraw> herbs,
            int start, int end)
        {
            for (int i = start; !stock && i < end; i++)
                stock = Tweak(herbs[i].Object) > 0f;
            if (stock || fallback)
            {
                DrawMixedTile(tile);
                return;
            }

            capturingTile = true;
            try
            {
                if (tree != null)
                    tree.Draw();
                for (int i = start; i < end; i++)
                    packed.DrawCatalogHerb(herbs[i], season);
            }
            finally { capturingTile = false; }
        }

        private void DrawEligibleTile(WorldObject major, List<WorldObject> minor)
        {
            if (major != null)
                packed.DrawEligibleObject(major, season);
            for (int i = 0; i < minor.Count; i++)
                packed.DrawEligibleObject(minor[i], season);
        }

        private void ReplayTiles()
        {
            replayedPasses++;
            replayedTiles += reusableTiles;
            stockTiles += boundaryCount;
            replayedQuads += packed == null ? quadCount : packed.QuadCount;
            int end = packed == null ? quadCount : packed.RunCount;
            if (packed != null)
                replayedRuns += end;
            int start = 0;
            for (int i = 0; i < boundaryCount; i++)
            {
                Boundary boundary = boundaries[i];
                ReplayRange(start, boundary.End);
                StockDrawTile(boundary.StockTile);
                start = boundary.End;
            }
            ReplayRange(start, end);
        }

        private void ReplayRange(int start, int end)
        {
            if (packed != null)
                packed.Replay(start, end);
            else
                for (int i = start; i < end; i++)
                    Append(blitters[i], ref quads[i]);
        }

        private void Append(Blitter blitter, ref Quad quad)
        {
            positions[0] = quad.A;
            positions[1] = quad.B;
            positions[2] = quad.C;
            positions[3] = quad.D;
            uvs[0] = quad.UvA;
            uvs[1] = quad.UvB;
            uvs[2] = quad.UvC;
            uvs[3] = quad.UvD;
            if (quad.UniformOverload)
                blitter.Draw(positions, uvs, quad.Color);
            else
            {
                colors[0] = colors[1] = colors[2] = colors[3] = quad.Color;
                blitter.Draw(positions, uvs, colors);
            }
        }

        private void Record(Blitter blitter, Vector3f[] verts, Vector2f[] texcoords, ColorF color, bool uniformOverload)
        {
            if (packed != null)
            {
                packed.BeforeAppend(blitter);
                return;
            }
            if (quadCount == quads.Length)
            {
                fallback = true;
                return;
            }
            blitters[quadCount] = blitter;
            quads[quadCount++] = new Quad {
                A = verts[0], B = verts[1], C = verts[2], D = verts[3],
                UvA = texcoords[0], UvB = texcoords[1], UvC = texcoords[2], UvD = texcoords[3],
                Color = color, UniformOverload = uniformOverload
            };
        }

        private static void RecordArrayDraw(Blitter blitter, Vector3f[] verts, Vector2f[] texcoords, ColorF[] color)
        {
            TileBatchReplay replay = Current;
            if (replay != null && replay.capturingTile && !replay.fallback)
                replay.Record(blitter, verts, texcoords, color[0], false);
            blitter.Draw(verts, texcoords, color);
        }

        private static void RecordUniformDraw(Blitter blitter, Vector3f[] verts, Vector2f[] texcoords, ColorF color)
        {
            TileBatchReplay replay = Current;
            if (replay != null && replay.capturingTile && !replay.fallback)
                replay.Record(blitter, verts, texcoords, color, true);
            blitter.Draw(verts, texcoords, color);
        }

        internal static void BeforeBlitterFlush(Blitter __instance)
        {
            TileBatchReplay replay = Current;
            if (replay != null && replay.capturingTile)
                replay.packed.BeforeFlush(__instance);
        }

        internal static bool StockHerbVisibility(bool stock)
        {
            TileBatchReplay replay = Current;
            return stock && (replay == null || !replay.packed.SkipStockHerbVisibility);
        }

        internal static bool CanUsePreparedHerbBasis()
        {
            TileBatchReplay replay = Current;
            return replay != null && replay.capturingTile && replay.packed.SkipStockHerbVisibility;
        }

        internal static bool BeforeBottomAnchor(ColorF __0, Rectangle __1, TextureHandle __2,
            Vector3f __3, float __4, float __5, Vector3f __6, Vector3f __7)
        {
            TileBatchReplay replay = Current;
            return replay == null || !replay.capturingTile || replay.fallback || replay.packed.Failed ||
                !replay.packed.TryAppendBottomAnchor(__0, __1, __2, __3, __4, __5, __6, __7);
        }

        internal static bool BeforeArrayBatch(Batcher __instance, long __0, Vector3f[] __1, Vector2f[] __2, ColorF[] __3)
        {
            TileBatchReplay replay = Current;
            if (replay == null || !replay.capturingTile || replay.fallback || replay.packed.Failed)
                return true;
            bool alpha = __3[0].A < 1f || __3[1].A < 1f || __3[2].A < 1f || __3[3].A < 1f;
            Blitter blitter = replay.packed.FindExisting(__instance, __0, alpha);
            if (blitter == null)
                return true;
            replay.packed.BeforeAppend(blitter);
            blitter.Draw(__1, __2, __3);
            return false;
        }

        internal static bool BeforeUniformBatch(Batcher __instance, TextureHandle __0, Vector3f[] __1, Vector2f[] __2, ColorF __3)
        {
            TileBatchReplay replay = Current;
            if (replay == null || !replay.capturingTile || replay.fallback || replay.packed.Failed)
                return true;
            Blitter blitter = replay.packed.FindExisting(__instance, __0.crc, __3.A < 1f);
            if (blitter == null)
                return true;
            replay.packed.BeforeAppend(blitter);
            blitter.Draw(__1, __2, __3);
            return false;
        }

        private static void FinishCapture()
        {
            TileBatchReplay replay = Current;
            if (replay != null && !replay.rightEye && replay.packed != null)
                replay.packed.Seal();
        }

        internal static IEnumerable<CodeInstruction> CaptureBlitter(IEnumerable<CodeInstruction> instructions)
        {
            var arrayDraw = AccessTools.Method(typeof(Blitter), "Draw",
                new[] { typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) });
            var uniformDraw = AccessTools.Method(typeof(Blitter), "Draw",
                new[] { typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF) });
            int calls = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                string replacement = instruction.Calls(arrayDraw) ? "RecordArrayDraw" :
                    instruction.Calls(uniformDraw) ? "RecordUniformDraw" : null;
                if (replacement != null)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(TileBatchReplay), replacement);
                    calls++;
                }
                yield return instruction;
            }
            if (calls != 1)
                throw new InvalidOperationException("Unexpected stock tile batch append.");
        }

        internal static IEnumerable<CodeInstruction> ReplayActiveTiles(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var stockDraw = AccessTools.Method(typeof(MapTile), "DrawObjects");
            var mask = AccessTools.Field(typeof(RealtimeObjectManager), "mActiveArea");
            int tileDraw = code.FindIndex(instruction => instruction.Calls(stockDraw));
            var maskReads = Enumerable.Range(0, code.Count).Where(i => code[i].LoadsField(mask)).ToArray();
            if (tileDraw < 0 || code.FindLastIndex(instruction => instruction.Calls(stockDraw)) != tileDraw ||
                maskReads.Length != 3 || maskReads[0] >= tileDraw || maskReads[1] <= tileDraw)
                throw new InvalidOperationException("Unexpected stock active-tile loop.");
            int start = code.FindLastIndex(maskReads[0], instruction =>
                instruction.opcode == OpCodes.Stloc_0) - 1;
            int exit = code.FindIndex(maskReads[2], instruction =>
                instruction.opcode == OpCodes.Br_S || instruction.opcode == OpCodes.Br);
            if (start < 0 || code[start].opcode != OpCodes.Ldc_I4_0 || exit < 0 ||
                !(code[exit].operand is Label) || !code.Skip(exit + 1).Any(instruction => instruction.labels.Contains((Label)code[exit].operand)))
                throw new InvalidOperationException("Unexpected stock active-tile loop boundaries.");

            code[tileDraw].opcode = OpCodes.Call;
            code[tileDraw].operand = AccessTools.Method(typeof(TileBatchReplay), "DrawTile");
            var finish = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TileBatchReplay), "FinishCapture"));
            finish.MoveLabelsFrom(code[exit]).MoveBlocksFrom(code[exit]);
            code.Insert(exit, finish);
            var loadManager = new CodeInstruction(OpCodes.Ldarg_0);
            loadManager.MoveLabelsFrom(code[start]).MoveBlocksFrom(code[start]);
            code.InsertRange(start, new[] {
                loadManager, new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TileBatchReplay), "ReplayOrBegin")),
                new CodeInstruction(OpCodes.Brtrue, code[exit + 1].operand)
            });
            return code;
        }
    }
}
