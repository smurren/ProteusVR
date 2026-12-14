using System;
using System.IO;
using System.Runtime.InteropServices;
using Valve.VR;

namespace ProteusVR.OpenVrProbe
{
    // No device IDs or runtime objects cross into gameplay.
    internal struct MotionSample
    {
        internal int Active;
        internal float MoveX, MoveY, TurnX, TurnY;
        internal bool Confirm, Menu, Back, Previous, Next, Recenter, LeftStick, RightStick, MenuTap;
        internal bool MenuTapChanged;
        internal float MenuTapUpdateTime;

        internal bool HasStickClicks { get { return IsActive(MotionInput.ActionId.LeftStick) && IsActive(MotionInput.ActionId.RightStick); } }
        internal bool IsActive(MotionInput.ActionId id) { return (Active & (1 << (int)id)) != 0; }
    }

    internal sealed class MotionInput
    {
        private const string SetPath = "/actions/game";
        internal enum ActionId { Move, Turn, Confirm, Menu, Back, Previous, Next, Recenter, LeftStick, RightStick, MenuTap }
        private static readonly string[] Names = Enum.GetNames(typeof(ActionId));
        private static readonly uint SetSize = (uint)Marshal.SizeOf(typeof(VRActiveActionSet_t));
        private static readonly uint AnalogSize = (uint)Marshal.SizeOf(typeof(InputAnalogActionData_t));
        private static readonly uint DigitalSize = (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t));
        private readonly VRActiveActionSet_t[] sets = new VRActiveActionSet_t[1];
        private readonly ulong[] handles = new ulong[Names.Length];
        private readonly CVRInput input;
        private readonly ProbeLog log;
        private bool resolved, interrupted;
        private int retryTicks, reports, availabilityReports, lastActive = -1;
        private ulong menuPressOrigin;

        internal static MotionInput Start(Func<string, IntPtr> getTable, string directory, ProbeLog log)
        {
            try
            {
                string path = Path.GetFullPath(Path.Combine(directory, "actions.json"));
                if (!File.Exists(path))
                    throw new FileNotFoundException("Missing actions.json");
                var input = new CVRInput(getTable(OpenVR.IVRInput_Version));
                EVRInputError error = input.SetActionManifestPath(path);
                if (error != EVRInputError.None)
                    throw new InvalidOperationException("SetActionManifestPath: " + error);
                log.Write("SteamVR motion input | {0} | {1}", OpenVR.IVRInput_Version, path);
                return new MotionInput(input, log);
            }
            catch (Exception error)
            {
                log.Write("SteamVR motion input unavailable | {0}", error.Message);
                return null;
            }
        }

        private MotionInput(CVRInput input, ProbeLog log)
        {
            this.input = input;
            this.log = log;
            Resolve();
        }

        private bool Resolve()
        {
            EVRInputError error = input.GetActionSetHandle(SetPath, ref sets[0].ulActionSet);
            if (error != EVRInputError.None || sets[0].ulActionSet == 0)
                return Failed(SetPath, error);
            for (int i = 0; i < handles.Length; i++)
            {
                string path = SetPath + "/in/" + Names[i].ToLowerInvariant();
                error = input.GetActionHandle(path, ref handles[i]);
                if (error != EVRInputError.None || handles[i] == 0)
                    return Failed(path, error);
            }
            resolved = true;
            return true;
        }

        internal void Observe(EVREventType type)
        {
            switch (type)
            {
                case EVREventType.VREvent_Input_ActionManifestReloaded:
                case EVREventType.VREvent_Input_ActionManifestLoadFailed:
                case EVREventType.VREvent_Input_BindingLoadFailed:
                case EVREventType.VREvent_Input_BindingLoadSuccessful:
                case EVREventType.VREvent_ActionBindingReloaded:
                case EVREventType.VREvent_Input_BindingsUpdated:
                case EVREventType.VREvent_Input_BindingSubscriptionChanged:
                    if (reports++ < 12) log.Write("SteamVR input | {0}", type);
                    resolved = false;
                    retryTicks = 0;
                    interrupted = true;
                    break;
                case EVREventType.VREvent_TrackedDeviceActivated:
                case EVREventType.VREvent_TrackedDeviceDeactivated:
                case EVREventType.VREvent_TrackedDeviceRoleChanged:
                case EVREventType.VREvent_WirelessDisconnect:
                case EVREventType.VREvent_WirelessReconnect:
                case EVREventType.VREvent_EnterStandbyMode:
                case EVREventType.VREvent_LeaveStandbyMode:
                case EVREventType.VREvent_InputFocusChanged:
                case EVREventType.VREvent_DashboardActivated:
                case EVREventType.VREvent_DashboardDeactivated:
                case EVREventType.VREvent_SceneApplicationChanged:
                case EVREventType.VREvent_SceneApplicationStateChanged:
                    interrupted = true;
                    break;
            }
        }

