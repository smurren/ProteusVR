using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection.Emit;
using HarmonyLib;
using Proteus.World;
using Wuwei.Maths;

namespace ProteusVR
{
    internal static class TreeCanopyFacing
    {
        internal static readonly Type TreeType = typeof(GameWorld).Assembly.GetType("Proteus.World.Tree", true);

        internal static float PitchSlope(Vector3f treePosition, float shelterHeight, Vector3 eye, float strength)
        {
            float x = treePosition.X - eye.X, y = treePosition.Y - eye.Y;
            float run = Math.Max((float)Math.Sqrt(x * x + y * y), 0.0001f);
            return (treePosition.Z + shelterHeight - eye.Z) * strength / run;
        }

        internal static Vector2 VirtualCenter(Vector3f anchor, Vector3f trunk, float collisionRadius, float strength)
        {
            var position = new Vector2(anchor.X, anchor.Y);
            if (strength == 0f || collisionRadius <= 0f)
                return position;

            var origin = new Vector2(trunk.X, trunk.Y);
            Vector2 offset = position - origin;
            // Compress ray distances monotonically toward a limit of half the trunk radius.
            // Keep the original anchor for geometry and use this point only for heading.
            float limit = collisionRadius * 0.5f;
            float scale = 1f - strength + strength * limit / (limit + offset.Length());
            return origin + offset * scale;
        }

        internal static Vector3f Direction(Vector2 center, Vector3 eye, float slope)
        {
            float x = center.X - eye.X, y = center.Y - eye.Y;
            float run = (float)Math.Sqrt(x * x + y * y);
            // At coincidence any horizontal bearing is valid. Keep the stock cross products finite.
            return run == 0f ? new Vector3f(1f, 0f, slope) : new Vector3f(x / run, y / run, slope);
        }

        internal static IEnumerable<CodeInstruction> UseClumpFacing(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator)
        {
            var code = instructions.ToList();
            var unitZ = AccessTools.PropertyGetter(typeof(Vector3f), "UnitZ");
            var cross = AccessTools.Method(typeof(Vector3f), "CrossProduct", new[] { typeof(Vector3f) });
            var add = AccessTools.Method(typeof(Vector3f), "op_Addition", new[] { typeof(Vector3f), typeof(Vector3f) });
            var normalize = AccessTools.Method(typeof(Vector3f), "Normalize");
            var facing = AccessTools.Method(typeof(GameVr), "ClumpFacing");
            var sites = Enumerable.Range(2, code.Count - 11).Where(i =>
                code[i - 2].Calls(add) && code[i - 1].IsStloc() &&
                code[i].opcode == OpCodes.Ldarga_S && code[i].ArgumentIndex() == 1 &&
                code[i + 1].Calls(unitZ) && code[i + 2].Calls(cross) &&
                code[i + 3].IsStloc() && code[i + 4].IsLdloc() &&
                code[i + 4].LocalIndex() == code[i + 3].LocalIndex() &&
                code[i + 5].Calls(normalize) && code[i + 6].opcode == OpCodes.Nop &&
                code[i + 7].IsLdloc() && code[i + 7].LocalIndex() == code[i + 3].LocalIndex() &&
                code[i + 8].IsLdarg(1) && code[i + 9].Calls(cross)).ToArray();
            if (sites.Length != 1)
                throw new InvalidOperationException("Unexpected stock leafy canopy basis.");

            int start = sites[0];
            var direction = generator.DeclareLocal(typeof(Vector3f));
            // The preceding store saves the stock world-space bottom anchor. Reuse one facing
            // for both cross products and leave the stock corner, UV and batch code intact.
            var loadFacing = new CodeInstruction(OpCodes.Ldarg_1);
            loadFacing.MoveLabelsFrom(code[start]).MoveBlocksFrom(code[start]);
            code[start] = new CodeInstruction(OpCodes.Ldloca, direction);
            code[start + 8].opcode = OpCodes.Ldloc;
            code[start + 8].operand = direction;
            code.InsertRange(start, new[]
            {
                loadFacing, CodeInstruction.LoadLocal(code[start - 1].LocalIndex()), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_S, (byte)4),
                new CodeInstruction(OpCodes.Call, facing), new CodeInstruction(OpCodes.Stloc, direction)
            });
            return code;
        }
    }
}
