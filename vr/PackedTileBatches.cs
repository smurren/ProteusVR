using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Proteus.World;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Filing;
using Wuwei.Maths;

namespace ProteusVR
{
    // The stock blitter owns three parallel arrays of native-facing value types.
    // Copy runs after stock packing and before a capacity flush can overwrite them.
    internal sealed class PackedTileBatches
    {
        internal const string EnvironmentVariable = "PROTEUSVR_REUSE_PACKED_TILE_BATCHES";
        internal const string FastBillboardsVariable = "PROTEUSVR_FAST_TILE_BILLBOARDS";
        private const int VerticesPerQuad = 4;
        private static readonly Func<Blitter, int> Counter = Read<int>("mVertexCounter");
        private static readonly Func<Blitter, int> Capacity = Read<int>("mMaxNumQuads");
        private static readonly Func<Blitter, bool> HasTexture = Read<bool>("mGotTexture");
        private static readonly Func<Blitter, GLSprite> Sprite = Read<GLSprite>("mGLSprite");
        private static readonly Func<Blitter, bool> UsesGl = (Func<Blitter, bool>)Delegate.CreateDelegate(
            typeof(Func<Blitter, bool>), AccessTools.PropertyGetter(typeof(Blitter), "GL"));
        private static readonly Func<Blitter, Array> StockPositions = Read<Array>("mVerts");
        private static readonly Func<Blitter, Array> StockUvs = Read<Array>("mTexCoords");
        private static readonly Func<Blitter, Array> StockColors = Read<Array>("mColours");
        private static readonly Action<Blitter, int> SetCounter = CreateCounterSetter();
        private static readonly Func<Batcher, Dictionary<long, Blitter>> Opaque =
            TileBatchReplay.ReadField<Batcher, Dictionary<long, Blitter>>(AccessTools.Field(typeof(Batcher), "mBlitters"));
        private static readonly Func<Batcher, Dictionary<long, Blitter>> Alpha =
            TileBatchReplay.ReadField<Batcher, Dictionary<long, Blitter>>(AccessTools.Field(typeof(Batcher), "mAlphaBlitters"));
        internal static readonly Func<WorldObject, bool[]> Hidden =
            TileBatchReplay.ReadField<WorldObject, bool[]>(AccessTools.Field(typeof(WorldObject), "HideInSeasons"));
        private static readonly Action<WorldObject> DrawHerb = CreateHerbDraw();
        private static readonly System.Reflection.FieldInfo HerbVisibilityCheck = AccessTools.Field(
            typeof(GameWorld).Assembly.GetType("Proteus.World.Herb", true), "oldStylePreCheck");

        private struct Run
        {
            internal Blitter Destination;
            internal int Start, Length, TextureId;
        }

        private readonly Run[] runs;
        private readonly Array positions, uvs, colors;
        private readonly Vector3f[] billboardPositions;
        private readonly Vector2f[] billboardUvs;
        private Blitter current;
        private Batcher lastBatcher;
        private long lastTexture;
        private bool lastAlpha;
        private Blitter lastDestination;
        private Vector3f cameraPosition, cameraDirection;
        private bool testHerbVisibility;
        internal bool SkipStockHerbVisibility { get; private set; }
        private int firstVertex, vertexCount;
        internal int RunCount { get; private set; }
        internal bool Failed { get; private set; }
        internal int QuadCount { get { return vertexCount / VerticesPerQuad; } }
        internal long FastAppends { get; private set; }
        internal long FastBillboards { get; private set; }
        internal bool UsesFastBillboards { get { return billboardPositions != null; } }

        internal PackedTileBatches(int quadLimit, bool fastBillboards = false)
        {
            runs = new Run[quadLimit];
            int vertices = checked(quadLimit * VerticesPerQuad);
            positions = CreateBuffer("mVerts", vertices);
            uvs = CreateBuffer("mTexCoords", vertices);
            colors = CreateBuffer("mColours", vertices);
            if (fastBillboards)
            {
                billboardPositions = new Vector3f[4];
                billboardUvs = new Vector2f[4];
            }
        }

        private static Func<Blitter, T> Read<T>(string name)
        {
            return TileBatchReplay.ReadField<Blitter, T>(AccessTools.Field(typeof(Blitter), name));
        }

        private static Array CreateBuffer(string name, int length)
        {
            return Array.CreateInstance(AccessTools.Field(typeof(Blitter), name).FieldType.GetElementType(), length);
        }

        private static Action<Blitter, int> CreateCounterSetter()
        {
            var method = new DynamicMethod("SetPackedVertexCount", typeof(void), new[] { typeof(Blitter), typeof(int) }, true);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, AccessTools.Field(typeof(Blitter), "mVertexCounter"));
            il.Emit(OpCodes.Ret);
            return (Action<Blitter, int>)method.CreateDelegate(typeof(Action<Blitter, int>));
        }

