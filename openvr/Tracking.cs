using System;
using System.Numerics;
using Valve.VR;

namespace ProteusVR.OpenVrProbe
{
    // Basis vectors are columns. A pose maps local coordinates into its parent space.
    internal struct RigidPose
    {
        internal readonly Vector3 X, Y, Z, Position;
        internal static readonly RigidPose Identity =
            new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Zero);

        internal RigidPose(Vector3 x, Vector3 y, Vector3 z, Vector3 position)
        {
            X = x; Y = y; Z = z; Position = position;
        }

        internal static RigidPose FromOpenVr(HmdMatrix34_t m)
        {
            return new RigidPose(new Vector3(m.m0, m.m4, m.m8), new Vector3(m.m1, m.m5, m.m9),
                new Vector3(m.m2, m.m6, m.m10), new Vector3(m.m3, m.m7, m.m11));
        }

        internal bool IsRigid
        {
            get
            {
                // Reject non-finite, degenerate, scaled and reflected input before using a rigid inverse.
                return IsFinite(Position.X) && IsFinite(Position.Y) && IsFinite(Position.Z)
                    && Math.Abs(X.LengthSquared() - 1) < 0.01f
                    && Math.Abs(Y.LengthSquared() - 1) < 0.01f
                    && Math.Abs(Z.LengthSquared() - 1) < 0.01f
                    && Math.Abs(Vector3.Dot(X, Y)) < 0.01f
                    && Math.Abs(Vector3.Dot(X, Z)) < 0.01f
                    && Math.Abs(Vector3.Dot(Y, Z)) < 0.01f
                    && Vector3.Dot(Vector3.Cross(X, Y), Z) > 0.99f;
            }
        }

        internal static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        internal Vector3 Direction(Vector3 v)
        {
            return X * v.X + Y * v.Y + Z * v.Z;
        }

        internal RigidPose Compose(RigidPose child)
        {
            return new RigidPose(Direction(child.X), Direction(child.Y), Direction(child.Z),
                Direction(child.Position) + Position);
        }

        internal RigidPose Inverse()
        {
            return new RigidPose(new Vector3(X.X, Y.X, Z.X), new Vector3(X.Y, Y.Y, Z.Y),
                new Vector3(X.Z, Y.Z, Z.Z),
                new Vector3(-Vector3.Dot(X, Position), -Vector3.Dot(Y, Position), -Vector3.Dot(Z, Position)));
        }

        internal void WriteGlMatrix(float[] m)
        {
            m[0] = X.X; m[1] = X.Y; m[2] = X.Z; m[3] = 0;
            m[4] = Y.X; m[5] = Y.Y; m[6] = Y.Z; m[7] = 0;
            m[8] = Z.X; m[9] = Z.Y; m[10] = Z.Z; m[11] = 0;
            m[12] = Position.X; m[13] = Position.Y; m[14] = Position.Z; m[15] = 1;
        }

        internal static bool TryAnchorScene(RigidPose head, out RigidPose scene)
        {
            Vector3 back = new Vector3(head.Z.X, 0, head.Z.Z);
            scene = Identity;
            if (back.LengthSquared() < 0.01f)
                return false;

            back = Vector3.Normalize(back);
            scene = new RigidPose(Vector3.Cross(Vector3.UnitY, back), Vector3.UnitY, back,
                new Vector3(head.Position.X, 0, head.Position.Z));
            return true;
        }
    }

    internal static class Projection
    {
        internal static float[] FromOpenVr(HmdMatrix44_t m)
        {
            return new[] { m.m0, m.m4, m.m8, m.m12, m.m1, m.m5, m.m9, m.m13,
                m.m2, m.m6, m.m10, m.m14, m.m3, m.m7, m.m11, m.m15 };
        }
    }

    internal static class TrackingTests
    {
        internal static void Run()
        {
            var head = RigidPose.FromOpenVr(new HmdMatrix34_t {
                m2 = 1, m5 = 1, m8 = -1, m3 = 2, m7 = 1.5f, m11 = -3
            });
            var left = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(-0.032f, 0, 0));
            var right = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.032f, 0, 0));
            var viewMatrix = new float[16];
            RigidPose.Identity.Inverse().WriteGlMatrix(viewMatrix);
            Close(Transform(viewMatrix, new Vector4(1, 2, -4, 1)), new Vector4(1, 2, -4, 1), "identity");
            if (!head.IsRigid || default(RigidPose).IsRigid)
                throw new InvalidOperationException("Rigid pose validation failed.");

            RigidPose leftWorld = head.Compose(left), rightWorld = head.Compose(right);
            Close(new Vector4(leftWorld.Position, 1), new Vector4(2, 1.5f, -2.968f, 1), "rotated left offset");
            Close(new Vector4(rightWorld.Position, 1), new Vector4(2, 1.5f, -3.032f, 1), "rotated right offset");
            leftWorld.Inverse().WriteGlMatrix(viewMatrix);
            Close(Transform(viewMatrix, new Vector4(leftWorld.Position, 1)), new Vector4(0, 0, 0, 1), "eye origin");
            Close(Transform(viewMatrix, new Vector4(leftWorld.Position - leftWorld.Z * 2, 1)),
                new Vector4(0, 0, -2, 1), "rotated pose inverse");
            var cantedEye = new RigidPose(-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, right.Position);
            RigidPose cantedWorld = head.Compose(cantedEye);
            cantedWorld.Inverse().WriteGlMatrix(viewMatrix);
            Close(Transform(viewMatrix, new Vector4(cantedWorld.Position + Vector3.UnitZ * 2, 1)),
                new Vector4(0, 0, -2, 1), "combined eye and head rotation");
            RigidPose scene;
            if (!RigidPose.TryAnchorScene(head, out scene))
                throw new InvalidOperationException("Standing scene anchor failed.");
            Close(new Vector4(scene.Inverse().Compose(head).Position, 1),
                new Vector4(0, 1.5f, 0, 1), "floor anchor");

            // Frustum edges at z=-1 are x=[-0.5,1.5], y=[-0.75,1.25], near=1 and far=3.
            var projection = Projection.FromOpenVr(new HmdMatrix44_t {
                m0 = 1, m2 = 0.5f, m5 = 1, m6 = 0.25f, m10 = -2, m11 = -3, m14 = -1
            });
            Close(Transform(projection, new Vector4(-0.5f, -0.75f, -1, 1)), new Vector4(-1, -1, -1, 1), "near lower left");
            Close(Transform(projection, new Vector4(1.5f, 1.25f, -1, 1)), new Vector4(1, 1, -1, 1), "near upper right");
            Close(Transform(projection, new Vector4(1.5f, 0.75f, -3, 1)), new Vector4(0, 0, 3, 3), "far centre");
        }

        private static Vector4 Transform(float[] m, Vector4 v)
        {
            return v.X * new Vector4(m[0], m[1], m[2], m[3]) + v.Y * new Vector4(m[4], m[5], m[6], m[7])
                + v.Z * new Vector4(m[8], m[9], m[10], m[11]) + v.W * new Vector4(m[12], m[13], m[14], m[15]);
        }

        private static void Close(Vector4 actual, Vector4 expected, string description)
        {
            if (!(Vector4.Distance(actual, expected) < 0.0001f))
                throw new InvalidOperationException("Tracking test failed: " + description + " | " + actual);
        }
    }
}
