using System;
using System.Numerics;
using ProteusVR.OpenVrProbe;

namespace ProteusVR
{
    // UpdateActiveArea also controls simulation. Keep its mask intact and
    // represent the render-time half of the draw square as one span per X.
    internal sealed class TileVisibility
    {
        private struct Span
        {
            internal int First, End;
        }

        private Span[] columns = new Span[0];
        internal bool[,] SimulationMask { get; private set; }
        internal int Count { get; private set; }

        internal bool Contains(int x, int y)
        {
            return y >= columns[x].First && y < columns[x].End;
        }

        internal void Clear() { SimulationMask = null; }

        // Minimum signed forward distance over the asymmetric eye frustum.
        // With a steep pitch or canted eyes, a corner can reach behind the
        // horizontal heading. Only relax the rear cutoff in that case.
        private static float RearReach(Vector3 head, Vector3 forward, RigidPose eye, float[] projection,
            int radius, VegetationTileCatalog catalog)
        {
            float x = Vector3.Dot(eye.X, forward) / projection[0];
            float y = Vector3.Dot(eye.Y, forward) / projection[5];
            float centre = x * projection[8] + y * projection[9] - Vector3.Dot(eye.Z, forward);
            float behind = Math.Abs(x) + Math.Abs(y) - centre;
            float offset = Vector3.Dot(head - eye.Position, forward);
            if (behind <= 0f)
                return offset;

            // A rear point cannot gain eye depth from the forward component.
            // Bound the other two components by the draw square's diagonal
            // (eye cant) and the island's height range plus sprite clearance.
            float depth = radius;
            if (catalog != null && Vector3.Dot(-eye.Z, forward) >= 0)
            {
                // The giant crown rises from ~2 units with an 8-unit sprite.
                float height = eye.Z.Z < 0 ? catalog.MaxHeight + 12f - eye.Position.Z
                    : eye.Position.Z - catalog.MinHeight + 3f;
                float lateral = Math.Abs(Vector3.Dot(eye.Z, Vector3.Cross(forward, Vector3.UnitZ)));
                depth = Math.Min(depth, lateral * (2 * radius) + Math.Abs(eye.Z.Z) * Math.Max(0f, height));
            }
            return offset + depth * behind;
        }

        internal void Prepare(bool[,] mask, Vector3 head, Vector3 forward, int radius,
            RigidPose left, float[] leftProjection, RigidPose right, float[] rightProjection,
            VegetationTileCatalog catalog = null)
        {
            int width = mask.GetLength(0), height = mask.GetLength(1);
            if (columns.Length != width)
                columns = new Span[width];
            SimulationMask = mask;
            Count = 0;

            // Match the stock three-tile setback and configured draw distance.
            // Widen the half-plane independently so the far side never moves in.
            Vector3 origin = head - 3f * forward;
            float rear = Math.Max(0f, Math.Max(RearReach(head, forward, left, leftProjection, radius, catalog),
                RearReach(head, forward, right, rightProjection, radius, catalog)));
            int low = Math.Max(0, (int)Math.Ceiling(origin.Y - radius));
            int high = Math.Min(height, (int)Math.Floor(origin.Y + radius) + 1);
            for (int x = 0; x < width; x++)
            {
                float dx = x - origin.X;
                int first = low, end = high;
                float along = dx * forward.X + rear;
                if (Math.Abs(dx) > radius || (forward.Y == 0 && along < 0))
                    end = first;
                else if (forward.Y != 0)
                {
                    float split = origin.Y - along / forward.Y;
                    split = Math.Max(-1f, Math.Min(height, split));
                    if (forward.Y > 0)
                        first = Math.Max(first, (int)Math.Ceiling(split));
                    else
                        end = Math.Min(end, (int)Math.Floor(split) + 1);
                }
                columns[x] = new Span { First = first, End = end };
                Count += Math.Max(0, end - first);
            }
        }
    }
}
