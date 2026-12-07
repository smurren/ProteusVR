using System;
using System.Numerics;
using ProteusVR.OpenVrProbe;

namespace ProteusVR
{
    internal sealed class MenuPanel
    {
        internal const float Distance = 1.6f, Width = 1.2f;
        internal bool Visible { get; private set; }
        private RigidPose pose;

        internal void Open(RigidPose head)
        {
            Vector3 back = new Vector3(head.Z.X, 0, head.Z.Z);
            if (back.LengthSquared() < 0.0001f)
                back = Vector3.Cross(new Vector3(head.X.X, 0, head.X.Z), Vector3.UnitY);
            back = Vector3.Normalize(back);
            pose = new RigidPose(Vector3.Cross(Vector3.UnitY, back), Vector3.UnitY, back,
                head.Position - back * Distance);
            Visible = true;
        }

        internal RigidPose ViewFrom(RigidPose eye) { return eye.Inverse().Compose(pose); }
        internal void Close() { Visible = false; }
    }

    internal sealed class TitleAlignment
    {
        private RigidPose candidate;
        private double since = -1, last;

        internal void Reset() { since = -1; }

        internal bool Observe(RigidPose head, bool runtimeReady, double now)
        {
            if (!runtimeReady || !head.IsRigid || Math.Abs(head.Z.Y) > 0.45f)
            {
                Reset();
                return false;
            }

            if (since < 0 || now - last > 0.25 ||
                Vector3.DistanceSquared(candidate.Position, head.Position) > 0.06f * 0.06f ||
                Vector3.Dot(candidate.Z, head.Z) < 0.996f)
            {
                candidate = head;
                since = now;
            }
            last = now;
            return now - since >= 0.75;
        }
    }
}
