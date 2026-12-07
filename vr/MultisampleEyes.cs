using System;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;

namespace ProteusVR
{
    // The two eyes are rendered serially. Only the resolved color textures outlive an eye draw.
    internal sealed class MultisampleEyes : IDisposable
    {
        private const int Framebuffer = 0x8D40, DrawFramebuffer = 0x8CA9, ReadFramebuffer = 0x8CA8;
        private const int Renderbuffer = 0x8D41, ColorAttachment = 0x8CE0, DepthAttachment = 0x8D00, StencilAttachment = 0x8D20;
        private int framebuffer, color, depthStencil;
        internal readonly int Samples;
        internal int FramebufferName { get { return framebuffer; } }

        internal MultisampleEyes(int width, int height, int samples)
        {
            foreach (string function in new[] { "glRenderbufferStorageMultisample", "glGetRenderbufferParameteriv", "glBlitFramebuffer" })
                if (EyeTargets.SDL_GL_GetProcAddress(function) == IntPtr.Zero)
                    throw new InvalidOperationException("Missing OpenGL function " + function + ".");

            int maximum, read, draw, renderbuffer;
            Gl.glGetIntegerv(0x8D57, out maximum); // GL_MAX_SAMPLES
            EyeTargets.CheckError("querying the MSAA sample limit");
            if (samples > maximum)
                throw new InvalidOperationException("GL_MAX_SAMPLES is " + maximum + ".");

            Gl.glGetIntegerv(0x8CAA, out read);
            Gl.glGetIntegerv(0x8CA6, out draw);
            Gl.glGetIntegerv(0x8CA7, out renderbuffer);
            try
            {
                Gl.glGenFramebuffers(1, out framebuffer);
                Gl.glBindFramebuffer(Framebuffer, framebuffer);
                Gl.glGenRenderbuffers(1, out color);
                Allocate(color, 0x8058, width, height, samples);
                Gl.glFramebufferRenderbuffer(Framebuffer, ColorAttachment, Renderbuffer, color);
                Gl.glGenRenderbuffers(1, out depthStencil);
                Allocate(depthStencil, 0x88F0, width, height, samples);
                Gl.glFramebufferRenderbuffer(Framebuffer, DepthAttachment, Renderbuffer, depthStencil);
                Gl.glFramebufferRenderbuffer(Framebuffer, StencilAttachment, Renderbuffer, depthStencil);
                int status = Gl.glCheckFramebufferStatus(Framebuffer);
                EyeTargets.CheckError("checking the MSAA eye framebuffer");
                if (status != 0x8CD5)
                    throw new InvalidOperationException("The MSAA eye framebuffer is incomplete.");
                Samples = samples;
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                Gl.glBindFramebuffer(ReadFramebuffer, read);
                Gl.glBindFramebuffer(DrawFramebuffer, draw);
                Gl.glBindRenderbuffer(Renderbuffer, renderbuffer);
            }
        }

        private static void Allocate(int name, int format, int width, int height, int samples)
        {
            Gl.glBindRenderbuffer(Renderbuffer, name);
            Gl.glRenderbufferStorageMultisample(Renderbuffer, samples, format, width, height);
            EyeTargets.CheckError("allocating MSAA renderbuffer storage");
            int actual;
            Gl.glGetRenderbufferParameteriv(Renderbuffer, 0x8CAB, out actual); // GL_RENDERBUFFER_SAMPLES
            EyeTargets.CheckError("checking MSAA renderbuffer samples");
            if (actual != samples)
                throw new InvalidOperationException("The driver returned " + actual + " samples for " + samples + " requested.");
        }

        internal void Bind()
        {
            Gl.glBindFramebuffer(Framebuffer, framebuffer);
            Gl.glEnable(0x809D); // GL_MULTISAMPLE
        }

        // Called within GameGl's saved GL state, after the last draw for this eye.
        internal void Resolve(EyeTargets targets, int eye)
        {
            Gl.glBindFramebuffer(ReadFramebuffer, framebuffer);
            Gl.glBindFramebuffer(DrawFramebuffer, (int)targets.FramebufferName(eye));
            Gl.glDisable(0x0C11); // GL_SCISSOR_TEST also affects blits.
            Gl.glBlitFramebuffer(0, 0, targets.Width, targets.Height, 0, 0, targets.Width, targets.Height, 0x4000, 0x2600);
            EyeTargets.CheckError("resolving the MSAA eye color");
        }

        internal bool IsIntact()
        {
            if (!Gl.glIsFramebuffer(framebuffer) || !Gl.glIsRenderbuffer(color) || !Gl.glIsRenderbuffer(depthStencil))
                return false;
            int previous;
            Gl.glGetIntegerv(0x8CA6, out previous);
            Gl.glBindFramebuffer(DrawFramebuffer, framebuffer);
            try
            {
                return Gl.glCheckFramebufferStatus(DrawFramebuffer) == 0x8CD5 &&
                    GameGl.HasAttachment(ColorAttachment, Renderbuffer, color) &&
                    GameGl.HasAttachment(DepthAttachment, Renderbuffer, depthStencil) &&
                    GameGl.HasAttachment(StencilAttachment, Renderbuffer, depthStencil);
            }
            finally { Gl.glBindFramebuffer(DrawFramebuffer, previous); }
        }

        public void Dispose()
        {
            if (framebuffer != 0) Gl.glDeleteFramebuffers(1, ref framebuffer);
            if (color != 0) Gl.glDeleteRenderbuffers(1, ref color);
            if (depthStencil != 0) Gl.glDeleteRenderbuffers(1, ref depthStencil);
            framebuffer = color = depthStencil = 0;
        }
    }
}
