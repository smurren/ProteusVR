using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using PlayerIndex = Microsoft.Xna.Framework.PlayerIndex;
using Proteus.Game;
using Proteus.UI;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using SDL2;
using Tao.OpenGl;
using Tianxia.Drawing;
using Valve.VR;
using Wuwei.Drawing;
using Wuwei.Maths;
using EngineGame = Wuwei.Core.Game;

[assembly: InternalsVisibleTo("ProteusVR.VRSmoke")]

namespace ProteusVR
{
    public sealed class GameVr : IDisposable
    {
        private const string PatchId = "ProteusVR.InGameOpenVr";
        private const string CanopyPitchStrengthVariable = "PROTEUSVR_CANOPY_PITCH_STRENGTH";
        private const string CanopyVirtualCenterStrengthVariable = "PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH";
        private const float DefaultCanopyPitchStrength = 0.20f;
        private const float DefaultCanopyVirtualCenterStrength = 0f;
        private const float StockTrunkAtlasMargin = 0.01f;
        private const float MultisampleAtlasMargin = 0.25f;
        private const float StockTowerAtlasMargin = 0.001f;
        [ThreadStatic] private static bool celestialDiscDraw;
        private bool towerAtlasPatched;
        private readonly ProbeLog log;
        private readonly float resolutionScale;
        internal const string MsaaVariable = "PROTEUSVR_MSAA";
        internal const string SharpVegetationVariable = "PROTEUSVR_SHARP_VEGETATION";
        private readonly VegetationSampling sampling;
        private readonly int msaaSamples;
        private readonly float canopyPitchStrength;
        internal readonly float CanopyVirtualCenterStrength;
        private bool UseAdaptiveCanopy { get { return CanopyVirtualCenterStrength == 0f; } }
        private readonly bool desktopTitle, useCurrentBodyYaw;
        internal const string CurrentBodyYawVariable = "PROTEUSVR_CURRENT_BODY_YAW";
        private PlayerObject turnedPlayer;
        private int turnCalls;
        private float yawBeforeRotation, yawAfterRotation;
        private readonly VrProfile profile;
        private readonly VrBenchmark benchmark;
        private readonly VrStallTrace stallTrace;
        private readonly VegetationReplay vegetation;
        private readonly TileBatchReplay tileBatches;
        private readonly Harmony harmony = new Harmony(PatchId);
        private readonly GameTracking tracking = new GameTracking();
        private readonly TileVisibility visibleTiles = new TileVisibility();
        private Func<float> drawDistance;
        private readonly VrControls controls = new VrControls();
        private uint processId;
        private bool dashboardActive, gameplayBlocked, inputAllowed, resetTurnSmoothing, loading;
        private string inputBlockReason;
        private readonly MenuPanel menu = new MenuPanel();
        private readonly MenuPanel title = new MenuPanel();
        private readonly TitleAlignment titleAlignment = new TitleAlignment();
        private readonly RenderRandom random = new RenderRandom();
        private readonly RigidPose[] eyeToHead = new RigidPose[2];
        private readonly float[][] optics = new float[2][];
        private readonly ProjectionCache[,] projections = new ProjectionCache[2, 2];
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly FieldInfo worldField = AccessTools.Field(typeof(GameState_RtGame), "mRtWorld");
        private readonly FieldInfo uiField = AccessTools.Field(typeof(GameState_RtGame), "mUI");
        private readonly FieldInfo postcardRack = AccessTools.Field(typeof(GameState_Title), "mPostcardRack");
        private readonly FieldInfo postcardWorker = AccessTools.Field(typeof(PostcardRack), "mWorkerThread");
        private readonly FieldInfo mode2DField = AccessTools.Field(typeof(GLSurface), "mode2D");
        private readonly FieldInfo camDir = AccessTools.Field(typeof(PlayerObject), "mCamDir");
        private readonly FieldInfo ahead = AccessTools.Field(typeof(PlayerObject), "mAheadVec");
        private readonly FieldInfo right = AccessTools.Field(typeof(PlayerObject), "mRightVec");
        private readonly FieldInfo lookAt = AccessTools.Field(typeof(Camera), "mLookAtMode");
        private readonly MethodInfo drawMethod = AccessTools.Method(typeof(GameState_RtGame), "DrawSingleEye");
        private readonly MethodInfo menuDrawMethod = AccessTools.Method(typeof(GameUi), "Draw");
        [ThreadStatic] private static GameVr active;
        private static ProbeLog loadingLog;
        private VrSession vr;
        private Func<EVREye, IntPtr, EVRCompositorError> submitEye;
        private GameGl graphics;
        private GameState_RtGame state;
        private GameState_Title titleState;
        private GameUi ui;
        private Action draw, drawMenu, stockMenuDraw;
        private Camera camera;
        private Vector3 canopyEye;
        private Vector3f cloudEyeOrigin;
        private HerbTweakDraw herbTweakDraw;
        private RigidPose inverseEye;
        private Vector3f celestialEyeOffset;
        private float horizonReach;
        private Exception failure;
        private int eye = -1, projectionsThisEye, stereoFrames, eyeDraws, updates, statusChanges, samples;
        private int mirrorWidth, mirrorHeight;
        private IntPtr modeContext;
        private int videoChanges;
        private bool checkModeChange, desktopFrameLogged;
        private bool desktopDirty, anchorPromptLogged, titlePromptLogged, firstTitlePair;
        private int generationRequests, titleEntries;
        private int titlePairs, transitionMessages, submittedPairs;
        private int renderAttempts, graphicsAllocations;
        private bool traceNextSubmit;
        private bool sampleSky;
        private bool? titleInputFocus;
        private long lastSuccess;
        private bool awaitingTransitionSubmit;
        private RigidPose trackingHead;
        private Vector3f? interactionForward;
        private Vector3 interactionHorizontalForward;
        private readonly Action<EVREventType> focusEvent;
        private double nextSample, firstSubmit, lastSubmit, cpuMs, waitMs, pausedSince = -1;
        private bool skipDesktopSwap, stereoDrewThisFrame, closed;
        private string trackingStatus;
        private Vector3 lastTrackedPosition;
        private double lastTrackedAt = -1;
        private bool trackingInterrupted;
        private int positionJumpReports;

        private struct ProjectionCache
        {
            internal float Near, Far;
            internal float[] Matrix;
        }

        private struct HerbTweakDraw
        {
            internal WorldObject Herb;
            internal Vector3f Anchor, Right;
        }

        private struct WindowGeometry
        {
            internal int X, Y, Width, Height, DrawableWidth, DrawableHeight, Display, FramebufferWidth, FramebufferHeight;
            internal SDL.SDL_WindowFlags Flags;

            internal static WindowGeometry Read(IntPtr window)
            {
                var geometry = new WindowGeometry();
                SDL.SDL_GetWindowPosition(window, out geometry.X, out geometry.Y);
                SDL.SDL_GetWindowSize(window, out geometry.Width, out geometry.Height);
                GameGl.SDL_GL_GetDrawableSize(window, out geometry.DrawableWidth, out geometry.DrawableHeight);
                geometry.Flags = (SDL.SDL_WindowFlags)SDL.SDL_GetWindowFlags(window);
                geometry.Display = SDL.SDL_GetWindowDisplayIndex(window);
                geometry.FramebufferWidth = EngineGame.GLFramebufferWidth;
                geometry.FramebufferHeight = EngineGame.GLFramebufferHeight;
                return geometry;
            }
        }

        internal GameVr(ProbeLog log, float resolutionScale, bool profileEnabled = false, bool desktopTitle = false,
            float canopyPitchStrength = DefaultCanopyPitchStrength,
            float canopyVirtualCenterStrength = DefaultCanopyVirtualCenterStrength, bool reuseVegetation = false,
            bool reuseTileBatches = false, bool reusePackedTileBatches = false, bool useCurrentBodyYaw = false,
            bool fastBillboards = false, bool traceStalls = false, bool useVegetationCatalog = false,
            int msaaSamples = 0, bool sharpVegetation = false)
        {
            this.log = log;
            this.resolutionScale = resolutionScale;
            this.msaaSamples = msaaSamples;
            sampling = sharpVegetation ? new VegetationSampling() : null;
            this.canopyPitchStrength = canopyPitchStrength;
            CanopyVirtualCenterStrength = canopyVirtualCenterStrength;
            this.desktopTitle = desktopTitle;
            this.useCurrentBodyYaw = useCurrentBodyYaw;
            profile = profileEnabled ? new VrProfile() : null;
            benchmark = profileEnabled ? new VrBenchmark(log) : null;
            stallTrace = profileEnabled && traceStalls ? new VrStallTrace() : null;
            vegetation = reuseVegetation && !reuseTileBatches ? new VegetationReplay() : null;
            tileBatches = reuseTileBatches ? new TileBatchReplay(reusePackedTileBatches, fastBillboards, useVegetationCatalog) : null;
            random.Profile = profile;
            focusEvent = ReportFocusEvent;
        }

        public static IDisposable Start(float resolutionScale, bool profileEnabled, bool desktopTitle, bool enableMotion)
        {
            float canopyPitchStrength = ParseCanopyPitchStrength(Environment.GetEnvironmentVariable(CanopyPitchStrengthVariable));
            float canopyVirtualCenterStrength = ParseCanopyVirtualCenterStrength(
                Environment.GetEnvironmentVariable(CanopyVirtualCenterStrengthVariable));
            bool reuseVegetation = Environment.GetEnvironmentVariable(VegetationReplay.EnvironmentVariable) == "1";
            bool fastBillboards = Environment.GetEnvironmentVariable(PackedTileBatches.FastBillboardsVariable) == "1";
            bool useVegetationCatalog = fastBillboards && Environment.GetEnvironmentVariable(VegetationTileCatalog.EnvironmentVariable) == "1";
            bool reusePackedTileBatches = fastBillboards || Environment.GetEnvironmentVariable(PackedTileBatches.EnvironmentVariable) == "1";
            bool reuseTileBatches = reusePackedTileBatches || Environment.GetEnvironmentVariable(TileBatchReplay.EnvironmentVariable) == "1";
            bool useCurrentBodyYaw = Environment.GetEnvironmentVariable(CurrentBodyYawVariable) == "1";
            bool traceStalls = Environment.GetEnvironmentVariable(VrStallTrace.EnvironmentVariable) == "1";
            var log = new ProbeLog("ProteusVR-VR.log");
            GameVr gameVr = null;
            try
            {
                log.Write("Canopy pitch strength (development): {0:R}", canopyPitchStrength);
                log.Write("Canopy virtual-center strength (development): {0:R}", canopyVirtualCenterStrength);
                log.Write("Canopy orientation | {0}", canopyVirtualCenterStrength == 0f ? "Adaptive" : "Independent (virtual centers)");
                string aa = Environment.GetEnvironmentVariable(MsaaVariable);
                int samples = 0;
                if (!string.IsNullOrEmpty(aa) && (!int.TryParse(aa, NumberStyles.None, CultureInfo.InvariantCulture, out samples) ||
                    (samples != 0 && samples != 2 && samples != 4)))
                {
                    log.Write("Unsupported {0} value '{1}'. Use 0, 2 or 4. MSAA disabled.", MsaaVariable, aa);
                    samples = 0;
                }
                bool sharpVegetation = Environment.GetEnvironmentVariable(SharpVegetationVariable) == "1";
                if (sharpVegetation && samples != 4)
                    log.Write("Vegetation AA | stock fallback | sharp vegetation requires requesting 4x MSAA");
                VerifyFiles();
                OpenGlSubmission.ReportMemory(log, "VR bootstrap before Harmony patches and OpenVR initialization");
                gameVr = new GameVr(log, resolutionScale, profileEnabled, desktopTitle, canopyPitchStrength,
                    canopyVirtualCenterStrength, reuseVegetation, reuseTileBatches, reusePackedTileBatches, useCurrentBodyYaw,
                    fastBillboards, traceStalls, useVegetationCatalog, samples, sharpVegetation && samples == 4);
                using (Process process = Process.GetCurrentProcess())
                    gameVr.processId = (uint)process.Id;
                gameVr.InstallPatches();
                log.Write("OpenVR startup deadline 20 seconds | pinned Valve v2.5.1 Win32 | restart SteamVR if startup stalls.");
                StartupDeadline.Run(20000, log, () =>
                {
                    WindowsContext.ReportNamespace(log);
                    if (!enableMotion) log.Write("SteamVR motion input disabled | check portable input files and setup log.");
                    gameVr.vr = new VrSession(EVRApplicationType.VRApplication_Scene, true, log, enableMotion);
                    gameVr.submitEye = gameVr.vr.Submit;
                    if (gameVr.vr.Width <= 0 || gameVr.vr.Height <= 0)
                        throw new InvalidOperationException("SteamVR returned invalid eye target dimensions.");
                    for (int i = 0; i < 2; i++)
                    {
                        VrSession.EyeView calibration = gameVr.vr.ReadEye((EVREye)i, log);
                        gameVr.eyeToHead[i] = calibration.EyeToHead;
                        gameVr.optics[i] = calibration.Projection;
                    }
                    return true;
                });
                active = gameVr;
                Volatile.Write(ref loadingLog, log);
                log.Write("Path: original DrawSingleEye twice, with a stereoscopic Proteus menu panel | scale={0:P0}",
                    resolutionScale);
                log.Write("Title presentation: {0} | sampled profiling={1}", desktopTitle ? "desktop fallback" : "headset panel",
                    profileEnabled);
                if (profileEnabled)
                    log.Write("Benchmark: press Insert during active gameplay to capture {0} seconds.", VrBenchmark.Seconds);
                log.Write("Vegetation reuse enabled: {0}", gameVr.vegetation != null);
                log.Write("Tile batch reuse enabled: {0}", gameVr.tileBatches != null);
                log.Write("Packed tile batch reuse enabled: {0}", reusePackedTileBatches);
                log.Write("Current body yaw enabled: {0}", useCurrentBodyYaw);
                log.Write("Fast tile billboards enabled: {0}", fastBillboards);
                log.Write("Vegetation tile catalog enabled: {0}", gameVr.tileBatches != null && gameVr.tileBatches.UsesCatalog);
                log.Write("Session stall trace enabled: {0}", gameVr.stallTrace != null);
                log.Write("VR controls | F3 or a Sense L3 + R3 hold recenters the VR title panel or island view.");
                log.Write("VR controls | The island also supports gamepad L3 + R3 and bound SteamVR Recenter.");
                log.Write("Sense | Options tap opens or closes the island menu. Options hold resets Sony's tracking origin.");
                return gameVr;
            }
            catch (Exception error)
            {
                log.Write("VR startup failed | {0}", error);
                if (gameVr == null)
                    log.Dispose();
                else
                    gameVr.Dispose();
                throw new InvalidOperationException(
                    "VR startup failed. See ProteusVR-VR.log. Restart SteamVR normally if OpenVR initialization failed.", error);
            }
        }