        internal MotionSample Read()
        {
            if (interrupted)
            {
                interrupted = false;
                menuPressOrigin = 0;
                return default(MotionSample);
            }
            if (retryTicks > 0)
            {
                retryTicks--;
                return default(MotionSample);
            }
            if (!resolved && !Resolve())
                return default(MotionSample);

            EVRInputError error = input.UpdateActionState(sets, SetSize);
            if (error != EVRInputError.None)
            {
                Failed("UpdateActionState", error);
                return default(MotionSample);
            }

            MotionSample sample = new MotionSample();
            if (!Analog(ActionId.Move, ref sample.Active, out sample.MoveX, out sample.MoveY) ||
                !Analog(ActionId.Turn, ref sample.Active, out sample.TurnX, out sample.TurnY) ||
                !Digital(ActionId.Confirm, ref sample.Active, out sample.Confirm) ||
                !Digital(ActionId.Menu, ref sample.Active, out sample.Menu) ||
                !Digital(ActionId.Back, ref sample.Active, out sample.Back) ||
                !Digital(ActionId.Previous, ref sample.Active, out sample.Previous) ||
                !Digital(ActionId.Next, ref sample.Active, out sample.Next) ||
                !Digital(ActionId.Recenter, ref sample.Active, out sample.Recenter) ||
                !Digital(ActionId.LeftStick, ref sample.Active, out sample.LeftStick) ||
                !Digital(ActionId.RightStick, ref sample.Active, out sample.RightStick) ||
                !ReadMenuTap(ref sample))
                return default(MotionSample);

            if (lastActive != sample.Active && availabilityReports++ < 12)
                log.Write("SteamVR active actions | mask=0x{0:X3} | dedicated recenter={1} | stick chord={2} | menu tap={3}",
                    sample.Active, sample.IsActive(ActionId.Recenter), sample.HasStickClicks, sample.IsActive(ActionId.MenuTap));
            lastActive = sample.Active;
            return sample;
        }

        private bool Analog(ActionId id, ref int active, out float x, out float y)
        {
            x = y = 0;
            var data = new InputAnalogActionData_t();
            EVRInputError error = input.GetAnalogActionData(handles[(int)id], ref data, AnalogSize, OpenVR.k_ulInvalidInputValueHandle);
            if (error != EVRInputError.None)
                return Failed(Names[(int)id], error);
            if (data.bActive && RigidPose.IsFinite(data.x) && RigidPose.IsFinite(data.y))
            {
                active |= 1 << (int)id;
                x = Math.Max(-1, Math.Min(1, data.x));
                y = Math.Max(-1, Math.Min(1, data.y));
            }
            return true;
        }

        private bool Digital(ActionId id, ref int active, out bool down)
        {
            InputDigitalActionData_t data;
            bool read = ReadDigital(id, ref active, out data);
            down = read && data.bActive && data.bState;
            return read;
        }

        private bool ReadDigital(ActionId id, ref int active, out InputDigitalActionData_t data)
        {
            data = new InputDigitalActionData_t();
            EVRInputError error = input.GetDigitalActionData(handles[(int)id], ref data, DigitalSize,
                OpenVR.k_ulInvalidInputValueHandle);
            if (error != EVRInputError.None)
                return Failed(Names[(int)id], error);
            if (data.bActive)
                active |= 1 << (int)id;
            return true;
        }

        private bool ReadMenuTap(ref MotionSample sample)
        {
            InputDigitalActionData_t data;
            if (!ReadDigital(ActionId.MenuTap, ref sample.Active, out data))
                return false;
            sample.MenuTap = data.bActive && data.bState;
            if (sample.MenuTap && data.bChanged && menuPressOrigin == 0)
                menuPressOrigin = data.activeOrigin;
            // Match edges to the same runtime source without passing its handle to gameplay.
            sample.MenuTapChanged = data.bActive && data.bChanged && menuPressOrigin != 0 &&
                data.activeOrigin == menuPressOrigin && RigidPose.IsFinite(data.fUpdateTime) && data.fUpdateTime <= 0;
            sample.MenuTapUpdateTime = data.fUpdateTime;
            if (!sample.MenuTap || data.activeOrigin != menuPressOrigin)
                menuPressOrigin = 0;
            return true;
        }

        private bool Failed(string operation, EVRInputError error)
        {
            if (reports++ < 12)
                log.Write("SteamVR input | {0} failed: {1}", operation,
                    error == EVRInputError.None ? "zero handle" : error.ToString());
            resolved = false;
            retryTicks = 60;
            menuPressOrigin = 0;
            return false;
        }
    }
}
