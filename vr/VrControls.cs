using Microsoft.Xna.Framework.Input;

namespace ProteusVR
{
    internal sealed class VrControls
    {
        internal const double RecenterHoldSeconds = 0.65;
        private static readonly Buttons[] GameButtons = { Buttons.A, Buttons.B, Buttons.Y, Buttons.Start,
            Buttons.Back, Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.DPadUp, Buttons.DPadDown,
            Buttons.DPadLeft, Buttons.DPadRight, Buttons.LeftStick, Buttons.RightStick };
        private bool requireNeutral, requireStickRelease;
        private double heldSince = -1;
        internal GamePadState Pad { get; private set; }

        internal void RequireNeutral()
        {
            requireNeutral = true;
            Pad = default(GamePadState);
            ObserveRecenter(false, 0);
        }

        internal GamePadState FilterPad(GamePadState sample, bool allowed)
        {
            if (!allowed || !sample.IsConnected)
                requireNeutral = true;
            if (allowed && sample.IsConnected && requireNeutral && IsNeutral(sample))
                requireNeutral = false;
            Pad = requireNeutral ? default(GamePadState) : sample;
            return Pad;
        }

        private static bool IsNeutral(GamePadState sample)
        {
            const float neutral = 0.05f; // Applied only when rearming, after the stock pad deadzone.
            if (sample.ThumbSticks.Left.LengthSquared > neutral * neutral ||
                sample.ThumbSticks.Right.LengthSquared > neutral * neutral)
                return false;
            foreach (Buttons button in GameButtons)
                if (sample.IsButtonDown(button))
                    return false;
            return true;
        }

        internal bool ObserveRecenter(bool allowed, double now)
        {
            bool left = Pad.IsButtonDown(Buttons.LeftStick), right = Pad.IsButtonDown(Buttons.RightStick);
            if (!allowed || !Pad.IsConnected)
            {
                heldSince = -1;
                requireStickRelease = true;
                return false;
            }
            if (!left && !right)
                requireStickRelease = false;
            if (requireStickRelease || !left || !right)
            {
                heldSince = -1;
                return false;
            }
            if (heldSince < 0)
                heldSince = now;
            if (now - heldSince < RecenterHoldSeconds)
                return false;
            requireStickRelease = true;
            return true;
        }
    }
}
