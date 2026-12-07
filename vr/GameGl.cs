using System;
using System.Numerics;
using System.Runtime.InteropServices;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;

namespace ProteusVR
{
    internal sealed class GameGl : IDisposable
    {
        private const int ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9;
        private const int Projection = 0x1701, ModelView = 0x1700, TextureMatrix = 0x1702;
        private const int Color = 0x4000, Depth = 0x0100, Stencil = 0x0400;
        private const int Scissor = 0x0C11, Texture2D = 0x0DE1;
        private const int Texture0 = 0x84C0;
        private readonly EyeTargets targets;
        private readonly MultisampleEyes multisample;
        internal readonly OpenGlSubmission Submission;
        private EyeTargets menu;
        private readonly ProbeLog log;
        private readonly int textureUnits;
        private readonly float[] projection = new float[16], modelView = new float[16], view = new float[16];
        private readonly float[] menuTextureMatrix = new float[16];
        private int read, draw, matrixMode, program, attributeDepth, clientDepth;

        internal GameGl(int width, int height, ProbeLog log, int samples = 0)
        {
            this.log = log;
            Context = CurrentContext();
            if (Context == IntPtr.Zero)
                throw new InvalidOperationException("The Proteus OpenGL context is not current.");
            log.Write("Game OpenGL: {0} | {1} | {2} | context=0x{3:X}", Gl.glGetString(0x1F02),
                Gl.glGetString(0x1F00), Gl.glGetString(0x1F01), Context.ToInt64());
            Check("before creating VR targets");
            textureUnits = GetInteger(0x84E2);
            var maxViewport = new int[2];
            Gl.glGetIntegerv(0x0D3A, maxViewport);
            Check("querying the eye viewport limits");
            log.Write("GL max viewport | {0}x{1}", maxViewport[0], maxViewport[1]);
            if (width > maxViewport[0] || height > maxViewport[1])
                throw new InvalidOperationException(string.Format("Eye viewport {0}x{1} exceeds the GL limit {2}x{3}.",
                    width, height, maxViewport[0], maxViewport[1]));
            Submission = new OpenGlSubmission();
            if (samples == 0)
                targets = new EyeTargets(width, height, log, stencil: true);
            else
            {
                multisample = new MultisampleEyes(width, height, samples);
                try
                {
                    targets = new EyeTargets(width, height, log, colorOnly: true);
                    ValidateResolves();
                }
                catch
                {
                    if (targets != null) targets.Dispose();
                    multisample.Dispose();
                    throw;
                }
            }
        }

        internal IntPtr Context { get; private set; }
        internal int Width { get { return targets.Width; } }
        internal int Height { get { return targets.Height; } }
        internal int Samples { get { return multisample == null ? 0 : multisample.Samples; } }
        internal string CaptureSize { get { return menu == null ? "none" : menu.Width + "x" + menu.Height; } }
        internal IntPtr Texture(int eye) { return targets.Texture(eye); }
        internal void Viewport() { Gl.glViewport(0, 0, targets.Width, targets.Height); }

        internal bool OwnsTargetsInCurrentContext()
        {
            return Context != IntPtr.Zero && Context == CurrentContext() &&
                TargetsIntact(targets, 2, multisample == null) && (multisample == null || multisample.IsIntact()) &&
                (menu == null || TargetsIntact(menu, 1, false));
        }

