using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using ProteusVR.OpenVrProbe;
using Valve.VR;
using Game = Wuwei.Core.Game;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private static void TestMotionInput(ProbeLog log)
        {
            Require(OpenVR.IVRInput_Version == "IVRInput_010" && IntPtr.Size == 4 &&
                Marshal.SizeOf(typeof(IVRInput)) == 128, "32 Win32 input slots");
            string[] slots = { "SetActionManifestPath", "GetActionSetHandle", "GetActionHandle",
                "GetInputSourceHandle", "UpdateActionState", "GetDigitalActionData", "GetAnalogActionData" };
            for (int i = 0; i < slots.Length; i++)
            {
                Type signature = AccessTools.Field(typeof(IVRInput), slots[i]).FieldType;
                var convention = (UnmanagedFunctionPointerAttribute)Attribute.GetCustomAttribute(signature,
                    typeof(UnmanagedFunctionPointerAttribute));
                Require(convention.CallingConvention == CallingConvention.StdCall &&
                    (int)Marshal.OffsetOf(typeof(IVRInput), slots[i]) == 4 * i, slots[i] + " Win32 ABI");
            }
            Require(Marshal.SizeOf(typeof(VRActiveActionSet_t)) == 32 &&
                (int)Marshal.OffsetOf(typeof(VRActiveActionSet_t), "nPriority") == 28 &&
                Marshal.SizeOf(typeof(InputAnalogActionData_t)) == 48 &&
                (int)Marshal.OffsetOf(typeof(InputAnalogActionData_t), "activeOrigin") == 8 &&
                (int)Marshal.OffsetOf(typeof(InputAnalogActionData_t), "x") == 16 &&
                (int)Marshal.OffsetOf(typeof(InputAnalogActionData_t), "fUpdateTime") == 40 &&
                Marshal.SizeOf(typeof(InputDigitalActionData_t)) == 24 &&
                (int)Marshal.OffsetOf(typeof(InputDigitalActionData_t), "bState") == 16 &&
                (int)Marshal.OffsetOf(typeof(InputDigitalActionData_t), "bChanged") == 17 &&
                (int)Marshal.OffsetOf(typeof(InputDigitalActionData_t), "fUpdateTime") == 20, "Win32 action data ABI");

            var fixture = new MotionFixture();
            fixture.Run(log);
            TestMotionMerge();
            TestMotionChord();
            TestMotionMenuTap();
            log.Write("SteamVR input ABI, polling, recovery, mixed controls, recenter chord, page navigation and menu tap passed.");
        }

        private sealed class MotionFixture
        {
            private const ulong SetHandle = 0x100000001UL;
            private readonly string[] names = { "move", "turn", "confirm", "menu", "back", "previous", "next", "recenter",
                "leftstick", "rightstick", "menutap" };
            private int registered, handles, updates, reads;
            private bool available = true, inactive, badHandle, reject;
            private bool optionalInactive, tapDown, tapChanged;
            private ulong tapOrigin = 101;
            private EVRInputError updateError, readError;
            private EVREventType pending;
            private string directory;

            private EVRInputError Manifest(IntPtr path)
            {
                string expected = Path.Combine(directory, "actions.json");
                byte[] bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(expected) + 1];
                Marshal.Copy(path, bytes, 0, bytes.Length);
                Require(System.Text.Encoding.UTF8.GetString(bytes) == expected + "\0", "absolute UTF-8 action manifest");
                registered++;
                return reject ? EVRInputError.MismatchedActionManifest : EVRInputError.None;
            }

            private EVRInputError Set(IntPtr name, ref ulong handle)
            {
                Require(registered > 0 && Marshal.PtrToStringAnsi(name) == "/actions/game", "manifest before handles");
                handle = SetHandle;
                return EVRInputError.None;
            }

            private EVRInputError Handle(IntPtr name, ref ulong handle)
            {
                int index = Array.IndexOf(names, Marshal.PtrToStringAnsi(name).Replace("/actions/game/in/", ""));
                Require(index >= 0, "known action");
                handles++;
                handle = badHandle ? 0 : SetHandle + 1 + (ulong)index;
                return EVRInputError.None;
            }

            private EVRInputError Update(VRActiveActionSet_t[] sets, uint size, uint count)
            {
                Require(handles >= names.Length && count == 1 && size == 32 && sets[0].ulActionSet == SetHandle &&
                    sets[0].ulRestrictedToDevice == 0, "one unrestricted action set");
                updates++;
                return updateError;
            }

            private EVRInputError Analog(ulong handle, ref InputAnalogActionData_t data, uint size, ulong source)
            {
                Require(updates > 0 && size == 48 && source == 0, "analog read after update");
                reads++;
                data.bActive = !inactive;
                data.x = handle == SetHandle + 1 ? -0.5f : 0.75f;
                data.y = handle == SetHandle + 2 ? -1 : 1;
                return EVRInputError.None;
            }

            private EVRInputError Digital(ulong handle, ref InputDigitalActionData_t data, uint size, ulong source)
            {
                Require(updates > 0 && size == 24 && source == 0, "digital read after update");
                reads++;
                data.bActive = !inactive && (!optionalInactive || handle <= SetHandle + 8);
                data.bState = handle == SetHandle + 3 || handle == SetHandle + 8 || handle == SetHandle + 9;
                if (handle == SetHandle + 11)
                {
                    data.bState = tapDown;
                    data.bChanged = tapChanged;
                    data.activeOrigin = tapOrigin;
                    data.fUpdateTime = -0.02f;
                }
                return readError;
            }

            private bool Poll(ref VREvent_t value, uint size)
            {
                Require(registered == 1, "registered before first event");
                value.eventType = (uint)pending;
                pending = 0;
                return value.eventType != 0;
            }

            internal void Run(ProbeLog log)
            {
                var table = new IVRInput { SetActionManifestPath = Manifest, GetActionSetHandle = Set,
                    GetActionHandle = Handle, UpdateActionState = Update, GetAnalogActionData = Analog,
                    GetDigitalActionData = Digital };
                IntPtr pointer = Marshal.AllocHGlobal(128);
                try
                {
                    Marshal.StructureToPtr(table, pointer, false);
                    Func<string, IntPtr> get = version => version == "IVRInput_010" ? pointer : IntPtr.Zero;
                    directory = AppDomain.CurrentDomain.BaseDirectory;
                    Require(MotionInput.Start(get, Path.Combine(directory, "absent"), log) == null && registered == 0,
                        "missing manifest is optional");
                    var runtime = (VrSession)FormatterServices.GetUninitializedObject(typeof(VrSession));
                    var system = (CVRSystem)FormatterServices.GetUninitializedObject(typeof(CVRSystem));
                    AccessTools.Field(typeof(CVRSystem), "FnTable").SetValue(system, new IVRSystem {
                        IsInputAvailable = () => available, PollNextEvent = Poll });
                    AccessTools.Field(typeof(VrSession), "system").SetValue(runtime, system);
                    AccessTools.Field(typeof(VrSession), "log").SetValue(runtime, log);
                    var input = MotionInput.Start(get, directory, log);
                    AccessTools.Field(typeof(VrSession), "motion").SetValue(runtime, input);
                    Require(!runtime.QuitRequested(), "first event poll");
                    MotionSample frame = runtime.ReadMotion(1, false);
                    Require(frame.Active == 0x7FF && frame.MoveX == -0.5f && frame.MoveY == 1 &&
                        frame.TurnX == 0.75f && frame.TurnY == -1 && frame.Confirm && !frame.Menu && frame.Recenter &&
                        frame.LeftStick && !frame.RightStick && !frame.MenuTap &&
                        updates == 1 && reads == 11 && handles == 11, "one action snapshot");
                    inactive = true;
                    frame = runtime.ReadMotion(1, false);
                    Require(handles == 11 && updates == 2 && reads == 22 && frame.Active == 0 &&
                        !frame.Confirm && frame.TurnX == 0, "cached handles and inactive payload discarded");
                    inactive = false;
                    available = false;
                    Require(runtime.ReadMotion(1, false).Active == 0 && updates == 2, "input unavailable");
                    available = true;
                    foreach (EVREventType e in new[] { EVREventType.VREvent_DashboardDeactivated,
                        EVREventType.VREvent_TrackedDeviceDeactivated, EVREventType.VREvent_WirelessReconnect,
                        EVREventType.VREvent_InputFocusChanged, EVREventType.VREvent_SceneApplicationStateChanged,
                        EVREventType.VREvent_Input_BindingsUpdated })
                    {
                        pending = e;
                        Require(!runtime.QuitRequested() && runtime.ReadMotion(1, false).Active == 0 &&
                            runtime.ReadMotion(1, false).Active == 0x7FF, "interrupt and resume " + e);
                    }
                    Require(handles == 22, "binding reload refreshes handles");
                    optionalInactive = true;
                    frame = input.Read();
                    Require(frame.Active == 0xFF && frame.Recenter && !frame.HasStickClicks && !frame.LeftStick,
                        "legacy binding works with new actions inactive");
                    optionalInactive = false;
                    tapDown = tapChanged = true;
                    frame = input.Read();
                    Require(frame.MenuTap && frame.MenuTapChanged && frame.MenuTapUpdateTime == -0.02f, "tap down edge timing");
                    tapDown = false;
                    Require(input.Read().MenuTapChanged, "release from the same action origin");
                    tapDown = true;
                    input.Read();
                    tapOrigin++;
                    tapDown = false;
                    Require(!input.Read().MenuTapChanged, "release from a different origin is ignored");
                    tapDown = true;
                    input.Read();
                    input.Observe(EVREventType.VREvent_TrackedDeviceDeactivated);
                    Require(input.Read().Active == 0, "disconnect discards the sample");
                    tapDown = false;
                    Require(!input.Read().MenuTapChanged, "disconnect invalidates the pending tap origin");
                    tapChanged = false;
                    readError = EVRInputError.InvalidHandle;
                    Require(input.Read().Active == 0, "discard partial data");
                    readError = EVRInputError.None;
                    for (int i = 0; i < 60; i++) Require(input.Read().Active == 0, "bounded retry");
                    Require(input.Read().Active == 0x7FF, "recover after read failure");
                    updateError = EVRInputError.IPCError;
                    Require(input.Read().Active == 0, "failed update clears snapshot");
                    updateError = EVRInputError.None;
                    badHandle = true;
                    input = MotionInput.Start(get, directory, log);
                    Require(input != null && input.Read().Active == 0, "zero handle");
                    badHandle = false;
                    reject = true;
                    Require(MotionInput.Start(get, directory, log) == null, "runtime manifest rejection");
                    reject = false;
                    Require(MotionInput.Start(get, directory, log).Read().Active == 0x7FF, "fresh session");
                }
                finally
                {
                    Marshal.FreeHGlobal(pointer);
                    GC.KeepAlive(table);
                }
            }
        }

        private static void TestMotionMerge()
        {
            var controls = new VrControls();
            var absent = default(GamePadState);
            var idle = new MotionSample { Active = 255 };
            var held = new MotionSample { Active = 255, MoveX = -0.7f, TurnY = 1, Confirm = true, Recenter = true };
            Require(!controls.Sample(absent, held, true, false, false, 0).IsConnected, "cold title needs motion release");
            controls.Sample(absent, idle, true, false, false, 0);
            Require(controls.Sample(absent, held, true, false, false, 0).IsButtonDown(Buttons.A) &&
                controls.TakeMotionRecenter(true, 0) == null, "motion-only title");
            controls.RequireNeutral();
            Require(!controls.Sample(absent, held, true, true, true, 0).IsConnected, "loading release");
            controls.Sample(Pad(0), idle, true, true, true, 0);
            var mixed = controls.Sample(Pad(Buttons.A | Buttons.Start, 0.8f, -0.4f), held, true, true, true, 0);
            Require(mixed.ThumbSticks.Left.X == 0.8f && mixed.ThumbSticks.Right.Y == 1 &&
                mixed.IsButtonDown(Buttons.A) && mixed.IsButtonDown(Buttons.Start), "whole sticks and combined levels");
            Require(controls.TakeMotionRecenter(true, 0) == "SteamVR Recenter" && controls.TakeMotionRecenter(true, 0) == null, "consume recenter once");
            Require(controls.Sample(Pad(0), held, true, true, true, 0).IsButtonDown(Buttons.A) &&
                controls.TakeMotionRecenter(true, 0) == null, "release one confirm source without another rising edge");
            var previous = AccessTools.Field(typeof(Game), "prevGamePadState");
            var current = AccessTools.Field(typeof(Game), "currentGamePadState");
            object oldPrevious = previous.GetValue(null), oldCurrent = current.GetValue(null);
            try
            {
                previous.SetValue(null, absent);
                current.SetValue(null, mixed);
                Require(Game.ButtonAJustPressed && Game.ButtonStartJustPressed, "stock combined button edges");
                previous.SetValue(null, mixed);
                current.SetValue(null, controls.Pad);
                Require(!Game.ButtonAJustPressed && !Game.ButtonStartJustPressed, "no repeated stock edge");
            }
            finally
            {
                previous.SetValue(null, oldPrevious);
                current.SetValue(null, oldCurrent);
            }
            controls.Sample(absent, idle, true, true, true, 0);
            controls.Sample(absent, held, true, true, true, 0);
            Require(controls.TakeMotionRecenter(false, 0) == null, "unanchored recenter discarded");
            controls.Sample(absent, held, true, true, true, 0);
            Require(controls.TakeMotionRecenter(true, 0) == null, "no delayed recenter");
            Require(!controls.Sample(Pad(Buttons.A), held, false, true, true, 0).IsConnected &&
                !controls.Sample(Pad(Buttons.A), held, true, true, true, 0).IsConnected, "focus requires both releases");
            controls.Sample(Pad(0), held, true, true, true, 0);
            Require(controls.Sample(Pad(Buttons.Start), held, true, true, true, 0).IsButtonDown(Buttons.Start),
                "held motion does not block rearmed pad");
            controls.Sample(absent, idle, true, true, true, 0);
            Require(controls.Sample(Pad(Buttons.Start), held, true, true, true, 0).ThumbSticks.Left.X == -0.7f,
                "held reconnecting pad does not block motion");
            controls.Sample(Pad(0), default(MotionSample), true, true, true, 0);
            Require(controls.MotionTurnInterrupted, "disconnect clears pending motion turn smoothing");
            Require(controls.Sample(Pad(0, 0.6f), held, true, true, true, 0).ThumbSticks.Left.X == 0.6f, "held motion reconnect");
            controls.Sample(absent, idle, true, true, true, 0);
            var back = new MotionSample { Active = 255, Back = true, MoveY = 0.12f };
            Require(controls.Sample(absent, back, true, true, true, 0).IsButtonDown(Buttons.Back) &&
                controls.Pad.ThumbSticks.Left.Y == 0, "island hold Back and drift cutoff");
            Require(!controls.Sample(absent, back, true, false, false, 0).IsConnected, "no held Back across menu transition");
            controls.Sample(absent, idle, true, false, false, 0);
            Require(controls.Sample(absent, back, true, false, false, 0).IsButtonDown(Buttons.B), "menu Back");
        }

        private static void TestMotionChord()
        {
            var controls = new VrControls();
            var neutral = new MotionSample { Active = 0x71F };
            var left = neutral;
            left.LeftStick = true;
            var right = neutral;
            right.RightStick = true;
            var both = left;
            both.RightStick = true;
            const string recenter = "SteamVR L3 + R3";
            Func<MotionSample, GamePadState, double, string> play = (motion, pad, time) =>
            {
                var merged = controls.Sample(pad, motion, true, true, true, time);
                Require(!merged.IsButtonDown(Buttons.LeftShoulder) && !merged.IsButtonDown(Buttons.RightShoulder),
                    "no stick page actions in gameplay");
                Require(!controls.ObserveRecenter(true, time), "motion clicks never form a physical pad chord");
                return controls.TakeMotionRecenter(true, time);
            };
            var noPad = default(GamePadState);
            play(neutral, Pad(0), 0);
            Require(play(left, Pad(Buttons.RightStick), 1) == null && play(left, Pad(Buttons.RightStick), 2) == null,
                "physical right plus motion left never recenters");
            Require(play(right, Pad(Buttons.LeftStick), 3) == null && play(right, Pad(Buttons.LeftStick), 4) == null,
                "physical left plus motion right never recenters");
            Require(play(both, noPad, 5) == null && play(both, noPad, 5.649) == null &&
                play(left, noPad, 5.651) == null, "releasing either click cancels an incomplete hold");
            Require(play(both, noPad, 6) == null && play(both, noPad, 6.649) == null &&
                play(both, noPad, 6.651) == recenter && play(both, noPad, 8) == null, "0.65 second hold fires once");
            Require(play(right, noPad, 9) == null && play(both, noPad, 10) == null && play(both, noPad, 11) == null,
                "after firing both sticks must return to neutral");
            play(neutral, noPad, 12);
            Require(play(both, noPad, 13) == null && play(both, noPad, 13.651) == recenter, "fresh repeat after release");

            play(neutral, noPad, 14);
            play(both, noPad, 15);
            Require(controls.TakeMotionRecenter(false, 16) == null && play(both, noPad, 17) == null,
                "an ineligible render or lost pose cancels the hold");
            play(neutral, noPad, 18);
            play(both, noPad, 19);
            play(default(MotionSample), noPad, 19.2);
            Require(play(both, noPad, 20) == null && play(both, noPad, 21) == null,
                "lost runtime input requires neutral on reconnect");
            play(neutral, noPad, 22);
            play(both, noPad, 23);
            controls.RequireNeutral();
            Require(play(both, noPad, 24) == null && play(both, noPad, 25) == null,
                "loading or dashboard transition discards a partial chord");

            Func<MotionSample, Buttons, bool> page = (motion, button) =>
                controls.Sample(noPad, motion, true, true, false, 26).IsButtonDown(button);
            page(neutral, Buttons.LeftShoulder);
            Require(!page(left, Buttons.LeftShoulder) && !page(both, Buttons.RightShoulder) &&
                !page(right, Buttons.RightShoulder) && !page(neutral, Buttons.LeftShoulder),
                "staggered chord produces no page change, including on release");
            Require(!page(left, Buttons.LeftShoulder) && page(neutral, Buttons.LeftShoulder) &&
                !page(neutral, Buttons.LeftShoulder), "individual left click pages once");
            Require(!page(right, Buttons.RightShoulder) && page(neutral, Buttons.RightShoulder) &&
                !page(neutral, Buttons.RightShoulder), "individual right click pages once");
            var legacy = new MotionSample { Active = 0xFF };
            page(legacy, Buttons.LeftShoulder);
            legacy.Previous = legacy.Next = true;
            Require(page(legacy, Buttons.LeftShoulder) && page(legacy, Buttons.RightShoulder) &&
                controls.TakeMotionRecenter(true, 28) == null, "legacy page actions do not represent stick clicks");
        }

        private static void TestMotionMenuTap()
        {
            var controls = new VrControls();
            var neutral = new MotionSample { Active = 0x71F };
            var release = neutral;
            release.MenuTapChanged = true;
            var down = release;
            down.MenuTap = true;
            var held = down;
            held.MenuTapChanged = false;
            Func<MotionSample, bool, double, bool> island = (motion, playing, now) =>
                controls.Sample(Pad(0), motion, true, true, playing, now).IsButtonDown(Buttons.Start);

            island(neutral, true, 1);
            Require(!island(down, true, 2) && island(release, true, 2.2) &&
                !island(neutral, false, 2.3), "short tap supplies one Start pulse to open the menu");
            Require(!island(down, false, 3) && island(release, false, 3.2) &&
                !island(neutral, true, 3.3), "short tap supplies one Start pulse to close the menu");
            Require(!island(down, true, 4) && !island(held, true, 5) && !island(release, true, 6),
                "holding Options never toggles, including on release");
            var delayed = down;
            delayed.MenuTapUpdateTime = -0.5f;
            Require(!island(delayed, true, 7) && !island(release, true, 7.1), "use the runtime edge time for a delayed press");
            Require(!island(down, true, 8) && !island(neutral, true, 8.1), "release requires a reported edge");

            Require(!island(down, true, 9), "begin tap before origin change");
            controls.CancelMenuTap();
            Require(!island(held, true, 9.1) && !island(release, true, 9.2), "system recenter cancels the pending tap");
            Require(!island(down, true, 10), "begin tap before focus loss");
            controls.Sample(Pad(0), held, false, true, true, 10.1);
            Require(!island(release, true, 10.2), "release during focus recovery is silent");
            Require(!island(down, true, 11), "begin tap before dashboard");
            controls.RequireNeutral();
            Require(!island(held, true, 11.1) && !island(release, true, 11.2),
                "dashboard rearm ignores held Options and its release");
            island(down, true, 12);
            island(default(MotionSample), true, 12.1);
            Require(!island(release, true, 12.2), "lost action availability cancels the press");
            island(down, true, 13);
            Require(!island(release, false, 13.2), "menu transition cancels a press started in gameplay");
            controls.RequireNeutral();
            controls.Sample(Pad(0), neutral, true, false, false, 14);
            Require(!controls.Sample(Pad(0), down, true, false, false, 14.1).IsButtonDown(Buttons.Start) &&
                !controls.Sample(Pad(0), release, true, false, false, 14.2).IsButtonDown(Buttons.Start),
                "title ignores tap gestures");
            controls.RequireNeutral();
            island(neutral, true, 15);
            Require(controls.Sample(Pad(Buttons.Start), down, true, true, true, 15.1).IsButtonDown(Buttons.Start),
                "conventional Start acts on press independently of Options");
            var fallback = neutral;
            fallback.Active = 0x31F;
            island(fallback, false, 16);
            fallback.Menu = true;
            Require(island(fallback, false, 16.1), "direct menu binding works when Options is unavailable");
        }
    }
}
