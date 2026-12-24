using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using Proteus.Game;
using Proteus.UI;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;
using Tianxia.Drawing;
using Wuwei.Animationery;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Filing;
using Valve.VR;
using Vector2f = Wuwei.Maths.Vector2f;
using Vector3f = Wuwei.Maths.Vector3f;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private static readonly List<Vector3[]> canopyQuads = new List<Vector3[]>();
        private static readonly ColorF canopyColor = new ColorF(0.25f, 0.5f, 0.75f, 1f);
        private static readonly TextureHandle canopyTexture = new TextureHandle("canopy-smoke");
        private static readonly Rectangle[] canopyFrames = { new Rectangle(3, 5, 11, 13), new Rectangle(7, 17, 19, 23) };
        private static readonly List<Tuple<Vector3[], Vector2f[], ColorF[]>> billboardQuads =
            new List<Tuple<Vector3[], Vector2f[], ColorF[]>>();

        [STAThread]
        private static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--sun-interaction" || args[0] == "--environment-interactions"))
            {
                using (var game = new GameVr(new ProbeLog("VrSun.log"), 0.5f, desktopTitle: false))
                {
                    game.InstallPatches();
                    TestSunInteraction(game);
                    if (args[0] == "--environment-interactions") TestEnvironmentalInteractions(game);
                    Console.WriteLine("Sun interaction regression passed.");
                }
                return 0;
            }
            if (args.Length == 1 && args[0] == "--msaa-gl")
            {
                TestMultisample();
                new TitleLifecycleSmoke().Run(4164, 4244, experimentalRenderer: true, msaaSamples: 4, sharpVegetation: true);
                new TitleLifecycleSmoke().Run(4164, 4244, experimentalRenderer: true, msaaSamples: 1024, sharpVegetation: true);
                string sharp = System.IO.File.ReadAllText("VrTitleLifecycle-4164-Ready-aa4.log");
                string fallback = System.IO.File.ReadAllText("VrTitleLifecycle-4164-Ready-aa1024.log");
                Require(sharp.Contains("Vegetation AA | active at island entry | method=sharp sample mask | MSAA=4 | stream=True"),
                    "the four-sample title-to-island fixture enables sharp streaming");
                Require(fallback.Contains("Vegetation AA | stock fallback | requested sharp 4x, effective MSAA=0"),
                    "the unsupported sample-count fixture falls back to stock vegetation");
                return 0;
            }
            if (args.Length == 1 && args[0] == "--canopy-crossing-gate")
            {
                float strength = GameVr.ParseCanopyVirtualCenterStrength(
                    Environment.GetEnvironmentVariable("PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH"));
                using (var game = new GameVr(new ProbeLog("VrCanopyGate.log"), 0.5f,
                    canopyVirtualCenterStrength: strength))
                {
                    game.InstallPatches();
                    bool passed = TestCanopyDraw(game);
                    Console.WriteLine(passed ? "Canopy crossing gate passed." :
                        "Canopy crossing gate failed: a virtual center is reachable or corner motion exceeds the crossing bound.");
                    return passed ? 0 : 1;
                }
            }
            if (args.Length == 1 && args[0] == "--full-size-gl")
            {
                using (var log = new ProbeLog("VrFullSizeGl.log"))
                using (new Desktop(true, log, gamePixelFormat: true))
                using (var graphics = new GameGl(4164, 4244, log))
                {
                    var identity = new float[16];
                    RigidPose.Identity.WriteGlMatrix(identity);
                    for (int eye = 0; eye < 2; eye++)
                    {
                        graphics.SaveState();
                        try
                        {
                            graphics.BeginEye(eye);
                            Gl.glClearColor(eye, 0, 1 - eye, 1);
                            GameGl.ClearSky();
                            Gl.glViewport(0, 0, 960, 600);
                            graphics.SetCamera(RigidPose.Identity, identity);
                            Gl.glColor4f(0, 1, 0, 1);
                            Gl.glBegin(7);
                            Gl.glVertex3f(0, 0, 0);
                            Gl.glVertex3f(1, 0, 0);
                            Gl.glVertex3f(1, 1, 0);
                            Gl.glVertex3f(0, 1, 0);
                            Gl.glEnd();
                            ExpectRgb(0, 0, (byte)(eye * 255), 0, (byte)((1 - eye) * 255));
                            ExpectRgb(4163, 4243, 0, 255, 0);
                            graphics.EndEye(eye);
                        }
                        finally { graphics.RestoreState(); }
                    }
                    Require(graphics.OwnsTargetsInCurrentContext(), "full-size eye attachments remain complete");
                    TestCloudHoleBlending(log);
                    log.Write("Full-size GL pixel checks passed for both eyes.");
                }
                new TitleLifecycleSmoke().Run(4164, 4244, experimentalRenderer: true);
                return 0;
            }
            using (var log = new ProbeLog(args.Length == 0 ? "VrSmoke.log" : "VrDeadline.log"))
            {
                if (args.Length == 1 && args[0] == "--simulate-timeout")
                {
                    StartupDeadline.Run(250, log, () => { Thread.Sleep(Timeout.Infinite); return 0; });
                    throw new InvalidOperationException("The startup deadline did not terminate the test process.");
                }

                TrackingTests.Run();
                TestArguments();
                TestCanopyTuning();
                TestTitleAlignment();
                TestNativeInterop();
                TestLuaDiagnostic(log);
                TestGameTracking();
                TestTileVisibility();
                TestGamepadControls();
                TestMotionInput(log);
                TestRandom();
                TestProfile(log);
                TestBenchmark();
                TestStallTrace();
                TestStockStackOverflow(log);
                Require(StartupDeadline.Run(2000, log, () => 42) == 42, "completed startup deadline");
            }
            using (var log = new ProbeLog("VrSmokeGl.log"))
            using (var game = new GameVr(new ProbeLog("VrPatches.log"), 0.5f, desktopTitle: false))
            {
                using (var herbs = new HerbSmoke(game))
                {
                    herbs.CaptureStock();
                    game.InstallPatches();
                    herbs.Verify();
                }
                TestSunInteraction(game);
                TestEnvironmentalInteractions(game);
                var methods = Harmony.GetAllPatchedMethods();
                Require(methods.Count(method => Harmony.GetPatchInfo(method).Owners.Contains("ProteusVR.InGameOpenVr")) == 47,
                    "all runtime patches installed against original game binaries");
                TestControlHooks(game);
                TestCanopyDraw(game);
                TestSunAngle();
                TestCelestialDraw(game);
                TestCloudDraw(game);
                AccessTools.Field(typeof(GameVr), "active").SetValue(null, game);
                TestGraphics(log);
                TestEngineVideoSetup(log, game);
                TestMenuTransitions(log);
                TestRecreatedContext(log);
            }
            Require(!Harmony.GetAllPatchedMethods().Any(method => Harmony.GetPatchInfo(method).Owners.Contains("ProteusVR.InGameOpenVr")),
                "clean unpatch");
            using (var game = new GameVr(new ProbeLog("VrDesktopTitlePatches.log"), 0.5f, profileEnabled: true,
                desktopTitle: true, reuseVegetation: true))
            {
                game.InstallPatches();
                TestVegetationReplay();
                Require(Harmony.GetPatchInfo(AccessTools.DeclaredMethod(typeof(Batcher), "Flush", Type.EmptyTypes))
                    .Prefixes.Any(patch => patch.PatchMethod.Name == "CountBatchFlush"), "opt-in batch measurement installed");
                foreach (string name in new[] { "onEnter", "Render" })
                {
                    var method = AccessTools.DeclaredMethod(typeof(GameState_Title), name);
                    var patches = Harmony.GetPatchInfo(method);
                    Require(patches == null || !patches.Owners.Contains("ProteusVR.InGameOpenVr"),
                        "the explicit desktop fallback installs no headset title hooks");
                }
            }
            TestTileBatchReplay();
            TestVegetationTileCatalog();
            TestPackedBatchReplay();
            new TitleLifecycleSmoke().Run(32, 32);
            new TitleLifecycleSmoke().Run(32, 32, TitleLifecycleSmoke.GenerationOutcome.QuitDuringLoad);
            new TitleLifecycleSmoke().Run(32, 32, TitleLifecycleSmoke.GenerationOutcome.FailedHandoff);
            Console.WriteLine("VR integration smoke tests passed.");
            return 0;
        }

        private static void TestMultisample()
        {
            using (var log = new ProbeLog("VrMultisampleGl.log"))
            using (new Desktop(true, log, gamePixelFormat: true))
            using (var plain = new GameGl(64, 64, log))
            using (var multisample = new GameGl(64, 64, log, 4))
            {
                Require(plain.Texture(0) != plain.Texture(1) && multisample.Texture(0) != multisample.Texture(1), "separate submitted eye textures");
                Require(RenderDiagonal(plain) == 0 && RenderDiagonal(multisample) > 20, "hardware coverage produces intermediate edge colors");
                Require(multisample.OwnsTargetsInCurrentContext(), "MSAA and resolve attachments remain valid");
            }
        }

        private static int RenderDiagonal(GameGl graphics)
        {
            int read, draw;
            Gl.glGetIntegerv(0x8CAA, out read);
            Gl.glGetIntegerv(0x8CA6, out draw);
            bool enabled = Gl.glIsEnabled(0x809D);
            var targets = (EyeTargets)AccessTools.Field(typeof(GameGl), "targets").GetValue(graphics);
            var identity = new float[16];
            RigidPose.Identity.WriteGlMatrix(identity);
            for (int eye = 0; eye < 2; eye++)
            {
                graphics.SaveState();
                try
                {
                    graphics.BeginEye(eye);
                    Gl.glDisable(0x0DE1);
                    Gl.glDisable(0x0BE2);
                    Gl.glDisable(0x0BC0);
                    Gl.glDisable(0x0B71);
                    Gl.glClearColor(eye, 0, 0, 1);
                    GameGl.ClearSky();
                    graphics.SetCamera(RigidPose.Identity, identity);
                    Gl.glColor4f(eye, 1, 0, 1);
                    Gl.glBegin(4);
                    Gl.glVertex3f(-1, -1, 0);
                    Gl.glVertex3f(1, -1, 0);
                    Gl.glVertex3f(1, 0.96f, 0);
                    Gl.glEnd();
                    graphics.EndEye(eye);
                    graphics.ResolveEye(eye);
                }
                finally { graphics.RestoreState(); }
            }
            int actualRead, actualDraw;
            Gl.glGetIntegerv(0x8CAA, out actualRead);
            Gl.glGetIntegerv(0x8CA6, out actualDraw);
            Require(read == actualRead && draw == actualDraw && enabled == Gl.glIsEnabled(0x809D), "resolve restores framebuffer bindings and multisample enable");
            try
            {
                Gl.glBindFramebuffer(0x8CA8, (int)targets.FramebufferName(1));
                ExpectRgb(0, 63, 255, 0, 0);
                Gl.glBindFramebuffer(0x8CA8, (int)targets.FramebufferName(0));
                ExpectRgb(0, 63, 0, 0, 0);
                var pixels = new byte[64 * 64 * 4];
                Gl.glReadPixels(0, 0, 64, 64, 0x1908, 0x1401, pixels);
                int edges = 0;
                for (int i = 1; i < pixels.Length; i += 4)
                    if (pixels[i] > 0 && pixels[i] < 255) edges++;
                return edges;
            }
            finally { Gl.glBindFramebuffer(0x8CA8, read); }
        }

        private static void TestProfile(ProbeLog log)
        {
            var profile = new VrProfile();
            Require(profile.Start() == 0, "profiling skips unsampled work");
            profile.Sampling = true;
            long start = profile.Start();
            Require(start > 0, "sampled profile starts a timer");
            profile.End(VrPhase.Submit, start);
            profile.Report(log);
        }

        private static void TestStallTrace()
        {
            int poseQueries = 0, historyQueries = 0;
            var compositor = (CVRCompositor)FormatterServices.GetUninitializedObject(typeof(CVRCompositor));
            AccessTools.Field(typeof(CVRCompositor), "FnTable").SetValue(compositor, new IVRCompositor
            {
                GetLastPosePredictionIDs = (ref uint render, ref uint game) =>
                {
                    render = (uint)(41 + poseQueries++);
                    game = render + 1;
                    return EVRCompositorError.None;
                },
                GetFrameTimings = (records, length) =>
                {
                    Require(length == (historyQueries < 2 ? 128 : 20) && records[0].m_nSize != 0,
                        "extended histories are bounded and declare their native size");
                    historyQueries++;
                    records[0].m_nFrameIndex = 77;
                    records[0].m_nReprojectionFlags = 0x14;
                    return 1;
                }
            });
            var session = (VrSession)FormatterServices.GetUninitializedObject(typeof(VrSession));
            AccessTools.Field(typeof(VrSession), "compositor").SetValue(session, compositor);
            const string file = "VrStallTraceSmoke.log";
            using (var log = new ProbeLog(file))
            {
                var trace = new VrStallTrace();
                long second = System.Diagnostics.Stopwatch.Frequency;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < 96; i++)
                {
                    bool focused = i != 30;
                    trace.Begin(now, focused, i >= 40);
                    trace.PoseStart();
                    trace.PoseEnd(now + second / 1000);
                    trace.View(10, 20, i < 40 ? 0 : -1);
                    trace.Workload(500, 1000);
                    bool slow = i == 12 || i == 64;
                    trace.Stage(VrPhase.WaitGetPoses, second / (slow ? 125 : 1000));
                    trace.Stage(VrPhase.LeftOriginalDraw, second / 250);
                    if (i == 42 || i == 50)
                        trace.ObservePrediction(new Compositor_FrameTiming { m_nReprojectionFlags = i == 42 ? 4u : 0x14u });
                    now += second / (slow ? 64 : 125);
                    trace.End(session, focused, now - second / 2000);
                }
                Require(new System.IO.FileInfo(file).Length == 0, "session trace never logs during a frame");
                Require(poseQueries == 12 && historyQueries == 3, "native histories are queried only around retained stalls and one prediction entry");
                trace.Report(log);
            }
            string report = System.IO.File.ReadAllText(file);
            Require(report.Contains("saved outside benchmark=1 inside=1") &&
                report.Contains("kind=observed prediction entry") &&
                report.Contains("target pose IDs render/game=41/42") &&
                report.Contains("index=77") && report.Contains("flags=0x14"),
                "session trace reports both gameplay windows and keeps native indices separate");
        }

        private static void TestBenchmark()
        {
            const string file = "VrBenchmarkSmoke.log";
            using (var log = new ProbeLog(file))
            using (var benchmark = new VrBenchmark(log))
            {
                long second = System.Diagnostics.Stopwatch.Frequency;
                Require(benchmark.Arm(null), "benchmark is ready to arm");
                Require(new System.IO.FileInfo(file).Length == 0, "arming writes no report on the render thread");
                benchmark.BeginTick(second, null);
                Require(benchmark.Detailed, "first capture tick samples renderer passes");
                benchmark.AddStage(VrPhase.LeftOriginalDraw, second / 4);
                benchmark.AddStage(VrPhase.WaitGetPoses, second / 2);
                benchmark.AddDrawPass(0, VrDrawPass.Terrain, second / 8);
                benchmark.CountFlush(0);
                benchmark.MarkView(359f, -179f, -0.8f);
                benchmark.MarkWorkload(100, 200);
                benchmark.MarkSubmitted(second + second * 3 / 4);
                benchmark.EndTick(null);
                benchmark.BeginTick(2 * second, null);
                Require(!benchmark.Detailed, "renderer pass samples are decimated");
                benchmark.AddStage(VrPhase.RightOriginalDraw, second / 2);
                benchmark.MarkRotation(0.016f);
                benchmark.MarkPadSample(2 * second + second / 100);
                benchmark.MarkPoseReady(2 * second + second / 50);
                benchmark.MarkView(1f, -177f, -0.8f, -179f, true);
                benchmark.MarkSubmitted(2 * second + second / 2);
                benchmark.EndTick(null);
                lock (AccessTools.Field(typeof(ProbeLog), "fileLock").GetValue(log))
                {
                    benchmark.BeginTick(21 * second, null);
                    Require(!benchmark.Active, "capture stops after 20 seconds of complete tick intervals");
                    Require(new System.IO.FileInfo(file).Length == 0, "finishing a window does not write on the render thread");
                    Require(!benchmark.Arm(null), "the worker owns the frozen capture until reporting finishes");
                }
                Require(SpinWait.SpinUntil(() => benchmark.Arm(null), 2000), "reporting releases the buffer for another capture");
                benchmark.Abort("fixture focus loss");
                Require(!benchmark.Active, "aborted capture stops recording");

                var compositor = (CVRCompositor)FormatterServices.GetUninitializedObject(typeof(CVRCompositor));
                uint submits = 40;
                AccessTools.Field(typeof(CVRCompositor), "FnTable").SetValue(compositor, new IVRCompositor {
                    GetCumulativeStats = (ref Compositor_CumulativeStats stats, uint size) =>
                    {
                        stats.m_nPid = 100;
                        stats.m_nNumFrameSubmits = submits;
                    },
                    GetFrameTiming = (ref Compositor_FrameTiming sample, uint framesAgo) =>
                    {
                        Require(framesAgo == 2 && sample.m_nSize != 0, "compositor query uses a delayed record and size");
                        sample.m_nFrameIndex = 100;
                        sample.m_flPreSubmitGpuMs = 1.5f;
                        sample.m_flTotalRenderGpuMs = 3f;
                        sample.m_nNumFramePresents = 2;
                        sample.m_nReprojectionFlags = 0x115;
                        sample.m_flClientFrameIntervalMs = 9;
                        sample.m_flNewPosesReadyMs = 1;
                        sample.m_flCompositorRenderStartMs = 6;
                        sample.m_flNewFrameReadyMs = 8;
                        return true;
                    },
                    GetFrameTimings = (Compositor_FrameTiming[] history, uint requested) =>
                    {
                        Require(requested == 10 && history[0].m_nSize != 0, "compositor history uses bounded records and size");
                        history[0].m_nFrameIndex = 97;
                        history[1].m_nFrameIndex = 98;
                        return 2;
                    }
                });
                var session = (VrSession)FormatterServices.GetUninitializedObject(typeof(VrSession));
                AccessTools.Field(typeof(VrSession), "compositor").SetValue(session, compositor);
                Require(SpinWait.SpinUntil(() => benchmark.Arm(session), 2000), "aborted captures also release the buffer");
                for (int i = 1; i <= 34; i++)
                {
                    benchmark.BeginTick(i * second / 2, session);
                    if (i == 18)
                    {
                        benchmark.MarkView(1, 1, 0);
                        benchmark.AddStage(VrPhase.WaitGetPoses, second / 100);
                    }
                    benchmark.EndTick(session);
                }
                submits += 34;
                benchmark.BeginTick(42 * second / 2, session);
            }
            string report = System.IO.File.ReadAllText(file);
            Require(report.Contains("status=complete | seconds=20.000 | pairs=2 | pairsHz=0.100 | p50Ms=1000.000 | p95Ms=19000.000") &&
                report.Contains("bothDrawsP95Ms=500.000") && report.Contains("Other | mean=9375.000 ms | in worst interval=18500.000 ms") &&
                report.Contains("Terrain | sampled ticks=1 | inclusive mean=125.000 ms") &&
                report.Contains("submit spacing p50=750.000 p95=750.000 p99=750.000 max=750.000 ms | tick through submit p95=750.000 ms") &&
                report.Contains("Benchmark aborted | id=2") &&
                report.Contains("id=3 | pid=100 | submits=34") &&
                report.Contains("id=3 | n=1 | pre-submit GPU mean=1.500") &&
                report.Contains("total render GPU interval mean=3.000 ms | repeated=1 mispresented=0 CPU reason=1 GPU reason=0") &&
                report.Contains("extra prediction=1 | throttled=1") &&
                report.Contains("poses ready to second submit mean=7.000 ms | second submit to compositor render start mean=-2.000 ms") &&
                report.Contains("body=1.0 view=-177.0 yaw delta=2.000 deg") &&
                report.Contains("rotation dt=16.000 ms calls=1 | body=1.00 stock camera=-179.00 view=-177.00") &&
                report.Contains("from tick start: pad sample=10.000 pose ready=20.000 app submit complete=500.000 ms") &&
                report.Contains("view bin center=-180 deg | yaw sign=+1 | n=1") &&
                report.Contains("submit spacing >=12.5 ms=1") && report.Contains("current yaw pairs=1") &&
                report.Contains("id=3 | queried on tick=17 | runtime index=100") &&
                report.Contains("event tick=17 queried on tick=20 | records=2") &&
                report.Contains("event tick=17 | runtime index=98"),
                "benchmark interval accounting, cancellation and compositor sampling");
        }

        private static void TestVegetationReplay()
        {
            var owner = (WorldObject)FormatterServices.GetUninitializedObject(TreeCanopyFacing.TreeType);
            var destination = (Blitter)FormatterServices.GetUninitializedObject(typeof(Blitter));
            var palette = new ColorF(0.2f, 0.5f, 0.8f, 0.6f);
            Vector3f[] vertices = { Vector3f.UnitX, Vector3f.UnitY, Vector3f.UnitZ, new Vector3f(1f, 2f, 3f) };
            Vector2f[] uv = { new Vector2f(0, 0), new Vector2f(2, 0), new Vector2f(2, 3), new Vector2f(0, 3) };
            ColorF[] tint = { palette, palette, palette, palette };
            const long texture = 0x7FE23F8B3451C650;
            Batcher batcher = Batcher.Instance;
            var solid = (Dictionary<long, Blitter>)AccessTools.Field(typeof(Batcher), "mBlitters").GetValue(batcher);
            var alpha = (Dictionary<long, Blitter>)AccessTools.Field(typeof(Batcher), "mAlphaBlitters").GetValue(batcher);
            var cache = new VegetationReplay();
            var hook = new Harmony("ProteusVR.TestVegetationReplay");
            hook.Patch(AccessTools.DeclaredMethod(typeof(Blitter), "Draw",
                new[] { typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) }),
                prefix: new HarmonyMethod(typeof(VrSmoke), "ObserveReplayedQuad"));
            solid.Add(texture, (Blitter)FormatterServices.GetUninitializedObject(typeof(Blitter)));
            alpha.Add(texture, destination);
            billboardQuads.Clear();
            try
            {
                float cutoff = 9f;
                bool capture;
                cache.BeginEye(0);
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && capture, "vegetation uses the original left draw");
                batcher.Draw(texture, vertices, uv, tint);
                cache.EndDraw(3f);
                vertices[3] = Vector3f.UnitY;
                uv[0] = new Vector2f(8, 9);
                tint[0] = ColorF.White;
                cache.BeginEye(1);
                Require(!cache.BeginDraw(owner, ref cutoff, out capture) && !capture && cutoff == 3f,
                    "matching canopy replays its vertices and trunk cutoff");
                Require(billboardQuads.Count == 2 && billboardQuads[0].Item1.SequenceEqual(billboardQuads[1].Item1) &&
                    billboardQuads[0].Item2.SequenceEqual(billboardQuads[1].Item2) &&
                    billboardQuads[0].Item3.SequenceEqual(billboardQuads[1].Item3) &&
                    observedBlitter == destination, "replay owns its scratch data and keeps the original alpha destination");
                cache.EndPair();

                cache.BeginEye(0);
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && capture, "new pair captures after clearing");
                cache.EndDraw(4f);
                owner.Position = Vector3f.UnitX;
                cache.BeginEye(1);
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && !capture && cutoff == 3f &&
                    billboardQuads.Count == 2, "changed input falls back without replaying or rewriting the cutoff");
                cache.EndPair();

                cache.BeginEye(0);
                for (int i = 0; i < VegetationReplay.MaxDraws; i++)
                {
                    Require(cache.BeginDraw(owner, ref cutoff, out capture) && capture, "capture within draw capacity");
                    cache.EndDraw(cutoff);
                }
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && !capture, "bounded cache falls back at capacity");
                cache.BeginEye(1);
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && !capture, "overflow pair retains the stock right draw");
                cache.EndPair();

                cache.BeginEye(0);
                Require(cache.BeginDraw(owner, ref cutoff, out capture) && capture, "capture following fallback");
                cache.EndPair();
                Require(VegetationReplay.Current == null, "ending an interrupted pair drops its active replay scope");
            }
            finally
            {
                cache.EndPair();
                solid.Remove(texture);
                alpha.Remove(texture);
                hook.UnpatchAll(hook.Id);
                billboardQuads.Clear();
                observedBlitter = null;
            }
        }

        private static Blitter observedBlitter;

        private static bool ObserveReplayedQuad(Blitter __instance, Vector3f[] __0, Vector2f[] __1, ColorF[] __2)
        {
            observedBlitter = __instance;
            return RecordBillboardQuad(__0, __1, __2);
        }

        private sealed class OrderedTileObject : WorldObject
        {
            private OrderedTileObject() : base("fixture", default(Vector3f), null) { }
            internal int Index;
            internal List<int> Trace;
            public override void Draw() { Trace.Add(Index); }
        }

        private static void TestTileVisibility()
        {
            var mask = new bool[96, 96];
            var view = new TileVisibility();
            var head = new Vector3(47.5f, 49.5f, 2.5f);
            var left = new float[16];
            var right = new float[16];
            left[0] = right[0] = 0.72f;
            left[5] = right[5] = 0.75f;
            left[8] = -0.32f;
            right[8] = 0.32f;
            foreach (Vector3 forward in new[] { Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitX,
                Vector3.UnitY, Vector3.Normalize(Vector3.UnitX + Vector3.UnitY) })
            {
                Vector3 side = Vector3.Cross(forward, Vector3.UnitZ);
                var a = new RigidPose(side, Vector3.UnitZ, -forward, head - side * 0.006f);
                var b = new RigidPose(side, Vector3.UnitZ, -forward, head + side * 0.006f);
                view.Prepare(mask, head, forward, 40, a, left, b, right);
                int count = 0;
                for (int x = 0; x < 96; x++)
                for (int y = 0; y < 96; y++)
                {
                    Vector3 delta = new Vector3(x, y, head.Z) - head + 3f * forward;
                    bool expected = Math.Abs(delta.X) <= 40 && Math.Abs(delta.Y) <= 40 && Vector3.Dot(delta, forward) >= 0;
                    if (expected) count++;
                    Require(expected == view.Contains(x, y) && !mask[x, y], "tracked half-plane leaves update mask intact");
                }
                Require(count == view.Count, "render workload counts selected tiles");
            }

            // A tilted right eye can see behind the horizontal cutoff. Either
            // eye must expand the common selection, regardless of draw order.
            var level = new RigidPose(-Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, head);
            var up = new RigidPose(-Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitZ, head);
            view.Prepare(mask, head, Vector3.UnitX, 40, level, left, up, right);
            Require(view.Contains(42, 49), "right eye expands tile selection");
            view.Prepare(mask, head, Vector3.UnitX, 40, up, left, level, right);
            Require(view.Contains(42, 49), "left eye expands tile selection");
            view.Prepare(mask, head, Vector3.UnitX, 40, level, left, level, right);
            Require(!view.Contains(42, 49), "level view immediately restores directional rejection");
            view.Clear();
            Require(view.SimulationMask == null, "pair releases simulation mask");
        }

        private static void TestTileBatchReplay()
        {
            using (var game = new GameVr(new ProbeLog("VrTileBatchReplay.log"), 0.5f, reuseTileBatches: true))
            {
                game.InstallPatches();
                var replay = (TileBatchReplay)AccessTools.Field(typeof(GameVr), "tileBatches").GetValue(game);
                var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
                var otherWorld = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
                var manager = (RealtimeObjectManager)FormatterServices.GetUninitializedObject(typeof(RealtimeObjectManager));
                var trace = new List<int>();
                var tiles = new MapTile[3, 1];
                var otherTiles = new MapTile[3, 1];
                var minor = AccessTools.Field(typeof(MapTile), "mMinorObjectInstantances");
                for (int i = 0; i < 3; i++)
                {
                    var items = new List<WorldObject>();
                    var differentItems = new List<WorldObject>();
                    if (i != 1)
                    {
                        var item = (OrderedTileObject)FormatterServices.GetUninitializedObject(typeof(OrderedTileObject));
                        item.Index = i;
                        item.Trace = trace;
                        items.Add(item);
                        var different = (OrderedTileObject)FormatterServices.GetUninitializedObject(typeof(OrderedTileObject));
                        different.Index = i + 3;
                        different.Trace = trace;
                        differentItems.Add(different);
                    }
                    tiles[i, 0] = (MapTile)FormatterServices.GetUninitializedObject(typeof(MapTile));
                    otherTiles[i, 0] = (MapTile)FormatterServices.GetUninitializedObject(typeof(MapTile));
                    minor.SetValue(tiles[i, 0], items);
                    minor.SetValue(otherTiles[i, 0], differentItems);
                }
                var grid = AccessTools.Field(typeof(GameWorld), "mGameWorldGrid");
                grid.SetValue(world, tiles);
                grid.SetValue(otherWorld, otherTiles);
                AccessTools.Field(typeof(RealtimeObjectManager), "mLimitedAreaUpdate").SetValue(manager, true);
                AccessTools.Field(typeof(RealtimeObjectManager), "mActiveArea").SetValue(manager, new[,] { { true }, { true }, { true } });
                var critters = AccessTools.Field(typeof(RealtimeObjectManager), "mCritterGroupList");
                critters.SetValue(manager, Activator.CreateInstance(critters.FieldType));
                var render = AccessTools.Method(typeof(RealtimeObjectManager), "Render");
                var mask = VegetationTileCatalog.ActiveMask(manager);
                var view = (TileVisibility)AccessTools.Field(typeof(GameVr), "visibleTiles").GetValue(game);
                var head = new Vector3(4, 0, 0);
                var pose = new RigidPose(-Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, head);
                var projection = new float[16];
                projection[0] = projection[5] = 1f;
                view.Prepare(mask, head, Vector3.UnitX, 40, pose, projection, pose, projection);
                AccessTools.Field(typeof(GameVr), "active").SetValue(null, game);
                AccessTools.Field(typeof(GameVr), "eye").SetValue(game, 0);
                render.Invoke(manager, new object[] { world });
                Require(trace.SequenceEqual(new[] { 2 }) && mask[0, 0], "original draw loop respects tracked visibility");
                AccessTools.Field(typeof(GameVr), "eye").SetValue(game, -1);
                view.Clear();
                trace.Clear();
                try
                {
                    replay.BeginEye(0);
                    render.Invoke(manager, new object[] { world });
                    replay.BeginEye(1);
                    render.Invoke(manager, new object[] { world });
                    replay.EndPair();
                    Require(trace.SequenceEqual(new[] { 0, 2, 0, 2 }), "tile replay keeps original mixed-tile side effects and order");

                    trace.Clear();
                    replay.BeginEye(0);
                    render.Invoke(manager, new object[] { world });
                    replay.BeginEye(1);
                    render.Invoke(manager, new object[] { otherWorld });
                    replay.EndPair();
                    Require(trace.SequenceEqual(new[] { 0, 2, 3, 5 }), "tile replay falls back for a different world");
                }
                finally { replay.EndPair(); }
            }
            var report = System.IO.File.ReadAllText("VrTileBatchReplay.log");
            Require(report.Contains("replayed passes=1 | fallback passes=1 | reused tiles=1 | stock tiles=2"),
                "tile replay bypasses only the eligible tile and resets between pairs");
        }

        private static List<float> packedFlushes;

        private static void TestVegetationTileCatalog()
        {
            var catalog = new VegetationTileCatalog();
            var replay = new TileBatchReplay(usePacked: true, fastBillboards: true);
            var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
            var manager = (RealtimeObjectManager)FormatterServices.GetUninitializedObject(typeof(RealtimeObjectManager));
            var tiles = new MapTile[3, 1];
            var active = new[,] { { true }, { true }, { true } };
            AccessTools.Field(typeof(GameWorld), "mObjectManager").SetValue(world, manager);
            AccessTools.Field(typeof(GameWorld), "mGameWorldGrid").SetValue(world, tiles);
            AccessTools.Field(typeof(RealtimeObjectManager), "mActiveArea").SetValue(manager, active);
            var stockActiveCount = AccessTools.Field(typeof(RealtimeObjectManager), "mActiveAreaCount");
            stockActiveCount.SetValue(manager, 3);
            var trace = new List<int>();
            var lists = new List<WorldObject>[3];
            var minor = AccessTools.Field(typeof(MapTile), "mMinorObjectInstantances");
            for (int i = 0; i < lists.Length; i++)
            {
                var item = (OrderedTileObject)FormatterServices.GetUninitializedObject(typeof(OrderedTileObject));
                item.Index = i;
                item.Trace = trace;
                lists[i] = i == 1 ? new List<WorldObject>() : new List<WorldObject> { item };
                tiles[i, 0] = (MapTile)FormatterServices.GetUninitializedObject(typeof(MapTile));
                minor.SetValue(tiles[i, 0], lists[i]);
            }

            int activeCount;
            catalog.Prepare(world);
            Require(catalog.TryDraw(manager, world, replay, out activeCount) && activeCount == 3 &&
                trace.SequenceEqual(new[] { 0, 2 }), "catalog skips empty tiles in stock order and preserves workload count");
            replay.EndPair();

            active[0, 0] = false;
            stockActiveCount.SetValue(manager, 2);
            trace.Clear();
            catalog.Prepare(world);
            Require(catalog.TryDraw(manager, world, replay, out activeCount) && catalog.Builds == 1 && activeCount == 2 &&
                trace.SequenceEqual(new[] { 2 }), "catalog reads current mask without rebuilding");
            replay.EndPair();

            var added = (OrderedTileObject)FormatterServices.GetUninitializedObject(typeof(OrderedTileObject));
            added.Index = 1;
            added.Trace = trace;
            lists[1].Add(added);
            VegetationTileCatalog.Invalidate();
            trace.Clear();
            Require(!catalog.TryDraw(manager, world, replay, out activeCount) && trace.Count == 0,
                "catalog defers to the stock path after a tile population change");
            catalog.Prepare(world);
            Require(catalog.TryDraw(manager, world, replay, out activeCount) && catalog.Builds == 2 &&
                trace.SequenceEqual(new[] { 1, 2 }), "catalog rebuild includes newly populated tiles");
            replay.EndPair();
            catalog.Reset();
            Require(!catalog.TryDraw(manager, world, replay, out activeCount), "catalog releases the previous island");
        }

        private static void TestPackedBatchReplay()
        {
            var blitter = (Blitter)FormatterServices.GetUninitializedObject(typeof(Blitter));
            var counter = AccessTools.Field(typeof(Blitter), "mVertexCounter");
            var parms = AccessTools.Field(typeof(Blitter), "mParms");
            object parameters = Activator.CreateInstance(parms.FieldType);
            AccessTools.Field(parms.FieldType, "SupportOpenGL").SetValue(parameters, true);
            parms.SetValue(blitter, parameters);
            AccessTools.Field(typeof(Blitter), "mGotTexture").SetValue(blitter, true);
            AccessTools.Field(typeof(Blitter), "mMaxNumQuads").SetValue(blitter, 12);
            var sprite = (GLSprite)FormatterServices.GetUninitializedObject(typeof(GLSprite));
            var textureId = AccessTools.Field(typeof(GLSurface), "textureId");
            textureId.SetValue(sprite, 17);
            AccessTools.Field(typeof(Blitter), "mGLSprite").SetValue(blitter, sprite);
            foreach (string name in new[] { "mVerts", "mTexCoords", "mColours" })
            {
                FieldInfo field = AccessTools.Field(typeof(Blitter), name);
                field.SetValue(blitter, Array.CreateInstance(field.FieldType.GetElementType(), 12));
            }
            var positions = (Array)AccessTools.Field(typeof(Blitter), "mVerts").GetValue(blitter);
            var x = AccessTools.Field(positions.GetType().GetElementType(), "x");
            Action<int, float> setQuad = (start, value) =>
            {
                for (int i = start; i < start + 4; i++)
                {
                    object vertex = positions.GetValue(i);
                    x.SetValue(vertex, value);
                    positions.SetValue(vertex, i);
                }
                counter.SetValue(blitter, start + 4);
            };
            var replay = new PackedTileBatches(4);
            var flushHook = new Harmony("ProteusVR.TestPackedFlush");
            flushHook.Patch(AccessTools.Method(typeof(Blitter), "Flush"),
                prefix: new HarmonyMethod(typeof(VrSmoke), "ObservePackedFlush"));
            packedFlushes = new List<float>();
            try
            {
                replay.BeforeAppend(blitter);
                setQuad(0, 1f);
                setQuad(4, 2f);
                replay.BeforeFlush(blitter);
                counter.SetValue(blitter, 0);
                setQuad(0, 3f);
                replay.Seal();
                Require(replay.RunCount == 2 && replay.QuadCount == 3 && replay.CanReplay(),
                    "packs both sides of the stock capacity flush");

                setQuad(0, 10f);
                replay.Replay(0, replay.RunCount);
                blitter.Flush();
                Require(packedFlushes.SequenceEqual(new[] { 10f, 1f, 2f, 3f }),
                    "packed replay splits at the right-eye capacity and preserves quad order");
                textureId.SetValue(sprite, 18);
                Require(!replay.CanReplay(), "packed replay rejects a changed texture before emitting output");
                replay.Clear();
                Require(replay.RunCount == 0 && replay.QuadCount == 0, "packed capture clears between pairs");
            }
            finally
            {
                packedFlushes = null;
                flushHook.UnpatchAll(flushHook.Id);
            }
        }

        private static bool ObservePackedFlush(Blitter __instance)
        {
            var counter = AccessTools.Field(typeof(Blitter), "mVertexCounter");
            int count = (int)counter.GetValue(__instance);
            var positions = (Array)AccessTools.Field(typeof(Blitter), "mVerts").GetValue(__instance);
            var x = AccessTools.Field(positions.GetType().GetElementType(), "x");
            for (int i = 0; i < count; i += 4)
                packedFlushes.Add((float)x.GetValue(positions.GetValue(i)));
            counter.SetValue(__instance, 0);
            return false;
        }

        private static void TestArguments()
        {
            MethodInfo parse = Assembly.LoadFrom("ProteusVR.exe").GetType("Bootstrap")
                .GetMethod("GetGameArguments", BindingFlags.NonPublic | BindingFlags.Static);
            object[] arguments = { new[] { "--vr", "--vr-scale=0.75", "--vr-profile", "--vr-desktop-title", "--no-render-hook", "--mute", "--example" },
                null, null, null, null, null, null };
            var forwarded = (string[])parse.Invoke(null, arguments);
            Require(forwarded.SequenceEqual(new[] { "--example", "-window" }) &&
                !(bool)arguments[1] && (bool)arguments[2] && (float)arguments[3] == 0.75f &&
                (bool)arguments[4] && (bool)arguments[5] && (bool)arguments[6], "VR and mute option consumption");
            arguments[0] = new[] { "--vr" };
            parse.Invoke(null, arguments);
            Require((bool)arguments[2] && !(bool)arguments[5] && !(bool)arguments[6], "VR title and normal audio are defaults with --vr");
            arguments[0] = new[] { "--vr", "--vr-scale=1.15" };
            forwarded = (string[])parse.Invoke(null, arguments);
            Require((float)arguments[3] == 1.15f && forwarded.SequenceEqual(new[] { "-window" }), "validated supersampling limit");
            arguments[0] = new[] { "--vr", "--vr-title" };
            forwarded = (string[])parse.Invoke(null, arguments);
            Require(!(bool)arguments[5] && forwarded.SequenceEqual(new[] { "-window" }), "the explicit VR title switch still works");
            arguments[0] = new[] { "--vr-title", "--vr-desktop-title", "--vr" };
            parse.Invoke(null, arguments);
            Require((bool)arguments[5], "the last title switch wins regardless of --vr position");
            arguments[0] = new[] { "--vr", "--vr-desktop-title", "--vr-title" };
            parse.Invoke(null, arguments);
            Require(!(bool)arguments[5], "a later --vr-title overrides the desktop fallback");
            arguments[0] = new string[0];
            forwarded = (string[])parse.Invoke(null, arguments);
            Require(!(bool)arguments[2] && !(bool)arguments[6] && forwarded.SequenceEqual(new[] { "-window" }), "a no-argument launch stays flat with normal audio");
            foreach (string titleOption in new[] { "--vr-title", "--vr-desktop-title" })
            {
                arguments[0] = new[] { titleOption };
                try { parse.Invoke(null, arguments); }
                catch (TargetInvocationException error)
                {
                    Require(error.InnerException is ArgumentException, "title switches require --vr");
                    continue;
                }
                throw new InvalidOperationException("A title switch was accepted without --vr.");
            }
        }

        private static void TestCanopyTuning()
        {
            Require(GameVr.ParseCanopyPitchStrength(null) == 0.20f, "default canopy pitch strength");
            Require(GameVr.ParseCanopyVirtualCenterStrength(null) == 0f &&
                GameVr.ParseCanopyVirtualCenterStrength("0") == 0f &&
                GameVr.ParseCanopyVirtualCenterStrength("0.75") == 0.75f &&
                GameVr.ParseCanopyVirtualCenterStrength("1") == 1f, "virtual-center tuning endpoints and default");
            Require(GameVr.ParseCanopyPitchStrength("0") == 0f && GameVr.ParseCanopyPitchStrength("1.00") == 1f &&
                GameVr.ParseCanopyPitchStrength("0.20") == 0.20f && GameVr.ParseCanopyPitchStrength("0.50") == 0.50f &&
                GameVr.ParseCanopyPitchStrength("0.75") == 0.75f, "invariant decimal canopy tuning values");
            foreach (string value in new[] { "", "0,35", "-0.1", "1.01", "NaN", "Infinity" })
            {
                bool rejected = false, rejectedCenter = false;
                try { GameVr.ParseCanopyPitchStrength(value); }
                catch (ArgumentException) { rejected = true; }
                try { GameVr.ParseCanopyVirtualCenterStrength(value); }
                catch (ArgumentException) { rejectedCenter = true; }
                Require(rejected, "reject invalid canopy pitch strength '" + value + "'");
                Require(rejectedCenter, "reject invalid canopy virtual-center strength '" + value + "'");
            }
            var anchor = new Vector3f(3f, 2f, 1f);
            var trunk = new Vector3f(2f, 2f, 0f);
            Require(TreeCanopyFacing.VirtualCenter(anchor, trunk, 1f, 0f) == new Vector2(3f, 2f) &&
                TreeCanopyFacing.VirtualCenter(anchor, trunk, 0f, 1f) == new Vector2(3f, 2f),
                "zero strength or no stock collision radius uses the original anchor");
            Close(new Vector3(TreeCanopyFacing.VirtualCenter(anchor, trunk, 1f, 0.75f), 0f),
                new Vector3(2.5f, 2f, 0f), "virtual center is contracted toward the trunk");
        }

        private static GamePadState Pad(Buttons buttons, float x = 0, float y = 0)
        {
            return new GamePadState(new GamePadThumbSticks(new Vector2f(x, 0), new Vector2f(0, y)),
                default(GamePadTriggers), new GamePadButtons(buttons), default(GamePadDPad));
        }

        private static void TestGamepadControls()
        {
            var controls = new VrControls();
            var neutral = Pad(0);
            var both = Pad(Buttons.LeftStick | Buttons.RightStick);
            Require(both.IsConnected, "stock pad fixture is connected");
            controls.FilterPad(Pad(Buttons.LeftStick), true);
            Require(!controls.ObserveRecenter(true, 0), "one stick click never recentres");
            controls.FilterPad(both, true);
            Require(!controls.ObserveRecenter(true, 1) && !controls.ObserveRecenter(true, 1.64) &&
                controls.ObserveRecenter(true, 1.66) && !controls.ObserveRecenter(true, 3), "hold and debounce");
            controls.FilterPad(Pad(Buttons.RightStick), true);
            controls.ObserveRecenter(true, 4);
            controls.FilterPad(both, true);
            Require(!controls.ObserveRecenter(true, 5) && !controls.ObserveRecenter(true, 6), "both clicks must release");
            controls.FilterPad(neutral, true);
            controls.ObserveRecenter(true, 7);
            controls.FilterPad(both, true);
            controls.ObserveRecenter(true, 8);
            Require(!controls.ObserveRecenter(false, 9) && !controls.ObserveRecenter(true, 10),
                "menu or tracking loss cancels a held chord");
            Require(!controls.FilterPad(both, false).IsConnected &&
                !controls.FilterPad(Pad(Buttons.Start), true).IsConnected &&
                !controls.FilterPad(Pad(0, x: 0.5f), true).IsConnected, "focus resume waits for neutral input");
            Require(controls.FilterPad(neutral, true).IsConnected &&
                controls.FilterPad(Pad(Buttons.A), true).IsButtonDown(Buttons.A), "fresh original actions after focus resumes");
            controls.ObserveRecenter(true, 11);
            controls.FilterPad(both, true);
            Require(!controls.ObserveRecenter(true, 12) && controls.ObserveRecenter(true, 12.7), "fresh chord after release");
        }

        private static void TestControlHooks(GameVr session)
        {
            var activeField = AccessTools.Field(typeof(GameVr), "active");
            MethodInfo crosshair = AccessTools.Method(typeof(GameVr), "CrosshairPrefix");
            Require((bool)crosshair.Invoke(null, null), "flat crosshair still uses the original game draw");
            try
            {
                activeField.SetValue(null, session);
                FieldInfo eye = AccessTools.Field(typeof(GameVr), "eye");
                eye.SetValue(session, 0);
                Require(!(bool)crosshair.Invoke(null, null), "desktop marker is suppressed in the VR eye");
                eye.SetValue(session, -1);
                var rotate = PatchProcessor.GetCurrentInstructions(AccessTools.Method(typeof(PlayerObject), "DoMouseRotation"));
                Require(rotate.Any(i => i.Calls(AccessTools.PropertyGetter(typeof(Game), "RightStickX"))) &&
                    rotate.Any(i => i.Calls(AccessTools.PropertyGetter(typeof(Game), "RightStickY"))) &&
                    rotate.Any(i => i.operand as FieldInfo == AccessTools.Field(typeof(PlayerObject), "joyPadRotationSmoothing")),
                    "original smooth yaw and simulation pitch inputs are intact");
                var walk = PatchProcessor.GetCurrentInstructions(AccessTools.Method(typeof(PlayerObject), "GetPlayerInputMove"));
                Require(walk.Any(i => i.Calls(AccessTools.PropertyGetter(typeof(PlayerObject), "CamDirFlat"))),
                    "movement keeps its original horizontal reference");
                TestTowerDirectionCheck();
                var rotationAllowed = AccessTools.Method(typeof(GameVr), "CanSteer");
                var ui = (GameUi)FormatterServices.GetUninitializedObject(typeof(GameUi));
                var state = (GameState_RtGame)FormatterServices.GetUninitializedObject(typeof(GameState_RtGame));
                AccessTools.Field(typeof(GameState_RtGame), "mUI").SetValue(state, ui);
                var input = AccessTools.Field(typeof(GameVr), "inputAllowed");
                var update = AccessTools.Method(typeof(GameVr), "UpdatePrefix");
                var uiState = AccessTools.Field(typeof(GameUi), "mState");
                input.SetValue(session, true);
                for (int i = 0; i <= 3; i++)
                {
                    uiState.SetValue(ui, Enum.ToObject(uiState.FieldType, i));
                    update.Invoke(null, new object[] { state, null });
                    Require((bool)rotationAllowed.Invoke(null, null) == (i == 0), "all menu transitions suspend gameplay steering");
                }
                uiState.SetValue(ui, Enum.ToObject(uiState.FieldType, 0));
                input.SetValue(session, false);
                update.Invoke(null, new object[] { state, null });
                Require(!(bool)rotationAllowed.Invoke(null, null), "focus loss suspends gameplay steering");
                input.SetValue(session, true);
                update.Invoke(null, new object[] { state, null });
                var rotatePrefix = AccessTools.Method(typeof(GameVr), "RotationPrefix");
                var pendingTurn = new object[] { null, 1f / 120f, new Vector2f(0.6f, 0) };
                Require((bool)rotatePrefix.Invoke(null, pendingTurn) && ((Vector2f)pendingTurn[2]).LengthSquared == 0,
                    "first resumed rotation discards old smoothing");
                pendingTurn[2] = new Vector2f(0.6f, 0);
                Require((bool)rotatePrefix.Invoke(null, pendingTurn) && ((Vector2f)pendingTurn[2]).X == 0.6f,
                    "ordinary rotation keeps its smoothing");
            }
            finally
            {
                activeField.SetValue(null, null);
            }
        }

        private static void TestTowerDirectionCheck()
        {
            var player = (PlayerObject)FormatterServices.GetUninitializedObject(typeof(PlayerObject));
            // The geometric overload accepts WorldObject. A stand-in avoids Broch's texture-loading initializer.
            var tower = (WorldObject)FormatterServices.GetUninitializedObject(typeof(PlayerObject));
            player.Position = Vector3f.Zero;
            tower.Position = new Vector3f(0.5f, 0, 0);
            var ahead = AccessTools.Field(typeof(PlayerObject), "mAheadVec");
            var tilt = AccessTools.PropertySetter(typeof(WorldObject), "HeadTiltAngle");
            var check = AccessTools.Method(typeof(PlayerObject), "CheckTowerTeleport", new[] { typeof(WorldObject) });
            var args = new object[] { tower };
            ahead.SetValue(player, new Vector3f(0.9f, 0.43589f, 0));
            Require((bool)check.Invoke(player, args), "stock tower check accepts a broad facing cone");
            ahead.SetValue(player, new Vector3f(0, 1, 0));
            Require(!(bool)check.Invoke(player, args), "stock tower check rejects facing away");
            ahead.SetValue(player, new Vector3f(1, 0, 0));
            tilt.Invoke(player, new object[] { 0.3f });
            Require(!(bool)check.Invoke(player, args), "stock tower check reads simulation pitch");
            tilt.Invoke(player, new object[] { 0f });
            tower.Position = new Vector3f(0.8f, 0, 0);
            Require(!(bool)check.Invoke(player, args), "stock tower check requires proximity");
        }

        private static bool TestCanopyDraw(GameVr game)
        {
            var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
            var player = (PlayerObject)FormatterServices.GetUninitializedObject(typeof(PlayerObject));
            var renderer = (TerrainRenderer)FormatterServices.GetUninitializedObject(typeof(TerrainRenderer));
            var startPosition = new Vector3(4.5f, 2.4f, 0f);
            var camera = new Camera { Position = ToGameVector(startPosition) };
            var objects = (RealtimeObjectManager)FormatterServices.GetUninitializedObject(typeof(RealtimeObjectManager));
            AccessTools.Field(typeof(GameWorld), "mTxRenderer").SetValue(world, renderer);
            AccessTools.Field(typeof(GameWorld), "mObjectManager").SetValue(world, objects);
            AccessTools.Field(typeof(GameWorld), "mPlayer").SetValue(world, player);
            AccessTools.Field(typeof(TerrainRenderer), "mCamera").SetValue(renderer, camera);
            AccessTools.Field(typeof(WorldObject), "mBasicEyeLevel").SetValue(player, 0.3f);
            var sizeScale = AccessTools.Field(typeof(WorldObject), "mCurrentSizeScale");
            sizeScale.SetValue(player, 1f);
            player.AdditionalSizeScale = 1f;
            player.Position = ToGameVector(startPosition);

            var clut = (ClutManager)FormatterServices.GetUninitializedObject(typeof(ClutManager));
            AccessTools.Field(typeof(ClutManager), "mColourCacheValid").SetValue(clut, true);
            AccessTools.Field(typeof(ClutManager), "mColourCache").SetValue(clut,
                new Dictionary<string, ColorF> { { "leaves", canopyColor } });
            AccessTools.Field(typeof(GameWorld), "mClutManagers").SetValue(world, new[] { clut });
            var vignette = (VignetteManager)FormatterServices.GetUninitializedObject(typeof(VignetteManager));
            AccessTools.Field(typeof(VignetteManager), "mSpriteScale").SetValue(vignette, 1f);
            AccessTools.Field(typeof(GameWorld), "mVignetteManager").SetValue(world, vignette);
            var animation = new Animation();
            AccessTools.Field(typeof(Animation), "mTextureHandle").SetValue(animation, canopyTexture);
            var frames = (System.Collections.ArrayList)AccessTools.Field(typeof(Animation), "mFrames").GetValue(animation);
            foreach (Rectangle frame in canopyFrames)
                frames.Add(new Frame { frame = frame });

            Vector3[] offsets = { new Vector3(-0.5f, 0, 0.45f), new Vector3(0.75f, 0.2f, 1.05f) };
            var treePosition = new Vector3(4.5f, 4.4f, 0.4f);
            var otherPosition = new Vector3(6.4f, 4.7f, 0.12f);
            const float shelterHeight = 1.35f;
            WorldObject tree = MakeCanopyTree(world, animation, offsets, treePosition, shelterHeight);
            WorldObject other = MakeCanopyTree(world, animation, offsets, otherPosition, 0.55f);
            var initField = AccessTools.Field(typeof(GameWorld), "mWorldInitData");
            object init = FormatterServices.GetUninitializedObject(initField.FieldType);
            AccessTools.Field(initField.FieldType, "mWorldSize").SetValue(init, 12);
            initField.SetValue(world, init);
            var tiles = new MapTile[12, 12];
            foreach (WorldObject parent in new[] { tree, other })
            {
                var tile = (MapTile)FormatterServices.GetUninitializedObject(typeof(MapTile));
                AccessTools.Field(typeof(MapTile), "mMajorObjectInstance").SetValue(tile, parent);
                tiles[(int)parent.Position.X, (int)parent.Position.Y] = tile;
            }
            AccessTools.Field(typeof(GameWorld), "mGameWorldGrid").SetValue(world, tiles);
            Vector3[] pivots = offsets.Select(offset => treePosition + offset).ToArray();
            Vector3[] otherPivots = offsets.Select(offset => otherPosition + offset).ToArray();

            var observer = new Harmony("ProteusVR.VRSmoke.Canopies");
            observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Draw",
                new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) }),
                prefix: new HarmonyMethod(typeof(VrSmoke), "RecordCanopyQuad"));
            var active = AccessTools.Field(typeof(GameVr), "active");
            var eye = AccessTools.Field(typeof(GameVr), "eye");
            var camDir = AccessTools.Field(typeof(PlayerObject), "mCamDir");
            var tracking = (GameTracking)AccessTools.Field(typeof(GameVr), "tracking").GetValue(game);
            try
            {
                var flatForward = new Vector3(0.2f, 0, 0.98f);
                camDir.SetValue(player, ToGameVector(flatForward));
                Vector3[][] flat = DrawTree(tree);
                Vector3 flatUp = Vector3.Normalize(Vector3.Cross(-Vector3.UnitY, flatForward));
                Close(CheckCanopyQuads(flat, pivots, Vector3.UnitX), flatUp, "stock flat canopy pitch");
                Close(CheckCanopyQuads(DrawTree(other), otherPivots, Vector3.UnitX), flatUp,
                    "flat trees share the original camera direction");
                active.SetValue(null, game);
                SameCanopy(DrawTree(tree), flat, "desktop fallback keeps stock geometry");

                Require(tracking.TryAnchor(RigidPose.Identity), "anchor canopy fixture");
                var bodyForward = new Vector3f(1, 0, 0);
                var yaw = new RigidPose(-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, Vector3.Zero);
                var pitch = new RigidPose(Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY, Vector3.Zero);
                var roll = new RigidPose(Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ, Vector3.Zero);
                var leaned = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.2f, 0.4f, -0.3f));
                Action<RigidPose, Vector3f> setView = (head, body) =>
                {
                    Vector3 origin = GameTracking.AvatarEyeOrigin(
                        new Vector3(player.Position.X, player.Position.Y, player.Position.Z), player.EyeLevel);
                    game.UpdateCanopyEye(origin);
                    RigidPose centre = game.TrackWorldHead(head, origin, body);
                    camera.Position = ToGameVector(centre.Position);
                    camDir.SetValue(player, ToGameVector(-centre.Z));
                };
                Func<WorldObject, Vector3[][]> drawStereo = target =>
                {
                    eye.SetValue(game, 0);
                    Vector3[][] left = DrawTree(target);
                    eye.SetValue(game, 1);
                    SameCanopy(DrawTree(target), left, "both eyes get identical canopy vertices");
                    return left;
                };

                setView(RigidPose.Identity, bodyForward);
                Vector3[][] initial = drawStereo(tree);
                Func<Vector3> avatarEye = () => new Vector3(player.Position.X, player.Position.Y, player.Position.Z + player.EyeLevel);
                Vector3 crown = treePosition + Vector3.UnitZ * shelterHeight;
                float strength = game.CanopyVirtualCenterStrength;
                float standingPitch = CheckAvatarCanopies(initial, pivots, avatarEye(), crown, tree.CollisionRadius, strength);
                float otherPitch = CheckAvatarCanopies(drawStereo(other), otherPivots, avatarEye(),
                    otherPosition + 0.55f * Vector3.UnitZ, other.CollisionRadius, strength);
                Require(Math.Abs(standingPitch - otherPitch) > 0.01f, "neighboring trees have independent pitch");
                Require(Vector3.Distance(CanopyYaw(initial[0]), CanopyYaw(initial[1])) > 0.01f,
                    "foliage clumps in one tree use their individual bearings");
                foreach (RigidPose head in new[] { yaw, pitch, roll, leaned, yaw.Compose(pitch).Compose(roll).Compose(leaned) })
                {
                    setView(head, bodyForward);
                    SameCanopy(drawStereo(tree), initial, "physical yaw, pitch, roll and translation keep tree geometry");
                }
                Require(tracking.TryAnchor(yaw.Compose(leaned)), "recenter a turned and translated view");
                setView(yaw.Compose(leaned), bodyForward);
                SameCanopy(drawStereo(tree), initial, "recentering keeps tree geometry");

                setView(yaw, new Vector3f(1, 0, 4));
                SameCanopy(drawStereo(tree), initial, "stationary internal pitch leaves canopy geometry alone");
                foreach (Vector3 body in new[] { Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitY, Vector3.UnitX })
                {
                    setView(yaw, ToGameVector(body));
                    SameCanopy(drawStereo(tree), initial, "stationary controller turning leaves the foliage facing the avatar");
                }

                setView(RigidPose.Identity, bodyForward);
                camera.Position = new Vector3f(0, 0, 11);
                camDir.SetValue(player, ToGameVector(flatForward));
                canopyQuads.Clear();
                tree.Draw();
                Require(canopyQuads.Count == 0, "stock visibility still uses the tracked view");
                camDir.SetValue(player, new Vector3f(0.2f, 0, -0.98f));
                SameCanopy(drawStereo(tree), initial, "tracked position and direction affect visibility only");

                player.Position = ToGameVector(startPosition + 0.7f * Vector3.UnitZ);
                setView(RigidPose.Identity, bodyForward);
                float raisedPitch = CheckAvatarCanopies(drawStereo(tree), pivots, avatarEye(), crown, tree.CollisionRadius, strength);
                Require(raisedPitch < standingPitch, "higher terrain lowers positive canopy pitch");
                sizeScale.SetValue(player, 0.5f);
                setView(RigidPose.Identity, bodyForward);
                float seatedPitch = CheckAvatarCanopies(drawStereo(tree), pivots, avatarEye(), crown, tree.CollisionRadius, strength);
                Require(player.EyeLevel < 0.3f && seatedPitch > raisedPitch, "a lower seated eye increases pitch");
                sizeScale.SetValue(player, 1f);

                Func<Vector3, Vector3[][]> walkAndDraw = position =>
                {
                    player.Position = ToGameVector(position);
                    setView(RigidPose.Identity, bodyForward);
                    Vector3[][] quads = drawStereo(tree);
                    CheckAvatarCanopies(quads, pivots, avatarEye(), crown, tree.CollisionRadius, strength);
                    return quads;
                };
                Vector3 trunk = new Vector3(treePosition.X, treePosition.Y, 0);
                foreach (Vector3 bearing in new[] { Vector3.UnitX, Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitY })
                    foreach (float distance in new[] { 4f, 0.75f, 4f })
                        walkAndDraw(trunk + distance * bearing);
                foreach (float elevation in new[] { -0.7f, 0f, 0.7f, 2f })
                    walkAndDraw(trunk + new Vector3(-0.75f, 0, elevation));

                Vector3[][] underside = walkAndDraw(trunk);
                foreach (Vector3[] quad in underside)
                    Require(ProjectedCanopyArea(quad, Vector3.UnitZ) > 0.999f, "direct underside coverage at tree axis");
                setView(yaw.Compose(pitch).Compose(roll).Compose(leaned), bodyForward);
                SameCanopy(drawStereo(tree), underside, "physical head motion at steep pitch preserves canopy vertices");

                var tile = tiles[(int)treePosition.X, (int)treePosition.Y];
                var shelterField = AccessTools.Field(TreeCanopyFacing.TreeType, "mCanopyShelterHeight");
                bool crossingGatePassed = CheckCanopyTrunkOrbit(player, tree, tile, trunk, 0.25f,
                    pivots, strength, walkAndDraw);
                float giantShelter = 2f + 128f / (2f * GameWorld.PixelsPerTile);
                shelterField.SetValue(tree, giantShelter);
                crown = treePosition + giantShelter * Vector3.UnitZ;
                crossingGatePassed &= CheckCanopyTrunkOrbit(player, tree, tile, trunk, 0.95f,
                    pivots, strength, walkAndDraw);
                shelterField.SetValue(tree, shelterHeight);
                crown = treePosition + shelterHeight * Vector3.UnitZ;

                AccessTools.Field(typeof(WorldObject), "mCollisionRadius").SetValue(tree, 0.25f);
                Vector3 clumpGround = new Vector3(pivots[0].X, pivots[0].Y, 0);
                var collisionTiles = new List<MapTile> { tile };
                var resolve = AccessTools.DeclaredMethod(typeof(PlayerObject), "ResolveCollisions");
                const float crossingCornerBound = 0.2f;
                foreach (float offset in new[] { 0f, 0.05f })
                {
                    var route = Enumerable.Range(-20, 41).Select(step =>
                        clumpGround + new Vector3(-offset, step * 0.01f, 0)).ToArray();
                    Vector3[][] start = walkAndDraw(route[0]);
                    Vector3[][] previous = start;
                    float maxStep = 0f;
                    for (int step = 1; step < route.Length; ++step)
                    {
                        object[] movement = { ToGameVector(route[step - 1]), ToGameVector(route[step]), collisionTiles };
                        Require(!(bool)resolve.Invoke(player, movement), "direct and off-center routes are reachable");
                        Vector3[][] quads = walkAndDraw(route[step]);
                        maxStep = Math.Max(maxStep, MaxCanopyCornerStep(previous, quads));
                        previous = quads;
                    }
                    foreach (Vector3 position in route.Reverse())
                        previous = walkAndDraw(position);
                    SameCanopy(previous, start, "returning after a clump crossing reproduces the same vertices");
                    Console.WriteLine("Reachable clump route offset {0:F2}: maximum ordered corner step {1:F4}.", offset, maxStep);
                    crossingGatePassed &= maxStep < crossingCornerBound;
                }
                SameCanopy(walkAndDraw(startPosition), initial, "repeated routes keep initial ordered vertices");

                eye.SetValue(game, -1);
                camDir.SetValue(player, ToGameVector(flatForward));
                SameCanopy(DrawTree(tree), flat, "flat geometry is identical after VR movement");
                return crossingGatePassed;
            }
            finally
            {
                eye.SetValue(game, -1);
                active.SetValue(null, null);
                observer.UnpatchAll(observer.Id);
            }
        }

        private static WorldObject MakeCanopyTree(GameWorld world, Animation animation, Vector3[] offsets,
            Vector3 position, float shelterHeight)
        {
            Type type = typeof(GameWorld).Assembly.GetType("Proteus.World.Tree", true);
            var tree = (WorldObject)FormatterServices.GetUninitializedObject(type);
            AccessTools.Field(typeof(WorldObject), "mWorld").SetValue(tree, world);
            AccessTools.Field(typeof(WorldObject), "mCollisionRadius").SetValue(tree, 0.25f);
            tree.Position = ToGameVector(position);
            AccessTools.Field(type, "mFoliageAnim").SetValue(tree, animation);
            AccessTools.Field(type, "mFoliageColourName").SetValue(tree, "leaves");
            AccessTools.Field(type, "mFoliageSize").SetValue(tree, 1f);
            AccessTools.Field(type, "mCanopyShelterHeight").SetValue(tree, shelterHeight);
            var foliage = AccessTools.Field(type, "mFoliagePositions");
            var clumps = (System.Collections.IList)Activator.CreateInstance(foliage.FieldType);
            Type clumpType = foliage.FieldType.GetGenericArguments()[0];
            foreach (Vector3 offset in offsets)
                clumps.Add(Activator.CreateInstance(clumpType, AccessTools.all, null,
                    new object[] { ToGameVector(offset), Vector3f.UnitZ, new Vector3f(1, 0, 0), 1f }, null));
            foliage.SetValue(tree, clumps);
            return tree;
        }

        private static Vector3f ToGameVector(Vector3 value)
        {
            return new Vector3f(value.X, value.Y, value.Z);
        }

        private static void TestSunInteraction(GameVr game)
        {
            var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
            var player = (PlayerObject)FormatterServices.GetUninitializedObject(typeof(PlayerObject));
            var renderer = (TerrainRenderer)FormatterServices.GetUninitializedObject(typeof(TerrainRenderer));
            var camera = new Camera { Position = new Vector3f(2, 3, 4) };
            camera.Target = camera.Position + Vector3f.UnitX;
            Type sphereType = typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialSphere", true);
            Type bodyType = typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialBody", true);
            Type fogType = typeof(GameWorld).Assembly.GetType("Proteus.World.FogData", true);
            object sphere = FormatterServices.GetUninitializedObject(sphereType);
            object sun = FormatterServices.GetUninitializedObject(bodyType);
            object fog = FormatterServices.GetUninitializedObject(fogType);
            AccessTools.Field(typeof(GameWorld), "mPlayer").SetValue(world, player);
            AccessTools.Field(typeof(WorldObject), "mWorld").SetValue(player, world);
            AccessTools.Field(typeof(GameWorld), "mTxRenderer").SetValue(world, renderer);
            AccessTools.Field(typeof(TerrainRenderer), "mCamera").SetValue(renderer, camera);
            AccessTools.Field(typeof(GameWorld), "mCelestialSphere").SetValue(world, sphere);
            AccessTools.Field(typeof(GameWorld), "mFogData").SetValue(world, fog);
            AccessTools.Field(sphereType, "mWorld").SetValue(sphere, world);
            AccessTools.Field(sphereType, "mSun").SetValue(sphere, sun);
            var season = AccessTools.Field(typeof(GameWorld), "mCurrentSeason");
            var hour = AccessTools.Field(sphereType, "mCurrentHour");
            var fogFactor = AccessTools.Field(fogType, "mFogFactor");
            var sunPosition = AccessTools.Field(bodyType, "mTerrainSpacePos");
            var glare = AccessTools.Field(typeof(PlayerObject), "mSunGlare");
            var blindness = AccessTools.Field(typeof(PlayerObject), "mSunBlindness");
            var update = AccessTools.Method(sphereType, "UpdateSunEffects");
            var updateGlare = AccessTools.Method(typeof(PlayerObject), "UpdateSunglare");
            // Exercise stock cue scoring without opening sound files or audio devices.
            var audio = (Proteus.Audio.Manager)FormatterServices.GetUninitializedObject(typeof(Proteus.Audio.Manager));
            var angry = (Proteus.Audio.LoopingElement)FormatterServices.GetUninitializedObject(typeof(Proteus.Audio.LoopingElement));
            var blind = (Proteus.Audio.LoopingElement)FormatterServices.GetUninitializedObject(typeof(Proteus.Audio.LoopingElement));
            var angrySet = new Proteus.Audio.ElementSet();
            var blindSet = new Proteus.Audio.ElementSet();
            AccessTools.Method(typeof(Proteus.Audio.ElementSet), "Add").Invoke(angrySet, new object[] { angry });
            AccessTools.Method(typeof(Proteus.Audio.ElementSet), "Add").Invoke(blindSet, new object[] { blind });
            AccessTools.Field(typeof(Proteus.Audio.Manager), "mEnabled").SetValue(audio, true);
            AccessTools.Field(typeof(Proteus.Audio.Manager), "mElements").SetValue(audio,
                new Dictionary<string, Proteus.Audio.ElementSet> { { "sun_angry", angrySet }, { "sun_blind", blindSet } });
            AccessTools.Field(typeof(GameWorld), "mAudioManagers").SetValue(world,
                new Proteus.Audio.Manager[] { null, audio, null, null });
            AccessTools.Field(typeof(GameWorld), "mDivineAdministrator").SetValue(world, new DivineAdministrator());
            var cueScore = AccessTools.Field(typeof(Proteus.Audio.LoopingElement), "mCurrentCueScore");
            var active = AccessTools.Field(typeof(GameVr), "active");
            var tracking = (GameTracking)AccessTools.Field(typeof(GameVr), "tracking").GetValue(game);
            Vector3 sunDirection = Vector3.Normalize(Vector3.UnitY + Vector3.UnitZ);
            Vector3 back = Vector3.Normalize(Vector3.UnitX - Vector3.UnitY);
            Vector3 right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, back));
            var lookingAtSun = new RigidPose(right, Vector3.Cross(back, right), back, Vector3.Zero);
            season.SetValue(world, 1);
            hour.SetValue(sphere, 12f);
            sunPosition.SetValue(sun, ToGameVector(sunDirection));
            Action<float, string> expect = (value, name) =>
            {
                update.Invoke(sphere, new object[] { 0.01f });
                Require(Math.Abs((float)glare.GetValue(player) - value) < 0.001f, name);
            };
            try
            {
                active.SetValue(null, game);
                Require(tracking.TryAnchor(RigidPose.Identity), "sun fixture anchor");
                expect(0, "unavailable headset uses the stock direction");
                RigidPose centre = game.TrackWorldHead(lookingAtSun, Vector3.Zero, Vector3f.UnitX);
                Close(-centre.Z, sunDirection, "sun fixture tracked yaw and pitch");
                expect(1, "headset looking at the sun produces full glare with stock camera facing away");
                for (int i = 0; i < 14; i++)
                    updateGlare.Invoke(player, new object[] { 1f });
                Require(Math.Abs((float)blindness.GetValue(player) - 14f / 15f) < 0.001f &&
                    Math.Abs((float)cueScore.GetValue(angry) - 14f / 15f) < 0.001f &&
                    (float)cueScore.GetValue(blind) == 1f && player.WhiteoutLevel > 0.8f,
                    "stock blindness, whiteout and both audio cues build while looking at the sun");
                double offset = 25 * Math.PI / 180;
                sunPosition.SetValue(sun, ToGameVector(sunDirection * (float)Math.Cos(offset) + Vector3.UnitX * (float)Math.Sin(offset)));
                expect(0.5f, "original angular glare interpolation");
                sunPosition.SetValue(sun, ToGameVector(sunDirection));
                fogFactor.SetValue(fog, 0.4f);
                expect(0.6f, "original fog scaling");
                season.SetValue(world, 2);
                expect(0.18f, "original seasonal glare scaling");
                hour.SetValue(sphere, 8f);
                expect(0.09f, "original time-of-day scaling");
                hour.SetValue(sphere, 0f);
                expect(0, "no nighttime sun glare");
                season.SetValue(world, 1);
                hour.SetValue(sphere, 12f);
                fogFactor.SetValue(fog, 0f);
                camera.Target = camera.Position + ToGameVector(sunDirection);
                game.TrackWorldHead(RigidPose.Identity, Vector3.Zero, Vector3f.UnitX);
                expect(0, "headset looking away overrides a stock camera facing the sun");
                cueScore.SetValue(angry, 0f);
                cueScore.SetValue(blind, 0f);
                updateGlare.Invoke(player, new object[] { 3f });
                Require(Math.Abs((float)blindness.GetValue(player) - 11f / 15f) < 0.001f &&
                    Math.Abs((float)cueScore.GetValue(angry) - 11f / 15f) < 0.001f &&
                    (float)cueScore.GetValue(blind) == 0f, "stock glare audio decays after looking away");
                Close(new Vector3(camera.Target.X, camera.Target.Y, camera.Target.Z),
                    new Vector3(2, 3, 4) + sunDirection, "sun check preserves the original camera");
                AccessTools.Method(typeof(GameVr), "UpdatePostfix").Invoke(null, new object[] { 0L });
                expect(1, "an update without a fresh render falls back to stock");
                active.SetValue(null, null);
                expect(1, "flat sun response is unchanged");
            }
            finally
            {
                tracking.Reset();
                active.SetValue(null, null);
            }
        }

        private static void TestSunAngle()
        {
            const double overshoot = 1.0000000478349325;
            Require(GameVr.SunAngle(overshoot) == 0 && GameVr.SunAngle(-overshoot) == Math.PI,
                "sun angle tolerates normalized dot product overshoot in both directions");
            foreach (double cosine in new[] { -1.0, -0.9, 0.0, 0.82, 0.966, 0.99999995829181465, 1.0 })
                Require(GameVr.SunAngle(cosine) == Math.Acos(cosine), "in-range sun angle matches stock");
        }

        private static void TestCelestialDraw(GameVr game)
        {
            var bodyType = typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialBody", true);
            var type = bodyType.GetNestedType("Type", BindingFlags.Public | BindingFlags.NonPublic);
            var palette = (ClutManager)FormatterServices.GetUninitializedObject(typeof(ClutManager));
            AccessTools.Field(typeof(ClutManager), "mColourCacheValid").SetValue(palette, true);
            AccessTools.Field(typeof(ClutManager), "mColourCache").SetValue(palette, new Dictionary<string, ColorF> {
                { "cel_sun", new ColorF(1f, 0.5f, 0.1f, 1f) }, { "cel_moon", new ColorF(0.5f, 0.7f, 1f, 1f) }
            });
            AccessTools.Field(bodyType, "anim").SetValue(null, CelestialAnimation(1));
            AccessTools.Method(bodyType, "SetFogParams").Invoke(null, new object[] { new ColorF(0.6f, 0.6f, 0.6f, 1), 0.2f, 0.4f });

            var observer = new Harmony("ProteusVR.VRSmoke.CelestialVertices");
            observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Draw",
                new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) }),
                prefix: new HarmonyMethod(typeof(VrSmoke), "RecordBillboardQuad"));
            FieldInfo active = AccessTools.Field(typeof(GameVr), "active");
            FieldInfo eye = AccessTools.Field(typeof(GameVr), "eye");
            FieldInfo offset = AccessTools.Field(typeof(GameVr), "celestialEyeOffset");
            var random = new RenderRandom();
            var rng = new WwRandom(47);
            MethodInfo draw = AccessTools.Method(bodyType, "Draw");
            Vector3 separation = Vector3.UnitY * (0.064f * GameTracking.UnitsPerMetre);
            try
            {
                foreach (int kind in new[] { 0, 1 })
                {
                    object body = FormatterServices.GetUninitializedObject(bodyType);
                    AccessTools.Field(bodyType, "mType").SetValue(body, Enum.ToObject(type, kind));
                    AccessTools.Field(bodyType, "mBaseSize").SetValue(body, 0.25f);
                    AccessTools.Field(bodyType, "mZOffset").SetValue(body, kind == 0 ? 0.1f : 0f);
                    AccessTools.Field(bodyType, "mColor").SetValue(body, kind == 0 ? "cel_sun" : "cel_moon");
                    AccessTools.Field(bodyType, "mTerrainSpacePos").SetValue(body,
                        ToGameVector(Vector3.Normalize(new Vector3(kind == 0 ? 1 : -1, 0, 0.08f))));
                    AccessTools.Field(bodyType, "flameAnim").SetValue(body, CelestialAnimation(4));
                    foreach (bool flames in kind == 0 ? new[] { false, true } : new[] { false })
                    {
                        AccessTools.PropertySetter(bodyType, "PulseFlames").Invoke(body, new object[] { flames });
                        object[] args = { Vector3f.Zero, 1f, palette, rng, 0.4f, flames ? 4f : 6f };
                        var reference = CaptureBillboards(draw, body, args);
                        Require(reference.Length == (flames ? 14 : 1), "stock sky fixture emits the authored disc and flame quads");
                        if (flames)
                            Require(Vector3.Distance(reference[1].Item1[0], reference[1].Item1[2]) > 0.05f,
                                "the stock flame fixture has a visible sprite extent");
                        Vector3 discCentre = (reference[0].Item1[0] + reference[0].Item1[2]) * 0.5f;
                        Vector3 oldLeftRay = Vector3.Normalize(discCentre + separation / 2);
                        Vector3 oldRightRay = Vector3.Normalize(discCentre - separation / 2);
                        double oldDisparity = Math.Acos(Vector3.Dot(oldLeftRay, oldRightRay)) * 180 / Math.PI;
                        Require(oldDisparity > 0.6 && oldDisparity < 0.75,
                            "the old one-unit sky creates about 0.67 degrees of stereo disparity");

                        active.SetValue(null, game);
                        RenderRandom.Current = random;
                        Tuple<Vector3[], Vector2f[], ColorF[]>[] left = null;
                        for (int i = 0; i < 2; i++)
                        {
                            bool right = i == 1;
                            Vector3 origin = right ? new Vector3(5, 9, 0.6f) : Vector3.Zero;
                            Vector3 displacement = (right ? 0.5f : -0.5f) * separation;
                            args[0] = ToGameVector(origin);
                            eye.SetValue(game, i);
                            offset.SetValue(game, ToGameVector(displacement));
                            random.Begin(right);
                            var quads = CaptureBillboards(draw, body, args);
                            random.Finish();
                            Require(reference.Length == quads.Length, "both eyes preserve the celestial draw count");
                            for (int quad = 0; quad < quads.Length; quad++)
                            {
                                for (int corner = 0; corner < 4; corner++)
                                    Close(quads[quad].Item1[corner] - origin - displacement, reference[quad].Item1[corner],
                                        "eye-relative celestial corners match the flat angular geometry after translation");
                                Require(quads[quad].Item3.SequenceEqual(reference[quad].Item3), "celestial tint stays authored");
                                if (right)
                                    Require(quads[quad].Item2.SequenceEqual(left[quad].Item2), "both eyes use matching celestial frames");
                            }
                            if (!right)
                                left = quads;
                        }
                        eye.SetValue(game, -1);
                        active.SetValue(null, null);
                        RenderRandom.Current = null;
                    }
                }
                Console.WriteLine("Celestial vertices: stock dusk discs and summer flames preserve angular geometry, tint and stereo frames.");
            }
            finally
            {
                eye.SetValue(game, -1);
                active.SetValue(null, null);
                RenderRandom.Current = null;
                observer.UnpatchAll(observer.Id);
            }
        }

        private static Animation CelestialAnimation(int count)
        {
            var animation = new Animation();
            AccessTools.Field(typeof(Animation), "mTextureHandle").SetValue(animation, new TextureHandle("celestial-smoke"));
            var frames = (System.Collections.ArrayList)AccessTools.Field(typeof(Animation), "mFrames").GetValue(animation);
            for (int i = 0; i < count; i++)
                frames.Add(new Frame { frame = new Rectangle(i * 16, 0, 16, 16) });
            return animation;
        }

        private static Tuple<Vector3[], Vector2f[], ColorF[]>[] CaptureBillboards(MethodInfo draw, object instance, object[] args)
        {
            billboardQuads.Clear();
            draw.Invoke(instance, args);
            return billboardQuads.ToArray();
        }

        private static bool RecordBillboardQuad(Vector3f[] __1, Vector2f[] __2, ColorF[] __3)
        {
            billboardQuads.Add(Tuple.Create(__1.Take(4).Select(vertex => new Vector3(vertex.X, vertex.Y, vertex.Z)).ToArray(),
                __2.Take(4).ToArray(), __3.Take(4).ToArray()));
            return false;
        }

        private static Vector3[][] DrawTree(WorldObject tree)
        {
            canopyQuads.Clear();
            tree.Draw();
            Require(canopyQuads.Count == 2, "both stock foliage clumps reached the batcher");
            return canopyQuads.ToArray();
        }

        private static bool RecordCanopyQuad(long __0, Vector3f[] __1, Vector2f[] __2, ColorF[] __3)
        {
            Require(__0 == canopyTexture.crc && __3.Take(4).All(color => color.Equals(canopyColor)),
                "canopy keeps the stock texture and vertex color");
            Rectangle frame = canopyFrames[canopyQuads.Count];
            Require(__2[0].X == frame.Left && __2[0].Y == frame.Top && __2[1].X == frame.Right && __2[1].Y == frame.Top &&
                __2[2].X == frame.Right && __2[2].Y == frame.Bottom && __2[3].X == frame.Left && __2[3].Y == frame.Bottom,
                "canopy keeps the stock frame and UV order at all four corners");
            canopyQuads.Add(__1.Select(vertex => new Vector3(vertex.X, vertex.Y, vertex.Z)).ToArray());
            return false;
        }

        private static Vector3 CheckCanopyQuads(Vector3[][] quads, Vector3[] pivots, Vector3 yaw)
        {
            Vector3 right = Vector3.Cross(yaw, Vector3.UnitZ);
            Vector3 up = quads[0][1] - quads[0][2];
            Require(Math.Abs(up.LengthSquared() - 1f) < 1e-5f && Math.Abs(Vector3.Dot(right, up)) < 1e-5f,
                "tree basis has stock dimensions and orthogonal axes");
            for (int i = 0; i < quads.Length; i++)
            {
                Vector3 left = pivots[i] - right * 0.5f;
                Vector3 edge = pivots[i] + right * 0.5f;
                Close(quads[i][0], left + up, "all clumps use the same top left basis");
                Close(quads[i][1], edge + up, "all clumps use the same top right basis");
                Close(quads[i][2], edge, "stock bottom right vertex and shared yaw");
                Close(quads[i][3], left, "stock bottom left vertex and shared yaw");
                Vector3 centreOffset = (quads[i][0] + quads[i][2] - quads[0][0] - quads[0][2]) * 0.5f;
                Close(centreOffset, pivots[i] - pivots[0], "clump centres keep their relative arrangement");
            }
            return up;
        }

        private static float CheckAvatarCanopies(Vector3[][] quads, Vector3[] anchors, Vector3 eye, Vector3 crown,
            float collisionRadius, float strength)
        {
            float treeRun = new Vector2(crown.X - eye.X, crown.Y - eye.Y).Length();
            float slope = 0.20f * (crown.Z - eye.Z) / Math.Max(treeRun, 0.0001f);
            float pitch = (float)Math.Atan(slope);
            for (int clump = 0; clump < quads.Length; ++clump)
            {
                Vector3 fromTrunk = anchors[clump] - crown;
                fromTrunk.Z = 0f;
                float distance = fromTrunk.Length();
                float limit = collisionRadius * 0.5f;
                float compressed = (1f - strength) * distance + strength * (limit * distance / (limit + distance));
                Vector3 heading = crown + fromTrunk * (compressed / distance) - eye;
                heading.Z = 0;
                heading = heading == Vector3.Zero ? Vector3.UnitX : Vector3.Normalize(heading);
                Vector3 right = Vector3.Cross(heading, Vector3.UnitZ);
                Vector3 up = Vector3.Normalize(Vector3.UnitZ - heading * slope);
                Vector3 left = anchors[clump] - 0.5f * right;
                Vector3 edge = anchors[clump] + 0.5f * right;
                Close(quads[clump][0], left + up, "independent clump top-left corner");
                Close(quads[clump][1], edge + up, "independent clump top-right corner");
                Close(quads[clump][2], edge, "independent clump bottom-right corner");
                Close(quads[clump][3], left, "independent clump bottom-left corner");
            }
            return pitch;
        }

        private static float ProjectedCanopyArea(Vector3[] quad, Vector3 direction)
        {
            Vector3 normal = Vector3.Cross(quad[2] - quad[3], quad[1] - quad[2]);
            return Math.Abs(Vector3.Dot(normal, Vector3.Normalize(direction)));
        }

        private static Vector3 CanopyYaw(Vector3[] quad)
        {
            return Vector3.Cross(Vector3.UnitZ, Vector3.Normalize(quad[2] - quad[3]));
        }

        private static float MaxCanopyCornerStep(Vector3[][] previous, Vector3[][] current)
        {
            return previous.Zip(current, (a, b) => a.Zip(b, Vector3.Distance).Max()).Max();
        }

        private static bool CheckCanopyTrunkOrbit(PlayerObject player, WorldObject tree, MapTile tile, Vector3 trunk,
            float collisionRadius, Vector3[] anchors, float strength, Func<Vector3, Vector3[][]> walkAndDraw)
        {
            AccessTools.Field(typeof(WorldObject), "mCollisionRadius").SetValue(tree, collisionRadius);
            AccessTools.Field(typeof(WorldObject), "mHeight").SetValue(tree, 1.4f);
            var resolve = AccessTools.DeclaredMethod(typeof(PlayerObject), "ResolveCollisions");
            var collisionTiles = new List<MapTile> { tile };
            Vector3 position = trunk - (collisionRadius + 0.25f) * Vector3.UnitX;
            Vector3[][] first = null, previous = null;
            float maxStep = 0f;
            for (int step = 0; step <= 540; ++step)
            {
                double angle = (step % 180) * Math.PI / 90;
                var radial = new Vector3(-(float)Math.Cos(angle), -(float)Math.Sin(angle), 0);
                object[] movement = { ToGameVector(position), ToGameVector(trunk + (collisionRadius - 0.015f) * radial), collisionTiles };
                Require((bool)resolve.Invoke(player, movement), "stock walking resolver contacts the trunk");
                var resolved = (Vector3f)movement[1];
                position = new Vector3(resolved.X, resolved.Y, resolved.Z);
                Require(Math.Abs(Vector3.Distance(position, trunk) - collisionRadius) < 1e-5f,
                    "stock resolver places the avatar on the collision footprint");
                Vector3[][] quads = walkAndDraw(position);
                if (step == 0)
                    first = quads;
                else
                    maxStep = Math.Max(maxStep, MaxCanopyCornerStep(previous, quads));
                if (step % 180 == 0)
                    SameCanopy(quads, first, "each stock-collision lap returns identical ordered corners");
                previous = quads;
            }
            Require(maxStep > 0.001f, "clumps respond during the collision-limited lap");
            Console.WriteLine("Trunk radius {0:F2}: three responsive laps, maximum ordered corner step {1:F4}.",
                collisionRadius, maxStep);
            int reachable = 0;
            foreach (Vector3 anchor in anchors)
            {
                Vector2 center = TreeCanopyFacing.VirtualCenter(ToGameVector(anchor), tree.Position, collisionRadius, strength);
                var destination = new Vector3(center, trunk.Z);
                Vector3 approach = trunk + Vector3.Normalize(destination - trunk) * (collisionRadius + 0.1f);
                object[] movement = { ToGameVector(approach), ToGameVector(destination), collisionTiles };
                if (!(bool)resolve.Invoke(player, movement))
                    reachable++;
            }
            Console.WriteLine("Trunk radius {0:F2}: {1} of {2} virtual centers reachable at floor level.",
                collisionRadius, reachable, anchors.Length);
            return reachable == 0;
        }

        private static void SameCanopy(Vector3[][] actual, Vector3[][] expected, string message)
        {
            Require(actual.SelectMany(quad => quad).SequenceEqual(expected.SelectMany(quad => quad)), message);
        }

        private static void TestTitleAlignment()
        {
            var align = new TitleAlignment();
            RigidPose nearLevel = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0, 1.5f, 0));
            Require(!align.Observe(default(RigidPose), true, 0), "invalid tracking cannot place title");
            Require(!align.Observe(nearLevel, false, 0.1), "inactive headset or dashboard defers placement");
            Require(!align.Observe(nearLevel, true, 0.2), "first active pose starts settling");
            Require(!align.Observe(nearLevel, true, 0.51), "a stale sample gap restarts settling");
            Require(!align.Observe(nearLevel, true, 0.71) && !align.Observe(nearLevel, true, 0.91) &&
                !align.Observe(nearLevel, true, 1.11) && align.Observe(nearLevel, true, 1.31),
                "steady current poses place title automatically");
            align.Reset();
            var downward = new RigidPose(Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY, nearLevel.Position);
            Require(!align.Observe(downward, true, 0.9), "strong pitch defers level title");
            var shifted = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, nearLevel.Position + Vector3.UnitX);
            Require(!align.Observe(nearLevel, true, 1.0) && !align.Observe(nearLevel, true, 1.15) &&
                !align.Observe(shifted, true, 1.27), "donning movement restarts placement");
        }

        private static void TestNativeInterop()
        {
            Require(IntPtr.Size == 4 && Marshal.SizeOf(typeof(TrackedDevicePose_t)) == 80
                && Marshal.OffsetOf(typeof(TrackedDevicePose_t), "bDeviceIsConnected").ToInt32() == 77,
                "Win32 OpenVR tracked-pose ABI");
            Require(Marshal.SizeOf(typeof(Texture_t)) == 12 && Marshal.SizeOf(typeof(VRTextureBounds_t)) == 16,
                "Win32 OpenVR texture submission ABI");
            Require(Marshal.SizeOf(typeof(VREvent_t)) == 64 && Marshal.OffsetOf(typeof(VREvent_t), "data").ToInt32() == 16,
                "Win32 OpenVR event ABI");
            var binding = (DllImportAttribute)typeof(SDL2.SDL_image).GetMethod("IMG_Load")
                .GetCustomAttributes(typeof(DllImportAttribute), false)[0];
            Require(binding.CallingConvention == CallingConvention.Cdecl, "original IMG_Load uses cdecl");
            var allocateChannels = typeof(SDL2.SDL_mixer).GetMethod("Mix_AllocateChannels");
            var mixerBinding = (DllImportAttribute)allocateChannels.GetCustomAttributes(typeof(DllImportAttribute), false)[0];
            Require(mixerBinding.Value == "SDL2_mixer.dll" && mixerBinding.CallingConvention == CallingConvention.Cdecl &&
                allocateChannels.ReturnType == typeof(int) && allocateChannels.GetParameters().Single().ParameterType == typeof(int),
                "original Mix_AllocateChannels uses an x86 cdecl int-to-int signature");
            var messageBox = (DllImportAttribute)typeof(SDL2.SDL).GetMethod("SDL_ShowSimpleMessageBox")
                .GetCustomAttributes(typeof(DllImportAttribute), false)[0];
            Require(messageBox.CallingConvention == CallingConvention.Cdecl, "original SDL message box uses cdecl");
            var drawable = (DllImportAttribute)AccessTools.Method(typeof(GameGl), "SDL_GL_GetDrawableSize")
                .GetCustomAttributes(typeof(DllImportAttribute), false)[0];
            Require(drawable.CallingConvention == CallingConvention.Cdecl, "SDL drawable-size call uses cdecl");
        }

        private static void TestLuaDiagnostic(ProbeLog log)
        {
            FieldInfo diagnostic = AccessTools.Field(typeof(GameVr), "loadingLog");
            diagnostic.SetValue(null, log);
            try
            {
                const string marker = "Synthetic original Lua failure";
                const string script = "resources/scripts/sound.lua";
                Require(GameVr.ReadLuaFailure(new InvalidOperationException(marker), script) == marker,
                    "Lua reporting retains the original managed exception message");
                var path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VrSmoke.log");
                using (var stream = System.IO.File.Open(path, System.IO.FileMode.Open, System.IO.FileAccess.Read,
                    System.IO.FileShare.ReadWrite))
                using (var reader = new System.IO.StreamReader(stream))
                {
                    string recorded = reader.ReadToEnd();
                    Require(recorded.Contains(marker) && recorded.Contains("script=" + script),
                        "original Lua exception and script recorded before the dialog");
                }
            }
            finally { diagnostic.SetValue(null, null); }
        }

        private static void TestGameTracking()
        {
            Vector3 advanced;
            var forward = new Vector3(1, 0, 0.2f);
            Require(GameTracking.TryAdvanceBodyYaw(forward, 0, 359.5f, out advanced) && advanced.Y < 0 &&
                advanced.Z == forward.Z && Math.Abs(advanced.LengthSquared() - forward.LengthSquared()) < 1e-6f,
                "current body yaw follows a right turn across zero and preserves pitch and length");
            Require(GameTracking.TryAdvanceBodyYaw(advanced, 359.5f, 0.5f, out advanced) && advanced.Y > 0,
                "current body yaw follows a left turn across zero");
            Require(!GameTracking.TryAdvanceBodyYaw(Vector3.UnitY, 0, 0.5f, out advanced) && advanced == Vector3.UnitY &&
                !GameTracking.TryAdvanceBodyYaw(forward, 0, 120, out advanced) && advanced == forward,
                "authored camera offsets and large yaw discontinuities keep their stock view");
            var tracking = new GameTracking();
            float yaw = (float)Math.PI / 3;
            var yawed = new RigidPose(new Vector3((float)Math.Cos(yaw), 0, -(float)Math.Sin(yaw)), Vector3.UnitY,
                new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw)), new Vector3(2, 1.5f, -3));
            var pitch = new RigidPose(Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY, Vector3.Zero);
            Require(!tracking.TryAnchor(yawed.Compose(pitch)), "vertical first gaze defers anchor");
            Require(tracking.TryAnchor(yawed), "initial reference at 60 degree yaw");
            var camera = new Vector3(10, 15, 0.6f);
            RigidPose world = tracking.HeadInWorld(yawed, camera, Vector3.UnitX);
            Close(world.Position, camera, "original eye height and origin");
            Close(-world.Z, Vector3.UnitX, "alignment removes initial 60 degree offset");
            Close(world.X, -Vector3.UnitY, "right-handed Z-up basis");
            var move = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.25f, -0.2f, -0.4f));
            world = tracking.HeadInWorld(yawed.Compose(move), camera, Vector3.UnitX);
            Close(world.Position, camera + new Vector3(0.4f, -0.25f, -0.2f) * GameTracking.UnitsPerMetre, "6DOF translation");
            RigidPose turned = tracking.HeadInWorld(yawed.Compose(pitch), camera, Vector3.UnitX);
            Close(-turned.Z, Vector3.UnitZ, "live pitch");
            Close(GameTracking.HorizontalForward(turned), Vector3.UnitX, "vertical gaze has stable billboard basis");
            var roll = new RigidPose(Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ, Vector3.Zero);
            RigidPose rolled = tracking.HeadInWorld(yawed.Compose(roll), camera, Vector3.UnitX);
            Close(rolled.X, Vector3.UnitZ, "live roll");

            var left = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(-0.031f, 0, 0));
            var right = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.034f, 0, 0));
            RigidPose leftWorld = GameTracking.EyeInWorld(world, left), rightWorld = GameTracking.EyeInWorld(world, right);
            Close(rightWorld.Position - leftWorld.Position, world.X * (0.065f * GameTracking.UnitsPerMetre), "independent eye spacing and order");
            Close(leftWorld.Inverse().Compose(leftWorld).Position, Vector3.Zero, "eye view inverse");
            var optics = new float[16];
            optics[0] = 0.8f;
            optics[5] = 1.2f;
            optics[8] = 0.2f;
            Require(Math.Abs(GameTracking.LateralReach(world, optics, -Vector3.UnitY) - 1.5f) < 1e-5f,
                "horizon includes the asymmetric frustum edge");
            var looked = yawed.Compose(yawed).Compose(move).Compose(roll);
            RigidPose before = tracking.HeadInWorld(looked, camera, Vector3.UnitY);
            Require(Vector3.Dot(-before.Z, Vector3.UnitY) < 0.9f, "head yaw composes independently of body turn");
            TestFullRecenter(tracking, looked, pitch);
            tracking.Reset();
            Require(!tracking.Anchored, "explicit recenter");
        }

        private static void TestFullRecenter(GameTracking tracking, RigidPose looked, RigidPose vertical)
        {
            var playerPosition = new Vector3(10, 15, 0.2f);
            var bodyForward = Vector3.UnitY;
            Vector3 origin = GameTracking.AvatarEyeOrigin(playerPosition, 0.13f);
            var jumped = new RigidPose(looked.X, looked.Y, looked.Z, looked.Position + new Vector3(0.65f, -3.5f, 1.1f));
            RigidPose shifted = tracking.HeadInWorld(jumped, origin, bodyForward);
            Require(shifted.Position.Z < origin.Z - 0.25f &&
                Vector2.Distance(new Vector2(shifted.Position.X, shifted.Position.Y), new Vector2(origin.X, origin.Y)) > 0.1f,
                "simulated tracking-space jump moves the view down and sideways");
            var invalid = new RigidPose(looked.X, looked.Y, looked.Z, new Vector3(float.NaN, 0, 0));
            Vector3 oldReference = tracking.ReferencePosition;
            Require(!tracking.TryAnchor(invalid) && !tracking.TryAnchor(default(RigidPose)),
                "invalid poses cannot replace the valid anchor");
            // Use the unrolled horizontal pose as the reference for the vertical-pose rejection.
            Require(!tracking.TryAnchor(RigidPose.Identity.Compose(vertical)), "vertical pose cannot define recenter yaw");
            Require(tracking.Anchored, "rejected recenter retains tracking");
            Close(tracking.ReferencePosition, oldReference, "rejected recenter retains position reference");
            for (int i = 0; i < 20; i++)
            {
                Require(tracking.TryAnchor(jumped), "full recenter accepts recovered pose");
                RigidPose recovered = tracking.HeadInWorld(jumped, origin, bodyForward);
                Close(recovered.Position, origin, "full recenter restores all offsets without drift");
                Close(-recovered.Z, bodyForward, "full recenter aligns yaw with body");
                Close(recovered.X, Vector3.UnitZ, "full recenter preserves physical roll");
            }
            Close(tracking.ReferencePosition, jumped.Position, "manual recenter uses the fresh tracked position");
            var translated = new RigidPose(jumped.X, jumped.Y, jumped.Z,
                jumped.Position + Vector3.UnitY * 0.2f - jumped.Z * 0.25f);
            Close(tracking.HeadInWorld(translated, origin, bodyForward).Position,
                origin + (Vector3.UnitZ * 0.2f + bodyForward * 0.25f) * GameTracking.UnitsPerMetre,
                "physical translation remains live after recenter");
            Close(origin, new Vector3(10, 15, 0.33f), "recenter uses the current sitting eye height above player position");
            Close(GameTracking.AvatarEyeOrigin(playerPosition, 0.3f), new Vector3(10, 15, 0.5f),
                "standing avatar eye height remains independent of tracking");
        }

        private static void TestRandom()
        {
            var source = new WwRandom(42);
            var control = new WwRandom(42);
            RenderRandom.Current = new RenderRandom();
            try
            {
                RenderRandom.Current.Begin(false);
                int integer = RenderRandom.Next(source, 4);
                int between = RenderRandom.NextBetween(source, 2, 4);
                float fractional = RenderRandom.Range(source, -0.1f, 0.1f);
                Require(integer == control.Next(4) && between == control.Next(2, 4)
                    && Math.Abs(fractional - control.RandomInRange(-0.1f, 0.1f)) < 1e-7f,
                    "stock render RNG");
                RenderRandom.Current.Finish();
                RenderRandom.Current.Begin(true);
                Require(integer == RenderRandom.Next(source, 4)
                    && between == RenderRandom.NextBetween(source, 2, 4)
                    && Math.Abs(fractional - RenderRandom.Range(source, -0.1f, 0.1f)) < 1e-7f, "replay render RNG");
                RenderRandom.Current.Finish();
                Require(source.Next() == control.Next(), "world RNG consumed one sequence");
            }
            finally { RenderRandom.Current = null; }
        }

        private static void TestGraphics(ProbeLog log)
        {
            using (var desktop = new Desktop(true, log))
            using (var desktopTarget = new EyeTargets(96, 64, log))
            {
                desktopTarget.Bind(0);
                Gl.glGetError();
                Gl.glViewport(3, 4, 50, 40);
                Gl.glClearColor(1, 0, 0, 1);
                Gl.glMatrixMode(0x1701);
                Gl.glLoadIdentity();
                Gl.glTranslatef(0.25f, 0.5f, 0.75f);
                Gl.glBindTexture(0x0DE1, desktopTarget.Texture(1).ToInt32());

                var originalViewport = new int[4];
                Gl.glGetIntegerv(0x0BA2, originalViewport);
                int draw;
                Gl.glGetIntegerv(0x8CA6, out draw);
                using (var game = new GameGl(32, 32, log))
                {
                    Require(game.Texture(0) != game.Texture(1), "distinct eye textures");
                    AssertBinding(draw, desktopTarget.Texture(1));
                    for (int i = 0; i < 2; i++)
                    {
                        game.SaveState();
                        try
                        {
                            Gl.glClearColor(1, 0.5f, 0, 1);
                            game.BeginEye(i);
                            Gl.glClearColor(1 - i, 0, i, 1);
                            GameGl.ClearSky();
                            if (i == 0)
                                game.LogSky(i, "fixture after atmospheric clear");
                            int stencilBits;
                            Gl.glGetIntegerv(0x0D57, out stencilBits);
                            Require(stencilBits == 8, "packed stencil");
                            Game.GLFramebufferWidth = 96;
                            Game.GLFramebufferHeight = 64;
                            GLSurface.Mode2D = true;
                            GLSurface.Mode2D = false;
                            var identity = new float[16];
                            RigidPose.Identity.WriteGlMatrix(identity);
                            game.SetCamera(RigidPose.Identity, identity);
                            Gl.glEnable(0x0C11);
                            Gl.glScissor(0, 16, 32, 16);
                            Gl.glClearColor(0, 1, 0, 1);
                            Gl.glClear(0x4000);
                            Gl.glDisable(0x0C11);
                            ExpectRgb(1, 1, (byte)((1 - i) * 255), 0, (byte)(i * 255));
                            ExpectRgb(1, 30, 0, 255, 0);
                            game.EndEye(i);
                        }
                        finally { game.RestoreState(); }
                        AssertBinding(draw, desktopTarget.Texture(1));
                        var viewport = new int[4];
                        Gl.glGetIntegerv(0x0BA2, viewport);
                        Require(originalViewport.SequenceEqual(viewport), "viewport restoration");
                        var projection = new float[16];
                        Gl.glGetFloatv(0x0BA7, projection);
                        Require(projection[12] == 0.25f && projection[13] == 0.5f && projection[14] == 0.75f,
                            "matrix restoration");
                    }

                    game.SaveState();
                    try { game.Mirror(draw, 96, 64); }
                    finally { game.RestoreState(); }
                    ExpectRgb(1, 1, 0, 0, 0);
                    ExpectRgb(48, 4, 255, 0, 0);
                    ExpectRgb(48, 58, 0, 255, 0);
                    Require(Gl.glGetError() == 0, "GL state and mirror operations");
                    int maxTexture;
                    Gl.glGetIntegerv(0x0D33, out maxTexture);
                    try
                    {
                        using (new EyeTargets(maxTexture + 1, 4244, log, stencil: true)) { }
                        throw new Exception("An oversized target was accepted.");
                    }
                    catch (InvalidOperationException error)
                    {
                        Require(error.Message.Contains("4244") && error.Message.Contains("GL attachment range"),
                            "oversized allocations report dimensions and GL limits");
                    }
                    TestSubmissionErrors(game, log);
                }
            }
        }

        private static void TestSubmissionErrors(GameGl game, ProbeLog log)
        {
            var submission = game.Submission;
            IntPtr left = game.Texture(0), right = game.Texture(1);
            int oldUnit = Depth(0x84E0), oldTexture = Depth(0x8069);
            int calls = 0;
            Func<EVREye, IntPtr, EVRCompositorError> callback = (eye, texture) =>
            {
                calls++;
                Require(texture == (eye == EVREye.Eye_Left ? left : right), "per-eye submit texture");
                Gl.glBindTexture(0x0DE1, texture.ToInt32());
                if (eye == EVREye.Eye_Left)
                    return EVRCompositorError.None;
                Gl.glEnable(-1); // A real GL error for provenance, without exhausting fixture memory.
                return EVRCompositorError.TextureUsesUnsupportedFormat;
            };
            try
            {
                submission.SubmitPair(callback, left, right, 3123, 3183, log, trace: true);
                throw new Exception("A failed right submission was accepted.");
            }
            catch (InvalidOperationException error)
            {
                Require(calls == 2 && error.Message.Contains("3123x3183") &&
                    error.Message.Contains("right=TextureUsesUnsupportedFormat") && error.Message.Contains("GL error stage=right Submit"),
                    "partial submission reports the right-eye GL error and runtime result");
                Require(Depth(0x84E0) == oldUnit && Depth(0x8069) == oldTexture && Gl.glGetError() == 0,
                    "partial failure restores the original texture binding");
            }
            calls = 0;
            callback = (eye, texture) =>
            {
                calls++;
                Gl.glEnable(-1);
                return EVRCompositorError.None;
            };
            try
            {
                submission.SubmitPair(callback, left, right, 4164, 4244, log, trace: false);
                throw new Exception("A left-eye GL failure was accepted.");
            }
            catch (InvalidOperationException error)
            {
                Require(calls == 1 && error.Message.Contains("right=not attempted") &&
                    error.Message.Contains("GL error stage=left Submit"), "left GL failure skips the right submission");
            }
            calls = 0;
            Gl.glEnable(-1);
            try
            {
                submission.SubmitPair(callback, left, right, 32, 32, log, trace: false);
                throw new Exception("An existing GL error was attributed to a submission.");
            }
            catch (InvalidOperationException error)
            {
                Require(calls == 0 && error.Message.Contains("before OpenVR submission"),
                    "a preexisting GL error stops before either eye");
            }
            Require(!submission.SubmitPair((eye, texture) => EVRCompositorError.DoNotHaveFocus,
                left, right, 32, 32, log, trace: false), "clean focus loss remains recoverable");
        }

        private static void TestStockStackOverflow(ProbeLog log)
        {
            using (var desktop = new Desktop(true, log))
            {
                Game.GLFramebufferWidth = 96;
                Game.GLFramebufferHeight = 64;
                GLSurface.Mode2D = true;
                Require(Gl.glGetError() == 0, "first stock 2D setup");
                int projectionDepth = Depth(0x0BA4);
                GLSurface.Mode2D = true;
                int firstDuplicateError = Gl.glGetError();
                Require(firstDuplicateError == 0x503 || Depth(0x0BA4) > projectionDepth,
                    "stock duplicate 2D setup grows the stack or overflows");
                for (int i = 0; i < 64 && firstDuplicateError == 0; i++)
                {
                    GLSurface.Mode2D = true;
                    firstDuplicateError = Gl.glGetError();
                }
                Require(firstDuplicateError == 0x503, "stock Mode2D overflow reproduced without the VR patches");
                log.Write("Reproduced stock GL_STACK_OVERFLOW after redundant Mode2D requests | {0}", GameGl.DescribeState());
            }
        }

        private static void TestMenuTransitions(ProbeLog log)
        {
            using (var desktop = new Desktop(true, log))
            using (var gameTarget = new EyeTargets(96, 64, log))
            using (var graphics = new GameGl(32, 32, log))
            {
                gameTarget.Bind(0);
                GameGl.ValidateDesktop((int)gameTarget.FramebufferName(0), 96, 64);
                Game.GLFramebufferWidth = 96;
                Game.GLFramebufferHeight = 64;
                GLSurface.Mode2D = true;
                Gl.glMatrixMode(0x1702);
                Gl.glLoadIdentity();
                Gl.glTranslatef(0.125f, 0, 0);
                Gl.glActiveTexture(0x84C1);
                Gl.glBindTexture(0x0DE1, gameTarget.Texture(1).ToInt32());
                Gl.glEnable(0x0DE1);
                Gl.glLoadIdentity();
                Gl.glTranslatef(0.25f, 0, 0);
                Gl.glMatrixMode(0x1700);
                string baseline = GameGl.DescribeState();
                int captures = 0;
                var panel = new MenuPanel();
                var projection = new float[16];
                projection[0] = projection[5] = 1;
                projection[10] = -1.01f;
                projection[11] = -1;
                projection[14] = -0.1f;
                var left = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(-0.0335f, 0, 0));
                var right = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.0335f, 0, 0));

                for (int i = 0; i < 40; i++)
                {
                    // Mimic both engine GLSetup calls and a logical size change while already in 2D.
                    Game.GLFramebufferWidth = 80;
                    Game.GLFramebufferHeight = 50;
                    GLSurface.Mode2D = true;
                    GLSurface.Mode2D = true;
                    var viewport = new int[4];
                    var ortho = new float[16];
                    Gl.glGetIntegerv(0x0BA2, viewport);
                    Gl.glGetFloatv(0x0BA7, ortho);
                    Require(viewport[2] == 80 && viewport[3] == 50 && Math.Abs(ortho[0] - 2f / 80) < 1e-6f,
                        "logical 2D mode refresh uses new desktop dimensions");
                    Game.GLFramebufferWidth = 96;
                    Game.GLFramebufferHeight = 64;
                    GLSurface.Mode2D = true;
                    Require(GameGl.DescribeState() == baseline, "redundant Mode2D requests keep original stack depths");

                    panel.Open(RigidPose.Identity);
                    RigidPose leftPanel = panel.ViewFrom(left), rightPanel = panel.ViewFrom(right);
                    Close(leftPanel.Position, new Vector3(0.0335f, 0, -MenuPanel.Distance), "left sees fixed menu plane");
                    Close(rightPanel.Position, new Vector3(-0.0335f, 0, -MenuPanel.Distance), "right sees fixed menu plane");
                    graphics.RenderMenu(96, 64, () =>
                    {
                        captures++;
                        var pixels = new int[4];
                        var uiProjection = new float[16];
                        Gl.glGetIntegerv(0x0BA2, pixels);
                        Gl.glGetFloatv(0x0BA7, uiProjection);
                        Require(pixels[2] == 1800 && pixels[3] == 1200 &&
                            Math.Abs(uiProjection[0] - 2f / 96) < 1e-6f, "native high-resolution UI raster with logical coordinates");
                        Gl.glClearColor(1, 0, 0, 1);
                        Gl.glClear(0x4000);
                        Gl.glEnable(0x0C11);
                        Gl.glScissor(0, 600, 1800, 600);
                        Gl.glClearColor(0, 1, 0, 1);
                        Gl.glClear(0x4000);
                    });
                    for (int eye = 0; eye < 2; eye++)
                    {
                        GLSurface.Mode2D = false;
                        graphics.SaveState();
                        try
                        {
                            graphics.BeginEye(eye);
                            GLSurface.Mode2D = true;
                            graphics.DrawMenu(eye == 0 ? leftPanel : rightPanel, projection);
                            ExpectRgb(16, 14, 255, 0, 0);
                            ExpectRgb(16, 18, 0, 255, 0);
                            graphics.EndEye(eye);
                        }
                        finally
                        {
                            GLSurface.Mode2D = false;
                            graphics.RestoreState();
                            GLSurface.Mode2D = true;
                        }
                    }
                    graphics.SaveState();
                    try { graphics.Mirror((int)gameTarget.FramebufferName(0), 96, 64, menuVisible: true); }
                    finally { graphics.RestoreState(); }
                    ExpectRgb(2, 4, 255, 0, 0);
                    ExpectRgb(92, 59, 0, 255, 0);
                    panel.Close();
                    Require(!panel.Visible && captures == i + 1, "one UI capture for each stereo menu frame");
                    Require(GameGl.DescribeState() == baseline, "gameplay and menu transitions preserve GL state");
                    GameGl.Check("after repeated gameplay/menu transition");
                }
                var textureMatrix = new float[16];
                Require(Depth(0x84E0) == 0x84C1 && Gl.glIsEnabled(0x0DE1) &&
                    Depth(0x8069) == gameTarget.Texture(1).ToInt32(), "active texture unit binding and enable restored");
                Gl.glGetFloatv(0x0BA8, textureMatrix);
                Require(textureMatrix[12] == 0.25f, "unit-one texture matrix preserved");
                Gl.glActiveTexture(0x84C0);
                Gl.glGetFloatv(0x0BA8, textureMatrix);
                Require(textureMatrix[12] == 0.125f, "unit-zero texture matrix restored");

                // Fill only the fixture's client stack, then check the mod unwinds its own
                // server push when the second push fails.
                int maxClients = Depth(0x0D3B), oldServer = Depth(0x0BB0);
                for (int i = 0; i < maxClients; i++)
                    Gl.glPushClientAttrib(-1);
                try
                {
                    bool rejected = false;
                    try { graphics.SaveState(); }
                    catch (InvalidOperationException error)
                    {
                        rejected = error.Message.Contains("0x503 pushing VR client attributes");
                    }
                    Require(rejected && Depth(0x0BB0) == oldServer && Depth(0x0BB1) == maxClients,
                        "partial state-save is attributed and rolled back");
                }
                finally
                {
                    for (int i = 0; i < maxClients; i++)
                        Gl.glPopClientAttrib();
                }
                graphics.Dispose();
                Require(Depth(0x8CA6) == (int)gameTarget.FramebufferName(0),
                    "destroying VR targets leaves the game's framebuffer bound");
            }
        }

        private static void TestEngineVideoSetup(ProbeLog log, GameVr session)
        {
            using (var desktop = new Desktop(true, log))
            using (var graphics = new GameGl(32, 32, log))
            {
                Game.SDLWindow = (IntPtr)AccessTools.Field(typeof(Desktop), "window").GetValue(desktop);
                FieldInfo ownedTargets = AccessTools.Field(typeof(GameVr), "graphics");
                ownedTargets.SetValue(session, graphics);
                try
                {
                    var game = (Game)FormatterServices.GetUninitializedObject(typeof(Proteus.Game.ProteusGame));
                    AccessTools.PropertySetter(typeof(Game), "GameDataLocation")
                        .Invoke(game, new object[] { AppDomain.CurrentDomain.BaseDirectory });
                    int fbo, color, depthStencil;
                    Gl.glGenFramebuffers(1, out fbo);
                    Gl.glGenTextures(1, out color);
                    Gl.glGenTextures(1, out depthStencil);
                    Gl.glBindFramebuffer(0x8D40, fbo);
                    Gl.glBindTexture(0x0DE1, color);
                    Gl.glFramebufferTexture2D(0x8D40, 0x8CE0, 0x0DE1, color, 0);
                    Gl.glBindTexture(0x0DE1, depthStencil);
                    Gl.glFramebufferTexture2D(0x8D40, 0x821A, 0x0DE1, depthStencil, 0);
                    Game.GLFramebuffer = fbo;
                    AccessTools.Field(typeof(Game), "GLColorAttachment").SetValue(null, color);
                    AccessTools.Field(typeof(Game), "GLDepthStencilAttachment").SetValue(null, depthStencil);
                    FieldInfo width = AccessTools.Field(typeof(Game), "mScreenWidth");
                    FieldInfo height = AccessTools.Field(typeof(Game), "mScreenHeight");
                    MethodInfo setMode = AccessTools.Method(typeof(Game), "SetVideoMode");
                    MethodInfo present = AccessTools.Method(typeof(Game), "PostRender");
                    MethodInfo afterFog = AccessTools.Method(typeof(GameVr), "AfterFogSetup");
                    FieldInfo activeEye = AccessTools.Field(typeof(GameVr), "eye");
                    IntPtr left = graphics.Texture(0), right = graphics.Texture(1);
                    graphics.RenderMenu(96, 60, () => { });
                    for (int i = 0; i < 5; i++)
                    {
                        // A deliberate large windowed request is a positive control for the
                        // old size report, independently of the eye and UI attachments.
                        int w = i == 4 ? 3840 : 400 + (i / 2) * 32;
                        int h = i == 4 ? 2160 : 300 + (i / 2) * 16;
                        width.SetValue(game, w);
                        height.SetValue(game, h);
                        setMode.Invoke(game, null);
                        int windowWidth, windowHeight;
                        SDL2.SDL.SDL_GetWindowSize(Game.SDLWindow, out windowWidth, out windowHeight);
                        Require(windowWidth == w && windowHeight == h &&
                            (SDL2.SDL.SDL_GetWindowFlags(Game.SDLWindow) & 1) == 0,
                            "stock windowed resizing applies the requested SDL extent without fullscreen");
                        Require(ReferenceEquals(ownedTargets.GetValue(session), graphics) && graphics.OwnsTargetsInCurrentContext()
                            && graphics.Texture(0) == left && graphics.Texture(1) == right,
                            "original mode setup retained both eye targets and UI target");
                        GameGl.ValidateDesktop(fbo, w, h);
                        Require(Game.GLFramebufferWidth == w && Game.GLFramebufferHeight == h, "stock video mode resized desktop FBO");
                        Require(Depth(0x0BA4) == 2 && Depth(0x0BA3) == 2 && Depth(0x0BB0) == 1,
                            "stock virtual GLSetup calls preserve a single 2D level");
                        graphics.SaveState();
                        try
                        {
                            int eye = i % 2;
                            graphics.BeginEye(eye);
                            activeEye.SetValue(session, eye);
                            // Simulate the next stock fog palette after video setup reset the clear color.
                            Gl.glClearColor(0, eye, 1 - eye, 1);
                            afterFog.Invoke(null, null);
                            ExpectRgb(31, 31, 0, (byte)(eye * 255), (byte)((1 - eye) * 255));
                        }
                        finally
                        {
                            activeEye.SetValue(session, -1);
                            graphics.RestoreState();
                        }
                        present.Invoke(game, null);
                        Require(Depth(0x8CA6) == fbo, "stock desktop present rebinds the game FBO");
                        GameGl.Check("after the engine's desktop presentation");
                    }
                    TestTitlePanel(graphics, fbo);
                    // A matching context handle alone is insufficient when a target has lost an attachment.
                    graphics.SaveState();
                    try
                    {
                        graphics.BeginEye(0);
                        Gl.glFramebufferTexture2D(0x8D40, 0x8CE0, 0x0DE1, 0, 0);
                        Require(!graphics.OwnsTargetsInCurrentContext(), "same-context broken target rejected");
                    }
                    finally { graphics.RestoreState(); }
                }
                finally
                {
                    ownedTargets.SetValue(session, null);
                    Game.SDLWindow = IntPtr.Zero;
                }
            }
        }

        private static void TestTitlePanel(GameGl graphics, int fbo)
        {
            Gl.glBindFramebuffer(0x8D40, fbo);
            Gl.glClearColor(0, 0, 1, 1);
            Gl.glClear(0x4000);
            graphics.CaptureDesktop(fbo, Game.GLFramebufferWidth, Game.GLFramebufferHeight);
            var panel = new MenuPanel();
            panel.Open(RigidPose.Identity);
            var perspective = new float[16];
            perspective[0] = perspective[5] = 1;
            perspective[10] = -1.01f;
            perspective[11] = -1;
            perspective[14] = -0.1f;
            for (int index = 0; index < 2; index++)
            {
                graphics.SaveState();
                try
                {
                    graphics.BeginTitleEye(index);
                    graphics.DrawMenu(panel.ViewFrom(RigidPose.Identity), perspective);
                    ExpectRgb(16, 16, 0, 0, 255);
                }
                finally { graphics.RestoreState(); }
            }
            ExpectRgb(2, 2, 0, 0, 255);
            Require(Depth(0x8CA6) == fbo, "title panel restores the desktop target");
        }

        private static void TestRecreatedContext(ProbeLog log)
        {
            GameGl retired;
            using (var originalContext = new Desktop(true, log))
                retired = new GameGl(32, 32, log);
            using (retired)
            using (var desktop = new Desktop(true, log))
            using (var gameTarget = new EyeTargets(80, 50, log))
            using (var graphics = new GameGl(32, 32, log))
            {
                Require(!retired.OwnsTargetsInCurrentContext(), "old target ownership rejected in a replacement context");
                gameTarget.Bind(0);
                Game.GLFramebufferWidth = 80;
                Game.GLFramebufferHeight = 50;
                GLSurface.Mode2D = true;
                Require(Depth(0x0BA4) == 2 && Depth(0x0BA3) == 2 && Depth(0x0BB0) == 1,
                    "a new GL context establishes one 2D stack entry");
                GLSurface.Mode2D = false;
                GLSurface.Mode2D = false;
                Require(Depth(0x0BA4) == 1 && Depth(0x0BA3) == 1 && Depth(0x0BB0) == 0,
                    "leaving 2D twice preserves the base stack depths");
                graphics.RenderMenu(80, 50, () => { });
                GameGl.Check("recreating eye and menu resources");
            }
        }

        private static int Depth(int name)
        {
            int result;
            Gl.glGetIntegerv(name, out result);
            return result;
        }

        private static void AssertBinding(int expectedFramebuffer, IntPtr expectedTexture)
        {
            int read, draw, texture;
            Gl.glGetIntegerv(0x8CAA, out read);
            Gl.glGetIntegerv(0x8CA6, out draw);
            Gl.glGetIntegerv(0x8069, out texture);
            Require(read == expectedFramebuffer && draw == expectedFramebuffer && texture == expectedTexture.ToInt32(),
                "framebuffer and texture restoration");
        }

        private static void ExpectRgb(int x, int y, byte r, byte g, byte b)
        {
            var pixel = new byte[4];
            Gl.glReadPixels(x, y, 1, 1, 0x1908, 0x1401, pixel);
            Require(pixel[0] == r && pixel[1] == g && pixel[2] == b,
                string.Format("RGB at {0},{1}: {2}/{3}/{4}", x, y, pixel[0], pixel[1], pixel[2]));
        }

        private static void Close(Vector3 actual, Vector3 expected, string name)
        {
            Require(Vector3.Distance(actual, expected) < 0.0001f, name + " " + actual);
        }

        private static void Require(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("VR smoke check failed: " + name);
        }
    }
}
