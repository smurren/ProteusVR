using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class ControllerMappings
{
    private const string MappingHint = "SDL_GAMECONTROLLERCONFIG";
    private const int SdlHintOverride = 2;

    // Add exact device GUIDs here after verifying the physical controls with the bundled SDL.
    private static readonly string[] VerifiedMappings = {
        "4c05cc09000000000000504944564944,Sony DualShock 4," +
        "a:b1,b:b2,x:b0,y:b3,leftshoulder:b4,rightshoulder:b5,back:b8,start:b9," +
        "leftstick:b10,rightstick:b11,dpup:h0.1,dpright:h0.2,dpdown:h0.4,dpleft:h0.8," +
        "leftx:a0,lefty:a1,rightx:a2,righty:a5,lefttrigger:a3,righttrigger:a4,",
        "4c05e60c000000000000504944564944,Sony DualSense," +
        "a:b1,b:b2,x:b0,y:b3,leftshoulder:b4,rightshoulder:b5,back:b8,start:b9," +
        "leftstick:b10,rightstick:b11,dpup:h0.1,dpright:h0.2,dpdown:h0.4,dpleft:h0.8," +
        "leftx:a0,lefty:a1,rightx:a2,righty:a5,lefttrigger:a3,righttrigger:a4,"
    };

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr SDL_GetHint(string name);

    [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int SDL_SetHintWithPriority(string name, byte[] value, int priority);

    internal static void Configure(string gameDirectory, string logPath)
    {
        if (!File.Exists(Path.Combine(gameDirectory, "SDL2.dll")))
            return;

        // SDL 2.0.1 loads this hint during controller initialization. Later rows take precedence.
        // Copy the existing hint verbatim so SDL still handles the user's rows and encoding.
        IntPtr existing = SDL_GetHint(MappingHint);
        int existingLength = 0;
        if (existing != IntPtr.Zero)
        {
            while (Marshal.ReadByte(existing, existingLength) != 0)
                existingLength++;
        }

        string prefix = string.Join("\n", VerifiedMappings);
        if (existingLength > 0)
            prefix += "\n";
        byte[] catalog = Encoding.UTF8.GetBytes(prefix);
        var combined = new byte[catalog.Length + existingLength + 1]; // SDL expects a NUL terminator.
        Array.Copy(catalog, combined, catalog.Length);
        if (existingLength > 0)
            Marshal.Copy(existing, combined, catalog.Length, existingLength);

        bool configured = SDL_SetHintWithPriority(MappingHint, combined, SdlHintOverride) != 0;
        File.AppendAllText(logPath, (configured ? "SDL controller catalog configured." :
            "SDL controller catalog could not be configured.") + Environment.NewLine);
    }
}
