using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Valve.VR;

namespace ProteusVR.OpenVrProbe
{
    internal static class Program
    {
        private const string FocusPaused = "Waiting for SteamVR focus";
        private const string Live = "Tracking live (left-eye mirror)";
        private static volatile bool stop;

        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.Length == 1 ? args[0] : "";
            bool initOnly = mode == "--init-only" || mode == "--runtime-probe" ||
                mode == "--environment-only" || mode == "--valve-init-only";
            bool submitOnly = mode.StartsWith("--submit-test=", StringComparison.Ordinal);
            using (var log = new ProbeLog(initOnly ? "OpenVrInit.log" : submitOnly ? "OpenVrSubmit.log" : "OpenVrProbe.log"))
            {
                try
                {
                    log.Write("Process: {0}-bit | CLR {1} | {2}", IntPtr.Size * 8, Environment.Version,
                        Thread.CurrentThread.GetApartmentState());
                    using (Process process = Process.GetCurrentProcess())
                        log.Write("PID={0}, Windows session={1}, thread={2}", process.Id, process.SessionId,
                            Thread.CurrentThread.ManagedThreadId);
                    if (Environment.Version.Major != 4 || (IntPtr.Size != 4 && !initOnly))
                        throw new InvalidOperationException("The renderer requires x86 .NET Framework. The x64 build only runs initialization diagnostics.");
                    if (initOnly)
                    {
                        log.Write("Initialization only. No SDL or OpenGL context.");
                        WindowsContext.Report(log);
                        if (mode == "--valve-init-only")
                            RunValveInit(log);
                        else if (mode != "--environment-only")
                        {
                            var appType = mode == "--runtime-probe"
                                ? EVRApplicationType.VRApplication_Background : EVRApplicationType.VRApplication_Scene;
                            using (var vr = new VrSession(appType, false, log)) { }
                        }
                    }
                    else if (args.Length == 0)
                        RunScene(log);
                    else if (submitOnly)
                    {
                        float scale;
                        switch (mode.Substring("--submit-test=".Length))
                        {
                            case "0.5": scale = 0.5f; break;
                            case "0.75": scale = 0.75f; break;
                            case "1.0": scale = 1.0f; break;
                            default: throw new ArgumentException("Use --submit-test=0.5, --submit-test=0.75 or --submit-test=1.0.");
                        }
                        TestSubmission(scale, log);
                    }
                    else if (args.Length == 1 && args[0] == "--self-test")
                    {
                        TrackingTests.Run();
                        log.Write("Tracking and projection tests passed.");
                    }
                    else if (args.Length == 1 && args[0] == "--desktop-test")
                        TestDesktop(log);
                    else
                        throw new ArgumentException("Options: --submit-test=<0.5|0.75|1.0>, --self-test, --desktop-test, --init-only, --runtime-probe, --environment-only or --valve-init-only");

                    log.Write("Exit complete.");
                    return 0;
                }
                catch (Exception error)
                {
                    log.Write("Stopped: {0}: {1}", error.GetType().Name, error.Message);
                    return 1;
                }
            }
        }

        private static void TestSubmission(float scale, ProbeLog log)
        {
            OpenGlSubmission.ReportMemory(log, "standalone probe before OpenVR initialization");
            using (var vr = StartupDeadline.Run(20000, log,
                () => new VrSession(EVRApplicationType.VRApplication_Scene, true, log)))
            {
                var left = vr.ReadEye(EVREye.Eye_Left, log);
                var right = vr.ReadEye(EVREye.Eye_Right, log);
                int width = EyeTargets.ScaleDimension(vr.Width, scale), height = EyeTargets.ScaleDimension(vr.Height, scale);
                using (var desktop = new Desktop(false, log, gamePixelFormat: true))
                {
                    OpenGlSubmission.ReportMemory(log, "standalone probe before eye allocation");
                    using (var renderer = new Renderer(width, height, log, stencil: true))
                    {
                        OpenGlSubmission.ReportMemory(log, "standalone probe after eye allocation");
                        try
                        {
                            var submission = new OpenGlSubmission();
                            var clock = Stopwatch.StartNew();
                            string tracking = "Waiting for scene focus";
                            RigidPose head;
                            while (clock.ElapsedMilliseconds < 10000 && !desktop.ExitRequested() && !vr.QuitRequested())
                            {
                                EVRCompositorError pose = vr.WaitForPose(out head, out tracking);
                                if (pose != EVRCompositorError.None && pose != EVRCompositorError.DoNotHaveFocus)
                                    throw new InvalidOperationException("WaitGetPoses: " + pose);
                                if (pose == EVRCompositorError.None && tracking == null)
                                {
                                    renderer.DrawEye(0, head.Compose(left.EyeToHead).Inverse(), left.Projection);
                                    renderer.DrawEye(1, head.Compose(right.EyeToHead).Inverse(), right.Projection);
                                    renderer.FinishEyes();
                                    if (!submission.SubmitPair(vr.Submit, renderer.Texture(0), renderer.Texture(1), width, height, log, trace: true))
                                        throw new InvalidOperationException("SteamVR scene focus changed during the diagnostic pair.");
                                    log.Write("Standalone compositor accepted both {0}x{1} eye textures at {2:P0}.", width, height, scale);
                                    return;
                                }
                                Thread.Sleep(15);
                            }
                            throw new InvalidOperationException("The standalone diagnostic ended before acquiring a usable pose with scene focus.");
                        }
                        finally { vr.Dispose(); } // Clear submitted frames before deleting the textures.
                    }
                }
            }
        }

