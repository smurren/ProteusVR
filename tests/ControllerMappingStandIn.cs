using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SDL2;

internal static class ControllerMappingStandIn
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SdlVersion { internal byte Major, Minor, Patch; }

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_GetVersion(out SdlVersion version);

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GameControllerMappingForGUID(SDL.SDL_JoystickGUID guid);

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_free(IntPtr mapping);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            SdlVersion version;
            SDL_GetVersion(out version);
            if (IntPtr.Size != 4 || version.Major != 2 || version.Minor != 0 || version.Patch != 1)
                throw new InvalidOperationException("Expected the bundled SDL 2.0.1 x86 library.");
            if (SDL.SDL_WasInit(0) != 0 || SDL.SDL_GetHint("SDL_XINPUT_ENABLED") != "1" ||
                Environment.GetEnvironmentVariable("SDL_AUDIODRIVER") != "dummy")
                throw new InvalidOperationException("Unexpected SDL or audio settings before Wuwei startup.");

            GamePad.GetState(PlayerIndex.One);
            const uint flags = SDL.SDL_INIT_JOYSTICK | SDL.SDL_INIT_GAMECONTROLLER;
            if (SDL.SDL_WasInit(flags) != flags)
                throw new InvalidOperationException(SDL.SDL_GetError());

            Report("DualShock4", "4c05cc09000000000000504944564944");
            Report("DualSense", "4c05e60c000000000000504944564944");
            Report("XInput", "xinput");
            Report("External", "00112233445566778899aabbccddeeff");
            Report("Unknown", "992233445566778899aabbccddeeff00");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally { SDL.SDL_Quit(); }
    }

    private static void Report(string name, string guid)
    {
        IntPtr mapping = SDL_GameControllerMappingForGUID(SDL.SDL_JoystickGetGUIDFromString(guid));
        try { Console.WriteLine("Mapping {0}={1}", name, Marshal.PtrToStringAnsi(mapping)); }
        finally { if (mapping != IntPtr.Zero) SDL_free(mapping); }
    }
}
