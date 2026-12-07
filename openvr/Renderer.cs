using System;
using System.Runtime.InteropServices;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class Renderer : IDisposable
    {
        private const uint Texture2D = 0x0DE1;
        private const uint ColorBuffer = 0x4000, DepthBuffer = 0x0100, ScissorTest = 0x0C11;
        private const uint ProjectionMatrix = 0x1701, ModelView = 0x1700, DepthTest = 0x0B71;
        private const uint Rgba = 0x1908, UnsignedByte = 0x1401, Quads = 7;
        private readonly int width, height;
        private readonly float[] viewMatrix = new float[16];
        private readonly EyeTargets targets;

        internal Renderer(int width, int height, ProbeLog log, bool stencil = false)
        {
            string version = GlString(0x1F02);
            log.Write("OpenGL: {0} | {1} | {2}", version, GlString(0x1F00), GlString(0x1F01));
            this.width = width;
            this.height = height;
            glDisable(0x0BD0); // Dither. The scene writes authored gamma-encoded RGB into RGBA8.
            targets = new EyeTargets(width, height, log, stencil);
        }

        internal IntPtr Texture(int eye) { return targets.Texture(eye); }

        internal void DrawEye(int eye, RigidPose worldToEye, float[] projection)
        {
            targets.Bind(eye);
            glViewport(0, 0, width, height);
            glClearColor(0.12f, 0.17f, 0.24f, 1);
            glClear(ColorBuffer | DepthBuffer);
            glEnable(DepthTest);
            glMatrixMode(ProjectionMatrix);
            glLoadMatrixf(projection);
            glMatrixMode(ModelView);
            worldToEye.WriteGlMatrix(viewMatrix);
            glLoadMatrixf(viewMatrix);
            DrawScene();
        }

        internal void FinishEyes()
        {
            targets.BindDefault();
            Check("drawing the eye textures");
        }

        internal static void Flush()
        {
            glFlush();
            Check("flushing OpenGL commands");
        }

        internal void Mirror(Desktop desktop)
        {
            if (!desktop.MirrorEnabled)
                return;
            DrawMirror(desktop);
            Check("drawing the desktop mirror");
            desktop.Present();
        }

        private void DrawMirror(Desktop desktop)
        {
            int w, h;
            desktop.DrawableSize(out w, out h);
            if (w <= 0 || h <= 0)
                return;
            targets.BindDefault();
            glClearColor(0, 0, 0, 1);
            glClear(ColorBuffer);
            double scale = Math.Min((double)w / width, (double)h / height);
            int mirrorWidth = (int)(width * scale), mirrorHeight = (int)(height * scale);
            glViewport((w - mirrorWidth) / 2, (h - mirrorHeight) / 2, mirrorWidth, mirrorHeight);
            glDisable(DepthTest);
            glMatrixMode(ProjectionMatrix);
            glLoadIdentity();
            glMatrixMode(ModelView);
            glLoadIdentity();
            glEnable(Texture2D);
            glBindTexture(Texture2D, unchecked((uint)targets.Texture(0).ToInt32()));
            glColor3f(1, 1, 1);
            glBegin(Quads);
            glTexCoord2f(0, 0); glVertex3f(-1, -1, 0);
            glTexCoord2f(1, 0); glVertex3f(1, -1, 0);
            glTexCoord2f(1, 1); glVertex3f(1, 1, 0);
            glTexCoord2f(0, 1); glVertex3f(-1, 1, 0);
            glEnd();
            glBindTexture(Texture2D, 0);
            glDisable(Texture2D);
        }

        internal void ClearMirror(Desktop desktop)
        {
            if (!desktop.MirrorEnabled)
                return;
            targets.BindDefault();
            glClearColor(0, 0, 0, 1);
            glClear(ColorBuffer);
            desktop.Present();
        }

        internal void CheckReadback(Desktop desktop)
        {
            // Different colours in each target and each vertical half expose aliasing and upside-down sampling.
            for (int i = 0; i < 2; i++)
            {
                targets.Bind(i);
                glClearColor(1 - i, 0, i, 1);
                glClear(ColorBuffer);
                glEnable(ScissorTest);
                glScissor(0, height / 2, width, height / 2);
                if (i == 0)
                    glClearColor(64 / 255f, 128 / 255f, 192 / 255f, 1);
                else
                    glClearColor(0, 0, 1, 1);
                glClear(ColorBuffer);
                glDisable(ScissorTest);
            }
            targets.Bind(1);
            ExpectPixel(width / 2, height / 4, 0, 0, 255);
            targets.Bind(0);
            ExpectPixel(width / 2, height / 4, 255, 0, 0);
            ExpectPixel(width / 2, height * 3 / 4, 64, 128, 192);
            DrawMirror(desktop);
            int w, h;
            desktop.DrawableSize(out w, out h);
            int offset = (int)(Math.Min(h, (double)w * height / width) / 4);
            if (offset <= 0)
                throw new InvalidOperationException("Desktop readback requires a nonzero drawable.");
            ExpectPixel(w / 2, h / 2 - offset, 255, 0, 0);
            ExpectPixel(w / 2, h / 2 + offset, 64, 128, 192);
            Check("eye and mirror readback");
        }

        private static void ExpectPixel(int x, int y, byte red, byte green, byte blue)
        {
            var pixel = new byte[4];
            glReadPixels(x, y, 1, 1, Rgba, UnsignedByte, pixel);
            if (pixel[0] != red || pixel[1] != green || pixel[2] != blue)
                throw new InvalidOperationException(string.Format(
                    "Readback at ({0},{1}) got RGB {2},{3},{4}, expected {5},{6},{7}.",
                    x, y, pixel[0], pixel[1], pixel[2], red, green, blue));
        }

        private static void DrawScene()
        {
            glColor3f(0.20f, 0.25f, 0.29f);
            glBegin(Quads);
            glVertex3f(-5, 0, 2); glVertex3f(5, 0, 2); glVertex3f(5, 0, -10); glVertex3f(-5, 0, -10);
            glEnd();
            glColor3f(0.41f, 0.48f, 0.50f);
            glBegin(1); // GL_LINES, spaced every half metre.
            for (int i = -10; i <= 10; i++)
            {
                glVertex3f(i * 0.5f, 0.002f, 2); glVertex3f(i * 0.5f, 0.002f, -10);
            }
            for (int i = -20; i <= 4; i++)
            {
                glVertex3f(-5, 0.002f, i * 0.5f); glVertex3f(5, 0.002f, i * 0.5f);
            }
            glEnd();

            Box(-0.32f, 0.61f, -0.9f, 0.16f, 1.22f, 0.16f, 0.93f, 0.21f, 0.18f);
            Box(-0.32f, 1.37f, -0.9f, 0.26f, 0.26f, 0.26f, 1, 0.36f, 0.23f);
            Box(0.55f, 0.82f, -1.8f, 0.21f, 1.64f, 0.21f, 0.12f, 0.79f, 0.87f);
            // Give the crossbar separate front and back planes where it overlaps the post.
            Box(0.74f, 1.52f, -1.8f, 0.40f, 0.13f, 0.23f, 0.20f, 0.89f, 0.96f);
            Box(0.08f, 1.15f, -4, 0.38f, 2.30f, 0.38f, 0.97f, 0.72f, 0.15f);
            Box(0.08f, 2.34f, -4, 0.62f, 0.15f, 0.42f, 1, 0.93f, 0.75f);
            Box(-1.2f, 0.28f, -3, 0.55f, 0.56f, 0.55f, 0.21f, 0.69f, 0.33f);
        }

        private static readonly float[] Cube = {
            -.5f,-.5f,.5f, .5f,-.5f,.5f, .5f,.5f,.5f, -.5f,.5f,.5f,
            .5f,-.5f,-.5f, -.5f,-.5f,-.5f, -.5f,.5f,-.5f, .5f,.5f,-.5f,
            -.5f,-.5f,-.5f, -.5f,-.5f,.5f, -.5f,.5f,.5f, -.5f,.5f,-.5f,
            .5f,-.5f,.5f, .5f,-.5f,-.5f, .5f,.5f,-.5f, .5f,.5f,.5f,
            -.5f,.5f,.5f, .5f,.5f,.5f, .5f,.5f,-.5f, -.5f,.5f,-.5f,
            -.5f,-.5f,-.5f, .5f,-.5f,-.5f, .5f,-.5f,.5f, -.5f,-.5f,.5f
        };
        private static readonly float[] Shades = { 1, 0.63f, 0.74f, 0.81f, 0.92f, 0.50f };

        private static void Box(float x, float y, float z, float w, float h, float d, float r, float g, float b)
        {
            glPushMatrix();
            glTranslatef(x, y, z);
            glScalef(w, h, d);
            glBegin(Quads);
            for (int face = 0; face < 6; face++)
            {
                float shade = Shades[face];
                glColor3f(r * shade, g * shade, b * shade);
                for (int i = face * 12; i < (face + 1) * 12; i += 3)
                    glVertex3f(Cube[i], Cube[i + 1], Cube[i + 2]);
            }
            glEnd();
            glPopMatrix();
        }

        private static string GlString(uint name)
        {
            IntPtr value = glGetString(name);
            return value == IntPtr.Zero ? "(unavailable)" : Marshal.PtrToStringAnsi(value);
        }

        private static void Check(string operation)
        {
            uint error = glGetError();
            if (error != 0)
                throw new InvalidOperationException(string.Format("OpenGL error 0x{0:X} while {1}.", error, operation));
        }

        public void Dispose()
        {
            targets.BindDefault();
            targets.Dispose();
        }

        private const string Gl = "opengl32.dll";
        [DllImport(Gl)] private static extern IntPtr glGetString(uint name);
        [DllImport(Gl)] private static extern uint glGetError();
        [DllImport(Gl)] private static extern void glEnable(uint capability);
        [DllImport(Gl)] private static extern void glDisable(uint capability);
        [DllImport(Gl)] private static extern void glViewport(int x, int y, int w, int h);
        [DllImport(Gl)] private static extern void glScissor(int x, int y, int w, int h);
        [DllImport(Gl)] private static extern void glClearColor(float r, float g, float b, float a);
        [DllImport(Gl)] private static extern void glClear(uint mask);
        [DllImport(Gl)] private static extern void glMatrixMode(uint mode);
        [DllImport(Gl)] private static extern void glLoadIdentity();
        [DllImport(Gl)] private static extern void glLoadMatrixf([In] float[] matrix);
        [DllImport(Gl)] private static extern void glPushMatrix();
        [DllImport(Gl)] private static extern void glPopMatrix();
        [DllImport(Gl)] private static extern void glTranslatef(float x, float y, float z);
        [DllImport(Gl)] private static extern void glScalef(float x, float y, float z);
        [DllImport(Gl)] private static extern void glBegin(uint mode);
        [DllImport(Gl)] private static extern void glEnd();
        [DllImport(Gl)] private static extern void glColor3f(float r, float g, float b);
        [DllImport(Gl)] private static extern void glVertex3f(float x, float y, float z);
        [DllImport(Gl)] private static extern void glTexCoord2f(float s, float t);
        [DllImport(Gl)] private static extern void glBindTexture(uint target, uint name);
        [DllImport(Gl)] private static extern void glReadPixels(int x, int y, int w, int h, uint format, uint type, [Out] byte[] pixels);
        [DllImport(Gl)] private static extern void glFlush();
    }
}