        internal static float ParseCanopyPitchStrength(string value)
        {
            return ParseCanopyStrength(value, CanopyPitchStrengthVariable, DefaultCanopyPitchStrength);
        }

        internal static float ParseCanopyVirtualCenterStrength(string value)
        {
            return ParseCanopyStrength(value, CanopyVirtualCenterStrengthVariable, DefaultCanopyVirtualCenterStrength);
        }

        private static float ParseCanopyStrength(string value, string variable, float defaultStrength)
        {
            if (value == null)
                return defaultStrength;

            float setting;
            if (!float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out setting) ||
                !(setting >= 0f && setting <= 1f))
                throw new ArgumentException(variable + " must be a decimal from 0 to 1.");
            return setting;
        }

        private static void VerifyFiles()
        {
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            VerifyFile(directory, "Proteus.exe", "6504F1A8ED233DA43F71B4B765D22A515B47B2F94F776625074A5BEE83B780EC");
            VerifyFile(directory, "Wuwei.dll", "5762E1D344776986B672911EB729FD5137D737B4161460540FBB3C0A7EC1C418");
            VerifyFile(directory, "Tianxia.dll", "C90DB66F5DDE6A61631B6BD527C38B82B5B8297C0C4C8179244260883CFAC2FC");
            VerifyFile(directory, "openvr_api.dll", "6FED734924B4B38FAA6417A6C711E3A78D1B162B1FD3042B7D9908EC8D41D2B5");
        }

