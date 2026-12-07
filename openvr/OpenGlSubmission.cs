using System;
using System.Runtime.InteropServices;
using Valve.VR;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class OpenGlSubmission
    {
        private const string Gl = "opengl32.dll";
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void ActiveTexture(uint unit);

        private readonly ActiveTexture activateTexture;

        internal OpenGlSubmission()
        {
            IntPtr address = EyeTargets.SDL_GL_GetProcAddress("glActiveTexture");
            if (address == IntPtr.Zero)
                throw new InvalidOperationException("Missing OpenGL glActiveTexture.");
            activateTexture = (ActiveTexture)Marshal.GetDelegateForFunctionPointer(address, typeof(ActiveTexture));
        }

        internal bool SubmitPair(Func<EVREye, IntPtr, EVRCompositorError> submit, IntPtr left, IntPtr right,
            int width, int height, ProbeLog log, bool trace)
        {
            RequireClean("before OpenVR submission", log, trace);
            uint unit, texture;
            glGetIntegerv(0x84E0, out unit);
            glGetIntegerv(0x8069, out texture);
            RequireClean("saving OpenVR texture state", log, trace);
            EVRCompositorError? leftResult = null, rightResult = null;
            string failedStage = null;
            bool restored = false;
            try
            {
                if (trace)
                    ReportMemory(log, "before left Submit");
                leftResult = submit(EVREye.Eye_Left, left);
                if (!CheckErrors("left Submit", log, trace))
                    failedStage = "left Submit";
                if (trace)
                    ReportMemory(log, "after left Submit / before any right Submit");

                if (leftResult == EVRCompositorError.None && failedStage == null)
                {
                    rightResult = submit(EVREye.Eye_Right, right);
                    if (!CheckErrors("right Submit", log, trace))
                        failedStage = "right Submit";
                    if (trace)
                        ReportMemory(log, "after right Submit");
                }
                if (rightResult == EVRCompositorError.None && failedStage == null)
                {
                    glFlush();
                    if (!CheckErrors("flushing after submission", log, trace))
                        failedStage = "submission flush";
                }
            }
            finally
            {
                // OpenVR documents the OpenGL texture binding as dirty state after Submit.
                activateTexture(unit);
                glBindTexture(0x0DE1, texture);
                restored = CheckErrors("restoring the texture binding", log, trace);
            }

            if (!restored && failedStage == null)
                failedStage = "binding restoration";
            if (trace || failedStage != null)
                log.Write("OpenVR submit {0}x{1} RGBA8 | left={2} right={3}", width, height,
                    Result(leftResult), Result(rightResult));
            if (failedStage == null && (leftResult == EVRCompositorError.DoNotHaveFocus ||
                rightResult == EVRCompositorError.DoNotHaveFocus))
                return false;
            if (failedStage != null || leftResult != EVRCompositorError.None || rightResult != EVRCompositorError.None)
            {
                if (!trace)
                    ReportMemory(log, "submission failure");
                throw new InvalidOperationException(string.Format(
                    "OpenVR submission stopped at {0}x{1} RGBA8 | left={2} right={3}{4}. See the GL checkpoints and SteamVR client log.",
                    width, height, Result(leftResult), Result(rightResult),
                    failedStage == null ? "" : " | GL error stage=" + failedStage));
            }
            return true;
        }

        internal static void ReportMemory(ProbeLog log, string stage)
        {
            log.Write("Memory {0} | {1}", stage, ProcessAddressSpace.DescribeOrError());
        }

        private static string Result(EVRCompositorError? result) { return result.HasValue ? result.ToString() : "not attempted"; }

        private static void RequireClean(string stage, ProbeLog log, bool trace)
        {
            if (!CheckErrors(stage, log, trace))
                throw new InvalidOperationException("OpenGL error " + stage + ". See the GL checkpoints.");
        }

        private static bool CheckErrors(string stage, ProbeLog log, bool trace)
        {
            uint error = glGetError();
            if (error == 0)
            {
                if (trace)
                    log.Write("GL checkpoint {0} | clean", stage);
                return true;
            }
            // Drivers can record multiple flags. Bound the drain in case a broken context repeats an error.
            for (int remaining = 16; remaining > 0 && error != 0; remaining--)
            {
                log.Write("GL checkpoint {0} | error=0x{1:X}{2}", stage, error, error == 0x505 ? " GL_OUT_OF_MEMORY" : "");
                error = glGetError();
            }
            return false;
        }

        [DllImport(Gl)] private static extern uint glGetError();
        [DllImport(Gl)] private static extern void glGetIntegerv(uint name, out uint value);
        [DllImport(Gl)] private static extern void glBindTexture(uint target, uint name);
        [DllImport(Gl)] private static extern void glFlush();
    }
}
