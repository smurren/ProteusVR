using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SDL2;
using SdlAxis = SDL2.SDL.SDL_GameControllerAxis;
using SdlBindType = SDL2.SDL.SDL_GameControllerBindType;

internal static class ControllerProbe
{
    private const string MappingHint = "SDL_GAMECONTROLLERCONFIG";
    private const string XInputHint = "SDL_XINPUT_ENABLED";
    private const BindingFlags StockFields = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly string[] SdlAxisNames = { "leftx", "lefty", "rightx", "righty", "lefttrigger", "righttrigger" };
    private static readonly Buttons[] PhysicalButtons = {
        Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back,
        Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick,
        Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SdlVersion { internal byte Major, Minor, Patch; }

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_GetVersion(out SdlVersion version);

    // The bundled binding applies a string-only UTF-8 marshaler to a StringBuilder.
    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_JoystickGetGUIDString(SDL.SDL_JoystickGUID guid, [Out] byte[] buffer, int size);

    // SDL allocates the mapping string. Keep its pointer so we can release it with SDL_free.
    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GameControllerMapping(IntPtr controller);

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_free(IntPtr pointer);

    private static volatile bool cancelled;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            int seconds = int.Parse(args[0], CultureInfo.InvariantCulture);
            bool directInputOnly = args[1] == "DirectInputOnly";
            Console.CancelKeyPress += (sender, e) => { e.Cancel = true; cancelled = true; };

            SdlVersion version;
            SDL_GetVersion(out version);
            Console.WriteLine("SDL {0}.{1}.{2} | x{3}", version.Major, version.Minor, version.Patch, IntPtr.Size * 8);
            if (version.Major != 2 || version.Minor != 0 || version.Patch != 1)
                throw new InvalidOperationException("Expected the bundled SDL 2.0.1.");

            // This console fixture has no SDL window to receive focus.
            SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            if (directInputOnly)
                SetHint(XInputHint, "0");
            if (args.Length > 2 && args[2] == "Catalog")
                ControllerMappings.Configure(AppDomain.CurrentDomain.BaseDirectory, "ControllerProbe.log");
            Console.WriteLine("SDL XInput hint: {0} | mapping hint {1}",
                SDL.SDL_GetHint(XInputHint) ?? "default", string.IsNullOrEmpty(SDL.SDL_GetHint(MappingHint)) ? "absent" : "set");
            try { Run(seconds); }
            finally { SDL.SDL_Quit(); }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Controller probe failed: " + error);
            return 1;
        }
    }

    private static void SetHint(string name, string value)
    {
        if (SDL.SDL_SetHintWithPriority(name, value, SDL.SDL_HintPriority.SDL_HINT_OVERRIDE) != SDL.SDL_bool.SDL_TRUE)
            throw new InvalidOperationException("Could not set process hint " + name);
    }

    private static Action<int> StockEventHandler(string name)
    {
        return (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), typeof(GamePad).GetMethod(name, StockFields));
    }

    private static void Run(int seconds)
    {
        var added = StockEventHandler("INTERNAL_AddInstance");
        var removed = StockEventHandler("INTERNAL_RemoveInstance");
        var slots = (Dictionary<int, int>)typeof(GamePad).GetField("INTERNAL_instanceList", StockFields).GetValue(null);
        var devices = new Dictionary<int, RawJoystick>();
        var previous = new string[4];
        try
        {
            // Stock GetState initializes SDL and populates the initial Wuwei slots.
            GamePad.GetState(PlayerIndex.One);
            if (SDL.SDL_WasInit(SDL.SDL_INIT_JOYSTICK | SDL.SDL_INIT_GAMECONTROLLER) !=
                (SDL.SDL_INIT_JOYSTICK | SDL.SDL_INIT_GAMECONTROLLER))
                throw new InvalidOperationException("SDL controller initialization failed: " + SDL.SDL_GetError());
            Refresh(devices, slots);
            Console.WriteLine("Sampling for {0} seconds. Player One is the stock gameplay slot. Ctrl+C stops sampling.", seconds);
            var elapsed = Stopwatch.StartNew();
            while (!cancelled && elapsed.Elapsed.TotalSeconds < seconds)
            {
                bool changed = false;
                SDL.SDL_Event e;
                while (SDL.SDL_PollEvent(out e) != 0)
                {
                    if (e.type == SDL.SDL_EventType.SDL_JOYDEVICEADDED)
                    {
                        added(e.jdevice.which);
                        changed = true;
                    }
                    else if (e.type == SDL.SDL_EventType.SDL_JOYDEVICEREMOVED)
                    {
                        removed(e.jdevice.which);
                        changed = true;
                    }
                }
                if (changed)
                    Refresh(devices, slots);
                foreach (RawJoystick device in devices.Values)
                    device.ReportChanges();
                for (int slot = 0; slot < previous.Length; slot++)
                {
                    string state = Describe(GamePad.GetState((PlayerIndex)slot));
                    if (state == previous[slot])
                        continue;
                    Console.WriteLine("Player {0}: {1}", (PlayerIndex)slot, state);
                    previous[slot] = state;
                }
                Thread.Sleep(20);
            }
        }
        finally
        {
            foreach (RawJoystick device in devices.Values)
                SDL.SDL_JoystickClose(device.Handle);
        }
    }

    private static void Refresh(Dictionary<int, RawJoystick> devices, Dictionary<int, int> slots)
    {
        foreach (var entry in devices.ToArray())
        {
            if (SDL.SDL_JoystickGetAttached(entry.Value.Handle) == SDL.SDL_bool.SDL_TRUE)
                continue;
            SDL.SDL_JoystickClose(entry.Value.Handle);
            devices.Remove(entry.Key);
            Console.WriteLine("Disconnected instance {0}", entry.Key);
        }

        int count = SDL.SDL_NumJoysticks();
        if (count < 0)
            throw new InvalidOperationException("SDL enumeration failed: " + SDL.SDL_GetError());
        Console.WriteLine("SDL devices: {0}", count);
        for (int index = 0; index < count; index++)
        {
            string name = ReadMetadata(index, "SDL_JoystickNameForIndex",
                () => SDL.SDL_JoystickNameForIndex(index), "unavailable");
            string guid = ReadMetadata(index, "SDL_JoystickGetDeviceGUID / SDL_JoystickGetGUIDString",
                () => FormatGuid(SDL.SDL_JoystickGetDeviceGUID(index)), "unavailable");
            bool? mapped = ReadMetadata<bool?>(index, "SDL_IsGameController",
                () => SDL.SDL_IsGameController(index) == SDL.SDL_bool.SDL_TRUE, null);
            Console.WriteLine("  Index {0} | {1} | GUID {2} | SDL_GameController: {3}",
                index, name, guid, mapped.HasValue ? (mapped.Value ? "recognized" : "unmapped") : "unavailable");

            IntPtr handle = SDL.SDL_JoystickOpen(index);
            if (handle == IntPtr.Zero)
            {
                Console.WriteLine("    Raw open failed: " + SDL.SDL_GetError());
                continue;
            }
            int instance = SDL.SDL_JoystickInstanceID(handle);
            if (devices.ContainsKey(instance))
                SDL.SDL_JoystickClose(handle);
            else
                devices.Add(instance, new RawJoystick(instance, handle));
            int slot;
            RawJoystick device = devices[instance];
            Console.WriteLine("    Instance {0} | {1} axes, {2} buttons, {3} hats | Wuwei slot: {4}",
                instance, device.Axes, device.Buttons, device.Hats,
                slots.TryGetValue(instance, out slot) ? ((PlayerIndex)slot).ToString() : "none");
            if (mapped == true)
                ReportMapping(index);
        }
    }

    private static T ReadMetadata<T>(int index, string operation, Func<T> read, T fallback)
    {
        try
        {
            T value = read();
            return value == null ? fallback : value;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Device {0} metadata unavailable ({1}): {2}", index, operation, error);
            return fallback;
        }
    }

    private static string FormatGuid(SDL.SDL_JoystickGUID guid)
    {
        var buffer = new byte[33]; // 32 ASCII hex digits and a NUL terminator.
        SDL_JoystickGetGUIDString(guid, buffer, buffer.Length);
        return Encoding.ASCII.GetString(buffer, 0, 32);
    }

    private static void ReportMapping(int index)
    {
        IntPtr controller = ReadMetadata(index, "SDL_GameControllerOpen",
            () => SDL.SDL_GameControllerOpen(index), IntPtr.Zero);
        if (controller == IntPtr.Zero)
        {
            Console.WriteLine("    Mapping: unavailable (SDL_GameControllerOpen: " + SDL.SDL_GetError() + ")");
            return;
        }
        try
        {
            Console.WriteLine("    Mapping: " + ReadMetadata(index, "SDL_GameControllerMapping",
                () => ReadMapping(controller), "unavailable"));
            Console.WriteLine("    SDL axis bindings: " + ReadMetadata(index, "SDL_GameControllerGetBindForAxis",
                () => DescribeAxisBindings(controller), "unavailable"));
        }
        finally { SDL.SDL_GameControllerClose(controller); }
    }

    private static string ReadMapping(IntPtr controller)
    {
        IntPtr mapping = SDL_GameControllerMapping(controller);
        if (mapping == IntPtr.Zero)
            return "unavailable (SDL_GameControllerMapping: " + SDL.SDL_GetError() + ")";
        try { return ReadUtf8(mapping); }
        finally { SDL_free(mapping); }
    }

    private static string DescribeAxisBindings(IntPtr controller)
    {
        var bindings = new string[SdlAxisNames.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            var binding = SDL.SDL_GameControllerGetBindForAxis(controller, (SdlAxis)i);
            string source = "unbound";
            if (binding.bindType == SdlBindType.SDL_CONTROLLER_BINDTYPE_AXIS)
                source = "a" + binding.axis;
            else if (binding.bindType == SdlBindType.SDL_CONTROLLER_BINDTYPE_BUTTON)
                source = "b" + binding.button;
            bindings[i] = SdlAxisNames[i] + ":" + source;
        }
        return string.Join(",", bindings);
    }

    private static string ReadUtf8(IntPtr pointer)
    {
        int length = 0;
        while (Marshal.ReadByte(pointer, length) != 0)
            length++;
        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, bytes.Length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static string Describe(GamePadState state)
    {
        if (!state.IsConnected)
            return "disconnected";
        var sticks = state.ThumbSticks;
        string down = string.Join(",", PhysicalButtons.Where(state.IsButtonDown));
        return string.Format("L({0:F2},{1:F2}) R({2:F2},{3:F2}) LT={4:F2} RT={5:F2} buttons={6}",
            sticks.Left.X, sticks.Left.Y, sticks.Right.X, sticks.Right.Y,
            state.Triggers.Left, state.Triggers.Right, down.Length == 0 ? "-" : down);
    }

    private sealed class RawJoystick
    {
        internal readonly IntPtr Handle;
        internal readonly int Axes, Buttons, Hats;
        private readonly int instance;
        private int[] lastAxes;
        private string lastButtons, lastHats;

        internal RawJoystick(int instance, IntPtr handle)
        {
            this.instance = instance;
            Handle = handle;
            Axes = SDL.SDL_JoystickNumAxes(handle);
            Buttons = SDL.SDL_JoystickNumButtons(handle);
            Hats = SDL.SDL_JoystickNumHats(handle);
        }

        internal void ReportChanges()
        {
            int[] axes = Enumerable.Range(0, Axes).Select(i => (int)SDL.SDL_JoystickGetAxis(Handle, i)).ToArray();
            string buttons = string.Join(",", Enumerable.Range(0, Buttons).Where(i => SDL.SDL_JoystickGetButton(Handle, i) != 0));
            string hats = string.Join(",", Enumerable.Range(0, Hats).Select(i => SDL.SDL_JoystickGetHat(Handle, i)));
            if (lastAxes != null && buttons == lastButtons && hats == lastHats
                && !axes.Where((value, axis) => Math.Abs(value - lastAxes[axis]) >= 1024
                    || (value != lastAxes[axis] && (Math.Abs(value) >= 32767 || value == 0))).Any())
                return;
            Console.WriteLine("Raw {0}: axes=[{1}] buttons=[{2}] hats=[{3}]",
                instance, string.Join(",", axes), buttons, hats);
            lastAxes = axes;
            lastButtons = buttons;
            lastHats = hats;
        }
    }
}