        private static bool TargetsIntact(EyeTargets target, int count, bool hasDepthStencil)
        {
            int previous = GetInteger(0x8CA6);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    int fbo = (int)target.FramebufferName(i), color = target.Texture(i).ToInt32();
                    if (!Gl.glIsFramebuffer(fbo) || !Gl.glIsTexture(color))
                        return false;
                    Gl.glBindFramebuffer(DrawFramebuffer, fbo);
                    if (Gl.glCheckFramebufferStatus(DrawFramebuffer) != 0x8CD5 ||
                        !HasAttachment(0x8CE0, 0x1702, color)) // GL_TEXTURE object type.
                        return false;
                    int depth = (int)target.DepthName(i);
                    if (hasDepthStencil && (!Gl.glIsRenderbuffer(depth) ||
                        !HasAttachment(0x8D00, 0x8D41, depth) || !HasAttachment(0x8D20, 0x8D41, depth)))
                        return false;
                }
                return true;
            }
            finally { Gl.glBindFramebuffer(DrawFramebuffer, previous); }
        }

        internal static bool HasAttachment(int attachment, int type, int name)
        {
            int actualType, actualName;
            Gl.glGetFramebufferAttachmentParameteriv(DrawFramebuffer, attachment, 0x8CD0, out actualType);
            Gl.glGetFramebufferAttachmentParameteriv(DrawFramebuffer, attachment, 0x8CD1, out actualName);
            return actualType == type && actualName == name;
        }

        internal static void ValidateDesktop(int framebuffer, int width, int height)
        {
            if (width <= 0 || height <= 0 || framebuffer == 0 || !Gl.glIsFramebuffer(framebuffer))
                throw new InvalidOperationException("The game has no usable desktop framebuffer in the current context.");
            int previous = GetInteger(0x8CA6);
            Gl.glBindFramebuffer(DrawFramebuffer, framebuffer);
            try
            {
                if (Gl.glCheckFramebufferStatus(DrawFramebuffer) != 0x8CD5)
                    throw new InvalidOperationException("The game's desktop framebuffer is incomplete.");
            }
            finally { Gl.glBindFramebuffer(DrawFramebuffer, previous); }
            Check("validating the desktop framebuffer");
        }

        internal void SaveState()
        {
            Check("before saving VR draw state");
            Gl.glGetIntegerv(0x8CAA, out read);
            Gl.glGetIntegerv(0x8CA6, out draw);
            Gl.glGetIntegerv(0x0BA0, out matrixMode);
            Gl.glGetIntegerv(0x8B8D, out program);
            Gl.glGetFloatv(0x0BA7, projection);
            Gl.glGetFloatv(0x0BA6, modelView);
            attributeDepth = GetInteger(0x0BB0);
            clientDepth = GetInteger(0x0BB1);
            Gl.glPushAttrib(0x000FFFFF); // Includes viewport, color/depth/stencil, and texture state.
            Check("pushing VR server attributes");
            try
            {
                Gl.glPushClientAttrib(-1);
                Check("pushing VR client attributes");
            }
            catch
            {
                Gl.glPopAttrib();
                throw;
            }
        }

        internal void RestoreState()
        {
            // A foreign stack change cannot be repaired by popping an unknown entry.
            if (GetInteger(0x0BB0) != attributeDepth + 1 || GetInteger(0x0BB1) != clientDepth + 1)
                throw new InvalidOperationException("Unbalanced attributes before VR state restoration | " + DescribeState());
            Gl.glBindFramebuffer(ReadFramebuffer, read);
            Gl.glBindFramebuffer(DrawFramebuffer, draw);
            Gl.glPopClientAttrib();
            Gl.glPopAttrib();
            Gl.glUseProgram(program);
            LoadMatrices(projection, modelView);
            Gl.glMatrixMode(matrixMode);
            Check("restoring VR draw state");
        }

        internal void BeginEye(int eye)
        {
            if (multisample == null)
                targets.Bind(eye);
            else
                multisample.Bind();
            Viewport();
            Gl.glDisable(Scissor);
            Gl.glColorMask(true, true, true, true);
            Gl.glDepthMask(true);
            Gl.glStencilMask(-1);
            Gl.glClearDepth(1);
            Gl.glClearStencil(0);
            Gl.glClear(Depth | Stencil);
            Check("preparing the eye framebuffer");
        }

        internal static void ClearSky()
        {
            // FogData has just set the original atmosphere palette on this eye's framebuffer.
            Gl.glClear(Color);
        }

        internal void LogSky(int eye, string stage)
        {
            log.Write("Sky draw state eye={0} {1} | {2}", eye, stage, DescribeState());
            var clear = new float[4];
            var current = new float[4];
            var fog = new float[4];
            Gl.glGetFloatv(0x0C22, clear);
            Gl.glGetFloatv(0x0B00, current);
            Gl.glGetFloatv(0x0B66, fog);
            var value = new float[1];
            var fogParameters = new float[3];
            for (int i = 0; i < fogParameters.Length; i++)
            {
                Gl.glGetFloatv(0x0B62 + i, value);
                fogParameters[i] = value[0];
            }
            int env;
            Gl.glGetTexEnviv(0x2300, 0x2200, out env);
            log.Write("Sky eye={0} {1} | clear={2} current={3} fog={4} enabled={5} mode=0x{6:X} density/start/end={7} blend={8} depth={9} program={10} unit={11} texture={12} env=0x{13:X}",
                eye, stage, FormatColor(clear), FormatColor(current), FormatColor(fog), Gl.glIsEnabled(0x0B60),
                GetInteger(0x0B65), FormatColor(fogParameters), Gl.glIsEnabled(0x0BE2), Gl.glIsEnabled(0x0B71),
                GetInteger(0x8B8D), GetInteger(0x84E0) - Texture0, GetInteger(0x8069), env);
            if (multisample != null || GetInteger(0x88ED) != 0 || GetInteger(0x8CAA) != (int)targets.FramebufferName(eye))
            {
                log.Write("Sky pixel sampling skipped because the eye is not the read target or a pixel pack buffer is bound.");
                return;
            }
            var pixel = new byte[4];
            var row = new string[5];
            Gl.glPushClientAttrib(1); // GL_CLIENT_PIXEL_STORE_BIT
            Check("saving pixel pack state for sky sampling");
            try
            {
                Gl.glPixelStorei(0x0D02, 0); // GL_PACK_ROW_LENGTH
                Gl.glPixelStorei(0x0D03, 0); // GL_PACK_SKIP_ROWS
                Gl.glPixelStorei(0x0D04, 0); // GL_PACK_SKIP_PIXELS
                for (int y = 9; y > 0; y--)
                {
                    for (int x = 0; x < row.Length; x++)
                    {
                        Gl.glReadPixels(Width * (2 * x + 1) / 10, Height * y / 10, 1, 1, 0x1908, 0x1401, pixel);
                        row[x] = string.Format("{0:X2}{1:X2}{2:X2}", pixel[0], pixel[1], pixel[2]);
                    }
                    log.Write("Sky pixels eye={0} y={1}/10 from bottom | {2}", eye, y, string.Join(" ", row));
                }
            }
            finally { Gl.glPopClientAttrib(); }
        }

        private static string FormatColor(float[] values)
        {
            return string.Join(",", Array.ConvertAll(values, value =>
                value.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)));
        }

        internal void EndEye(int eye)
        {
            int bound;
            Gl.glGetIntegerv(0x8CA6, out bound);
            int expected = multisample == null ? unchecked((int)targets.FramebufferName(eye)) : multisample.FramebufferName;
            if (bound != expected)
                throw new InvalidOperationException("The game changed the eye draw framebuffer.");
            Check(eye == 0 ? "after the original left draw" : "after the original right draw");
        }

        internal void ResolveEye(int eye)
        {
            if (multisample != null)
                multisample.Resolve(targets, eye);
        }

        private void ValidateResolves()
        {
            SaveState();
            try
            {
                BeginEye(0);
                Gl.glClearColor(0, 0, 0, 1);
                Gl.glClear(Color);
                ResolveEye(0);
                ResolveEye(1);
            }
            finally { RestoreState(); }
        }

        internal void SetCamera(RigidPose worldToEye, float[] eyeProjection)
        {
            Viewport();
            worldToEye.WriteGlMatrix(view);
            LoadMatrices(eyeProjection, view);
        }

        private static void LoadMatrices(float[] eyeProjection, float[] eyeView)
        {
            Gl.glMatrixMode(Projection);
            Gl.glLoadMatrixf(eyeProjection);
            Gl.glMatrixMode(ModelView);
            Gl.glLoadMatrixf(eyeView);
        }

        private void EnsureMenu(int width, int height)
        {
            if (menu == null || menu.Width != width || menu.Height != height)
            {
                if (menu != null)
                    menu.Dispose();
                menu = new EyeTargets(width, height, log, menu: true);
            }
        }

        internal void RenderMenu(int width, int height, Action drawMenu)
        {
            int pixelsWide, pixelsHigh;
            Fit(width, height, 1920, 1200, out pixelsWide, out pixelsHigh);
            EnsureMenu(pixelsWide, pixelsHigh);
            SaveState();
            try
            {
                menu.Bind(0);
                SelectMenuTextureUnit();
                Gl.glDisable(Scissor);
                Gl.glColorMask(true, true, true, true);
                Gl.glClearColor(0.045f, 0.055f, 0.07f, 1);
                Gl.glClear(Color);
                Refresh2D(width, height);
                Gl.glViewport(0, 0, pixelsWide, pixelsHigh);
                drawMenu();
                Check("capturing the original Proteus menu");
            }
            finally { RestoreState(); }
        }

        internal void CaptureDesktop(int framebuffer, int width, int height)
        {
            EnsureMenu(width, height);
            SaveState();
            try
            {
                Gl.glBindFramebuffer(ReadFramebuffer, framebuffer);
                Gl.glBindFramebuffer(DrawFramebuffer, menu.FramebufferName(0));
                Gl.glDisable(Scissor);
                Gl.glBlitFramebuffer(0, 0, width, height, 0, 0, width, height, Color, 0x2600);
                Check("capturing the original desktop title");
            }
            finally { RestoreState(); }
        }

        internal void BeginTitleEye(int eye)
        {
            Gl.glClearColor(0.025f, 0.03f, 0.045f, 1);
            BeginEye(eye);
            Gl.glClear(Color);
        }

        internal void DrawMenu(RigidPose panelToEye, float[] eyeProjection)
        {
            SetCamera(panelToEye, eyeProjection);
            Gl.glUseProgram(0);
            Gl.glDisable(Scissor);
            Gl.glDisable(0x0B71); // Depth test.
            Gl.glDisable(0x0B90); // Stencil test.
            Gl.glDisable(0x0BC0); // Alpha test.
            Gl.glDisable(0x0B44); // Cull face.
            Gl.glDisable(0x0BE2); // Blend.
            Gl.glDisable(0x0B60); // Fog.
            Gl.glDisable(0x0B50); // Lighting.
            Gl.glColorMask(true, true, true, true);
            SelectMenuTextureUnit();
            Gl.glEnable(Texture2D);
            Gl.glBindTexture(Texture2D, menu.Texture(0).ToInt32());
            Gl.glTexEnvi(0x2300, 0x2200, 0x1E01); // Texture environment replace.
            Gl.glGetFloatv(0x0BA8, menuTextureMatrix);
            Gl.glMatrixMode(TextureMatrix);
            Gl.glLoadIdentity();

            float x = MenuPanel.Width * 0.5f, y = x * menu.Height / menu.Width;
            Gl.glBegin(7);
            Gl.glTexCoord2f(0, 0); Gl.glVertex3f(-x, -y, 0);
            Gl.glTexCoord2f(1, 0); Gl.glVertex3f(x, -y, 0);
            Gl.glTexCoord2f(1, 1); Gl.glVertex3f(x, y, 0);
            Gl.glTexCoord2f(0, 1); Gl.glVertex3f(-x, y, 0);
            Gl.glEnd();
            Gl.glLoadMatrixf(menuTextureMatrix);
            Gl.glMatrixMode(ModelView);
            Check("drawing the stereoscopic menu panel");
        }

        private void SelectMenuTextureUnit()
        {
            for (int unit = 1; unit < textureUnits; unit++)
            {
                Gl.glActiveTexture(Texture0 + unit);
                Gl.glDisable(Texture2D);
            }
            Gl.glActiveTexture(Texture0);
        }

        internal static void Refresh2D(int width, int height)
        {
            Gl.glDisable(0x0B71);
            Gl.glDisable(0x0B44);
            Gl.glEnable(Texture2D);
            Gl.glEnable(0x0BE2);
            Gl.glBlendFunc(0x0302, 0x0303);
            Gl.glViewport(0, 0, width, height);
            Gl.glMatrixMode(Projection);
            Gl.glLoadIdentity();
            Gl.glOrtho(0, width, height, 0, 100, -100);
            Gl.glMatrixMode(ModelView);
            Gl.glLoadIdentity();
        }

        internal void Mirror(int gameFramebuffer, int width, int height, bool menuVisible = false)
        {
            if (width <= 0 || height <= 0)
                return;

            Gl.glBindFramebuffer(DrawFramebuffer, gameFramebuffer);
            EyeTargets source = menuVisible ? menu : targets;
            Gl.glBindFramebuffer(ReadFramebuffer, source.FramebufferName(0));
            Gl.glDisable(Scissor);
            Gl.glColorMask(true, true, true, true);
            Gl.glClearColor(0, 0, 0, 1);
            Gl.glClear(Color);

            int w, h;
            if (menuVisible)
            {
                w = width;
                h = height;
            }
            else
                Fit(source.Width, source.Height, width, height, out w, out h);
            int x = (width - w) / 2, y = (height - h) / 2;
            Gl.glBlitFramebuffer(0, 0, source.Width, source.Height, x, y, x + w, y + h, Color, 0x2601);
            Check("blitting the left eye mirror");
        }

        internal static void Fit(int width, int height, int maxWidth, int maxHeight, out int fittedWidth, out int fittedHeight)
        {
            double scale = Math.Min((double)maxWidth / width, (double)maxHeight / height);
            fittedWidth = Math.Max(1, (int)Math.Round(width * scale));
            fittedHeight = Math.Max(1, (int)Math.Round(height * scale));
        }

        internal void Abandon() { Context = IntPtr.Zero; }

        private static int GetInteger(int name)
        {
            int value;
            Gl.glGetIntegerv(name, out value);
            return value;
        }

        internal static string DescribeState()
        {
            var viewport = new int[4];
            Gl.glGetIntegerv(0x0BA2, viewport);
            return string.Format("context=0x{0:X} draw/read={1}/{2} viewport={3},{4} {5}x{6} mode=0x{7:X} texture unit={8} stacks MV/P/T={9}/{10}/{11} attrib/client={12}/{13}",
                CurrentContext().ToInt64(), GetInteger(0x8CA6), GetInteger(0x8CAA),
                viewport[0], viewport[1], viewport[2], viewport[3], GetInteger(0x0BA0), GetInteger(0x84E0) - 0x84C0,
                GetInteger(0x0BA3), GetInteger(0x0BA4), GetInteger(0x0BA5), GetInteger(0x0BB0), GetInteger(0x0BB1));
        }

        internal static void Check(string operation)
        {
            int error = Gl.glGetError();
            if (error != 0)
                throw new InvalidOperationException(string.Format("OpenGL error 0x{0:X} {1} | {2}", error, operation, DescribeState()));
        }

        public void Dispose()
        {
            if (Context == CurrentContext())
            {
                if (menu != null)
                    menu.Dispose();
                targets.Dispose();
                if (multisample != null)
                    multisample.Dispose();
            }
            Context = IntPtr.Zero;
        }

        [DllImport("opengl32.dll", EntryPoint = "wglGetCurrentContext")]
        internal static extern IntPtr CurrentContext();
        [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SDL_GL_SetSwapInterval(int interval);
        [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int SDL_GL_GetSwapInterval();
        [DllImport("SDL2.dll", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void SDL_GL_GetDrawableSize(IntPtr window, out int width, out int height);
    }
}
