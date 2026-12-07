using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Proteus.World;
using Wuwei.Maths;

namespace ProteusVR
{
    internal static class AdaptiveCanopy
    {
        private static readonly ConditionalWeakTable<WorldObject, Crown> crowns = new ConditionalWeakTable<WorldObject, Crown>();
        private static int pair, prepared, unprotected, bases, reused, near, blended;

        private sealed class Crown
        {
            internal Vector3f Center;
            internal float RadiusSquared;
            internal int Pair = -1;
            internal Vector3f Right, Up, Blend;
            internal bool HasBasis;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.GetDeclaredConstructors(TreeCanopyFacing.TreeType).Single(),
                postfix: new HarmonyMethod(typeof(AdaptiveCanopy), "Prepare"));
        }

        private static readonly Func<WorldObject, IList> Clumps =
            TileBatchReplay.ReadField<WorldObject, IList>(AccessTools.Field(TreeCanopyFacing.TreeType, "mFoliagePositions"));
        private static readonly Func<WorldObject, int, Vector3f> ClumpPosition = ReadPosition();

        private static Func<WorldObject, int, Vector3f> ReadPosition()
        {
            var tree = TreeCanopyFacing.TreeType;
            var field = AccessTools.Field(tree, "mFoliagePositions");
            var item = AccessTools.PropertyGetter(field.FieldType, "Item");
            var method = new DynamicMethod("ReadCrownClumpPosition", typeof(Vector3f),
                new[] { typeof(WorldObject), typeof(int) }, true);
            var il = method.GetILGenerator();
            var clump = il.DeclareLocal(item.ReturnType);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, tree);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, item);
            il.Emit(OpCodes.Stloc, clump);
            il.Emit(OpCodes.Ldloca, clump);
            il.Emit(OpCodes.Call, AccessTools.PropertyGetter(item.ReturnType, "Pos"));
            il.Emit(OpCodes.Ret);
            return (Func<WorldObject, int, Vector3f>)method.CreateDelegate(typeof(Func<WorldObject, int, Vector3f>));
        }

        private static void Prepare(WorldObject __instance, float ___mFoliageSize)
        {
            IList clumps = Clumps(__instance);
            if (clumps == null || clumps.Count == 0)
                return;
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < clumps.Count; i++)
            {
                Vector3f offset = ClumpPosition(__instance, i);
                x += offset.X;
                y += offset.Y;
                z += offset.Z;
            }
            float centerX = (float)(x / clumps.Count), centerY = (float)(y / clumps.Count);
            float extentSquared = 0f;
            for (int i = 0; i < clumps.Count; i++)
            {
                Vector3f offset = ClumpPosition(__instance, i);
                float dx = offset.X - centerX, dy = offset.Y - centerY;
                extentSquared = Math.Max(extentSquared, dx * dx + dy * dy);
            }
            float trunkOffsetSquared = centerX * centerX + centerY * centerY;
            float halfSize = ___mFoliageSize * 0.5f;
            float radius = Math.Max((float)Math.Sqrt(extentSquared) + halfSize,
                (float)Math.Sqrt(trunkOffsetSquared) + __instance.CollisionRadius);
            crowns.Add(__instance, new Crown {
                Center = new Vector3f(centerX, centerY, (float)(z / clumps.Count) + halfSize),
                RadiusSquared = radius * radius
            });
            Interlocked.Increment(ref prepared);
            if (trunkOffsetSquared >= __instance.CollisionRadius * __instance.CollisionRadius)
                Interlocked.Increment(ref unprotected);
        }

        internal static void BeginPair() { pair++; }

        internal static bool TryBasis(WorldObject tree, float slope, Vector3 eye, out Vector3f right,
            out Vector3f up, out Vector3f blend)
        {
            Crown crown;
            if (!crowns.TryGetValue(tree, out crown))
            {
                right = up = blend = default(Vector3f);
                return false;
            }
            if (crown.Pair != pair)
            {
                PrepareBasis(crown, tree.Position, slope, eye);
                crown.Pair = pair;
            }
            else
                reused++;
            right = crown.Right;
            up = crown.Up;
            blend = crown.Blend;
            return crown.HasBasis;
        }

        private static void PrepareBasis(Crown crown, Vector3f origin, float slope, Vector3 eye)
        {
            var center = new Vector2(origin.X + crown.Center.X, origin.Y + crown.Center.Y);
            crown.Blend = default(Vector3f);
            float dx = center.X - eye.X, dy = center.Y - eye.Y;
            float weight = SharedWeight(dx * dx + dy * dy, origin.Z + crown.Center.Z - eye.Z,
                crown.RadiusSquared);
            if (weight < 1f)
            {
                crown.HasBasis = false;
                if (weight == 0f)
                    near++;
                else
                {
                    crown.Blend = new Vector3f(center.X, center.Y, weight);
                    blended++;
                }
                return;
            }
            Vector3f facing = TreeCanopyFacing.Direction(center, eye, slope);
            Vector3f right = facing.CrossProduct(Vector3f.UnitZ);
            right.Normalize();
            Vector3f up = right.CrossProduct(facing);
            up.Normalize();
            crown.Right = right;
            crown.Up = up;
            crown.HasBasis = true;
            bases++;
        }

        internal static float SharedWeight(float runSquared, float rise, float radiusSquared)
        {
            const float nearSquared = 1.5f * 1.5f, farSquared = 3.5f * 3.5f;
            if (runSquared <= nearSquared * radiusSquared)
                return 0f;
            // Enlarge the independent/blend region for steep views. Horizontal
            // clearance still controls admission, including directly overhead.
            const float maxElevationScaleSquared = 2.25f;
            if (runSquared >= farSquared * maxElevationScaleSquared * radiusSquared)
                return 1f;
            float riseSquared = rise * rise;
            float scaleSquared = 1f + (maxElevationScaleSquared - 1f) * riseSquared / (runSquared + riseSquared);
            float range = radiusSquared * scaleSquared;
            float t = (runSquared - nearSquared * range) / ((farSquared - nearSquared) * range);
            t = Math.Max(0f, Math.Min(1f, t));
            return t * t * (3f - 2f * t);
        }

        internal static void Report(OpenVrProbe.ProbeLog log)
        {
            log.Write("Adaptive canopy | prepared={0} | centers outside collision={1} | bases={2} | reused={3} | near={4} | blended={5}",
                prepared, unprotected, bases, reused, near, blended);
        }

        // Compute one basis before the leafy loop. A missing entry or non-VR call
        // takes the same per-clump or stock basis as the existing renderer.
        internal static IEnumerable<CodeInstruction> HoistBasis(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = TreeCanopyFacing.UseClumpFacing(instructions, generator).ToList();
            var facing = AccessTools.Method(typeof(GameVr), "ClumpFacing");
            var adaptive = AccessTools.Method(typeof(GameVr), "AdaptiveClumpFacing");
            var build = AccessTools.Method(typeof(GameVr), "SharedCrownBasis");
            var normalize = AccessTools.Method(typeof(Vector3f), "Normalize");
            int helper = code.FindIndex(i => i.Calls(facing));
            if (helper < 4 || code.FindLastIndex(i => i.Calls(facing)) != helper ||
                !code[helper + 5].IsStloc() || !code[helper + 12].IsStloc() || !code[helper + 14].Calls(normalize))
                throw new InvalidOperationException("Unexpected leafy basis layout.");
            int right = code[helper + 5].LocalIndex();
            int up = code[helper + 12].LocalIndex();
            int first = helper - 4, last = helper + 14;
            // The sole leafy for-loop begins just after fetching its current palette color.
            int clut = code.FindLastIndex(first, i => i.Calls(AccessTools.Method(typeof(ClutManager), "GetColor")));
            int entry = clut + 2;
            if (clut < 0 || !code[clut + 1].IsStloc() || !code[entry].LoadsConstant(0) ||
                !code[entry + 1].IsStloc() || code[entry + 2].opcode != OpCodes.Br)
                throw new InvalidOperationException("Unexpected leafy loop entry.");
            var shared = generator.DeclareLocal(typeof(bool));
            var blend = generator.DeclareLocal(typeof(Vector3f));
            Label afterBasis = generator.DefineLabel();
            code[last + 1].labels.Add(afterBasis);
            var check = CodeInstruction.LoadLocal(shared.LocalIndex);
            check.MoveLabelsFrom(code[first]).MoveBlocksFrom(code[first]);
            code.InsertRange(first, new[] { check, new CodeInstruction(OpCodes.Brtrue, afterBasis) });
            code[helper + 2].operand = adaptive;
            code.Insert(helper + 2, CodeInstruction.LoadLocal(blend.LocalIndex));
            var tree = new CodeInstruction(OpCodes.Ldarg_0);
            tree.MoveLabelsFrom(code[entry]).MoveBlocksFrom(code[entry]);
            code.InsertRange(entry, new[] {
                tree, new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_S, (byte)4),
                CodeInstruction.LoadLocal(right, true), CodeInstruction.LoadLocal(up, true),
                CodeInstruction.LoadLocal(blend.LocalIndex, true),
                new CodeInstruction(OpCodes.Call, build), CodeInstruction.StoreLocal(shared.LocalIndex)
            });
            return code;
        }
    }
}