        private static void VerifyFile(string directory, string name, string expected)
        {
            using (var file = File.OpenRead(Path.Combine(directory, name)))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                    throw new InvalidOperationException("VR requires the verified build of " + name + ".");
            }
        }

        internal void InstallPatches()
        {
            if (worldField == null || uiField == null || mode2DField == null || camDir == null ||
                ahead == null || right == null || lookAt == null || drawMethod == null || menuDrawMethod == null ||
                (!desktopTitle && (postcardRack == null || postcardWorker == null)))
                throw new MissingMemberException("Proteus game camera or draw bindings changed.");
            Patch(typeof(EngineGame), "OnTick", prefix: "TickPrefix", postfix: profile == null ? null : "TickPostfix",
                transpiler: new HarmonyMethod(typeof(GameVr), "SampleGamepad"));
            Patch(typeof(PlayerObject), "GetPlayerInputMove", prefix: "MovementPrefix");
            Patch(typeof(PlayerObject), "DoPlayerInputRotate", prefix: "RotationPrefix",
                postfix: useCurrentBodyYaw ? "RotationPostfix" : null);
            Patch(typeof(EngineGame), "Initialise", prefix: "ContextCreationPrefix");
            Patch(typeof(EngineGame), "Quit", prefix: "QuitPrefix");
            Patch(typeof(EngineGame), "SetVideoMode", prefix: "VideoModePrefix", postfix: "VideoModePostfix");
            Patch(typeof(EngineGame), "PostRender", prefix: "PresentPrefix", postfix: "PresentPostfix",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseDrawableDimensions"));
            Patch(typeof(GameState_RtGame), "Render", prefix: "RenderPrefix");
            Patch(typeof(GameState_RtGame), "Update", prefix: "UpdatePrefix", postfix: "UpdatePostfix");
            Patch(typeof(ProteusGame), "BeginWorldGeneration", prefix: "BeforeWorldGeneration");
            Patch(typeof(GameWorld), "IsFinished", postfix: "CheckPostcardAudioReady");
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.LuaHelper", true), "InitLua",
                transpiler: new HarmonyMethod(typeof(GameVr), "LogOriginalLuaFailure"));
            if (!desktopTitle)
            {
                Patch(typeof(GameState_Title), "onEnter", postfix: "TitleEnterPostfix");
                Patch(typeof(GameState_Title), "Render", postfix: "TitlePostfix");
                Patch(typeof(GameState_RtGame), "onEnter", postfix: "WorldEnterPostfix");
            }
            Patch(typeof(GameState_RtGame), "onExit", prefix: "WorldExitPrefix");
            Patch(typeof(GameState_RtGame), "DrawCrosshair", prefix: "CrosshairPrefix");
            Patch(typeof(Camera), "SetUpProjectionNearAndFar", prefix: "CameraPrefix",
                arguments: new[] { typeof(float), typeof(float) });
            Patch(typeof(GLSurface), "set_Mode2D", prefix: "ModePrefix", postfix: "ModePostfix");
            Patch(typeof(GameUi), "Draw", prefix: "MenuDrawPrefix");
            Patch(typeof(ViewMatrices), "StoreMatrices", prefix: "MatricesPrefix");
            if (sampling != null)
                VegetationSampling.Install(harmony);
            if (UseAdaptiveCanopy)
                AdaptiveCanopy.Install(harmony);
            Patch(TreeCanopyFacing.TreeType, "DrawCanopy", prefix: "GetTreePitch",
                transpiler: UseAdaptiveCanopy
                    ? new HarmonyMethod(typeof(AdaptiveCanopy), "HoistBasis")
                    : new HarmonyMethod(typeof(TreeCanopyFacing), "UseClumpFacing"));
            if (msaaSamples != 0)
            {
                Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.PgTrunkData", true), "Draw",
                    transpiler: new HarmonyMethod(typeof(GameVr), "InsetMultisampleTrunkAtlas"));
                Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.SimpleBB", true), "Draw",
                    arguments: new[] { typeof(Wuwei.Core.ColorF), typeof(System.Drawing.Rectangle), typeof(Wuwei.Filing.TextureHandle),
                        typeof(Vector3f), typeof(float), typeof(float), typeof(Vector3f), typeof(Vector3f) },
                    transpiler: new HarmonyMethod(typeof(GameVr), "InsetMultisampleSpiritHeadTop"));
            }
            var herb = typeof(GameWorld).Assembly.GetType("Proteus.World.Herb", true);
            var herbRight = new HarmonyMethod(typeof(GameVr), "UseHerbRight");
            Patch(herb, "Draw", prefix: "BeginHerbDraw", transpiler: herbRight, finalizer: "EndHerbDraw");
            Patch(herb, "DrawHerb", transpiler: herbRight);
            if (vegetation != null)
            {
                Patch(TreeCanopyFacing.TreeType, "DrawCanopy", prefix: "ReplayCanopy", postfix: "CaptureCanopyCutoff");
                Patch(herb, "DrawHerb", prefix: "ReplayHerb", postfix: "FinishHerbCapture");
                Patch(typeof(Batcher), "Draw",
                    transpiler: new HarmonyMethod(typeof(VegetationReplay), "CaptureBlitter"),
                    arguments: new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(Wuwei.Core.ColorF[]) });
            }
            Patch(typeof(RealtimeObjectManager), "Render",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedTileVisibility"));
            if (tileBatches != null)
            {
                if (tileBatches.UsesCatalog)
                    harmony.Patch(AccessTools.Method(typeof(MapTile), "InstantiateObjects"),
                        postfix: new HarmonyMethod(typeof(VegetationTileCatalog), "Invalidate"));
                Patch(typeof(RealtimeObjectManager), "Render",
                    transpiler: new HarmonyMethod(typeof(TileBatchReplay), "ReplayActiveTiles"));
                var capture = new HarmonyMethod(typeof(TileBatchReplay), "CaptureBlitter");
                Patch(typeof(Batcher), "Draw", transpiler: capture,
                    arguments: new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(Wuwei.Core.ColorF[]) });
                Patch(typeof(Batcher), "Draw", transpiler: capture,
                    arguments: new[] { typeof(Wuwei.Filing.TextureHandle), typeof(Vector3f[]), typeof(Vector2f[]), typeof(Wuwei.Core.ColorF) });
                if (tileBatches.UsesPacked)
                {
                    Patch(herb, "DrawHerb",
                        transpiler: new HarmonyMethod(typeof(PackedTileBatches), "UsePreparedHerbVisibility"));
                    harmony.Patch(AccessTools.Method(typeof(Batcher), "Draw",
                        new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(Wuwei.Core.ColorF[]) }),
                        prefix: new HarmonyMethod(typeof(TileBatchReplay), "BeforeArrayBatch"));
                    harmony.Patch(AccessTools.Method(typeof(Batcher), "Draw",
                        new[] { typeof(Wuwei.Filing.TextureHandle), typeof(Vector3f[]), typeof(Vector2f[]), typeof(Wuwei.Core.ColorF) }),
                        prefix: new HarmonyMethod(typeof(TileBatchReplay), "BeforeUniformBatch"));
                    harmony.Patch(AccessTools.Method(typeof(Blitter), "Flush"),
                        prefix: new HarmonyMethod(typeof(TileBatchReplay), "BeforeBlitterFlush"));
                    if (tileBatches.UsesFastBillboards)
                    {
                        Patch(herb, "DrawHerb", transpiler: new HarmonyMethod(typeof(PackedTileBatches), "UsePreparedHerbBasis"));
                        harmony.Patch(AccessTools.Method(typeof(GameWorld).Assembly.GetType("Proteus.World.SimpleBB", true), "DrawBottomAnchor"),
                            prefix: new HarmonyMethod(typeof(TileBatchReplay), "BeforeBottomAnchor"));
                    }
                }
            }
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.SurroundingPlane", true), "Render",
                prefix: "BeforeHorizon", postfix: "AfterHorizon",
                transpiler: new HarmonyMethod(typeof(GameVr), "WidenHorizon"));
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.FogData", true), "Render", postfix: "AfterFogSetup");
            Type cloudLayer = typeof(GameWorld).Assembly.GetType("Proteus.World.CloudLayer", true);
            var cloudCover = new HarmonyMethod(typeof(GameVr), "UseLocalSpriteCover");
            Patch(cloudLayer, "UpdateClouds", transpiler: cloudCover);
            Patch(cloudLayer, "CheckAndReposition", transpiler: cloudCover);
            Patch(cloudLayer, "WithinDrawRadius", postfix: "CheckWeatherDepth");
            Patch(cloudLayer, "Render", transpiler: new HarmonyMethod(typeof(GameVr), "UseAvatarCloudDistance"),
                prefix: profile == null ? null : "DrawPassPrefix", postfix: profile == null ? null : "CloudPassPostfix");
            Patch(cloudLayer, "DrawStenciledHoles",
                transpiler: new HarmonyMethod(typeof(GameVr), "BlendCloudHoleFlush"));
            Patch(AccessTools.Inner(cloudLayer, "Sprite"), "Draw",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseAvatarCloudRight"));
            var randomCalls = new HarmonyMethod(typeof(RenderRandom), "ReplaceCalls");
            Patch(typeof(GameState_RtGame), "DrawBlackout", transpiler: randomCalls);
            Type celestialBody = typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialBody", true);
            Patch(celestialBody, "Draw", transpiler: randomCalls,
                prefix: msaaSamples != 0 ? "BeginCelestialDraw" : null,
                finalizer: msaaSamples != 0 ? "EndCelestialDraw" : null);
            Patch(celestialBody, "DrawBillboard", prefix: "CentreCelestialBillboardOnEye",
                transpiler: msaaSamples != 0 ? new HarmonyMethod(typeof(GameVr), "InsetMultisampleCelestialDisc") : null);
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialSphere", true), "UpdateSunEffects",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedSunDirection"));
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.Aurora", true), "DoAudioCues",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedPitch"));
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.MeteorDispenser", true), "Update",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedForward"));
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.GuideThing", true), "CalcPlayerLookFactor",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedHorizontal"));
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.VignetteManager", true), "GetLookAtVolume",
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedHorizontal"));
            Patch(typeof(PlayerObject), "CheckTowerTeleport", arguments: new[] { typeof(WorldObject) },
                transpiler: new HarmonyMethod(typeof(GameVr), "UseTrackedTowerDirection"));
            Patch(typeof(PlayerObject), "DoTowerTeleport", prefix: "TowerTravelPrefix");
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.SeasonTransitionGate", true), "DrawSparks", transpiler: randomCalls);
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.Frog", true), "Draw", transpiler: randomCalls);
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.Lovebird", true), "DrawTail", transpiler: randomCalls);
            if (profile != null)
            {
                Patch(typeof(TerrainRenderer), "Render", prefix: "DrawPassPrefix", postfix: "TerrainPassPostfix",
                    arguments: new[] { typeof(bool), typeof(Wuwei.Core.ColorF), typeof(float) });
                Patch(typeof(GameWorld), "RenderObjects", prefix: "DrawPassPrefix", postfix: "ObjectsPassPostfix");
                Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.RealtimeObjectManager", true),
                    "Render", prefix: "DrawPassPrefix", postfix: "TraversalPassPostfix");
                Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.CelestialSphere", true),
                    "Render", prefix: "DrawPassPrefix", postfix: "CelestialPassPostfix");
                Patch(typeof(Batcher), "Flush", arguments: Type.EmptyTypes, prefix: "CountBatchFlush");
            }
        }

        private static bool ReplayCanopy(WorldObject __instance, ref float __2, bool __3, out bool __state)
        {
            __state = false;
            return VegetationReplay.Current == null || !UseAvatarCanopy(__3) ||
                VegetationReplay.Current.BeginDraw(__instance, ref __2, out __state);
        }

        private static void CaptureCanopyCutoff(float __2, bool __state)
        {
            if (__state)
                VegetationReplay.Current.EndDraw(__2);
        }

        private static bool ReplayHerb(WorldObject __instance, bool ___oldStyleRender, out bool __state)
        {
            __state = false;
            float cutoff = 0;
            return VegetationReplay.Current == null || ___oldStyleRender || !UseAvatarHerbs() ||
                VegetationReplay.Current.BeginDraw(__instance, ref cutoff, out __state);
        }

        private static void FinishHerbCapture(bool __state)
        {
            if (__state)
                VegetationReplay.Current.EndDraw(0);
        }

        private static void DrawPassPrefix(out long __state)
        {
            __state = active != null && active.eye >= 0 && active.benchmark.Detailed ? Stopwatch.GetTimestamp() : 0;
        }

        private static void EndDrawPass(VrDrawPass pass, long started)
        {
            if (started != 0)
                active.benchmark.AddDrawPass(active.eye, pass, Stopwatch.GetTimestamp() - started);
        }

        private static void TerrainPassPostfix(long __state) { EndDrawPass(VrDrawPass.Terrain, __state); }
        private static void ObjectsPassPostfix(long __state) { EndDrawPass(VrDrawPass.Objects, __state); }
        private static void TraversalPassPostfix(long __state) { EndDrawPass(VrDrawPass.ObjectTraversal, __state); }
        private static void CloudPassPostfix(long __state) { EndDrawPass(VrDrawPass.StratusAndPrecipitation, __state); }
        private static void CelestialPassPostfix(long __state) { EndDrawPass(VrDrawPass.Celestial, __state); }

        private static void CountBatchFlush()
        {
            if (active != null && active.eye >= 0 && active.benchmark.Detailed)
                active.benchmark.CountFlush(active.eye);
        }

        private void Patch(Type owner, string method, string prefix = null, string postfix = null,
            Type[] arguments = null, HarmonyMethod transpiler = null, string finalizer = null)
        {
            MethodInfo original = AccessTools.DeclaredMethod(owner, method, arguments);
            if (original == null)
                throw new MissingMethodException(owner.FullName, method);
            harmony.Patch(original,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(GameVr), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(GameVr), postfix),
                transpiler: transpiler,
                finalizer: finalizer == null ? null : new HarmonyMethod(typeof(GameVr), finalizer));
            log.Write("Harmony patched {0}.{1}", owner.FullName, method);
        }

        private static IEnumerable<CodeInstruction> UseTrackedTileVisibility(IEnumerable<CodeInstruction> instructions)
        {
            // Only the original Render loop reads through this hook. The catalogue
            // uses the same spans directly and the right eye replays that selection.
            return ReplaceCall(instructions, typeof(bool[,]).GetMethod("Get"),
                AccessTools.Method(typeof(GameVr), "TileVisible"));
        }

        internal static TileVisibility VisibilityFor(bool[,] mask)
        {
            return active != null && active.eye >= 0 && active.visibleTiles.SimulationMask == mask
                ? active.visibleTiles : null;
        }

        private static bool TileVisible(bool[,] mask, int x, int y)
        {
            TileVisibility view = VisibilityFor(mask);
            return view == null ? mask[x, y] : view.Contains(x, y);
        }

        private void PrepareVisibleTiles(RealtimeObjectManager manager, Vector3 head, Vector3 forward,
            RigidPose leftEye, RigidPose rightEye)
        {
            if (manager == null)
                return;
            if (drawDistance == null)
            {
                // Bind the non-public settings getter once, but read the live
                // distance each pair, including changes made in the menu.
                object settings = AccessTools.PropertyGetter(typeof(ProteusGame), "Settings").Invoke(ProteusGame.ProteusInstance, null);
                drawDistance = (Func<float>)Delegate.CreateDelegate(typeof(Func<float>), settings,
                    AccessTools.Method(settings.GetType(), "GetDrawDist"));
            }
            visibleTiles.Prepare(VegetationTileCatalog.ActiveMask(manager), head, forward,
                (int)drawDistance(), leftEye, optics[0], rightEye, optics[1],
                tileBatches == null ? null : tileBatches.Catalog);
        }

        private static IEnumerable<CodeInstruction> WidenHorizon(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.Method(typeof(Camera), "CalcAspectRatio"),
                AccessTools.Method(typeof(GameVr), "HorizonAspect"));
        }

        private static IEnumerable<CodeInstruction> UseDrawableDimensions(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.Method(typeof(SDL), "SDL_GetWindowSize"),
                AccessTools.Method(typeof(GameGl), "SDL_GL_GetDrawableSize"));
        }

        // Stock keeps the sprite pool in a 20-unit square ten units ahead of
        // the body. Use the equivalent periodic positions around the avatar
        // for drawing and cloud size easing only. Leave the simulated drops,
        // ground hits, wind, weather queries and random sequence alone.
        private static Vector3f LocalWeatherPosition(Vector3f position, Vector3f avatar)
        {
            float x = position.X - avatar.X, y = position.Y - avatar.Y;
            if (x > 10f) position.X -= 20f;
            else if (x < -10f) position.X += 20f;
            if (y > 10f) position.Y -= 20f;
            else if (y < -10f) position.Y += 20f;
            return position;
        }

        private static Vector3f WeatherDrawPosition(Vector3f position)
        {
            return active != null && active.eye >= 0 ? LocalWeatherPosition(position, active.cloudEyeOrigin) : position;
        }

        private static void CheckWeatherDepth(Vector3f __0, ref bool __result)
        {
            if (!__result || active == null || active.eye < 0) return;
            // Reject only quads wholly behind this eye. The largest sprite
            // is 2 by 2, so even its far corner is within sqrt(2) units.
            RigidPose view = active.inverseEye;
            float z = view.X.Z * __0.X + view.Y.Z * __0.Y + view.Z.Z * __0.Z + view.Position.Z;
            __result = z <= 1.5f;
        }

        private static Vector3f WeatherEasePosition(Vector3f position, GameWorld world)
        {
            return active != null && !active.closed ? LocalWeatherPosition(position, world.Player.Position) : position;
        }

        private static IEnumerable<CodeInstruction> UseLocalSpriteCover(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            // These two calls feed only Sprite.UpdateSpriteEaseSize. In
            // particular, never redirect CloudCoverAtPos globally.
            var cover = AccessTools.Method(original.DeclaringType, "CloudCoverAtPos");
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(cover))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(original.DeclaringType, "mWorld"));
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "WeatherEasePosition"));
                    matches++;
                }
                yield return instruction;
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected cloud sprite cover check.");
        }

        private static IEnumerable<CodeInstruction> UseAvatarCloudDistance(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var subtract = AccessTools.Method(typeof(Vector3f), "op_Subtraction",
                new[] { typeof(Vector3f), typeof(Vector3f) });
            var replacement = AccessTools.Method(typeof(GameVr), "CloudToViewer");
            var position = AccessTools.PropertyGetter(AccessTools.Inner(original.DeclaringType, "Sprite"), "Position");
            int matches = 0, positions = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                // The first vector delta feeds the stratus quads. The second feeds rain.
                if (instruction.Calls(subtract) && ++matches == 1)
                    instruction.operand = replacement;
                yield return instruction;
                if (instruction.Calls(position))
                {
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "WeatherDrawPosition"));
                    positions++;
                }
            }
            if (matches != 2 || positions != 2)
                throw new InvalidOperationException("Unexpected stock cloud and rain distance calculations.");
        }

        private static IEnumerable<CodeInstruction> UseTrackedSunDirection(IEnumerable<CodeInstruction> instructions)
        {
            var tracked = ReplaceCall(instructions, AccessTools.Method(typeof(Vector3f), "op_Subtraction",
                new[] { typeof(Vector3f), typeof(Vector3f) }),
                AccessTools.Method(typeof(GameVr), "SunViewingDirection"));
            return ReplaceCall(tracked, AccessTools.Method(typeof(Math), "Acos"),
                AccessTools.Method(typeof(GameVr), "SunAngle"));
        }

        internal static double SunAngle(double cosine)
        {
            // Normalized float vectors can still produce a dot just outside the unit interval.
            return Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosine)));
        }

        private static Vector3f SunViewingDirection(Vector3f target, Vector3f position)
        {
            return HasInteractionDirection()
                ? active.interactionForward.Value : target - position;
        }

        private static bool HasInteractionDirection()
        {
            return active != null && !active.closed && active.interactionForward.HasValue;
        }

        private static IEnumerable<CodeInstruction> UseTrackedForward(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(PlayerObject), "CamDir"),
                AccessTools.Method(typeof(GameVr), "InteractionForward"));
        }

        private static IEnumerable<CodeInstruction> UseTrackedHorizontal(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(PlayerObject), "AheadVec"),
                AccessTools.Method(typeof(GameVr), "InteractionHorizontal"));
        }

        private static IEnumerable<CodeInstruction> UseTrackedPitch(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.PropertyGetter(typeof(WorldObject), "HeadTiltAngle"),
                AccessTools.Method(typeof(GameVr), "InteractionPitch"));
        }

        private static IEnumerable<CodeInstruction> UseTrackedTowerDirection(IEnumerable<CodeInstruction> instructions)
        {
            return UseTrackedPitch(UseTrackedHorizontal(instructions));
        }

        private static Vector3f InteractionForward(PlayerObject player)
        {
            return HasInteractionDirection() ? active.interactionForward.Value : player.CamDir;
        }

        private static Vector3f InteractionHorizontal(PlayerObject player)
        {
            return HasInteractionDirection() ? ToGame(active.interactionHorizontalForward) : player.AheadVec;
        }

        private static float InteractionPitch(WorldObject player)
        {
            if (!HasInteractionDirection()) return player.HeadTiltAngle;
            Vector3f forward = active.interactionForward.Value;
            double horizontal = Math.Sqrt(forward.X * forward.X + forward.Y * forward.Y);
            // Stock camera Z is atan(HeadTiltAngle) with a unit horizontal vector.
            // Clamp the slope before inverting it, including at vertical headset poses.
            double slope = forward.Z / Math.Max(horizontal, 0.000001);
            return (float)Math.Tan(Math.Max(Math.Atan(-1.5f), Math.Min(Math.Atan(1.57f), slope)));
        }

        private static bool TowerTravelPrefix()
        {
            // Skip the travel routine itself during interruptions so its latch is preserved.
            return active == null || active.closed || (CanSteer() && HasInteractionDirection());
        }

        private static Vector3f CloudToViewer(Vector3f cameraPosition, Vector3f cloudPosition)
        {
            Vector3f observer = active != null && active.eye >= 0 ? active.cloudEyeOrigin : cameraPosition;
            return observer - cloudPosition;
        }

        private static IEnumerable<CodeInstruction> BlendCloudHoleFlush(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.Method(typeof(Batcher), "Flush", Type.EmptyTypes),
                AccessTools.Method(typeof(GameVr), "FlushCloudHoles"));
        }

        internal static void FlushCloudHoles(Batcher batcher)
        {
            if (active == null || active.eye < 0 || Gl.glIsEnabled(Gl.GL_BLEND))
            {
                batcher.Flush();
                return;
            }

            // The stock depth cutouts carry alpha 0.015. Without blending, their sky tint
            // overwrites scenery near the cloud plane. Preserve the stock depth writes.
            Gl.glEnable(Gl.GL_BLEND);
            try { batcher.Flush(); }
            finally { Gl.glDisable(Gl.GL_BLEND); }
        }

        private static IEnumerable<CodeInstruction> UseAvatarCloudRight(IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            var rightAxis = AccessTools.Field(original.DeclaringType, "CAM_RIGHT");
            var position = AccessTools.Field(original.DeclaringType, "mPos");
            var replacement = AccessTools.Method(typeof(GameVr), "CloudRight");
            int matches = 0, positions = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                // Sprite.Draw reads CAM_RIGHT separately in the cloud and rain branches.
                yield return instruction;
                if (instruction.LoadsField(position))
                {
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "WeatherDrawPosition"));
                    positions++;
                }
                if (instruction.LoadsField(rightAxis) && ++matches == 1)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_2);
                    yield return new CodeInstruction(OpCodes.Call, replacement);
                }
            }
            if (matches != 2 || positions != 1)
                throw new InvalidOperationException("Unexpected stock cloud and rain billboard axes.");
        }

        private static Vector3f CloudRight(Vector3f stockRight, Vector3f cloudToViewer)
        {
            if (active == null || active.eye < 0)
                return stockRight;
            float x = cloudToViewer.X, y = cloudToViewer.Y;
            float lengthSquared = x * x + y * y;
            // Directly overhead, choose a fixed horizontal axis. The stock cross
            // product still aligns the other edge to the avatar-to-cloud slope.
            if (lengthSquared < 1e-12f)
                return new Vector3f(1f, 0f, 0f);
            float length = (float)Math.Sqrt(lengthSquared);
            return new Vector3f(-y / length, x / length, 0f);
        }

        private static IEnumerable<CodeInstruction> LogOriginalLuaFailure(IEnumerable<CodeInstruction> instructions)
        {
            var message = AccessTools.PropertyGetter(typeof(Exception), "Message");
            var report = AccessTools.Method(typeof(GameVr), "ReadLuaFailure");
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(message))
                {
                    // InitLua has already resolved its filename through the stock mod lookup.
                    var script = new CodeInstruction(OpCodes.Ldarg_2);
                    script.MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return script;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = report;
                    matches++;
                }
                yield return instruction;
            }
            if (matches != 1)
                throw new InvalidOperationException("Unexpected stock Lua exception message call count.");
        }

        private static void GetTreePitch(WorldObject __instance, ref Vector3f __0, bool __3,
            float ___mCanopyShelterHeight)
        {
            if (UseAvatarCanopy(__3))
                __0 = new Vector3f(1f, 0f, TreeCanopyFacing.PitchSlope(__instance.Position,
                    ___mCanopyShelterHeight, active.canopyEye, active.canopyPitchStrength));
        }

        private static IEnumerable<CodeInstruction> InsetMultisampleTrunkAtlas(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            // Stock trunk quads leave translucent slivers at the horizontal atlas boundaries
            // with multisampling. Set both authored margins once per trunk. Keep stock UVs
            // for the flat renderer and for single-sample fallback.
            LocalBuilder margin = generator.DeclareLocal(typeof(float));
            yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "TrunkAtlasMargin"));
            yield return new CodeInstruction(OpCodes.Stloc, margin);
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldc_R4 && (float)instruction.operand == StockTrunkAtlasMargin)
                {
                    instruction.opcode = OpCodes.Ldloc;
                    instruction.operand = margin;
                    matches++;
                }
                yield return instruction;
            }
            if (matches != 2)
                throw new InvalidOperationException("Unexpected stock trunk atlas margins.");
        }

        private static float TrunkAtlasMargin()
        {
            return MultisampledEye() ? MultisampleAtlasMargin : StockTrunkAtlasMargin;
        }

        private static bool MultisampledEye()
        {
            return active != null && active.eye >= 0 && active.graphics != null && active.graphics.Samples > 0;
        }

        private static IEnumerable<CodeInstruction> InsetMultisampleTowerTop(IEnumerable<CodeInstruction> instructions)
        {
            // Broch.DrawWall defines the left, right, top and bottom margins in that order.
            // Only the upper boundary can expose the preceding wall's opaque base.
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldc_R4 && (float)instruction.operand == StockTowerAtlasMargin && ++matches == 3)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(GameVr), "TowerTopMargin");
                }
                yield return instruction;
            }
            if (matches != 4) throw new InvalidOperationException("Unexpected stock tower atlas margins.");
        }

        private static float TowerTopMargin()
        {
            return MultisampledEye() ? MultisampleAtlasMargin : StockTowerAtlasMargin;
        }

        private void InstallTowerAtlasPatch()
        {
            if (towerAtlasPatched || msaaSamples == 0 || EngineGame.Instance == null || EngineGame.Instance.ModLookup == null)
                return;
            // Harmony can initialize Broch while patching. Its static initializer loads
            // tower.png through the stock game's asset lookup, available during generation.
            Patch(typeof(GameWorld).Assembly.GetType("Proteus.World.Broch", true), "DrawWall",
                transpiler: new HarmonyMethod(typeof(GameVr), "InsetMultisampleTowerTop"));
            towerAtlasPatched = true;
        }

        private static void BeginCelestialDraw(int ___mType, out bool __state)
        {
            __state = celestialDiscDraw;
            celestialDiscDraw = ___mType == 0 || ___mType == 1; // Sol and Luna.
        }

        private static void EndCelestialDraw(bool __state) { celestialDiscDraw = __state; }

        private static IEnumerable<CodeInstruction> InsetMultisampleCelestialDisc(IEnumerable<CodeInstruction> instructions)
        {
            // DrawBillboard reads the four UV limits from DrawPrepare's source
            // rectangle (local 0). Inset in atlas space before corner assignment.
            var rectangle = typeof(System.Drawing.Rectangle);
            var left = AccessTools.PropertyGetter(rectangle, "Left");
            var right = AccessTools.PropertyGetter(rectangle, "Right");
            var top = AccessTools.PropertyGetter(rectangle, "Top");
            var bottom = AccessTools.PropertyGetter(rectangle, "Bottom");
            int edge = 0, edges = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (edge != 0)
                {
                    if (instruction.opcode != OpCodes.Conv_R4 || (edges & edge) != 0)
                        throw new InvalidOperationException("Unexpected celestial UV conversion.");
                    yield return new CodeInstruction(OpCodes.Ldloc_0);
                    yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4); // DrawBillboard size
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "CelestialDiscMargin"));
                    yield return new CodeInstruction(edge == 1 || edge == 2 ? OpCodes.Add : OpCodes.Sub);
                    edges |= edge;
                }
                edge = instruction.Calls(left) ? 1 : instruction.Calls(top) ? 2 :
                    instruction.Calls(right) ? 4 : instruction.Calls(bottom) ? 8 : 0;
            }
            if (edges != 15) throw new InvalidOperationException("Unexpected celestial disc UV bounds.");
        }

        private static float CelestialDiscMargin(System.Drawing.Rectangle frame, float size)
        {
            // ShuffleSprites chooses any of the four discs. Stars share this
            // row, while the summer flames use a different row.
            if (!celestialDiscDraw || frame.Y != 96 || frame.Width != 32 || frame.Height != 32 ||
                frame.X < 0 || frame.X > 96 || frame.X % 32 != 0 || !MultisampledEye())
                return 0f;

            // Keep the guard near half a projected pixel at unit sky radius.
            // A fixed fraction of a texel expands large silhouettes visibly.
            // Use the smaller projection scale for a common stereo margin.
            float[] left = active.optics[0], right = active.optics[1];
            if (left == null || right == null) return 1f / 32f;
            float scale = Math.Min(active.graphics.Width * Math.Min(left[0], right[0]),
                active.graphics.Height * Math.Min(left[5], right[5]));
            return Math.Min(0.375f, 32f / (size * scale));
        }

        private static IEnumerable<CodeInstruction> InsetMultisampleSpiritHeadTop(IEnumerable<CodeInstruction> instructions)
        {
            var top = AccessTools.PropertyGetter(typeof(System.Drawing.Rectangle), "Top");
            bool convert = false;
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (convert)
                {
                    if (instruction.opcode != OpCodes.Conv_R4) throw new InvalidOperationException("Unexpected stock rectangle UV conversion.");
                    yield return new CodeInstruction(OpCodes.Ldarg_1);
                    yield return new CodeInstruction(OpCodes.Ldarg_2);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GameVr), "SpiritHeadTop"));
                    matches++;
                }
                convert = instruction.Calls(top);
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected stock rectangle top UV.");
        }

        private static float SpiritHeadTop(float top, System.Drawing.Rectangle frame, Wuwei.Filing.TextureHandle texture)
        {
            // The seven head variants occupy two columns of 16x16 cells in memorials.png.
            if (frame.Width == 16 && frame.Height == 16 && (frame.X == 64 || frame.X == 80) &&
                frame.Y >= 0 && frame.Y <= 96 && frame.Y % 16 == 0 && MultisampledEye() &&
                string.Equals(texture.filename, "resources/bitmaps/memorials.png", StringComparison.OrdinalIgnoreCase))
                return top + MultisampleAtlasMargin;
            return top;
        }

        private static bool SharedCrownBasis(WorldObject tree, Vector3f facing, bool bottomAnchor,
            ref Vector3f right, ref Vector3f up, ref Vector3f blend)
        {
            return UseAvatarCanopy(bottomAnchor) &&
                AdaptiveCanopy.TryBasis(tree, facing.Z, active.canopyEye, out right, out up, out blend);
        }

        private static Vector3f AdaptiveClumpFacing(Vector3f facing, Vector3f anchor, WorldObject tree,
            bool bottomAnchor, Vector3f blend)
        {
            if (blend.Z == 0f)
                return ClumpFacing(facing, anchor, tree, bottomAnchor);

            var center = new Vector2(anchor.X + (blend.X - anchor.X) * blend.Z,
                anchor.Y + (blend.Y - anchor.Y) * blend.Z);
            return TreeCanopyFacing.Direction(center, active.canopyEye, facing.Z);
        }

        private static Vector3f ClumpFacing(Vector3f facing, Vector3f anchor, WorldObject tree, bool bottomAnchor)
        {
            if (!UseAvatarCanopy(bottomAnchor))
                return facing;

            Vector2 center = TreeCanopyFacing.VirtualCenter(anchor, tree.Position, tree.CollisionRadius,
                active.CanopyVirtualCenterStrength);
            return TreeCanopyFacing.Direction(center, active.canopyEye, facing.Z);
        }

        private static bool UseAvatarCanopy(bool bottomAnchor)
        {
            return active != null && active.eye >= 0 && bottomAnchor && OcculusRift.OcculusMode == 0;
        }

        private static bool UseAvatarHerbs()
        {
            return active != null && active.eye >= 0 && OcculusRift.OcculusMode == 0;
        }

        private static void BeginHerbDraw(WorldObject __instance, float ___mTweakTime, out HerbTweakDraw? __state)
        {
            __state = null;
            if (!(___mTweakTime > 0f) || !UseAvatarHerbs())
                return;

            // Stock temporarily moves this plant before building its quad. Both operations
            // should use the bearing to the unshifted anchor.
            Vector3f anchor = __instance.Position;
            __state = active.herbTweakDraw;
            active.herbTweakDraw = new HerbTweakDraw { Herb = __instance, Anchor = anchor, Right = AvatarHerbRight(anchor) };
        }

        private static void EndHerbDraw(WorldObject __instance, HerbTweakDraw? __state)
        {
            if (!__state.HasValue)
                return;

            // Adding and subtracting the tweak offset can round the plant's position
            // differently before the next eye. Restore the saved anchor exactly.
            __instance.Position = active.herbTweakDraw.Anchor;
            active.herbTweakDraw = __state.Value;
        }

        private static Vector3f HerbRight(PlayerObject player, WorldObject herb)
        {
            if (!UseAvatarHerbs())
                return player.RightVec;
            return active.herbTweakDraw.Herb == herb ? active.herbTweakDraw.Right : AvatarHerbRight(herb.Position);
        }

        private static Vector3f AvatarHerbRight(Vector3f anchor)
        {
            float x = anchor.X - active.canopyEye.X, y = anchor.Y - active.canopyEye.Y;
            float length = (float)Math.Sqrt(x * x + y * y);
            return length == 0f ? Vector3f.UnitX : new Vector3f(y / length, -x / length, 0f);
        }

        private static Vector3f PreparedHerbRight(WorldObject herb) { return AvatarHerbRight(herb.Position); }

        private static IEnumerable<CodeInstruction> UseHerbRight(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.PropertyGetter(typeof(PlayerObject), "RightVec");
            var replacement = AccessTools.Method(typeof(GameVr), "HerbRight");
            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    var loadHerb = new CodeInstruction(OpCodes.Ldarg_0);
                    loadHerb.MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return loadHerb;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    ++matches;
                }
                yield return instruction;
            }
            if (matches != 1)
                throw new InvalidOperationException("Unexpected stock herb right-vector call count.");
        }

        internal static string ReadLuaFailure(Exception error, string script)
        {
            for (Exception cause = error; cause != null; cause = cause.InnerException)
                if (cause is AccessViolationException)
                    ExceptionDispatchInfo.Capture(error).Throw();
            ProbeLog diagnostic = Volatile.Read(ref loadingLog);
            if (diagnostic != null)
            {
                try { diagnostic.WriteFile("Original Lua initialization exception before SDL dialog | thread={0} | script={1} | {2}",
                    Thread.CurrentThread.ManagedThreadId, script, error); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
            return error.Message;
        }

        private static void CheckPostcardAudioReady(GameWorld __instance, ref bool __result,
            Proteus.Audio.Manager[] ___mAudioManagers, Thread ___mAudioLoaderThread)
        {
            // The generation worker waits for spring, but PostGeneration immediately
            // starts the saved season. Keep the title polling while that slot loads.
            PostcardData card = __instance.PostcardData;
            if (!__result || card == null || ___mAudioLoaderThread == null || !___mAudioLoaderThread.IsAlive)
                return;
            int season = card.Season;
            if ((uint)season < (uint)___mAudioManagers.Length && Volatile.Read(ref ___mAudioManagers[season]) == null)
                __result = false;
        }

        private static void BeforeWorldGeneration(GameWorld __0)
        {
            if (active == null || active.closed)
                return;
            active.InstallTowerAtlasPatch();
            active.titleState = null;
            active.loading = true;
            active.controls.RequireNeutral();
            active.title.Close();
            if (!active.desktopTitle)
                active.ReleaseGraphics("ending experimental title submissions before original world generation");
            int request = ++active.generationRequests;
            active.log.Write("Before original world generation | request={0} | title={1} | submitted pairs={2} | thread={3}",
                request, active.desktopTitle ? "desktop" : "suspended", active.submittedPairs,
                Thread.CurrentThread.ManagedThreadId);
            WorldInitData world = __0.WorldInitData;
            if (world != null)
                active.log.Write("Stock generation inputs | request={0} | seed={1} | size={2} | populated={3} | wild={4} | balanced={5}",
                    request, world.WorldSeed, world.WorldSize, world.Populated, world.WorldWildness, world.BalancedGeography);
            if (request <= 8)
            {
                OpenGlSubmission.ReportMemory(active.log, "before original world generation");
                foreach (string file in new[] { "SDL2.dll", "SDL2_image.dll", "SDL2_mixer.dll",
                    "libpng12-0.dll", "libpng16-16.dll", "zlib1.dll", "KopiLuaDll.dll" })
                    active.log.Write("Loading module | {0} | {1}", file, NativeModule.LoadedPath(file));
            }
        }

        private static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> instructions,
            MethodInfo original, MethodInfo replacement)
        {
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(original))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    replacements++;
                }
                yield return instruction;
            }
            if (replacements != 1)
                throw new InvalidOperationException("Unexpected call count for " + original);
        }

        private static IEnumerable<CodeInstruction> SampleGamepad(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCall(instructions, AccessTools.Method(typeof(GamePad), "GetState", new[] { typeof(PlayerIndex) }),
                AccessTools.Method(typeof(GameVr), "ReadGamepad"));
        }

        private static GamePadState ReadGamepad(PlayerIndex index)
        {
            GamePadState sample = GamePad.GetState(index);
            if (active == null || active.closed || index != PlayerIndex.One)
                return sample;
            if (active.benchmark != null && active.benchmark.Active)
                active.benchmark.MarkPadSample(Stopwatch.GetTimestamp());
            bool allowed = active.inputAllowed && !active.loading;
            MotionSample motion = allowed ? active.vr.ReadMotion(active.processId, active.state == null) : default(MotionSample);
            bool onIsland = active.ui != null;
            GamePadState merged = active.controls.Sample(sample, motion, allowed, onIsland,
                onIsland && (int)active.ui.State == 0, active.clock.Elapsed.TotalSeconds);
            active.resetTurnSmoothing |= active.controls.MotionTurnInterrupted;
            return merged;
        }

        private static bool CanSteer() { return active == null || active.closed || !active.gameplayBlocked; }

        private static bool RotationPrefix(PlayerObject __instance, float __0, ref Vector2f ___mSmoothedRotateStick)
        {
            if (active != null && !active.closed && active.resetTurnSmoothing)
            {
                ___mSmoothedRotateStick = Vector2f.Zero;
                active.resetTurnSmoothing = false;
            }
            bool allowed = CanSteer();
            if (allowed && active != null && !active.closed)
            {
                if (active.benchmark != null && active.benchmark.Active)
                    active.benchmark.MarkRotation(__0);
                if (active.useCurrentBodyYaw)
                {
                    active.turnCalls++;
                    if (active.turnCalls == 1 && (EngineGame.RightStickX != 0f || Math.Abs(___mSmoothedRotateStick.X) >= 0.001f))
                    {
                        active.turnedPlayer = __instance;
                        active.yawBeforeRotation = __instance.FacingAngle;
                    }
                }
            }
            return allowed;
        }

        private static void RotationPostfix(PlayerObject __instance)
        {
            if (active != null && active.turnCalls == 1 && active.turnedPlayer == __instance)
                active.yawAfterRotation = __instance.FacingAngle;
        }

        private static bool MovementPrefix(ref Vector2f __result)
        {
            if (CanSteer())
                return true;
            __result = Vector2f.Zero;
            return false;
        }

        private static double HorizonAspect()
        {
            double desktop = Camera.CalcAspectRatio();
            if (active == null || active.eye < 0)
                return desktop;
            double halfVertical = Math.Tan(active.camera.FOV * Math.PI / 360);
            return halfVertical > 0 ? Math.Max(desktop, active.horizonReach / halfVertical) : desktop;
        }

        private static void AfterFogSetup()
        {
            if (active == null || active.eye < 0)
                return;
            GameGl.ClearSky();
            SampleSky("after atmospheric clear");
        }

        private static void CentreCelestialBillboardOnEye(ref Vector3f __0)
        {
            // The stock sky follows the camera origin at a short, artificial radius.
            // Keep its angular geometry after the stereo view subtracts the eye position.
            // The stock radial axes, sprite size and animation are already calculated.
            if (active != null && active.eye >= 0)
                __0 += active.celestialEyeOffset;
        }

        private static void BeforeHorizon() { SampleSky("before SurroundingPlane.Render"); }
        private static void AfterHorizon() { SampleSky("after SurroundingPlane.Render"); }

        private static void SampleSky(string stage)
        {
            if (active != null && active.sampleSky && active.eye >= 0)
                active.graphics.LogSky(active.eye, stage);
        }

        private static bool TickPrefix(EngineGame __instance)
        {
            if (active == null || active.closed)
                return true;
            if (active.useCurrentBodyYaw)
            {
                active.turnedPlayer = null;
                active.turnCalls = 0;
            }
            if (active.benchmark != null)
            {
                VrBenchmark capture = active.benchmark;
                capture.PairSubmitted = false;
                bool inWindow = capture.Active;
                long now = inWindow || active.stallTrace != null ? Stopwatch.GetTimestamp() : 0;
                if (inWindow)
                    capture.BeginTick(now, active.vr);
                if (active.stallTrace != null)
                {
                    active.stallTrace.Begin(now, active.state != null && !active.menu.Visible && active.inputAllowed, capture.Active);
                    if (inWindow && !capture.Active)
                        active.stallTrace.Stage(VrPhase.TimingQuery, Stopwatch.GetTimestamp() - now);
                }
            }
            active.stereoDrewThisFrame = false;
            bool quit = active.failure != null;
            if (!quit)
            {
                try
                {
                    bool originChanged;
                    quit = active.vr.QuitRequested(out originChanged, active.focusEvent);
                    if (!quit)
                        active.UpdateInputFocus();
                    if (originChanged)
                    {
                        active.interactionForward = null;
                        active.controls.CancelMenuTap();
                        if (active.tracking.Anchored)
                            active.ReportStatus("SteamVR tracking origin changed. To align the island view, look forward and press F3, hold L3 + R3 on gamepad or Sense, or use your SteamVR Recenter binding.");
                    }
                }
                catch (Exception error)
                {
                    active.RecordFailure(error);
                    quit = true;
                }
            }
            if (!quit)
                return true;
            __instance.Quit();
            return false;
        }

        private static void TickPostfix()
        {
            if (active == null || active.closed)
                return;
            VrBenchmark capture = active.benchmark;
            bool eligible = capture.PairSubmitted && active.state != null && !active.menu.Visible && active.inputAllowed;
            if (capture.Active)
            {
                if (eligible)
                {
                    long query = capture.EndTick(active.vr, active.stallTrace);
                    if (active.stallTrace != null)
                        active.stallTrace.Stage(VrPhase.TimingQuery, query);
                }
                else
                    capture.Abort("gameplay, input focus or successful stereo submission interrupted");
            }
            else if (EngineGame.Keys != null && EngineGame.Keys.KeyJustPressed(SDL.SDL_Keycode.SDLK_INSERT))
            {
                if (eligible)
                {
                    long started = active.stallTrace == null ? 0 : Stopwatch.GetTimestamp();
                    if (!capture.Arm(active.vr))
                        active.log.Write("Benchmark ignored | previous report still writing.");
                    if (started != 0)
                        active.stallTrace.Stage(VrPhase.TimingQuery, Stopwatch.GetTimestamp() - started);
                }
                else
                    active.log.Write("Benchmark ignored | Insert requires focused island gameplay and a successful stereo pair.");
            }
            if (active.stallTrace != null)
            {
                long query = active.stallTrace.End(active.vr, eligible, active.lastSuccess);
                if (query != 0 && capture.Active && active.stallTrace.InBenchmark)
                    capture.AddTraceQueryTime(query);
            }
        }

        private void UpdateInputFocus()
        {
            string reason = null;
            if (dashboardActive || (state != null && !vr.SceneAcceptsGameplayInput(processId)))
                reason = "SteamVR dashboard or scene focus";
            else if (EngineGame.SDLWindow == IntPtr.Zero || SDL.SDL_GetKeyboardFocus() != EngineGame.SDLWindow)
                reason = "desktop window lacks focus";
            inputAllowed = reason == null;
            if (inputBlockReason != reason)
            {
                inputBlockReason = reason;
                TraceTransition(inputAllowed ? "gamepad focus restored; release held controls to resume"
                    : "gamepad suspended: " + reason);
            }
        }

        private static void QuitPrefix()
        {
            if (active != null)
            {
                try { active.Close(); }
                catch (Exception error) { active.RecordFailure(error); }
            }
        }

        private static void UpdatePrefix(GameState_RtGame __instance, out long __state)
        {
            if (active != null && !active.closed)
            {
                var gameUi = (GameUi)active.uiField.GetValue(__instance);
                active.gameplayBlocked = !active.inputAllowed || (int)gameUi.State != 0;
                active.resetTurnSmoothing |= active.gameplayBlocked;
            }
            __state = active != null && active.profile != null &&
                (active.benchmark.Active || active.updates % VrProfile.Interval == 0 ||
                 (active.stallTrace != null && active.stallTrace.Collecting))
                ? Stopwatch.GetTimestamp() : 0;
        }

        private static void UpdatePostfix(long __state)
        {
            if (active != null)
            {
                // Consume the previous render's direction for this update only.
                active.interactionForward = null;
                active.updates++;
                active.ProfileEnd(VrPhase.Update, __state);
            }
        }

        private static void WorldEnterPostfix()
        {
            // The stock title joins the generation worker before the state machine enters gameplay.
            if (active != null && !active.closed)
            {
                active.loading = false;
                active.controls.RequireNeutral();
            }
        }

        private static void WorldExitPrefix()
        {
            if (active == null || active.closed)
                return;
            if (active.benchmark != null)
                active.benchmark.Abort("leaving island");
            try { active.ClearFrame(active.desktopTitle ? "leaving island for desktop title" : "leaving island for VR title"); }
            catch (Exception error) { active.RecordFailure(error); }
            if (active.tileBatches != null)
                active.tileBatches.ResetCatalog();
            active.state = null;
            active.draw = null;
            active.drawMenu = null;
            active.stockMenuDraw = null;
            active.ui = null;
            active.menu.Close();
            active.tracking.Reset();
            active.interactionForward = null;
            active.controls.RequireNeutral();
            active.gameplayBlocked = false;
            active.pausedSince = -1;
            active.trackingStatus = null;
            active.lastTrackedAt = -1;
            active.trackingInterrupted = false;
            active.positionJumpReports = 0;
        }

        private static bool RenderPrefix(GameState_RtGame __instance)
        {
            if (active == null || active.closed)
                return true;
            try { return !active.RenderStereo(__instance); }
            catch (Exception error)
            {
                active.RecordFailure(error);
                return false; // OnTick will take the game's orderly quit path next frame.
            }
        }

        private static bool PresentPrefix(EngineGame __instance, out long __state)
        {
            __state = 0;
            if (active == null || active.closed)
                return true;
            bool sampleWindow = EngineGame.Keys != null && EngineGame.Keys.KeyJustPressed(SDL.SDL_Keycode.SDLK_F8);
            if (!active.desktopFrameLogged || sampleWindow)
            {
                string stage = active.desktopFrameLogged ? "F8 desktop sample" : "first desktop present";
                active.desktopFrameLogged = true;
                try
                {
                    active.TraceVideoMode(stage, __instance);
                    int displayCount = SDL.SDL_GetNumVideoDisplays();
                    for (int display = 0; display < displayCount; display++)
                    {
                        SDL.SDL_Rect bounds;
                        if (SDL.SDL_GetDisplayBounds(display, out bounds) == 0)
                            active.log.Write("SDL display layout | display={0}/{1} bounds={2},{3} {4}x{5}",
                                display, displayCount, bounds.x, bounds.y, bounds.w, bounds.h);
                    }
                }
                catch (Exception error) { active.RecordFailure(error); }
            }
            bool present = !active.stereoDrewThisFrame || !active.skipDesktopSwap;
            if (present && active.stereoDrewThisFrame)
                __state = active.ProfileStart();
            return present;
        }

        private static void PresentPostfix(long __state)
        {
            if (active == null)
                return;
            active.ProfileEnd(VrPhase.Present, __state);
        }

        private static bool CrosshairPrefix() { return active == null || active.eye < 0; }
        private static bool MatricesPrefix() { return active == null || active.eye != 1; }
        private static bool MenuDrawPrefix() { return active == null || active.eye < 0 || !active.menu.Visible; }

        private static void VideoModePrefix(EngineGame __instance, out WindowGeometry __state)
        {
            __state = default(WindowGeometry);
            if (active == null || active.closed)
                return;
            active.checkModeChange = true;
            try
            {
                if (EngineGame.SDLWindow != IntPtr.Zero)
                    __state = WindowGeometry.Read(EngineGame.SDLWindow);
                if (GameGl.CurrentContext() != IntPtr.Zero)
                    GameGl.Check("before game video setup");
                if (active.videoChanges < 12)
                    active.TraceVideoMode("before game video setup", __instance, __state);
            }
            catch (Exception error) { active.RecordFailure(error); }
            if (active.graphics != null)
                active.TraceTransition("game video setup requested");
        }

        private static void VideoModePostfix(EngineGame __instance, WindowGeometry __state)
        {
            if (active == null || active.closed)
                return;
            try
            {
                if (GameGl.CurrentContext() != IntPtr.Zero)
                    GameGl.Check("after game video setup");
                if (EngineGame.SDLWindow != IntPtr.Zero)
                {
                    WindowGeometry current = WindowGeometry.Read(EngineGame.SDLWindow);
                    const SDL.SDL_WindowFlags fullscreen = SDL.SDL_WindowFlags.SDL_WINDOW_FULLSCREEN_DESKTOP;
                    bool changed = current.X != __state.X || current.Y != __state.Y ||
                        current.Width != __state.Width || current.Height != __state.Height ||
                        current.DrawableWidth != __state.DrawableWidth || current.DrawableHeight != __state.DrawableHeight ||
                        current.FramebufferWidth != __state.FramebufferWidth || current.FramebufferHeight != __state.FramebufferHeight ||
                        current.Display != __state.Display || (current.Flags & fullscreen) != (__state.Flags & fullscreen);
                    if (changed || active.videoChanges < 12)
                        active.TraceVideoMode("after game video setup", __instance, current);
                    if (changed)
                        active.log.Write("Changed game video setup | previous window={0},{1} {2}x{3} drawable={4}x{5} flags=0x{6:X} display={7} desktop FBO size={8}x{9}\n{10}",
                            __state.X, __state.Y, __state.Width, __state.Height, __state.DrawableWidth, __state.DrawableHeight,
                            __state.Flags, __state.Display, __state.FramebufferWidth, __state.FramebufferHeight, new StackTrace(1, false));
                }
                active.videoChanges++;
                active.desktopDirty = true;
                if (active.graphics != null)
                {
                    if (active.graphics.OwnsTargetsInCurrentContext())
                        active.TraceTransition("retained eye and UI targets across video setup");
                    else
                    {
                        active.graphics.Abandon();
                        active.ReleaseGraphics("VR target ownership lost during video setup");
                    }
                }
            }
            catch (Exception error) { active.RecordFailure(error); }
            finally { active.checkModeChange = false; }
        }

        private static void ContextCreationPrefix()
        {
            if (active == null || active.closed)
                return;
            active.ReleaseGraphics("engine game-context creation");
            active.modeContext = IntPtr.Zero;
            active.desktopDirty = true;
        }

        private void TraceVideoMode(string stage, EngineGame game, WindowGeometry? sampled = null)
        {
            if (GameGl.CurrentContext() == IntPtr.Zero || EngineGame.SDLWindow == IntPtr.Zero)
                return;
            GameGl.Check(stage);
            WindowGeometry window = sampled ?? WindowGeometry.Read(EngineGame.SDLWindow);
            log.Write("{0} | window={1},{2} {3}x{4} drawable={5}x{6} desktop FBO={7} size={8}x{9} | {10}",
                stage, window.X, window.Y, window.Width, window.Height, window.DrawableWidth, window.DrawableHeight, EngineGame.GLFramebuffer,
                EngineGame.GLFramebufferWidth, EngineGame.GLFramebufferHeight, GameGl.DescribeState());
            SDL.SDL_Rect bounds;
            if (window.Display >= 0 && SDL.SDL_GetDisplayBounds(window.Display, out bounds) == 0)
                log.Write("SDL display {0}/{1} | bounds={2},{3} {4}x{5}", window.Display, SDL.SDL_GetNumVideoDisplays(),
                    bounds.x, bounds.y, bounds.w, bounds.h);
            if (game != null)
                log.Write("Video mode | engine={0}x{1} fullscreen={2} | SDL flags=0x{3:X} display={4}",
                    game.ScreenWidth, game.ScreenHeight, game.Fullscreen, window.Flags, window.Display);
            if (graphics != null)
                log.Write("VR render targets | each eye={0}x{1} menu/title capture={2}", graphics.Width, graphics.Height, graphics.CaptureSize);
        }

        private static bool ModePrefix(bool __0)
        {
            if (active == null || active.closed)
                return true;
            IntPtr context = GameGl.CurrentContext();
            if (context != active.modeContext)
            {
                // A new GL context starts at base stack depth even though the managed flag is static.
                active.mode2DField.SetValue(null, false);
                active.modeContext = context;
            }
            if (active.checkModeChange)
                GameGl.Check("before changing the game's 2D mode");
            if (__0 != GLSurface.Mode2D)
                return true;
            if (__0)
                GameGl.Refresh2D(EngineGame.GLFramebufferWidth, EngineGame.GLFramebufferHeight);
            return false;
        }

        private static void ModePostfix(bool __0)
        {
            if (active == null || active.closed)
                return;
            if (__0 && active.eye >= 0)
                active.graphics.Viewport();
            if (active.checkModeChange)
                GameGl.Check("after changing the game's 2D mode");
        }

        private static bool CameraPrefix(Camera __instance, float __0, float __1)
        {
            if (active == null || active.eye < 0 || __instance != active.camera)
                return true;
            long started = active.profile == null ? 0 : active.profile.Start();
            active.graphics.SetCamera(active.inverseEye, active.ProjectionForEye(__0, __1));
            active.projectionsThisEye++;
            active.ProfileEnd(VrPhase.CameraHook, started);
            return false;
        }

        private float[] ProjectionForEye(float near, float far)
        {
            // Both passes retain their original far distance in game units. The original
            // near values, interpreted in metres, leave useful close-range stereo depth.
            float gameNear = near * GameTracking.UnitsPerMetre;
            int slot = near == 0.05f ? 0 : 1;
            ProjectionCache cached = projections[eye, slot];
            if (cached.Matrix != null && cached.Near == gameNear && cached.Far == far)
                return cached.Matrix;
            float[] matrix = vr.ReadProjection((EVREye)eye, gameNear, far);
            if (!(gameNear > 0 && far > gameNear && matrix[0] > 0 && matrix[5] > 0 && matrix[11] < 0)
                || Array.Exists(matrix, value => !RigidPose.IsFinite(value)))
                throw new InvalidOperationException("OpenVR returned an invalid game projection.");
            projections[eye, slot] = new ProjectionCache { Near = gameNear, Far = far, Matrix = matrix };
            log.Write("Eye {0} projection | near={1:R} far={2:R} world units | offsets={3:F5},{4:F5}",
                (EVREye)eye, gameNear, far, matrix[8], matrix[9]);
            return matrix;
        }

        private bool TryPose(bool frontEnd, out RigidPose head)
        {
            string trackingMessage;
            bool trace = !frontEnd && stallTrace != null && stallTrace.Collecting;
            if (trace)
                stallTrace.PoseStart();
            long timing = ProfileStart();
            if (!frontEnd && benchmark != null && benchmark.Active)
                benchmark.MarkPoseCall(timing);
            EVRCompositorError poseResult = vr.WaitForPose(out head, out trackingMessage);
            ProfileEnd(VrPhase.WaitGetPoses, timing);
            if (trace)
                stallTrace.PoseEnd(timing);
            if (!frontEnd && benchmark != null && benchmark.Active)
                benchmark.MarkPoseReady(Stopwatch.GetTimestamp());
            if (poseResult == EVRCompositorError.DoNotHaveFocus)
            {
                controls.RequireNeutral();
                resetTurnSmoothing = true;
                Pause("Waiting for SteamVR scene focus.", false);
                return false;
            }
            if (poseResult != EVRCompositorError.None)
                throw new InvalidOperationException("WaitGetPoses: " + poseResult);
            if (trackingMessage != null)
            {
                if (!frontEnd && !trackingInterrupted)
                {
                    trackingInterrupted = true;
                    log.Write("Gameplay tracking lost | {0}", trackingMessage);
                }
                Pause(trackingMessage, !frontEnd);
                return false;
            }
            if (trackingStatus != null && (frontEnd || !trackingInterrupted))
                ReportStatus("Tracking and scene focus restored.");
            trackingStatus = null;
            pausedSince = -1;
            return true;
        }

        private void ObserveTrackedPosition(Vector3 position, double now)
        {
            if (trackingInterrupted)
            {
                if (lastTrackedAt < 0)
                    log.Write("Gameplay tracking recovered | XYZ(m)={0}", position);
                else
                    log.Write("Gameplay tracking recovered | XYZ(m) before={0} after={1} delta={2} | gap={3:F2} s",
                        lastTrackedPosition, position, position - lastTrackedPosition, now - lastTrackedAt);
                trackingInterrupted = false;
            }
            else if (lastTrackedAt >= 0 && now - lastTrackedAt <= 0.10 &&
                Vector3.DistanceSquared(lastTrackedPosition, position) >= 0.50f * 0.50f && positionJumpReports < 8)
            {
                positionJumpReports++;
                log.Write("Large change between valid HMD samples | XYZ(m) before={0} after={1} delta={2} | gap={3:F3} s",
                    lastTrackedPosition, position, position - lastTrackedPosition, now - lastTrackedAt);
            }
            lastTrackedPosition = position;
            lastTrackedAt = now;
        }

        private static void TitleEnterPostfix(GameState_Title __instance)
        {
            if (active == null || active.closed || active.failure != null)
                return;
            // The stock state machine completes island onExit before entering the title.
            // Loading renders also use GameState_Title, so Render alone cannot rearm it.
            active.titleState = __instance;
            active.loading = false;
            active.title.Close();
            active.titleAlignment.Reset();
            active.titlePromptLogged = false;
            active.titleInputFocus = null;
            active.desktopDirty = true;
            active.firstTitlePair = true;
            if (++active.titleEntries > 1)
            {
                active.controls.RequireNeutral();
                active.log.Write("VR title re-entry | visit={0} | generation requests={1}",
                    active.titleEntries, active.generationRequests);
            }
            else
                active.log.Write("VR title cold entry.");
        }

        private static void TitlePostfix(GameState_Title __instance)
        {
            if (active == null || active.closed || active.failure != null || active.titleState == null || active.titleState != __instance)
                return;
            try { active.RenderTitle(__instance); }
            catch (Exception error) { active.RecordFailure(error); }
        }

        private void RenderTitle(GameState_Title originalTitle)
        {
            bool focused = SDL.SDL_GetKeyboardFocus() == EngineGame.SDLWindow;
            if (titleInputFocus != focused)
            {
                titleInputFocus = focused;
                log.Write(focused ? "SDL desktop title has keyboard focus."
                    : "SDL desktop title lacks keyboard focus. Select the Proteus window to activate its original input.");
                log.Write("Original game input focus flag | {0}", EngineGame.IsActive);
            }
            // The stock title can also start an image-loading worker for postcard thumbnails.
            object rack = postcardRack.GetValue(originalTitle);
            var worker = rack == null ? null : (Thread)postcardWorker.GetValue(rack);
            if (worker != null && worker.IsAlive)
            {
                controls.ObserveMotionChord(false, 0);
                titleAlignment.Reset();
                return;
            }
            if (profile != null)
                profile.Sampling = false;
            RigidPose head;
            if (!TryPose(true, out head))
            {
                controls.ObserveMotionChord(false, 0);
                titleAlignment.Reset();
                return;
            }
            bool keyboardRecenter = EngineGame.Keys.KeyJustPressed(SDL.SDL_Keycode.SDLK_F3);
            bool motionRecenter = controls.ObserveMotionChord(inputAllowed, clock.Elapsed.TotalSeconds);
            if (keyboardRecenter || motionRecenter)
            {
                title.Open(head);
                log.Write("VR title recenter via {0}", keyboardRecenter ? "F3" : "SteamVR L3 + R3");
            }
            else if (!title.Visible)
            {
                if (!titleAlignment.Observe(head, vr.ReadyForTitleAnchor(), clock.Elapsed.TotalSeconds))
                {
                    if (!titlePromptLogged)
                    {
                        log.Write("Waiting to place the title panel. Wear the headset and look forwards briefly.");
                        titlePromptLogged = true;
                    }
                    return;
                }
                title.Open(head);
                log.Write("Placed title panel from current active head pose | position={0} heading={1}", head.Position, -head.Z);
            }
            PrepareGraphics(frontEnd: true);
            Batcher.Instance.Flush();
            graphics.CaptureDesktop(EngineGame.GLFramebuffer, mirrorWidth, mirrorHeight);
            for (int i = 0; i < 2; i++)
            {
                graphics.SaveState();
                try
                {
                    graphics.BeginTitleEye(i);
                    graphics.DrawMenu(title.ViewFrom(head.Compose(eyeToHead[i])), optics[i]);
                    graphics.ResolveEye(i);
                }
                finally { graphics.RestoreState(); }
            }
            if (SubmitEyes())
            {
                titlePairs++;
                if (firstTitlePair)
                {
                    firstTitlePair = false;
                    if (titleEntries == 1)
                        log.Write("First original title panel submission.");
                    else
                        log.Write("Resumed original title panel submissions | visit={0} | cumulative title pairs={1}",
                            titleEntries, titlePairs);
                }
            }
        }

        private bool RenderStereo(GameState_RtGame current)
        {
            interactionForward = null;
            if (failure != null)
                return true;
            if (profile != null)
                profile.Sampling = renderAttempts++ % VrProfile.Interval == 0 && !benchmark.Active;

            var world = (GameWorld)worldField.GetValue(current);
            PlayerObject player = world.Player;
            float eyeLevel = player.EyeLevel;
            Vector3 eyeOrigin = GameTracking.AvatarEyeOrigin(ToNumerics(player.Position), eyeLevel);
            UpdateCanopyEye(eyeOrigin);
            cloudEyeOrigin = ToGame(eyeOrigin);
            if (tileBatches != null)
                tileBatches.PrepareCatalog(world);

            long started = Stopwatch.GetTimestamp();
            RigidPose head;
            if (!TryPose(false, out head))
            {
                controls.ObserveRecenter(false, 0);
                controls.TakeMotionRecenter(false, 0);
                return false;
            }
            double waited = MillisecondsSince(started);

            if (state != current)
            {
                loading = false;
                if (generationRequests <= 8)
                    OpenGlSubmission.ReportMemory(log, "after generation, before first island eye draw");
                if (profile != null)
                    profile.MarkWorldEntry();
                draw = (Action)Delegate.CreateDelegate(typeof(Action), current, drawMethod);
                ui = (GameUi)uiField.GetValue(current);
                stockMenuDraw = (Action)Delegate.CreateDelegate(typeof(Action), ui, menuDrawMethod);
                drawMenu = CaptureMenu;
                state = current;
                tracking.Reset();
                title.Close();
                anchorPromptLogged = false;
                TraceTransition("entering original island render");
            }
            double now = clock.Elapsed.TotalSeconds;
            ObserveTrackedPosition(head.Position, now);
            bool canRecenter = inputAllowed && tracking.Anchored && (int)ui.State == 0 && !player.QuitRequest;
            bool gamepadRecenter = controls.ObserveRecenter(canRecenter, now);
            string motionRecenter = controls.TakeMotionRecenter(canRecenter, now);
            bool keyboardRecenter = inputAllowed && EngineGame.Keys.KeyJustPressed(SDL.SDL_Keycode.SDLK_F3);
            string recenterSource = keyboardRecenter ? "F3" : gamepadRecenter ? "L3 + R3" : motionRecenter;
            Vector3? previousReference = null;
            if (recenterSource != null)
            {
                if (tracking.Anchored)
                    previousReference = tracking.ReferencePosition;
                if (tracking.TryAnchor(head))
                    menu.Close();
                else
                {
                    ReportStatus("VR recenter requires a valid, roughly horizontal head pose. Look forward and try again.");
                    recenterSource = null;
                }
            }
            if (!tracking.Anchored)
            {
                if (!tracking.TryAnchor(head))
                {
                    if (!anchorPromptLogged)
                    {
                        ReportStatus("Look horizontally to set the initial VR heading.");
                        anchorPromptLogged = true;
                    }
                    return false;
                }
                log.Write("Tracking reference: standing origin | captured XYZ(m)={0} | head forward={1} | {2:F5} game units/m",
                    head.Position, -head.Z, GameTracking.UnitsPerMetre);
            }
            PrepareGraphics();
            sampleSky = EngineGame.Keys.KeyJustPressed(SDL.SDL_Keycode.SDLK_F8);
            long renderStart = Stopwatch.GetTimestamp();
            trackingHead = head;
            if (sampling != null)
                sampling.Observe((int)ui.State == 0, graphics.Samples, log);
            if ((int)ui.State != 0)
            {
                if (!menu.Visible)
                {
                    menu.Open(head);
                    TraceTransition("Proteus in-game menu opened");
                }
                long capture = ProfileStart();
                graphics.RenderMenu(mirrorWidth, mirrorHeight, drawMenu);
                ProfileEnd(VrPhase.MenuCapture, capture);
            }
            else if (menu.Visible)
            {
                menu.Close();
                TraceTransition("Proteus in-game menu closed");
            }
            camera = world.TxRenderer.Camera;
            Vector3f oldPosition = camera.Position, oldTarget = camera.Target;
            object oldCamDir = camDir.GetValue(player), oldLookAt = lookAt.GetValue(camera);
            object oldAhead = ahead.GetValue(player), oldRight = right.GetValue(player);
            Vector3f stockForward = oldTarget - oldPosition;
            Vector3f bodyForward = stockForward;
            Vector3 advanced;
            bool yawAdvanced = false;
            if (turnedPlayer == player && turnCalls == 1 && inputAllowed && !menu.Visible && player.FacingAngle == yawAfterRotation &&
                GameTracking.TryAdvanceBodyYaw(ToNumerics(stockForward), yawBeforeRotation, yawAfterRotation, out advanced))
            {
                bodyForward = ToGame(advanced);
                yawAdvanced = true;
            }
            RigidPose centre = TrackWorldHead(head, eyeOrigin, bodyForward);
            if (recenterSource != null)
                log.Write("Full VR recenter via {0} | tracking reference XYZ(m) previous={1} new={2} | avatar eye height={3:F4} | virtual eye XYZ={4} forward={5}",
                    recenterSource, previousReference.HasValue ? previousReference.Value.ToString() : "unset",
                    tracking.ReferencePosition, eyeLevel, centre.Position, -centre.Z);
            Vector3 horizontalForward = interactionHorizontalForward;
            bool inWindow = benchmark != null && benchmark.Active;
            bool tracing = stallTrace != null && stallTrace.Collecting;
            if (inWindow || tracing)
            {
                float heading = (float)(Math.Atan2(horizontalForward.Y, horizontalForward.X) * 180 / Math.PI);
                float stick = controls.Pad.ThumbSticks.Right.X;
                if (inWindow)
                    benchmark.MarkView(player.FacingAngle, heading, stick,
                        (float)(Math.Atan2(stockForward.Y, stockForward.X) * 180 / Math.PI), yawAdvanced);
                if (tracing)
                    stallTrace.View(player.FacingAngle, heading, stick);
            }
            if (sampleSky)
                log.Write("Sky sample | season={0} fog factor={1:F4} | position={2} forward={3} | menu={4}",
                    world.CurrentSeason, world.Fog.FogFactor, centre.Position, -centre.Z, menu.Visible);
            Vector3 horizontalRight = Vector3.Cross(horizontalForward, Vector3.UnitZ);
            RigidPose leftEye = GameTracking.EyeInWorld(centre, eyeToHead[0]);
            RigidPose rightEye = GameTracking.EyeInWorld(centre, eyeToHead[1]);
            horizonReach = Math.Max(GameTracking.LateralReach(leftEye, optics[0], horizontalRight),
                GameTracking.LateralReach(rightEye, optics[1], horizontalRight));
            Vector3 cpuForward = -centre.Z;
            if (new Vector2(cpuForward.X, cpuForward.Y).LengthSquared() < 0.0001f)
                cpuForward = Vector3.Normalize(cpuForward + 0.01f * horizontalForward);
            if (stereoFrames == 0)
                log.Write("First tracked world head | eye-origin={0} | body facing={1} | position={2} | forward={3}",
                    eyeOrigin, bodyForward, centre.Position, -centre.Z);

            try
            {
                // The CPU culls and builds billboards around one tracked head. Each GL view
                // still comes from the independently calibrated OpenVR eye.
                camera.Position = ToGame(centre.Position);
                camera.Target = ToGame(centre.Position + cpuForward);
                camDir.SetValue(player, ToGame(cpuForward));
                ahead.SetValue(player, ToGame(horizontalForward));
                right.SetValue(player, ToGame(horizontalRight));
                PrepareVisibleTiles(world.ObjectManager, centre.Position, horizontalForward, leftEye, rightEye);

                // The stock mode switch owns a matrix and attribute stack level. Close it
                // before saving state and give each stock draw one matching level to pop.
                if (GLSurface.Mode2D)
                    GLSurface.Mode2D = false;
                try
                {
                    DrawEye(0, leftEye, centre.Position);
                    DrawEye(1, rightEye, centre.Position);
                    if (!skipDesktopSwap)
                    {
                        long mirror = ProfileStart();
                        graphics.SaveState();
                        try { graphics.Mirror(EngineGame.GLFramebuffer, mirrorWidth, mirrorHeight, menu.Visible); }
                        finally { graphics.RestoreState(); }
                        ProfileEnd(VrPhase.Mirror, mirror);
                    }
                }
                finally
                {
                    GLSurface.Mode2D = true;
                }
            }
            finally
            {
                sampleSky = false;
                eye = -1;
                visibleTiles.Clear();
                RenderRandom.Current = null;
                if (vegetation != null)
                    vegetation.EndPair();
                if (tileBatches != null)
                {
                    int tiles, quads;
                    if ((inWindow || tracing) && tileBatches.TryGetWorkload(out tiles, out quads))
                    {
                        if (inWindow) benchmark.MarkWorkload(tiles, quads);
                        if (tracing) stallTrace.Workload(tiles, quads);
                    }
                    tileBatches.EndPair();
                }
                camera.Position = oldPosition;
                camera.Target = oldTarget;
                lookAt.SetValue(camera, oldLookAt);
                camDir.SetValue(player, oldCamDir);
                ahead.SetValue(player, oldAhead);
                right.SetValue(player, oldRight);
                camera = null;
            }

            if (SubmitEyes())
                RecordFrame(waited, MillisecondsSince(renderStart));
            return true;
        }

        internal RigidPose TrackWorldHead(RigidPose head, Vector3 eyeOrigin, Vector3f bodyForward)
        {
            RigidPose centre = tracking.HeadInWorld(head, eyeOrigin, ToNumerics(bodyForward));
            if (!centre.IsRigid)
                throw new InvalidOperationException("The game supplied a degenerate camera position or heading.");

            // The next simulation update uses this actual rendered heading, including
            // the current body yaw and any recenter applied for this pair.
            interactionForward = ToGame(-centre.Z);
            interactionHorizontalForward = GameTracking.HorizontalForward(centre);
            return centre;
        }

        internal void UpdateCanopyEye(Vector3 eyeOrigin)
        {
            canopyEye = eyeOrigin;
            if (UseAdaptiveCanopy)
                AdaptiveCanopy.BeginPair();
        }

        private bool SubmitEyes()
        {
            long started = ProfileStart();
            bool trace = traceNextSubmit;
            traceNextSubmit = false;
            bool submitted = graphics.Submission.SubmitPair(submitEye, graphics.Texture(0), graphics.Texture(1),
                graphics.Width, graphics.Height, log, trace);
            ProfileEnd(VrPhase.Submit, started);
            stereoDrewThisFrame = true;
            if (!submitted)
            {
                Pause("SteamVR scene focus changed during submit.", false);
                return false;
            }
            submittedPairs++;
            if (sampling != null)
                sampling.ReportPair(log);
            if (awaitingTransitionSubmit)
            {
                log.Write("First successful pair after transition | pair={0} gap={1:F2} ms eye textures={2}/{3}",
                    submittedPairs, lastSuccess == 0 ? 0 : MillisecondsSince(lastSuccess), graphics.Texture(0), graphics.Texture(1));
                awaitingTransitionSubmit = false;
            }
            lastSuccess = Stopwatch.GetTimestamp();
            return true;
        }

        private void DrawEye(int index, RigidPose worldEye, Vector3 headCentre)
        {
            inverseEye = worldEye.Inverse();
            celestialEyeOffset = ToGame(worldEye.Position - headCentre);
            if (stereoFrames == 0 && eyeDraws < 2)
                log.Write("First {0} world eye | position={1} | right={2} up={3} forward={4}",
                    (EVREye)index, worldEye.Position, worldEye.X, worldEye.Y, -worldEye.Z);

            long setup = ProfileStart();
            graphics.SaveState();
            try
            {
                graphics.BeginEye(index);
                eye = index;
                projectionsThisEye = 0;
                random.Begin(index == 1);
                RenderRandom.Current = random;
                GLSurface.Mode2D = true;
                ProfileEnd(VrPhase.EyeSetupAndRestore, setup);
                long original = ProfileStart();
                if (vegetation != null)
                    vegetation.BeginEye(index);
                if (tileBatches != null)
                    tileBatches.BeginEye(index);
                if (sampling == null)
                    draw();
                else
                {
                    sampling.BeginEye(index, graphics.Samples);
                    try { draw(); }
                    finally { sampling.EndEye(); }
                }
                if (vegetation != null)
                    VegetationReplay.Current = null;
                if (tileBatches != null)
                    TileBatchReplay.Current = null;
                ProfileEnd(index == 0 ? VrPhase.LeftOriginalDraw : VrPhase.RightOriginalDraw, original);
                random.Finish();
                if (projectionsThisEye == 0)
                    throw new InvalidOperationException("The original eye draw did not reach the VR projection hook.");
                graphics.EndEye(index);
                SampleSky("after original eye draw");
                if (menu.Visible)
                {
                    long panel = ProfileStart();
                    graphics.DrawMenu(menu.ViewFrom(trackingHead.Compose(eyeToHead[index])), optics[index]);
                    ProfileEnd(VrPhase.PanelDraw, panel);
                }
                if (graphics.Samples != 0)
                {
                    long resolve = ProfileStart();
                    graphics.ResolveEye(index);
                    ProfileEnd(VrPhase.EyeResolve, resolve);
                }
                eyeDraws++;
            }
            finally
            {
                long restore = ProfileStart();
                eye = -1;
                RenderRandom.Current = null;
                if (vegetation != null)
                    VegetationReplay.Current = null;
                if (tileBatches != null)
                    TileBatchReplay.Current = null;
                if (GLSurface.Mode2D)
                    GLSurface.Mode2D = false;
                graphics.RestoreState();
                ProfileEnd(VrPhase.EyeSetupAndRestore, restore);
            }
        }

        private void PrepareGraphics(bool frontEnd = false)
        {
            IntPtr context = GameGl.CurrentContext();
            if (graphics != null && graphics.Context != context)
            {
                ReleaseGraphics("current OpenGL context changed");
            }
            int width = EngineGame.GLFramebufferWidth, height = EngineGame.GLFramebufferHeight;
            if (desktopDirty || graphics == null || mirrorWidth != width || mirrorHeight != height)
            {
                GameGl.ValidateDesktop(EngineGame.GLFramebuffer, width, height);
                int previous = GameGl.SDL_GL_GetSwapInterval();
                int result = frontEnd || previous == 0 ? 0 : GameGl.SDL_GL_SetSwapInterval(0);
                int interval = GameGl.SDL_GL_GetSwapInterval();
                skipDesktopSwap = !frontEnd && interval != 0;
                mirrorWidth = width;
                mirrorHeight = height;
                desktopDirty = false;
                log.Write("Desktop FBO={0} dimensions={1}x{2} | swap interval={3} (was {4}, set result={5}) | mirror={6}",
                    EngineGame.GLFramebuffer, width, height, interval, previous, result, !skipDesktopSwap);
            }
            if (graphics == null)
            {
                traceNextSubmit = graphicsAllocations++ < 8;
                if (traceNextSubmit)
                    OpenGlSubmission.ReportMemory(log, "before eye allocation");
                float effectiveScale = resolutionScale;
                try { graphics = AllocateGraphics(effectiveScale); }
                catch (InvalidOperationException error)
                {
                    if (effectiveScale <= 1f)
                    {
                        OpenGlSubmission.ReportMemory(log, "after failed eye allocation");
                        throw;
                    }
                    log.Write("Supersampled eye targets unavailable | {0} | retrying at recommended dimensions", error.Message);
                    effectiveScale = 1f;
                    graphics = AllocateGraphics(effectiveScale);
                }
                log.Write("VR eye quality | requested scale={0:R} MSAA={1} | effective scale={2:R} MSAA={3} | {4}x{5} per eye",
                    resolutionScale, msaaSamples, effectiveScale, graphics.Samples, graphics.Width, graphics.Height);
                if (traceNextSubmit)
                    OpenGlSubmission.ReportMemory(log, "after eye allocation");
                TraceTransition("allocated eye render targets");
            }
        }

        private GameGl AllocateGraphics(float scale)
        {
            int width = EyeTargets.ScaleDimension(vr.Width, scale);
            int height = EyeTargets.ScaleDimension(vr.Height, scale);
            if (msaaSamples != 0)
            {
                log.Write("MSAA eye attachment storage estimate | {0:F1} MiB at {1}x | {2}x{3}",
                    8.0 * (1 + msaaSamples) * width * height / 1048576, msaaSamples, width, height);
                try { return new GameGl(width, height, log, msaaSamples); }
                catch (InvalidOperationException error)
                {
                    log.Write("MSAA {0}x unavailable | {1} | retrying with single-sample eyes", msaaSamples, error.Message);
                }
            }
            log.Write("Eye attachment budget (two RGBA8 and two packed depth/stencil): {0:F1} MiB",
                16.0 * width * height / 1048576);
            return new GameGl(width, height, log);
        }

        private void CaptureMenu()
        {
            stockMenuDraw();
            Batcher.Instance.Flush();
        }

        private void ReleaseGraphics(string reason)
        {
            if (graphics == null)
                return;
            TraceTransition(reason);
            try { ClearFrame(reason); }
            finally
            {
                if (sampling != null) sampling.Release(log);
                graphics.Dispose();
                graphics = null;
            }
        }

        private void ReportFocusEvent(EVREventType type)
        {
            if (type == EVREventType.VREvent_DashboardActivated || type == EVREventType.VREvent_DashboardDeactivated)
            {
                dashboardActive = type == EVREventType.VREvent_DashboardActivated;
                controls.RequireNeutral();
                resetTurnSmoothing = true;
            }
            TraceTransition("SteamVR runtime event " + type);
        }

        private void Pause(string message, bool trackingTimeout)
        {
            ClearFrame(message);
            if (trackingStatus != message)
                ReportStatus(message);
            trackingStatus = message;
            if (!trackingTimeout)
                pausedSince = -1;
            else if (pausedSince < 0)
                pausedSince = clock.Elapsed.TotalSeconds;
            else if (clock.Elapsed.TotalSeconds - pausedSince >= 5)
                throw new InvalidOperationException("No usable HMD pose for five focused seconds.");
        }

        private void ClearFrame(string reason)
        {
            if (vr != null && vr.Clear())
                TraceTransition("ClearLastSubmittedFrame | " + reason);
        }

        private void TraceTransition(string message)
        {
            if (transitionMessages++ >= 48)
                return;
            log.Write("Transition | {0} | last successful pair={1} age={2:F2} ms", message, submittedPairs,
                lastSuccess == 0 ? 0 : MillisecondsSince(lastSuccess));
            awaitingTransitionSubmit = true;
        }

        private long ProfileStart()
        {
            if (profile == null)
                return 0;
            return benchmark.Active || (stallTrace != null && stallTrace.Collecting) ? Stopwatch.GetTimestamp() : profile.Start();
        }

        private void ProfileEnd(VrPhase phase, long started)
        {
            if (started == 0)
                return;
            bool tracing = stallTrace != null && stallTrace.Collecting;
            long duration = benchmark.Active || tracing ? Stopwatch.GetTimestamp() - started : 0;
            if (tracing)
                stallTrace.Stage(phase, duration);
            if (benchmark.Active)
                benchmark.AddStage(phase, duration);
            else if (!tracing || (phase == VrPhase.Update ? (updates - 1) % VrProfile.Interval == 0 : profile.Sampling))
                profile.End(phase, started);
        }

        private void ReportStatus(string message)
        {
            if (statusChanges++ < 24)
                log.Write(message);
        }

        private void RecordFrame(double waited, double cpu)
        {
            if (benchmark != null)
                benchmark.MarkSubmitted(lastSuccess);
            double now = clock.Elapsed.TotalSeconds;
            if (stereoFrames++ == 0)
            {
                firstSubmit = now;
                nextSample = now + 5;
                log.Write("First original stereo render and successful submissions | left texture={0} | right texture={1} | updates={2} eye draws={3}",
                    graphics.Texture(0), graphics.Texture(1), updates, eyeDraws);
            }
            lastSubmit = now;
            cpuMs += cpu;
            waitMs += waited;
            if (now < nextSample || samples >= 24 || (benchmark != null && benchmark.Active))
                return;
            samples++;
            nextSample = now + 5;
            Compositor_FrameTiming timing;
            if (vr.TryGetTiming(out timing))
                log.Write("Compositor frame sample | index={0} pre-submit GPU={1:F2} ms post-submit GPU={2:F2} ms compositor GPU={3:F2} ms total render GPU interval={4:F2} ms presents={5} dropped={6} reprojection=0x{7:X}",
                    timing.m_nFrameIndex, timing.m_flPreSubmitGpuMs, timing.m_flPostSubmitGpuMs,
                    timing.m_flCompositorRenderGpuMs, timing.m_flTotalRenderGpuMs,
                    timing.m_nNumFramePresents, timing.m_nNumDroppedFrames, timing.m_nReprojectionFlags);
        }

        private void RecordFailure(Exception error)
        {
            if (failure == null)
                failure = error;
            log.Write("VR stopped | {0}", error);
        }

        private void Close()
        {
            if (closed)
                return;
            closed = true;
            if (UseAdaptiveCanopy)
                AdaptiveCanopy.Report(log);
            if (benchmark != null)
                benchmark.Abort("VR shutdown");
            if (stallTrace != null)
                stallTrace.Report(log);
            double hz = lastSubmit > firstSubmit ? (stereoFrames - 1) / (lastSubmit - firstSubmit) : 0;
            log.Write("App totals | world updates={0}, eye draws={1}, stereo pairs submitted={2}, rate across first to last submission={3:F1} Hz, mean CPU draw+mirror+submit={4:F2} ms, mean WaitGetPoses={5:F2} ms",
                updates, eyeDraws, stereoFrames, hz, cpuMs / Math.Max(1, stereoFrames), waitMs / Math.Max(1, stereoFrames));
            log.Write("Original title panel pairs submitted: {0}", titlePairs);
            if (profile != null)
                profile.Report(log);
            if (vegetation != null)
                vegetation.Report(log);
            if (tileBatches != null)
                tileBatches.Report(log);
            if (graphics != null)
                OpenGlSubmission.ReportMemory(log, "before shutdown and graphics release");
            try
            {
                if (vr != null)
                {
                    if (submittedPairs > 0)
                        vr.ReportCumulativeStats(log);
                    ClearFrame("shutdown");
                }
            }
            finally
            {
                try
                {
                    if (graphics != null)
                    {
                        bool canDelete = graphics.Context == GameGl.CurrentContext();
                        if (sampling != null) sampling.Release(log);
                        graphics.Dispose();
                        log.Write(canDelete ? "Deleted eye and menu framebuffer resources."
                            : "The render context is no longer current. Context teardown owns its GL objects.");
                    }
                }
                finally
                {
                    if (vr != null)
                        vr.Dispose();
                }
            }
        }

        public void Dispose()
        {
            active = null;
            Volatile.Write(ref loadingLog, null);
            try { Close(); }
            finally
            {
                try { harmony.UnpatchAll(PatchId); }
                finally
                {
                    try { if (benchmark != null) benchmark.Dispose(); }
                    finally { log.Dispose(); }
                }
            }
            if (failure != null)
                throw new InvalidOperationException("In-game VR stopped. " + failure.Message + " See ProteusVR-VR.log.", failure);
        }

        private static double MillisecondsSince(long start)
        {
            return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        }

        private static Vector3 ToNumerics(Vector3f v) { return new Vector3(v.X, v.Y, v.Z); }
        private static Vector3f ToGame(Vector3 v) { return new Vector3f(v.X, v.Y, v.Z); }
    }
}