        private static void RunValveInit(ProbeLog log)
        {
            log.Call("LoadLibraryEx openvr_api.dll", () => NativeModule.LoadBesideExecutable("openvr_api.dll"));
            EVRInitError error = EVRInitError.None;
            CVRSystem system = log.Call("Valve OpenVR.Init (VRApplication_Scene)",
                () => OpenVR.Init(ref error, EVRApplicationType.VRApplication_Scene, ""),
                result => string.Format("system={0}, error={1} ({2})", result != null, error, (int)error));
            if (error != EVRInitError.None)
                throw new InvalidOperationException("Valve OpenVR.Init failed: " + error);
            try
            {
                if (system == null || log.Call("Valve OpenVR.Compositor " + OpenVR.IVRCompositor_Version,
                    () => OpenVR.Compositor) == null)
                    throw new InvalidOperationException("Valve's wrapper did not obtain both interfaces.");
                log.Write("Valve wrapper negotiated {0} and {1}.", OpenVR.IVRSystem_Version, OpenVR.IVRCompositor_Version);
            }
            finally { log.Call("Valve OpenVR.Shutdown", OpenVR.Shutdown); }
        }

        private static void TestDesktop(ProbeLog log)
        {
            using (var desktop = new Desktop(true, log))
            using (var renderer = new Renderer(320, 240, log))
            {
                renderer.CheckReadback(desktop);
                float[] projection = Projection.FromOpenVr(new HmdMatrix44_t {
                    m0 = 0.9f, m5 = 1.2f, m10 = -1.00334f, m11 = -0.10017f, m14 = -1
                });
                var view = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0, -1.6f, 0));
                renderer.DrawEye(0, view, projection);
                renderer.DrawEye(1, view, projection);
                renderer.FinishEyes();
                Renderer.Flush();
                log.Write("Desktop GL passed: independent FBOs, vertical orientation and RGB readback, scene drawing.");
            }
        }

        private static void RunScene(ProbeLog log)
        {
            using (var vr = new VrSession(EVRApplicationType.VRApplication_Scene, true, log))
            {
                VrSession.EyeView left = vr.ReadEye(EVREye.Eye_Left, log), right = vr.ReadEye(EVREye.Eye_Right, log);
                using (var desktop = new Desktop(false, log))
                using (var renderer = log.Call("Create OpenGL eye targets", () => new Renderer(vr.Width, vr.Height, log)))
                {
                    Console.CancelKeyPress += RequestStop;
                    try { RenderLoop(desktop, vr, renderer, left, right, log); }
                    finally
                    {
                        // Release compositor ownership before deleting the textures it was given.
                        Console.CancelKeyPress -= RequestStop;
                        vr.Dispose();
                    }
                }
            }
        }

        private static void RequestStop(object sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop = true;
        }

        private static void RenderLoop(Desktop desktop, VrSession vr, Renderer renderer,
            VrSession.EyeView left, VrSession.EyeView right, ProbeLog log)
        {
            var clock = Stopwatch.StartNew();
            var timing = new FrameStats();
            RigidPose standingToScene = default(RigidPose);
            bool anchored = false;
            double invalidSince = -1;
            string state = null;
            int stateLogs = 0;
            try
            {
                while (!stop && !desktop.ExitRequested() && !vr.QuitRequested())
                {
                    RigidPose head;
                    string tracking;
                    double waitStart = clock.Elapsed.TotalMilliseconds;
                    EVRCompositorError poseError = vr.WaitForPose(out head, out tracking);
                    double poseTime = clock.Elapsed.TotalMilliseconds;
                    if (poseError == EVRCompositorError.DoNotHaveFocus)
                    {
                        Pause(desktop, vr, renderer, log, FocusPaused, ref state, ref stateLogs);
                        invalidSince = -1;
                        continue;
                    }
                    if (poseError != EVRCompositorError.None)
                        throw new InvalidOperationException("WaitGetPoses: " + poseError);
                    if (stop)
                        break;
                    if (tracking == null && !anchored)
                    {
                        RigidPose sceneToStanding;
                        if (RigidPose.TryAnchorScene(head, out sceneToStanding))
                        {
                            standingToScene = sceneToStanding.Inverse();
                            anchored = true;
                            log.Write("First valid pose at {0} m. Scene anchored to floor at {1}.", head.Position, sceneToStanding.Position);
                        }
                        else
                            tracking = "Waiting for tracking: look forward to place the scene";
                    }
                    if (tracking != null)
                    {
                        if (invalidSince < 0) invalidSince = poseTime;
                        Pause(desktop, vr, renderer, log, tracking, ref state, ref stateLogs);
                        if (poseTime - invalidSince >= 5000)
                            throw new InvalidOperationException("No usable tracking for five seconds.");
                        continue;
                    }
                    invalidSince = -1;

                    RigidPose sceneHead = standingToScene.Compose(head);
                    renderer.DrawEye(0, sceneHead.Compose(left.EyeToHead).Inverse(), left.Projection);
                    renderer.DrawEye(1, sceneHead.Compose(right.EyeToHead).Inverse(), right.Projection);
                    renderer.FinishEyes();
                    EVRCompositorError l = vr.Submit(EVREye.Eye_Left, renderer.Texture(0));
                    EVRCompositorError r = l == EVRCompositorError.None
                        ? vr.Submit(EVREye.Eye_Right, renderer.Texture(1)) : l;
                    Renderer.Flush();
                    if (l == EVRCompositorError.DoNotHaveFocus || r == EVRCompositorError.DoNotHaveFocus)
                    {
                        Pause(desktop, vr, renderer, log, FocusPaused, ref state, ref stateLogs);
                        continue;
                    }
                    if (l != EVRCompositorError.None || r != EVRCompositorError.None)
                        throw new InvalidOperationException("Submit failed: left=" + l +
                            ", right=" + (l == EVRCompositorError.None ? r.ToString() : "skipped"));
                    if (timing.FrameCount == 0)
                        log.Write("First stereo Submit: left={0}, right={1}; OpenGL texture names {2}, {3}; Gamma, full bounds.", l, r, renderer.Texture(0), renderer.Texture(1));
                    SetState(desktop, log, desktop.MirrorEnabled ? Live : "Tracking live (mirror disabled)", ref state, ref stateLogs);
                    double submitTime = clock.Elapsed.TotalMilliseconds;
                    renderer.Mirror(desktop);
                    double end = clock.Elapsed.TotalMilliseconds;
                    timing.Record(vr, log, end, poseTime - waitStart, submitTime - poseTime, end - submitTime);
                }
            }
            finally
            {
                timing.Summary(log);
            }
        }

        private static void Pause(Desktop desktop, VrSession vr, Renderer renderer, ProbeLog log, string next,
            ref string state, ref int stateLogs)
        {
            vr.Clear();
            if (state != next)
                renderer.ClearMirror(desktop);
            SetState(desktop, log, next, ref state, ref stateLogs);
            Thread.Sleep(15);
        }

        private static void SetState(Desktop desktop, ProbeLog log, string next, ref string state, ref int stateLogs)
        {
            if (state == next)
                return;
            state = next;
            desktop.State(state);
            if (stateLogs++ < 16)
                log.Write("State: {0}", state);
        }
    }

    internal sealed class FrameStats
    {
        private double first, last, next, waitTotal, renderTotal, mirrorTotal, maxRender;
        private int samples;
        internal long FrameCount { get; private set; }

        internal void Record(VrSession vr, ProbeLog log, double end, double wait, double render, double mirror)
        {
            if (FrameCount++ == 0)
            {
                first = end;
                next = end + 5000;
            }
            last = end;
            waitTotal += wait;
            renderTotal += render;
            mirrorTotal += mirror;
            maxRender = Math.Max(maxRender, render);
            if (end < next || samples >= 12)
                return;
            samples++;
            next = end + 5000;
            Compositor_FrameTiming timing;
            if (vr.TryGetTiming(out timing))
                log.Write("Compositor frame {0}: client interval {1:F2} ms, render GPU {2:F2} ms, compositor GPU {3:F2} ms / CPU {4:F2} ms, dropped {5}, reprojection flags 0x{6:X}.",
                    timing.m_nFrameIndex, timing.m_flClientFrameIntervalMs, timing.m_flTotalRenderGpuMs,
                    timing.m_flCompositorRenderGpuMs, timing.m_flCompositorRenderCpuMs, timing.m_nNumDroppedFrames, timing.m_nReprojectionFlags);
            else
                log.Write("Compositor timing unavailable at frame {0}.", FrameCount);
        }

        internal void Summary(ProbeLog log)
        {
            if (FrameCount == 0)
            {
                log.Write("No stereo frames submitted.");
                return;
            }
            double hz = last > first ? 1000 * (FrameCount - 1) / (last - first) : 0;
            log.Write("Stereo frames={0}; session rate={1:F1} Hz (includes pauses); mean wait={2:F2} ms, draw+submit={3:F2} ms, mirror={4:F2} ms, max draw+submit={5:F2} ms.",
                FrameCount, hz, waitTotal / FrameCount, renderTotal / FrameCount, mirrorTotal / FrameCount, maxRender);
        }
    }
}
