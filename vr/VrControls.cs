using Microsoft.Xna.Framework.Input;
using ProteusVR.OpenVrProbe;
using Wuwei.Maths;

namespace ProteusVR
{
    internal sealed class VrControls
    {
        internal const double RecenterHoldSeconds = 0.65;
        private static readonly Buttons[] GameButtons = { Buttons.A, Buttons.B, Buttons.Y, Buttons.Start,
            Buttons.Back, Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.DPadUp, Buttons.DPadDown,
            Buttons.DPadLeft, Buttons.DPadRight, Buttons.LeftStick, Buttons.RightStick };
        private bool requireNeutral, requireStickRelease;
        private bool motionArmed, recenterDown, recenterPending, wasPlaying;
        private bool motionTurning;
        internal bool MotionTurnInterrupted { get; private set; }
        private int activeActions;
        private GamePadState physical;
        private double heldSince = -1;
        internal GamePadState Pad { get; private set; }

        internal void RequireNeutral()
        {
            requireNeutral = true;
            motionArmed = recenterPending = false;
            physical = Pad = default(GamePadState);
            ObserveRecenter(false, 0);
        }

        internal GamePadState FilterPad(GamePadState sample, bool allowed)
        {
            if (!allowed || !sample.IsConnected)
                requireNeutral = true;
            if (allowed && sample.IsConnected && requireNeutral && IsNeutral(sample))
                requireNeutral = false;
            physical = Pad = requireNeutral ? default(GamePadState) : sample;
            return Pad;
        }

        internal GamePadState Sample(GamePadState gamepad, MotionSample motion, bool allowed, bool playing)
        {
            FilterPad(gamepad, allowed);
            recenterPending = false;
            bool interrupted = !allowed || motion.Active != activeActions || playing != wasPlaying;
            MotionTurnInterrupted = interrupted && motionTurning;
            motionTurning = false;
            if (interrupted) motionArmed = false;
            activeActions = motion.Active;
            wasPlaying = playing;
            if (!allowed || activeActions == 0)
                return Pad;

            var move = new Vector2f(Axis(motion.MoveX), Axis(motion.MoveY));
            var turn = new Vector2f(Axis(motion.TurnX), Axis(motion.TurnY));
            Buttons buttons = 0;
            if (motion.Confirm) buttons |= Buttons.A;
            if (motion.Menu) buttons |= Buttons.Start;
            if (motion.Back) buttons |= playing ? Buttons.Back : Buttons.B;
            if (motion.Previous) buttons |= Buttons.LeftShoulder;
            if (motion.Next) buttons |= Buttons.RightShoulder;

            bool idle = buttons == 0 && move.LengthSquared == 0 && turn.LengthSquared == 0;
            if (!motionArmed)
            {
                motionArmed = idle && !motion.Recenter;
                recenterDown = false;
                return Pad;
            }
            recenterPending = playing && motion.Recenter && !recenterDown;
            recenterDown = motion.Recenter;
            if (idle) return Pad;

            // Merge levels before Wuwei compares consecutive states for button edges.
            // Select each whole vector independently, keeping Player One on ties.
            if (physical.IsConnected)
            {
                foreach (Buttons button in GameButtons)
                    if (physical.IsButtonDown(button)) buttons |= button;
                if (physical.IsButtonDown(Buttons.X)) buttons |= Buttons.X;
                if (physical.IsButtonDown(Buttons.BigButton)) buttons |= Buttons.BigButton;
                if (physical.ThumbSticks.Left.LengthSquared >= move.LengthSquared)
                    move = physical.ThumbSticks.Left;
            }
            motionTurning = turn.LengthSquared > physical.ThumbSticks.Right.LengthSquared;
            if (!motionTurning) turn = physical.ThumbSticks.Right;
            Pad = new GamePadState(new GamePadThumbSticks(move, turn), physical.Triggers,
                new GamePadButtons(buttons), physical.DPad);
            return Pad;
        }

        private static float Axis(float value)
        {
            // Same independent-axis cutoff as Wuwei's default GetState(PlayerIndex).
            return System.Math.Abs(value) < 0.27f ? 0 : value;
        }

        internal bool TakeMotionRecenter(bool allowed)
        {
            bool fire = recenterPending && allowed;
            recenterPending = false;
            return fire;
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
            bool left = physical.IsButtonDown(Buttons.LeftStick), right = physical.IsButtonDown(Buttons.RightStick);
            if (!allowed || !physical.IsConnected)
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
