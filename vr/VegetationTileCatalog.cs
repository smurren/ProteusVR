using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Proteus.World;

namespace ProteusVR
{
    // The verified MapTile implementation populates its instantiated object
    // list in InstantiateObjects. The stock update still owns the active mask.
    internal sealed class VegetationTileCatalog
    {
        internal const string EnvironmentVariable = "PROTEUSVR_VEGETATION_TILE_CATALOG";
        private static readonly Func<GameWorld, RealtimeObjectManager> ObjectManager =
            TileBatchReplay.ReadField<GameWorld, RealtimeObjectManager>(AccessTools.Field(typeof(GameWorld), "mObjectManager"));
        internal static readonly Func<RealtimeObjectManager, bool[,]> ActiveMask =
            TileBatchReplay.ReadField<RealtimeObjectManager, bool[,]>(AccessTools.Field(typeof(RealtimeObjectManager), "mActiveArea"));
        private static readonly Func<RealtimeObjectManager, int> ActiveCount =
            TileBatchReplay.ReadField<RealtimeObjectManager, int>(AccessTools.Field(typeof(RealtimeObjectManager), "mActiveAreaCount"));
        private static int revision;

        internal struct HerbDraw
        {
            internal WorldObject Object;
            internal bool[] Hidden;
            internal float DrawDistanceSquared;
        }

        private struct TileDraw
        {
            internal MapTile Tile;
            internal WorldObject Tree;
            internal int X, Y, HerbStart, HerbEnd;
            internal bool Stock;
        }

        private readonly List<TileDraw> tiles = new List<TileDraw>();
        private readonly List<HerbDraw> herbs = new List<HerbDraw>();
        private GameWorld world;
        private bool[,] mask;
        private int builtRevision;

        internal int Builds { get; private set; }
        internal int Passes { get; private set; }
        internal float MinHeight { get; private set; }
        internal float MaxHeight { get; private set; }

        internal static void Invalidate()
        {
            Interlocked.Increment(ref revision);
        }

        internal void Reset()
        {
            world = null;
            mask = null;
            MinHeight = MaxHeight = 0f;
            tiles.Clear();
            herbs.Clear();
        }

        internal void Prepare(GameWorld current)
        {
            RealtimeObjectManager manager = ObjectManager(current);
            bool[,] active = manager == null ? null : ActiveMask(manager);
            int version = Volatile.Read(ref revision);
            if (world == current && mask == active && builtRevision == version)
                return;

            Reset();
            if (active == null)
                return;
            for (int x = 0; x < active.GetLength(0); x++)
            for (int y = 0; y < active.GetLength(1); y++)
            {
                MapTile tile = current.GetTileUnsafe(x, y);
                WorldObject major = TileBatchReplay.Major(tile);
                List<WorldObject> minor = TileBatchReplay.Minor(tile);
                if (major == null && minor.Count == 0)
                    continue;

                MinHeight = Math.Min(MinHeight, tile.MinHeight);
                MaxHeight = Math.Max(MaxHeight, tile.MaxHeight);
                var entry = new TileDraw { Tile = tile, X = x, Y = y, HerbStart = herbs.Count };
                if (major != null)
                {
                    if (major.GetType() == TreeCanopyFacing.TreeType)
                        entry.Tree = major;
                    else
                        entry.Stock = !AddHerb(major);
                }
                for (int i = 0; i < minor.Count && !entry.Stock; i++)
                    entry.Stock = !AddHerb(minor[i]);
                if (entry.Stock)
                    herbs.RemoveRange(entry.HerbStart, herbs.Count - entry.HerbStart);
                entry.HerbEnd = herbs.Count;
                tiles.Add(entry);
            }

            world = current;
            mask = active;
            builtRevision = version;
            Builds++;
        }

        private bool AddHerb(WorldObject item)
        {
            if (item.GetType() != TileBatchReplay.Herb)
                return false;
            float distance = item.DrawDistance;
            herbs.Add(new HerbDraw {
                Object = item, Hidden = PackedTileBatches.Hidden(item), DrawDistanceSquared = distance * distance
            });
            return true;
        }

        internal bool TryDraw(RealtimeObjectManager manager, GameWorld current, TileBatchReplay replay, out int activeCount)
        {
            activeCount = 0;
            if (world != current || mask != ActiveMask(manager) || builtRevision != Volatile.Read(ref revision))
                return false;

            TileVisibility view = GameVr.VisibilityFor(mask);
            activeCount = view == null ? ActiveCount(manager) : view.Count;
            for (int i = 0; i < tiles.Count; i++)
            {
                TileDraw tile = tiles[i];
                if (view == null ? mask[tile.X, tile.Y] : view.Contains(tile.X, tile.Y))
                    replay.DrawCatalogTile(tile.Tile, tile.Stock, tile.Tree, herbs, tile.HerbStart, tile.HerbEnd);
            }
            Passes++;
            return true;
        }
    }
}
