using System;
using System.Numerics;
using ProteusVR.OpenVrProbe;

namespace ProteusVR
{
    internal sealed class GameTracking
    {
        // The original standing camera is 0.30 world units above the player.
        internal const float UnitsPerMetre = 0.30f / 1.65f;
        private RigidPose trackingToReference;
        internal bool Anchored { get; private set; }
        internal Vector3 ReferencePosition { get { return trackingToReference.Inverse().Position; } }

        internal void Reset() { Anchored = false; }

        internal bool TryAnchor(RigidPose head)
        {
            RigidPose reference;
            if (!head.IsRigid || !RigidPose.TryAnchorScene(head, out reference))
                return false;
            // Preserve the avatar's eye height at entry, including for a seated user.
            reference = new RigidPose(reference.X, reference.Y, reference.Z, head.Position);
            trackingToReference = reference.Inverse();
            Anchored = true;
            return true;
        }

        internal static Vector3 AvatarEyeOrigin(Vector3 playerPosition, float eyeLevel)
        {
            return playerPosition + Vector3.UnitZ * eyeLevel;
        }

        internal static bool TryAdvanceBodyYaw(Vector3 stockForward, float before, float after, out Vector3 forward)
        {
            forward = stockForward;
            float step = YawDelta(after, before);
            double cameraYaw = Math.Atan2(stockForward.Y, stockForward.X) * 180.0 / Math.PI;
            // Only replace the yaw of a camera that still has the pre-update
            // first-person heading. Leave authored camera moves and snaps alone.
            if (!(Math.Abs(step) > 0f && Math.Abs(step) <= 5f &&
                Math.Abs(YawDelta((float)cameraYaw, before)) <= 0.125f) ||
                stockForward.X * stockForward.X + stockForward.Y * stockForward.Y < 0.0001f)
                return false;
            double radians = after * Math.PI / 180.0;
            float length = (float)Math.Sqrt(stockForward.X * stockForward.X + stockForward.Y * stockForward.Y);
            forward = new Vector3(length * (float)Math.Cos(radians), length * (float)Math.Sin(radians), stockForward.Z);
            return true;
        }

        internal static float YawDelta(float current, float previous)
        {
            float delta = (current - previous) % 360f;
            return delta > 180f ? delta - 360f : delta < -180f ? delta + 360f : delta;
        }

        internal RigidPose HeadInWorld(RigidPose head, Vector3 eyeOrigin, Vector3 bodyForward)
        {
            Vector3 forward = Vector3.Normalize(new Vector3(bodyForward.X, bodyForward.Y, 0));
            var referenceToWorld = new RigidPose(Vector3.Cross(forward, Vector3.UnitZ),
                Vector3.UnitZ, -forward, eyeOrigin);
            return referenceToWorld.Compose(InGameUnits(trackingToReference.Compose(head)));
        }

        internal static RigidPose EyeInWorld(RigidPose headInWorld, RigidPose eyeToHead)
        {
            return headInWorld.Compose(InGameUnits(eyeToHead));
        }

        internal static Vector3 HorizontalForward(RigidPose head)
        {
            Vector3 forward = new Vector3(-head.Z.X, -head.Z.Y, 0);
            if (forward.LengthSquared() < 0.0001f)
                forward = Vector3.Cross(Vector3.UnitZ, head.X);
            return Vector3.Normalize(forward);
        }

        internal static float LateralReach(RigidPose eye, float[] projection, Vector3 horizontalRight)
        {
            // At one unit of forward eye depth, bound all four rays in the direction
            // used by the stock horizon's horizontal geometry.
            float x = Vector3.Dot(eye.X, horizontalRight) / projection[0];
            float y = Vector3.Dot(eye.Y, horizontalRight) / projection[5];
            float centre = x * projection[8] + y * projection[9] - Vector3.Dot(eye.Z, horizontalRight);
            return Math.Abs(centre) + Math.Abs(x) + Math.Abs(y);
        }

        private static RigidPose InGameUnits(RigidPose pose)
        {
            return new RigidPose(pose.X, pose.Y, pose.Z, pose.Position * UnitsPerMetre);
        }
    }
}
