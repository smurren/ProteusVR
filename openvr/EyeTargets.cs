using System;
using System.Runtime.InteropServices;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class EyeTargets : IDisposable
    {
        internal const uint Framebuffer = 0x8D40, ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9;
        private const uint Renderbuffer = 0x8D41, Texture2D = 0x0DE1, Rgba = 0x1908, UnsignedByte = 0x1401;
        private readonly EyeTarget[] eyes;
        private readonly Framebuffers fb;
        private readonly bool stencil;
        private readonly bool hasDepth;
        internal readonly int Width, Height;

        internal static int ScaleDimension(int recommended, float scale)
        {
            return Math.Max(1, checked((int)Math.Round(recommended * scale)));
        }

        internal EyeTargets(int width, int height, ProbeLog log, bool stencil = false, bool menu = false, bool colorOnly = false)
        {
            eyes = new EyeTarget[menu ? 1 : 2];
            bool core = SDL_GL_GetProcAddress("glGenFramebuffers") != IntPtr.Zero;
            fb = new Framebuffers(core ? "" : "EXT");
            bool splitBindings = core || SDL_GL_GetProcAddress("glBlitFramebufferEXT") != IntPtr.Zero;
            int maxTexture, maxRenderbuffer;
            glGetIntegerv(0x0D33, out maxTexture);
            glGetIntegerv(0x84E8, out maxRenderbuffer);
            CheckError("querying render target limits");
            log.Write("GL attachment limits | texture={0} renderbuffer={1} | requested={2}x{3}",
                maxTexture, maxRenderbuffer, width, height);
            int limit = menu ? maxTexture : Math.Min(maxTexture, maxRenderbuffer);
            if (width <= 0 || height <= 0 || Math.Max(width, height) > limit)
                throw new InvalidOperationException(string.Format("Render target {0}x{1} exceeds the valid GL attachment range (1–{2}).", width, height, limit));

            Width = width;
            Height = height;
            this.stencil = stencil;
            hasDepth = !menu && !colorOnly;
            int read, draw, texture, renderbuffer;
            glGetIntegerv(0x8CA6, out draw);
            read = draw;
            if (splitBindings)
                glGetIntegerv(0x8CAA, out read);
            glGetIntegerv(0x8069, out texture);
            glGetIntegerv(0x8CA7, out renderbuffer);
            try
            {
                for (int i = 0; i < eyes.Length; i++)
                    CreateTarget(i);
                if (!menu && eyes[0].Color == eyes[1].Color)
                    throw new InvalidOperationException("Eye texture names must be distinct.");
                if (menu)
                    log.Write("Complete RGBA8 menu FBO at {0}x{1} | FBO={2} texture={3}",
                        width, height, eyes[0].Framebuffer, eyes[0].Color);
                else
                    log.Write("Complete RGBA8{0} eye FBOs at {1}x{2} | left FBO={3} texture={4} | right FBO={5} texture={6}",
                        hasDepth ? (stencil ? "/depth24-stencil8" : "/depth24") : " resolve", width, height, eyes[0].Framebuffer, eyes[0].Color,
                        eyes[1].Framebuffer, eyes[1].Color);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                if (read == draw)
                    fb.BindFramebuffer(Framebuffer, (uint)draw);
                else
                {
                    fb.BindFramebuffer(ReadFramebuffer, (uint)read);
                    fb.BindFramebuffer(DrawFramebuffer, (uint)draw);
                }
                fb.BindRenderbuffer(Renderbuffer, (uint)renderbuffer);
                glBindTexture(Texture2D, (uint)texture);
            }
        }

        internal uint FramebufferName(int eye) { return eyes[eye].Framebuffer; }
        internal uint DepthName(int eye) { return eyes[eye].Depth; }
        internal IntPtr Texture(int eye) { return new IntPtr(unchecked((int)eyes[eye].Color)); }
        internal void Bind(int eye) { fb.BindFramebuffer(Framebuffer, FramebufferName(eye)); }
        internal void BindDefault() { fb.BindFramebuffer(Framebuffer, 0); }

        private void CreateTarget(int eye)
        {
            var target = new EyeTarget();
            eyes[eye] = target;
            glGenTextures(1, out target.Color);
            glBindTexture(Texture2D, target.Color);
            CheckError("creating and binding the RGBA8 texture");
            glTexImage2D(Texture2D, 0, 0x8058, Width, Height, 0, Rgba, UnsignedByte, IntPtr.Zero);
            CheckError("allocating RGBA8 texture storage");
            glTexParameteri(Texture2D, 0x2801, 0x2601);
            glTexParameteri(Texture2D, 0x2800, 0x2601);
            glTexParameteri(Texture2D, 0x2802, 0x812F);
            glTexParameteri(Texture2D, 0x2803, 0x812F);
            glBindTexture(Texture2D, 0);
            fb.GenFramebuffers(1, out target.Framebuffer);
            fb.BindFramebuffer(Framebuffer, target.Framebuffer);
            fb.FramebufferTexture2D(Framebuffer, 0x8CE0, Texture2D, target.Color, 0);
            if (hasDepth)
            {
                fb.GenRenderbuffers(1, out target.Depth);
                fb.BindRenderbuffer(Renderbuffer, target.Depth);
                CheckError("configuring attachments and binding the depth renderbuffer");
                fb.RenderbufferStorage(Renderbuffer, stencil ? 0x88F0u : 0x81A6u, Width, Height);
                CheckError("allocating depth renderbuffer storage");
                fb.FramebufferRenderbuffer(Framebuffer, 0x8D00, Renderbuffer, target.Depth);
                if (stencil)
                    fb.FramebufferRenderbuffer(Framebuffer, 0x8D20, Renderbuffer, target.Depth);
            }
            uint status = fb.CheckFramebufferStatus(Framebuffer);
            CheckError("attaching and checking the framebuffer");
            if (status != 0x8CD5 || target.Color == 0 || target.Framebuffer == 0 || (hasDepth && target.Depth == 0))
                throw new InvalidOperationException(string.Format("Render target {0} FBO incomplete: 0x{1:X}.", eye, status));
        }

        internal static void CheckError(string operation)
        {
            uint error = glGetError();
            if (error != 0)
                throw new InvalidOperationException(string.Format("OpenGL error 0x{0:X} while {1}.", error, operation));
        }

        public void Dispose()
        {
            for (int i = 0; i < eyes.Length; i++)
            {
                EyeTarget target = eyes[i];
                if (target == null)
                    continue;
                if (target.Framebuffer != 0) fb.DeleteFramebuffers(1, ref target.Framebuffer);
                if (target.Depth != 0) fb.DeleteRenderbuffers(1, ref target.Depth);
                if (target.Color != 0) glDeleteTextures(1, ref target.Color);
                eyes[i] = null;
            }
        }

        private sealed class EyeTarget
        {
            internal uint Framebuffer, Color, Depth;
        }

        private const string Gl = "opengl32.dll";
        [DllImport(Gl)] private static extern uint glGetError();
        [DllImport(Gl)] private static extern void glGetIntegerv(uint name, out int value);
        [DllImport(Gl)] private static extern void glGenTextures(int count, out uint name);
        [DllImport(Gl)] private static extern void glDeleteTextures(int count, ref uint name);
        [DllImport(Gl)] private static extern void glBindTexture(uint target, uint name);
        [DllImport(Gl)] private static extern void glTexImage2D(uint target, int level, int internalFormat, int w, int h, int border, uint format, uint type, IntPtr pixels);
        [DllImport(Gl)] private static extern void glTexParameteri(uint target, uint name, int value);
        [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr SDL_GL_GetProcAddress(string name);
    }

    internal sealed class Framebuffers
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void Generate(int count, out uint name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void Delete(int count, ref uint name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void Bind(uint target, uint name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void TextureAttachment(uint target, uint attachment, uint textureTarget, uint texture, int level);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void RenderbufferAttachment(uint target, uint attachment, uint bufferTarget, uint buffer);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate void Storage(uint target, uint format, int width, int height);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] internal delegate uint Status(uint target);

        internal readonly Generate GenFramebuffers, GenRenderbuffers;
        internal readonly Delete DeleteFramebuffers, DeleteRenderbuffers;
        internal readonly Bind BindFramebuffer, BindRenderbuffer;
        internal readonly TextureAttachment FramebufferTexture2D;
        internal readonly RenderbufferAttachment FramebufferRenderbuffer;
        internal readonly Storage RenderbufferStorage;
        internal readonly Status CheckFramebufferStatus;

        internal Framebuffers(string suffix)
        {
            GenFramebuffers = Load<Generate>("glGenFramebuffers" + suffix);
            GenRenderbuffers = Load<Generate>("glGenRenderbuffers" + suffix);
            DeleteFramebuffers = Load<Delete>("glDeleteFramebuffers" + suffix);
            DeleteRenderbuffers = Load<Delete>("glDeleteRenderbuffers" + suffix);
            BindFramebuffer = Load<Bind>("glBindFramebuffer" + suffix);
            BindRenderbuffer = Load<Bind>("glBindRenderbuffer" + suffix);
            FramebufferTexture2D = Load<TextureAttachment>("glFramebufferTexture2D" + suffix);
            FramebufferRenderbuffer = Load<RenderbufferAttachment>("glFramebufferRenderbuffer" + suffix);
            RenderbufferStorage = Load<Storage>("glRenderbufferStorage" + suffix);
            CheckFramebufferStatus = Load<Status>("glCheckFramebufferStatus" + suffix);
        }

        private static T Load<T>(string function) where T : class
        {
            IntPtr address = EyeTargets.SDL_GL_GetProcAddress(function);
            if (address == IntPtr.Zero)
                throw new InvalidOperationException("Missing OpenGL framebuffer function " + function);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }
    }
}
