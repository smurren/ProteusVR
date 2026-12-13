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
            log.Write("SteamVR input ABI, registration, polling, recovery and mixed controls passed.");
        }

        private sealed class MotionFixture
        {
            private const ulong SetHandle = 0x100000001UL;
            private readonly string[] names = { "move", "turn", "confirm", "menu", "back", "previous", "next", "recenter" };
            private int registered, handles, updates, reads;
            private bool available = true, inactive, badHandle, reject;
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
                Require(handles >= 8 && count == 1 && size == 32 && sets[0].ulActionSet == SetHandle &&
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
                data.bActive = !inactive;
                data.bState = handle == SetHandle + 3 || handle == SetHandle + 8;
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
                    Require(frame.Active == 255 && frame.MoveX == -0.5f && frame.MoveY == 1 &&
                        frame.TurnX == 0.75f && frame.TurnY == -1 && frame.Confirm && !frame.Menu && frame.Recenter &&
                        updates == 1 && reads == 8 && handles == 8, "one action snapshot");
                    inactive = true;
                    frame = runtime.ReadMotion(1, false);
                    Require(handles == 8 && updates == 2 && reads == 16 && frame.Active == 0 &&
                        !frame.Confirm && frame.TurnX == 0, "cached handles and inactive payload discarded");
                    inactive = false;
                    available = false;
                    Require(runtime.ReadMotion(1, false).Active == 0 && updates == 2, "input unavailable");
                    available = true;
                    foreach (EVREventType e in new[] { EVREventType.VREvent_DashboardDeactivated,
                        EVREventType.VREvent_TrackedDeviceDeactivated, EVREventType.VREvent_WirelessReconnect,
                        EVREventType.VREvent_Input_BindingsUpdated })
                    {
                        pending = e;
                        Require(!runtime.QuitRequested() && runtime.ReadMotion(1, false).Active == 0 &&
                            runtime.ReadMotion(1, false).Active == 255, "interrupt and resume " + e);
                    }
                    Require(handles == 16, "binding reload refreshes handles");
                    readError = EVRInputError.InvalidHandle;
                    Require(input.Read().Active == 0, "discard partial data");
                    readError = EVRInputError.None;
                    for (int i = 0; i < 60; i++) Require(input.Read().Active == 0, "bounded retry");
                    Require(input.Read().Active == 255, "recover after read failure");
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
                    Require(MotionInput.Start(get, directory, log).Read().Active == 255, "fresh session");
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
            Require(!controls.Sample(absent, held, true, false).IsConnected, "cold title needs motion release");
            controls.Sample(absent, idle, true, false);
            Require(controls.Sample(absent, held, true, false).IsButtonDown(Buttons.A) &&
                !controls.TakeMotionRecenter(true), "motion-only title");
            controls.RequireNeutral();
            Require(!controls.Sample(absent, held, true, true).IsConnected, "loading release");
            controls.Sample(Pad(0), idle, true, true);
            var mixed = controls.Sample(Pad(Buttons.A | Buttons.Start, 0.8f, -0.4f), held, true, true);
            Require(mixed.ThumbSticks.Left.X == 0.8f && mixed.ThumbSticks.Right.Y == 1 &&
                mixed.IsButtonDown(Buttons.A) && mixed.IsButtonDown(Buttons.Start), "whole sticks and combined levels");
            Require(controls.TakeMotionRecenter(true) && !controls.TakeMotionRecenter(true), "consume recenter once");
            Require(controls.Sample(Pad(0), held, true, true).IsButtonDown(Buttons.A) &&
                !controls.TakeMotionRecenter(true), "release one confirm source without another rising edge");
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
            controls.Sample(absent, idle, true, true);
            controls.Sample(absent, held, true, true);
            Require(!controls.TakeMotionRecenter(false), "unanchored recenter discarded");
            controls.Sample(absent, held, true, true);
            Require(!controls.TakeMotionRecenter(true), "no delayed recenter");
            Require(!controls.Sample(Pad(Buttons.A), held, false, true).IsConnected &&
                !controls.Sample(Pad(Buttons.A), held, true, true).IsConnected, "focus requires both releases");
            controls.Sample(Pad(0), held, true, true);
            Require(controls.Sample(Pad(Buttons.Start), held, true, true).IsButtonDown(Buttons.Start),
                "held motion does not block rearmed pad");
            controls.Sample(absent, idle, true, true);
            Require(controls.Sample(Pad(Buttons.Start), held, true, true).ThumbSticks.Left.X == -0.7f,
                "held reconnecting pad does not block motion");
            controls.Sample(Pad(0), default(MotionSample), true, true);
            Require(controls.MotionTurnInterrupted, "disconnect clears pending motion turn smoothing");
            Require(controls.Sample(Pad(0, 0.6f), held, true, true).ThumbSticks.Left.X == 0.6f, "held motion reconnect");
            controls.Sample(absent, idle, true, true);
            var back = new MotionSample { Active = 255, Back = true, MoveY = 0.12f };
            Require(controls.Sample(absent, back, true, true).IsButtonDown(Buttons.Back) &&
                controls.Pad.ThumbSticks.Left.Y == 0, "island hold Back and drift cutoff");
            Require(!controls.Sample(absent, back, true, false).IsConnected, "no held Back across menu transition");
            controls.Sample(absent, idle, true, false);
            Require(controls.Sample(absent, back, true, false).IsButtonDown(Buttons.B), "menu Back");
        }
    }
}
