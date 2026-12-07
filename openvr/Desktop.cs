using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class Desktop : IDisposable
    {
        private const string Sdl = "SDL2.dll";
        private IntPtr window, context;
        private bool initialized;
        private string title;

        internal Desktop(bool hidden, ProbeLog log, bool gamePixelFormat = false)
        {
            log.Call("LoadLibraryEx SDL2.dll", () => NativeModule.LoadBesideExecutable(Sdl));
            try
            {
                Require(log.Call("SDL_Init (video)", () => SDL_Init(0x20)), "SDL video initialization");
                initialized = true;
                if (gamePixelFormat)
                {
                    // Wuwei requests RGBA8, depth24, stencil8 and SDL's default context version.
                    for (int channel = 0; channel < 4; channel++)
                        SetAttribute(channel, 8);
                    SetAttribute(7, 8);
                }
                else
                {
                    SetAttribute(17, 2); // Version 2.1 requests the legacy desktop context.
                    SetAttribute(18, 1);
                }
                SetAttribute(5, 1); // Double buffer the desktop mirror.
                SetAttribute(6, 24);
                const int centered = 0x2fff0000;
                window = log.Call("SDL_CreateWindow", () => SDL_CreateWindow("ProteusVR OpenVR Probe",
                    centered, centered, 800, 600, 0x02u | (hidden ? 0x08u : 0x04u)));
                if (window == IntPtr.Zero)
                    throw Error("Creating the SDL OpenGL window");
                context = log.Call("SDL_GL_CreateContext", () => SDL_GL_CreateContext(window));
                if (context == IntPtr.Zero)
                    throw Error("Creating the legacy OpenGL context");
                Require(log.Call("SDL_GL_MakeCurrent", () => SDL_GL_MakeCurrent(window, context)), "Making the GL context current");
                int setInterval = log.Call("SDL_GL_SetSwapInterval(0)", () => SDL_GL_SetSwapInterval(0));
                int interval = log.Call<int>("SDL_GL_GetSwapInterval", SDL_GL_GetSwapInterval);
                MirrorEnabled = interval == 0;
                log.Write("Desktop swap interval: {0} (set result={1}, mirror={2})", interval, setInterval, MirrorEnabled);
                // Keep the diagnostic window responsive even when desktop presentation would block.
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool MirrorEnabled { get; private set; }

        internal bool ExitRequested()
        {
            SdlEvent e;
            while (SDL_PollEvent(out e) != 0)
            {
                if (e.Type == 0x100 || (e.Type == 0x300 && e.Key == 27) ||
                    (e.Type == 0x200 && e.WindowEvent == 14))
                    return true;
            }
            return false;
        }

        internal void State(string state)
        {
            if (title == state)
                return;
            title = state;
            SDL_SetWindowTitle(window, "ProteusVR OpenVR Probe | " + state + " | Esc to exit");
        }

        internal void DrawableSize(out int width, out int height)
        {
            SDL_GL_GetDrawableSize(window, out width, out height);
        }

        internal void Present()
        {
            SDL_GL_SwapWindow(window);
        }

        public void Dispose()
        {
            if (context != IntPtr.Zero) { SDL_GL_DeleteContext(context); context = IntPtr.Zero; }
            if (window != IntPtr.Zero) { SDL_DestroyWindow(window); window = IntPtr.Zero; }
            if (initialized) { SDL_Quit(); initialized = false; }
        }

        private static void SetAttribute(int attribute, int value)
        {
            Require(SDL_GL_SetAttribute(attribute, value), "Setting the SDL OpenGL attribute " + attribute);
        }

        private static void Require(int result, string action)
        {
            if (result != 0)
                throw Error(action);
        }

        private static InvalidOperationException Error(string action)
        {
            return new InvalidOperationException(action + " | " + Marshal.PtrToStringAnsi(SDL_GetError()));
        }

        // SDL 2.0 uses a 56-byte event union on x86. Only the fields used by the probe are declared.
        [StructLayout(LayoutKind.Explicit, Size = 56)]
        private struct SdlEvent
        {
            [FieldOffset(0)] internal uint Type;
            [FieldOffset(12)] internal byte WindowEvent;
            [FieldOffset(20)] internal int Key;
        }

        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_Init(uint flags);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_Quit();
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr SDL_GetError();
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GL_SetAttribute(int attr, int value);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr SDL_CreateWindow(string name, int x, int y, int w, int h, uint flags);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_DestroyWindow(IntPtr window);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_SetWindowTitle(IntPtr window, string name);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr SDL_GL_CreateContext(IntPtr window);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_GL_DeleteContext(IntPtr context);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GL_MakeCurrent(IntPtr window, IntPtr context);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GL_SetSwapInterval(int interval);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GL_GetSwapInterval();
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_GL_GetDrawableSize(IntPtr window, out int width, out int height);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_GL_SwapWindow(IntPtr window);
        [DllImport(Sdl, CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_PollEvent(out SdlEvent e);
    }
}