        private static Action<WorldObject> CreateHerbDraw()
        {
            var herb = typeof(GameWorld).Assembly.GetType("Proteus.World.Herb", true);
            var method = new DynamicMethod("DrawUntweakedHerb", typeof(void), new[] { typeof(WorldObject) }, true);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, herb);
            il.Emit(OpCodes.Call, AccessTools.Method(herb, "DrawHerb"));
            il.Emit(OpCodes.Ret);
            return (Action<WorldObject>)method.CreateDelegate(typeof(Action<WorldObject>));
        }

        internal void PrepareHerbs(GameWorld world)
        {
            cameraPosition = world.TxRenderer.Camera.Position;
            cameraDirection = world.Player.CamDir;
            testHerbVisibility = (bool)HerbVisibilityCheck.GetValue(null);
        }

        internal void DrawEligibleObject(WorldObject item, int season)
        {
            if (item.GetType() == TreeCanopyFacing.TreeType)
            {
                item.Draw();
                return;
            }
            if (Hidden(item)[season])
                return;
            if (testHerbVisibility)
            {
                Vector3f offset = cameraPosition - item.Position;
                float distanceSquared = offset.LengthSquared;
                float drawDistance = item.DrawDistance;
                if (distanceSquared > drawDistance * drawDistance ||
                    (offset.DotProduct(cameraDirection) > 0f && distanceSquared > 4f))
                    return;
            }

            DrawVisibleHerb(item);
        }

        internal void DrawCatalogHerb(VegetationTileCatalog.HerbDraw herb, int season)
        {
            if (herb.Hidden[season])
                return;
            if (testHerbVisibility)
            {
                Vector3f position = herb.Object.Position;
                float x = cameraPosition.X - position.X, y = cameraPosition.Y - position.Y, z = cameraPosition.Z - position.Z;
                float distanceSquared = x * x + y * y + z * z;
                if (distanceSquared > herb.DrawDistanceSquared ||
                    (x * cameraDirection.X + y * cameraDirection.Y + z * cameraDirection.Z > 0f && distanceSquared > 4f))
                    return;
            }
            DrawVisibleHerb(herb.Object);
        }

        private void DrawVisibleHerb(WorldObject item)
        {
            SkipStockHerbVisibility = true;
            try { DrawHerb(item); }
            finally { SkipStockHerbVisibility = false; }
        }

        internal static IEnumerable<CodeInstruction> UsePreparedHerbVisibility(IEnumerable<CodeInstruction> instructions)
        {
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (instruction.LoadsField(HerbVisibilityCheck))
                {
                    matches++;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TileBatchReplay), "StockHerbVisibility"));
                }
            }
            if (matches != 1)
                throw new InvalidOperationException("Unexpected stock herb visibility precheck.");
        }

        internal static IEnumerable<CodeInstruction> UsePreparedHerbBasis(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var avatarRight = AccessTools.Method(typeof(GameVr), "HerbRight");
            var spriteRect = AccessTools.Field(HerbVisibilityCheck.DeclaringType, "mSrcRect");
            var lerp = AccessTools.Method(typeof(Vector3f), "Lerp");
            int rightCall = code.FindIndex(i => i.Calls(avatarRight));
            bool hasAvatarHook = rightCall >= 0;
            // Harmony can remove the avatar-basis hook first during teardown.
            if (!hasAvatarHook)
                rightCall = code.FindIndex(i => i.Calls(AccessTools.PropertyGetter(typeof(PlayerObject), "RightVec")));
            int start = rightCall - (hasAvatarHook ? 4 : 3);
            int draw = code.FindIndex(i => i.LoadsField(spriteRect)) - 2;
            if (start < 0 || draw <= rightCall || !code[start].IsLdarg(0) || (hasAvatarHook && !code[rightCall - 1].IsLdarg(0)) ||
                !code[start + 1].Calls(AccessTools.PropertyGetter(typeof(WorldObject), "World")) ||
                !code[start + 2].Calls(AccessTools.PropertyGetter(typeof(GameWorld), "Player")) ||
                !code[rightCall + 1].IsStloc() || !code[draw].IsLdloc() || !code[draw + 1].IsLdarg(0))
                throw new InvalidOperationException("Unexpected stock herb direction block.");
            int blend = code.FindIndex(rightCall + 2, draw - rightCall - 2, i => i.Calls(lerp));
            if (blend < 0 || !code[blend + 1].IsStloc())
                throw new InvalidOperationException("Unexpected stock herb direction blend.");

            // With legacy Oculus disabled, the stock draw uses the accepted
            // avatar basis directly. Skip the unused legacy cross and distance.
            Label original = generator.DefineLabel(), emitQuad = generator.DefineLabel();
            var canUse = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TileBatchReplay), "CanUsePreparedHerbBasis"));
            canUse.MoveLabelsFrom(code[start]).MoveBlocksFrom(code[start]);
            code[start].labels.Add(original);
            code[draw].labels.Add(emitQuad);
            code.InsertRange(start, new[] {
                canUse, new CodeInstruction(OpCodes.Brfalse, original), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "PreparedHerbRight")),
                CodeInstruction.StoreLocal(code[blend + 1].LocalIndex()), new CodeInstruction(OpCodes.Br, emitQuad)
            });
            return code;
        }

        internal void BeforeAppend(Blitter target)
        {
            if (target == current || Failed)
                return;
            Seal();
            if (!UsesGl(target) || !HasTexture(target) || Capacity(target) <= VerticesPerQuad)
                Failed = true;
            if (Failed)
                return;
            current = target;
            firstVertex = Counter(target);
        }

        internal Blitter FindExisting(Batcher batcher, long texture, bool alpha)
        {
            // Stock only adds entries to these dictionaries. Keep the stock path
            // for first registration, including creation of both alpha groups.
            if (batcher != lastBatcher || texture != lastTexture || alpha != lastAlpha)
            {
                lastBatcher = batcher;
                lastTexture = texture;
                lastAlpha = alpha;
                var batches = alpha ? Alpha(batcher) : Opaque(batcher);
                if (!batches.TryGetValue(texture, out lastDestination))
                    lastBatcher = null;
            }
            if (lastDestination != null)
                FastAppends++;
            return lastDestination;
        }

        internal bool TryAppendBottomAnchor(ColorF color, Rectangle atlas, TextureHandle texture,
            Vector3f anchor, float width, float height, Vector3f up, Vector3f right)
        {
            Blitter destination = FindExisting(Batcher.Instance, texture.crc, color.A < 1f);
            // The stock path owns texture registration and exceptional draw modes.
            if (destination == null || !UsesGl(destination) || !HasTexture(destination))
                return false;

            Vector3f halfWidth = right * (width / 2f);
            Vector3f rise = up * height;
            Vector3f topLeft = (anchor - halfWidth) + rise;
            Vector3f topRight = (anchor + halfWidth) + rise;
            billboardPositions[0] = topLeft;
            billboardPositions[1] = topRight;
            // Match stock rounding by subtracting from the computed top corners.
            billboardPositions[2] = topRight - rise;
            billboardPositions[3] = topLeft - rise;
            billboardUvs[0] = new Vector2f(atlas.Left, atlas.Top);
            billboardUvs[1] = new Vector2f(atlas.Right, atlas.Top);
            billboardUvs[2] = new Vector2f(atlas.Right, atlas.Bottom);
            billboardUvs[3] = new Vector2f(atlas.Left, atlas.Bottom);
            BeforeAppend(destination);
            destination.Draw(billboardPositions, billboardUvs, color);
            FastBillboards++;
            return true;
        }

        internal void BeforeFlush(Blitter target)
        {
            if (target != current)
                return;
            Seal();
            if (!Failed)
            {
                current = target;
                firstVertex = 0;
            }
        }

        internal void Seal()
        {
            Blitter target = current;
            current = null;
            if (target == null || Failed)
                return;
            int length = Counter(target) - firstVertex;
            if (length == 0)
                return;
            int texture = Sprite(target).TextureId;
            if (length < 0 || length % VerticesPerQuad != 0 || texture <= 0 ||
                length > positions.Length - vertexCount || RunCount == runs.Length)
            {
                Failed = true;
                return;
            }
            Array.Copy(StockPositions(target), firstVertex, positions, vertexCount, length);
            Array.Copy(StockUvs(target), firstVertex, uvs, vertexCount, length);
            Array.Copy(StockColors(target), firstVertex, colors, vertexCount, length);
            runs[RunCount++] = new Run { Destination = target, Start = vertexCount, Length = length, TextureId = texture };
            vertexCount += length;
        }

        internal bool CanReplay()
        {
            if (Failed)
                return false;
            // Complete the check before modifying any right-eye batch. The context
            // and game textures are owned by the render thread for the whole pair.
            for (int i = 0; i < RunCount; i++)
                if (Sprite(runs[i].Destination).TextureId != runs[i].TextureId)
                    return false;
            return true;
        }

        internal void Replay(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                Run run = runs[i];
                Blitter target = run.Destination;
                int limit = Capacity(target);
                int source = run.Start;
                int remaining = run.Length;
                Array destPositions = StockPositions(target), destUvs = StockUvs(target), destColors = StockColors(target);
                while (remaining > 0)
                {
                    int destination = Counter(target);
                    // Stock requires counter + 4 < capacity before each append.
                    // Split runs at the same boundary even if an earlier stock
                    // pass left a different number of vertices queued in this eye.
                    if (destination + VerticesPerQuad >= limit)
                    {
                        target.Flush();
                        destination = Counter(target);
                    }
                    int space = (limit - 1 - destination) / VerticesPerQuad * VerticesPerQuad;
                    int length = Math.Min(remaining, space);
                    Array.Copy(positions, source, destPositions, destination, length);
                    Array.Copy(uvs, source, destUvs, destination, length);
                    Array.Copy(colors, source, destColors, destination, length);
                    SetCounter(target, destination + length);
                    remaining -= length;
                    source += length;
                }
            }
        }

        internal void Clear()
        {
            current = null;
            lastBatcher = null;
            lastDestination = null;
            Array.Clear(runs, 0, RunCount);
            vertexCount = RunCount = 0;
            Failed = false;
            SkipStockHerbVisibility = false;
        }
    }
}
