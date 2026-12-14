using Microsoft.Xna.Framework.Input;
using ProteusVR.OpenVrProbe;
using Wuwei.Maths;

namespace ProteusVR
{
    internal sealed class VrControls
    {
        internal const double RecenterHoldSeconds = 0.65;
        internal const double MenuTapSeconds = 0.35;
        private static readonly Buttons[] GameButtons = { Buttons.A, Buttons.B, Buttons.Y, Buttons.Start,
            Buttons.Back, Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.DPadUp, Buttons.DPadDown,
            Buttons.DPadLeft, Buttons.DPadRight, Buttons.LeftStick, Buttons.RightStick };
        private bool requireNeutral;
        private bool motionArmed, recenterDown, recenterPending, wasPlaying;
        private bool motionTurning;
        private bool motionLeftStick, motionRightStick, motionHasStickClicks;
        private bool pageChord;
        private Buttons pendingPage;
        private bool menuTapArmed;
        private double? menuPressTime;
        internal bool MotionTurnInterrupted { get; private set; }
        private int activeActions;
        private GamePadState physical;
        private StickHold gamepadHold, motionHold;
        internal GamePadState Pad { get; private set; }

        internal void RequireNeutral()
        {
            requireNeutral = true;
            InterruptMotion();
            recenterPending = false;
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

        internal GamePadState Sample(GamePadState gamepad, MotionSample motion, bool allowed, bool onIsland, bool playing, double now)
        {
            FilterPad(gamepad, allowed);
            recenterPending = false;
            bool interrupted = !allowed || motion.Active != activeActions || playing != wasPlaying;
            MotionTurnInterrupted = interrupted && motionTurning;
            motionTurning = false;
            if (interrupted) InterruptMotion();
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

            if (!motionArmed)
            {
                motionArmed = buttons == 0 && move.LengthSquared == 0 && turn.LengthSquared == 0 &&
                    !motion.Recenter && !motion.LeftStick && !motion.RightStick && !motion.MenuTap;
                recenterDown = false;
                if (!motionArmed) return Pad;
            }
            recenterPending = playing && motion.Recenter && !recenterDown;
            recenterDown = motion.Recenter;
            motionHasStickClicks = motion.HasStickClicks;
            motionLeftStick = motion.LeftStick;
            motionRightStick = motion.RightStick;
            if (ObserveMenuTap(onIsland, motion, now)) buttons |= Buttons.Start;
            if (!playing) buttons |= ObserveStickPages();
            if (buttons == 0 && move.LengthSquared == 0 && turn.LengthSquared == 0) return Pad;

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

        private void InterruptMotion()
        {
            motionArmed = motionHasStickClicks = motionLeftStick = motionRightStick = false;
            motionHold.Observe(false, false, false, 0);
            pendingPage = 0;
            pageChord = false;
            CancelMenuTap();
        }

        private Buttons ObserveStickPages()
        {
            Buttons click = (motionLeftStick ? Buttons.LeftShoulder : 0) |
                (motionRightStick ? Buttons.RightShoulder : 0);
            if (click == 0)
            {
                Buttons page = pendingPage;
                pendingPage = 0;
                pageChord = false;
                return page;
            }
            // Wait for release so a staggered two-stick press cannot turn a page.
            pageChord |= (motionLeftStick && motionRightStick) || (pendingPage != 0 && pendingPage != click);
            pendingPage = pageChord ? 0 : click;
            return 0;
        }

        internal void CancelMenuTap()
        {
            menuTapArmed = false;
            menuPressTime = null;
        }

        private bool ObserveMenuTap(bool onIsland, MotionSample motion, double now)
        {
            if (!onIsland || !motion.IsActive(MotionInput.ActionId.MenuTap))
            {
                CancelMenuTap();
                return false;
            }

            double edgeTime = now + motion.MenuTapUpdateTime;
            if (!motion.MenuTap)
            {
                double? duration = edgeTime - menuPressTime;
                bool fire = motion.MenuTapChanged && duration >= 0 && duration <= MenuTapSeconds;
                menuPressTime = null;
                menuTapArmed = true;
                return fire;
            }
            if (menuTapArmed)
            {
                menuTapArmed = false;
                if (motion.MenuTapChanged) menuPressTime = edgeTime;
            }
            return false;
        }

        internal bool ObserveMotionChord(bool allowed, double now)
        {
            return motionHold.Observe(allowed && motionArmed && motionHasStickClicks,
                motionLeftStick, motionRightStick, now);
        }

        internal string TakeMotionRecenter(bool allowed, double now)
        {
            bool chord = ObserveMotionChord(allowed, now);
            bool dedicated = recenterPending && allowed;
            recenterPending = false;
            return chord ? "SteamVR L3 + R3" : dedicated ? "SteamVR Recenter" : null;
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
            return gamepadHold.Observe(allowed && physical.IsConnected, physical.IsButtonDown(Buttons.LeftStick),
                physical.IsButtonDown(Buttons.RightStick), now);
        }

        private struct StickHold
        {
            private bool requireRelease;
            private double? heldSince;

            internal bool Observe(bool allowed, bool left, bool right, double now)
            {
                if (!allowed) requireRelease = true;
                else if (!left && !right) requireRelease = false;
                if (requireRelease || !left || !right)
                {
                    heldSince = null;
                    return false;
                }
                if (!heldSince.HasValue) heldSince = now;
                if (now - heldSince.Value < RecenterHoldSeconds) return false;
                requireRelease = true;
                return true;
            }
        }
    }
}
