using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.Serialization;
using System.Threading;
using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using Proteus.Game;
using Proteus.UI;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using SDL2;
using Tao.OpenGl;
using Tianxia.Drawing;
using Valve.VR;
using Wuwei.AI;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Input;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private sealed class TitleLifecycleSmoke
        {
            internal enum GenerationOutcome { Ready, QuitDuringLoad, FailedHandoff }
            private sealed class SimulatedGenerationFailure : Exception { }

            private const string PatchId = "ProteusVR.TestTitleLifecycle";
            private static TitleLifecycleSmoke current;
            private readonly ProteusGame game = Make<ProteusGame>();
            private readonly GameWorld world = Make<GameWorld>();
            private readonly Camera camera = new Camera();
            private readonly GameState_Title title = Make<GameState_Title>();
            private readonly GameState_RtGame island = Make<GameState_RtGame>();
            private readonly FiniteStateMachine<ProteusGameStateId> states = new FiniteStateMachine<ProteusGameStateId>();
            private readonly int[] submittedTextures = new int[2];
            private GameVr session;
            private int width, height, poses, eyeSubmissions, clears, completedGenerations;
            private int handoffs, desktopPresents;
            private bool experimentalRenderer;
            private int expectedSamples;
            private bool titleDrawn, workerSawSuspension, recenterKey, checkingTitleRecenter;
            private GenerationOutcome outcome;
            private ManualResetEvent workerEntered, finishWorker;
            private HmdMatrix34_t head = new HmdMatrix34_t { m0 = 1, m5 = 1, m10 = 1 };

            private GameGl Graphics { get { return Get<GameGl>(session, "graphics"); } }
            private VrControls Controls { get { return Get<VrControls>(session, "controls"); } }
            private GameTracking Tracking { get { return Get<GameTracking>(session, "tracking"); } }
            private MenuPanel TitlePanel { get { return Get<MenuPanel>(session, "title"); } }

            internal void Run(int width, int height, GenerationOutcome outcome = GenerationOutcome.Ready, bool experimentalRenderer = false,
                int msaaSamples = 0, bool sharpVegetation = false)
            {
                this.width = width;
                this.height = height;
                this.outcome = outcome;
                this.experimentalRenderer = experimentalRenderer;
                expectedSamples = msaaSamples == 1024 ? 0 : msaaSamples;
                var fixture = new Harmony(PatchId);
                using (var log = new ProbeLog("VrTitleLifecycle-" + width + "-" + outcome + "-aa" + msaaSamples + ".log"))
                using (var desktop = new Desktop(true, log, gamePixelFormat: true))
                using (var target = new EyeTargets(96, 60, log))
                {
                    session = new GameVr(log, 1f, desktopTitle: false, reuseTileBatches: experimentalRenderer,
                        reusePackedTileBatches: experimentalRenderer, useCurrentBodyYaw: experimentalRenderer,
                        fastBillboards: experimentalRenderer, useVegetationCatalog: experimentalRenderer, msaaSamples: msaaSamples,
                        sharpVegetation: sharpVegetation);
                    try
                    {
                        current = this;
                        session.InstallPatches();
                        if (width == 32 && outcome == GenerationOutcome.Ready)
                            CheckPostcardAudioReadiness();
                        ConfigureStockStandIns(fixture);
                        ConfigureRuntime();
                        Game.SDLWindow = Get<IntPtr>(desktop, "window");
                        Set(typeof(Game), null, "mKeyboard", new KeyboardStateRecorder());
                        Game.GLFramebuffer = (int)target.FramebufferName(0);
                        Game.GLFramebufferWidth = target.Width;
                        Game.GLFramebufferHeight = target.Height;
                        target.Bind(0);
                        GLSurface.Mode2D = true;

                        AssertTitleInactive("before stock title entry");
                        SwitchTo(title);
                        Require(Controls.FilterPad(Pad(Buttons.A), true).IsButtonDown(Buttons.A),
                            "cold title accepts a gamepad immediately");
                        DrawUntilTitleSubmits();
                        if (width == 32 && outcome == GenerationOutcome.Ready)
                            CheckTitleRecenter("cold title");
                        GameGl coldTargets = Graphics;
                        if (outcome != GenerationOutcome.Ready)
                            Generate();
                        else
                        {
                            for (int visit = 1; visit <= 2; visit++)
                            {
                                Generate();
                                EnterIsland(visit);
                                ReturnToTitle(visit);
                            }
                            Require(completedGenerations == 2 && Get<int>(session, "graphicsAllocations") == 3,
                                "cold title and two islands allocate one pair apiece");
                            QuitAndCheckTargets();
                        }
                        Require(!coldTargets.OwnsTargetsInCurrentContext(), "cold title targets remained released");
                        Console.WriteLine("VR title lifecycle passed at {0}x{1} per eye ({2}).", width, height, outcome);
                    }
                    finally
                    {
                        current = null;
                        fixture.UnpatchAll(fixture.Id);
                        session.Dispose();
                        Game.SDLWindow = IntPtr.Zero;
                    }
                }
            }

            private static void CheckPostcardAudioReadiness()
            {
                var island = Make<GameWorld>();
                var audio = new Proteus.Audio.Manager[4];
                audio[0] = Make<Proteus.Audio.Manager>();
                Set(island, "mAudioManagers", audio);
                Set(island, "mAudioLoaderThread", Thread.CurrentThread);
                var check = AccessTools.Method(typeof(GameWorld), "IsFinished");
                Func<bool> ready = () => (bool)check.Invoke(island, null);
                Set(island, "mGenerationFinished", true);
                Require(ready(), "new islands retain stock readiness");
                var card = Make<PostcardData>();
                card.Season = 2;
                Set(island, "mPostcardData", card);
                Require(!ready(), "spring audio alone cannot start an autumn postcard");
                audio[2] = Make<Proteus.Audio.Manager>();
                Require(ready(), "an autumn postcard does not wait for winter audio");
                Set(island, "mGenerationFinished", false);
                Require(!ready(), "audio readiness cannot finish generation early");
            }

            private void ConfigureStockStandIns(Harmony fixture)
            {
                // Use the stock state machine, worker start/join and quit. Stand in for bodies
                // that would require the game's assets, audio, or native generation libraries.
                Stub(fixture, typeof(GameState_Title), "onEnter", "SkipBody");
                Stub(fixture, typeof(GameState_Title), "onExit", "SkipBody");
                Stub(fixture, typeof(GameState_Title), "Render", "DrawStockTitle");
                Stub(fixture, typeof(GameState_RtGame), "onEnter", "SkipBody");
                Stub(fixture, typeof(GameState_RtGame), "onExit", "InsideIslandTeardown");
                Stub(fixture, typeof(GameState_RtGame), "DrawSingleEye", "DrawStockIsland");
                Stub(fixture, typeof(Game), "PostRender", "PresentStockWindow");
                Stub(fixture, typeof(GameWorld), "TickGenerationUntilFinished", "HoldWorker");
                Stub(fixture, typeof(GameWorld), "PostGeneration", "FinishGeneration");
                Stub(fixture, typeof(ProteusGame), "Shutdown", "InsideShutdown");
                fixture.Patch(AccessTools.Method(typeof(KeyboardStateRecorder), "KeyJustPressed",
                    new[] { typeof(SDL.SDL_Keycode) }), prefix: new HarmonyMethod(typeof(TitleLifecycleSmoke), "KeyJustPressed"));

                Call(title, "SetName", (ProteusGameStateId)1);
                Call(island, "SetName", (ProteusGameStateId)2);
                states.AddState(title);
                states.AddState(island);
                Set(world, "mWorldInitData", new WorldInitData(96) { WorldSeed = 1437662866 });
                Set(world, "mPlayer", Make<PlayerObject>());
                var renderer = Make<TerrainRenderer>();
                Set(renderer, "mCamera", camera);
                Set(world, "mTxRenderer", renderer);
                Set(island, "mRtWorld", world);
                Set(island, "mUI", Make<GameUi>());
                camera.Target = Wuwei.Maths.Vector3f.UnitY;
            }

            private void ConfigureRuntime()
            {
                // Supply the managed function tables used by VrSession. Submit and clear still
                // traverse the normal session code, using real GL targets in the fixture context.
                var system = Make<CVRSystem>();
                Set(system, "FnTable", new IVRSystem {
                    ShouldApplicationPause = () => false,
                    GetTrackedDeviceActivityLevel = device => EDeviceActivityLevel.k_EDeviceActivityLevel_UserInteraction,
                    GetProjectionMatrix = (eye, near, far) => new HmdMatrix44_t {
                        m0 = 1, m5 = 1, m10 = -(far + near) / (far - near), m11 = -2 * far * near / (far - near), m14 = -1
                    }
                });
                var compositor = Make<CVRCompositor>();
                Set(compositor, "FnTable", new IVRCompositor {
                    WaitGetPoses = WaitForPose,
                    Submit = Submit,
                    PostPresentHandoff = () => handoffs++,
                    ClearLastSubmittedFrame = ClearFrame,
                    GetCumulativeStats = (ref Compositor_CumulativeStats stats, uint size) => { }
                });
                var runtime = Make<VrSession>();
                Set(runtime, "system", system);
                Set(runtime, "compositor", compositor);
                Set(runtime, "poses", new TrackedDevicePose_t[1]);
                Set(runtime, "noGamePoses", new TrackedDevicePose_t[0]);
                AccessTools.PropertySetter(typeof(VrSession), "Width").Invoke(runtime, new object[] { width });
                AccessTools.PropertySetter(typeof(VrSession), "Height").Invoke(runtime, new object[] { height });
                Set(session, "vr", runtime);
                Set(session, "submitEye", (Func<EVREye, IntPtr, EVRCompositorError>)runtime.Submit);
                var offsets = Get<RigidPose[]>(session, "eyeToHead");
                var projections = Get<float[][]>(session, "optics");
                for (int i = 0; i < 2; i++)
                {
                    offsets[i] = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
                        new Vector3(i == 0 ? -0.033f : 0.033f, 0, 0));
                    projections[i] = runtime.ReadProjection((EVREye)i, 0.05f, 30f);
                }
                Set(typeof(GameVr), null, "active", session);
            }

            private EVRCompositorError WaitForPose(TrackedDevicePose_t[] render, uint renderCount,
                TrackedDevicePose_t[] gamePoses, uint gameCount)
            {
                poses++;
                render[0] = new TrackedDevicePose_t { bDeviceIsConnected = true, bPoseIsValid = true,
                    eTrackingResult = ETrackingResult.Running_OK, mDeviceToAbsoluteTracking = head };
                return EVRCompositorError.None;
            }

            private EVRCompositorError Submit(EVREye eye, ref Texture_t texture, ref VRTextureBounds_t bounds, EVRSubmitFlags flags)
            {
                int index = (int)eye;
                Require(index == eyeSubmissions % 2 && texture.handle == Graphics.Texture(index) &&
                    Gl.glIsTexture(texture.handle.ToInt32()), "each submission has the current live eye texture");
                var targets = Get<EyeTargets>(Graphics, "targets");
                Require(targets.Width == width && targets.Height == height && Graphics.Samples == expectedSamples,
                    "both eyes use the expected dimensions and effective sample count");
                int previousRead = Depth(0x8CAA);
                try
                {
                    Gl.glBindFramebuffer(0x8CA8, targets.FramebufferName(index));
                    if (!titleDrawn || !checkingTitleRecenter)
                        ExpectRgb(width / 2, height / 2, 0, (byte)(titleDrawn ? 0 : 255), (byte)(titleDrawn ? 255 : 0));
                }
                finally { Gl.glBindFramebuffer(0x8CA8, previousRead); }
                submittedTextures[index] = texture.handle.ToInt32();
                eyeSubmissions++;
                return EVRCompositorError.None;
            }

            private void ClearFrame()
            {
                foreach (int texture in submittedTextures)
                    Require(Gl.glIsTexture(texture), "compositor frame is cleared while the submitted textures are still live");
                clears++;
            }

            private void Generate()
            {
                GameGl previous = Graphics;
                int[] textures = TextureNames(previous);
                int previousClears = clears;
                using (workerEntered = new ManualResetEvent(false))
                using (finishWorker = new ManualResetEvent(false))
                {
                    try
                    {
                        Call(game, "BeginWorldGeneration", world);
                        Require(Get<bool>(session, "loading"), "generation suspends controller sampling");
                        Require(workerEntered.WaitOne(3000) && workerSawSuspension,
                            "original worker starts after title suspension and target release");
                        Require(clears == previousClears + 1, "clear last submitted title frame before generation");
                        RequireTargetsDeleted(textures);
                        AssertTitleInactive("while the generation worker is active");
                        if (outcome == GenerationOutcome.QuitDuringLoad)
                            QuitAndCheckTargets();
                    }
                    finally
                    {
                        finishWorker.Set();
                        var worker = Get<Thread>(game, "mWorldGenBackgroundWorkerThread");
                        if (worker != null)
                            Require(worker.Join(6000), "fixture generation worker exited");
                    }
                }
                AssertTitleInactive("after worker ends and before stock state transition");
                if (outcome == GenerationOutcome.Ready)
                    Call(game, "JoinWorldGenThread");
                else
                {
                    if (outcome == GenerationOutcome.FailedHandoff)
                    {
                        bool failed = false;
                        try { Call(game, "JoinWorldGenThread"); }
                        catch (System.Reflection.TargetInvocationException error)
                        {
                            if (!(error.InnerException is SimulatedGenerationFailure))
                                throw;
                            failed = true;
                        }
                        Require(failed, "simulated PostGeneration failure reaches the caller");
                        AssertTitleInactive("after failed generation handoff");
                        QuitAndCheckTargets();
                    }
                    Require(completedGenerations == 0, "incomplete generation bypasses the gameplay handoff");
                }
            }

            private void EnterIsland(int visit)
            {
                Controls.FilterPad(Pad(Buttons.Start), true);
                SwitchTo(island);
                Require(!Get<bool>(session, "loading"), "island resumes sampling");
                Require(!Controls.FilterPad(Pad(Buttons.Start), true).IsConnected &&
                    Controls.FilterPad(Pad(0), true).IsConnected, "gameplay requires release after loading");
                int before = eyeSubmissions;
                Set(session, "inputAllowed", true);
                island.Render();
                Require(eyeSubmissions == before + 2 && Graphics.OwnsTargetsInCurrentContext() && Tracking.Anchored &&
                    Get<int>(session, "stereoFrames") == visit, "stock island transition produces a fresh stereo pair");
                int previousHandoffs = handoffs, previousPresents = desktopPresents;
                bool skipMirror = visit == 2;
                Set(session, "skipDesktopSwap", skipMirror);
                Call(game, "PostRender");
                Require(desktopPresents == previousPresents + (skipMirror ? 0 : 1) &&
                    handoffs == previousHandoffs, "companion presentation keeps implicit compositor scheduling");
                if (visit == 2)
                {
                    Set(session, "inputAllowed", false);
                    previousHandoffs = handoffs;
                    island.Render();
                    Call(game, "PostRender");
                    Require(handoffs == previousHandoffs, "unfocused gameplay keeps its normal compositor path");
                    Set(session, "inputAllowed", true);
                    if (width == 32) CheckRecenterSources();
                }
            }

            private void CheckRecenterSources()
            {
                var initialHead = head;
                var targetHead = new HmdMatrix34_t { m2 = -1, m3 = -0.4f, m5 = 1, m7 = 1.7f, m8 = 1, m11 = 0.3f };
                var anchor = RigidPose.FromOpenVr(initialHead);
                var pose = RigidPose.FromOpenVr(targetHead);
                var neutral = new MotionSample { Active = 0x7FF };
                var sticks = neutral;
                sticks.LeftStick = sticks.RightStick = true;
                var dedicated = neutral;
                dedicated.Recenter = true;
                var eyeOrigin = new Vector3(10, 15, 0.33f);
                RigidPose keyboard = default(RigidPose);
                foreach (string source in new[] { "F3", "gamepad chord", "motion chord", "dedicated motion action" })
                {
                    Tracking.TryAnchor(anchor);
                    double now = Get<Stopwatch>(session, "clock").Elapsed.TotalSeconds;
                    double start = now - 0.7;
                    Controls.Sample(Pad(0), neutral, true, true, true, start);
                    Controls.ObserveRecenter(true, start);
                    Controls.TakeMotionRecenter(true, start);
                    switch (source)
                    {
                        case "F3":
                            recenterKey = true;
                            break;
                        case "gamepad chord":
                            Controls.Sample(Pad(Buttons.LeftStick | Buttons.RightStick), neutral, true, true, true, start);
                            Require(!Controls.ObserveRecenter(true, start), "gamepad hold starts before capture");
                            break;
                        case "motion chord":
                            Controls.Sample(Pad(0), sticks, true, true, true, start);
                            Require(Controls.TakeMotionRecenter(true, start) == null, "motion hold starts before capture");
                            break;
                        case "dedicated motion action":
                            Controls.Sample(Pad(0), dedicated, true, true, true, now);
                            break;
                    }
                    head = targetHead;
                    island.Render();
                    Call(game, "PostRender");
                    recenterKey = false;
                    Close(Tracking.ReferencePosition, pose.Position, source + " captures the current rendered HMD position");
                    RigidPose view = Tracking.HeadInWorld(pose, eyeOrigin, Vector3.UnitY);
                    if (source == "F3") keyboard = view;
                    Close(view.Position, keyboard.Position, source + " has F3 position");
                    Close(view.X, keyboard.X, source + " has F3 right basis");
                    Close(view.Y, keyboard.Y, source + " has F3 up basis");
                    Close(view.Z, keyboard.Z, source + " has F3 heading");
                }
                head = initialHead;
                Controls.Sample(Pad(0), dedicated, true, true, true, 0);
                island.Render();
                Call(game, "PostRender");
                Close(Tracking.ReferencePosition, pose.Position, "held dedicated action does not follow the head");
            }

            private void ReturnToTitle(int visit)
            {
                GameGl islandTargets = Graphics;
                islandTargets.RenderMenu(96, 60, () => { });
                EyeTargets pauseCapture = Get<EyeTargets>(islandTargets, "menu");
                MenuPanel pause = Get<MenuPanel>(session, "menu");
                pause.Open(RigidPose.Identity);
                // Turn 90 degrees and move away from the island tracking origin.
                head = new HmdMatrix34_t { m2 = 1, m3 = visit, m5 = 1, m7 = 1.4f, m8 = -1, m11 = visit * -0.75f };
                Controls.FilterPad(Pad(Buttons.A | Buttons.LeftStick | Buttons.RightStick), true);
                int previousClears = clears;
                SwitchTo(title);
                Require(clears == previousClears + 1 && !Tracking.Anchored && !pause.Visible && !TitlePanel.Visible,
                    "island teardown clears the submitted frame and resets its tracking and menu");
                Require(!Controls.FilterPad(Pad(Buttons.A), true).IsConnected &&
                    Controls.FilterPad(Pad(0), true).IsConnected && Controls.FilterPad(Pad(Buttons.A), true).IsConnected,
                    "returning title ignores the held action until release");
                DrawUntilTitleSubmits();
                Close(TitlePanel.ViewFrom(RigidPose.FromOpenVr(head)).Position, new Vector3(0, 0, -MenuPanel.Distance),
                    "returned panel is centered from the new head pose");
                EyeTargets titleCapture = Get<EyeTargets>(Graphics, "menu");
                Require(ReferenceEquals(Graphics, islandTargets) && !ReferenceEquals(titleCapture, pauseCapture) &&
                    titleCapture.Width == Game.GLFramebufferWidth && titleCapture.Height == Game.GLFramebufferHeight,
                    "returned title reuses the valid eye targets and replaces the resized pause capture");
                if (width == 32 && visit == 1)
                    CheckTitleRecenter("returned title");
            }

            private void CheckTitleRecenter(string stage)
            {
                bool wasAllowed = Get<bool>(session, "inputAllowed");
                Set(session, "inputAllowed", true);
                checkingTitleRecenter = true; // The panel is deliberately moved outside the centre pixel.
                var original = head;
                var originalPanel = TitlePanel.ViewFrom(RigidPose.Identity);
                var target = new HmdMatrix34_t { m2 = -1, m3 = -0.4f, m5 = 1, m7 = 1.7f, m8 = 1, m11 = 0.3f };
                head = target;
                recenterKey = true;
                title.Render();
                recenterKey = false;
                RigidPose keyboard = TitlePanel.ViewFrom(RigidPose.Identity);
                Close(TitlePanel.ViewFrom(RigidPose.FromOpenVr(target)).Position, new Vector3(0, 0, -MenuPanel.Distance),
                    stage + ": F3 centers the panel in front of the current head");

                head = original;
                recenterKey = true;
                title.Render();
                recenterKey = false;
                var neutral = new MotionSample { Active = 0x71F };
                var sticks = neutral;
                sticks.LeftStick = sticks.RightStick = true;
                Controls.Sample(Pad(0), neutral, true, false, false, 0);
                title.Render();
                var pressed = Controls.Sample(Pad(0), sticks, true, false, false, 0);
                head = target;
                title.Render();
                Close(TitlePanel.ViewFrom(RigidPose.Identity).Position, originalPanel.Position,
                    stage + ": the first stick sample does not recenter");
                Thread.Sleep((int)(VrControls.RecenterHoldSeconds * 1000) + 40);
                title.Render();
                RigidPose motion = TitlePanel.ViewFrom(RigidPose.Identity);
                Close(motion.Position, keyboard.Position, stage + ": the hold uses F3's panel position");
                Close(motion.X, keyboard.X, stage + ": the hold uses F3's panel right basis");
                Close(motion.Y, keyboard.Y, stage + ": the hold uses F3's panel up basis");
                Close(motion.Z, keyboard.Z, stage + ": the hold uses F3's panel heading");
                head = original;
                title.Render();
                Close(TitlePanel.ViewFrom(RigidPose.Identity).Position, keyboard.Position,
                    stage + ": the held chord does not follow the head");
                var released = Controls.Sample(Pad(0), neutral, true, false, false, 0);
                foreach (Buttons button in new[] { Buttons.LeftShoulder, Buttons.RightShoulder })
                    Require(!pressed.IsButtonDown(button) && !released.IsButtonDown(button), stage + ": the chord does not page");
                checkingTitleRecenter = false;
                Set(session, "inputAllowed", wasAllowed);
            }

            private void DrawUntilTitleSubmits()
            {
                int before = eyeSubmissions;
                title.Render();
                Require(eyeSubmissions == before && !TitlePanel.Visible, "title waits for a stable head pose on each entry");
                var wait = Stopwatch.StartNew();
                while (eyeSubmissions == before && wait.ElapsedMilliseconds < 3000)
                {
                    Thread.Sleep(80);
                    title.Render();
                }
                Require(eyeSubmissions == before + 2 && TitlePanel.Visible && Graphics.OwnsTargetsInCurrentContext(),
                    "title entry submits both freshly captured eyes");
                GameGl targets = Graphics;
                EyeTargets capture = Get<EyeTargets>(targets, "menu");
                title.Render();
                Require(eyeSubmissions == before + 4 && ReferenceEquals(Graphics, targets) &&
                    ReferenceEquals(Get<EyeTargets>(targets, "menu"), capture), "consecutive title frames retain targets");
                int previousHandoffs = handoffs;
                Call(game, "PostRender");
                Require(handoffs == previousHandoffs, "title keeps its normal compositor path");
            }

            private void QuitAndCheckTargets()
            {
                int[] textures = Graphics == null ? new int[0] : TextureNames(Graphics);
                Call(game, "Quit");
                Require(Get<bool>(session, "closed"), "quit closes the session before engine shutdown");
                RequireTargetsDeleted(textures);
            }

            private void AssertTitleInactive(string stage)
            {
                int before = poses, pairsBefore = eyeSubmissions;
                GameGl targets = Graphics;
                title.Render();
                Require(poses == before && eyeSubmissions == pairsBefore && ReferenceEquals(Graphics, targets),
                    "no VR title rendering " + stage);
            }

            private void SwitchTo(GameState state) { Call(states, "Transition", state.Name); }

            private static bool SkipBody() { return false; }

            private static bool KeyJustPressed(SDL.SDL_Keycode __0, ref bool __result)
            {
                __result = current.recenterKey && __0 == SDL.SDL_Keycode.SDLK_F3;
                return false;
            }

            private static bool PresentStockWindow()
            {
                current.desktopPresents++;
                return false;
            }

            private static bool DrawStockTitle()
            {
                current.titleDrawn = true;
                Gl.glClearColor(0, 0, 1, 1);
                Gl.glClear(0x4000);
                return false;
            }

            private static bool DrawStockIsland()
            {
                current.titleDrawn = false;
                GLSurface.Mode2D = false;
                current.camera.SetUpProjectionNearAndFar(0.05f, 140f);
                Gl.glClearColor(0, 1, 0, 1);
                Gl.glClear(0x4000);
                return false;
            }

            private static bool HoldWorker()
            {
                current.workerSawSuspension = Get<GameState_Title>(current.session, "titleState") == null && current.Graphics == null;
                current.workerEntered.Set();
                current.finishWorker.WaitOne(5000);
                return false;
            }

            private static bool FinishGeneration()
            {
                if (current.outcome == GenerationOutcome.FailedHandoff)
                    throw new SimulatedGenerationFailure();
                current.completedGenerations++;
                return false;
            }

            private static bool InsideIslandTeardown()
            {
                current.AssertTitleInactive("inside stock island teardown");
                return false;
            }

            private static bool InsideShutdown()
            {
                current.AssertTitleInactive("inside stock shutdown");
                return false;
            }

            private static int[] TextureNames(GameGl targets)
            {
                return new[] { targets.Texture(0).ToInt32(), targets.Texture(1).ToInt32(),
                    Get<EyeTargets>(targets, "menu").Texture(0).ToInt32() };
            }

            private static void RequireTargetsDeleted(int[] textures)
            {
                foreach (int texture in textures)
                    Require(!Gl.glIsTexture(texture), "retired eye or capture texture was deleted");
            }

            private static void Stub(Harmony fixture, Type type, string method, string prefix)
            {
                fixture.Patch(AccessTools.Method(type, method, Type.EmptyTypes),
                    prefix: new HarmonyMethod(typeof(TitleLifecycleSmoke), prefix) { priority = Priority.Last });
            }

            private static T Make<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
            private static T Get<T>(object target, string field)
            {
                return (T)AccessTools.Field(target.GetType(), field).GetValue(target);
            }
            private static void Set(object target, string field, object value) { Set(target.GetType(), target, field, value); }
            private static void Set(Type type, object target, string field, object value)
            {
                AccessTools.Field(type, field).SetValue(target, value);
            }
            private static void Call(object target, string method, params object[] args)
            {
                AccessTools.Method(target.GetType(), method).Invoke(target, args);
            }
        }
    }
}
