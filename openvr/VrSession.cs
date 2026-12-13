using System;
using System.Runtime.InteropServices;
using System.Text;
using Valve.VR;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class VrSession : IDisposable
    {
        private const uint Hmd = OpenVR.k_unTrackedDeviceIndex_Hmd;
        private const ETrackingUniverseOrigin Universe = ETrackingUniverseOrigin.TrackingUniverseStanding;
        private static readonly uint EventSize = (uint)Marshal.SizeOf(typeof(VREvent_t));
        private static readonly uint TimingSize = (uint)Marshal.SizeOf(typeof(Compositor_FrameTiming));
        private static readonly uint CumulativeStatsSize = (uint)Marshal.SizeOf(typeof(Compositor_CumulativeStats));
        private readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private readonly TrackedDevicePose_t[] noGamePoses = new TrackedDevicePose_t[0];
        private readonly CVRSystem system;
        private readonly CVRCompositor compositor;
        private readonly ProbeLog log;
        private MotionInput motion;
        private bool initialized, hasSubmitted;

        internal VrSession(EVRApplicationType appType, bool configureScene, ProbeLog log, bool enableMotion = false)
        {
            this.log = log;
            log.Call("LoadLibraryEx openvr_api.dll", () => NativeModule.LoadBesideExecutable("openvr_api.dll"));
            var runtimePath = new StringBuilder(1024);
            uint required = 0;
            log.Call("VR_GetRuntimePath", () => OpenVRInterop.GetRuntimePath(runtimePath, (uint)runtimePath.Capacity, ref required),
                found => string.Format("found={0}, required={1}, path={2}", found, required, runtimePath));
            EVRInitError error = EVRInitError.None;
            try
            {
                // Use the pinned Valve binding's native wrappers and typed function tables.
                // Split the work hidden inside OpenVR.Init so the last START identifies the blocked operation.
                uint token = log.Call("VR_InitInternal2 (" + appType + ")",
                    () => OpenVR.InitInternal2(ref error, appType, ""),
                    result => string.Format("token={0}, error={1} ({2})", result, error, (int)error));
                initialized = error == EVRInitError.None;
                if (!initialized || token == 0)
                    throw new InvalidOperationException("OpenVR initialization failed: " + error);
                string client = IntPtr.Size == 4 ? "vrclient.dll" : "vrclient_x64.dll";
                log.Write("Loaded runtime module: {0}", NativeModule.LoadedPath(client));
                uint currentToken = log.Call<uint>("VR_GetInitToken", OpenVR.GetInitToken);
                if (token != currentToken)
                    throw new InvalidOperationException("OpenVR initialization token changed unexpectedly.");
                if (!log.Call("VR_IsInterfaceVersionValid " + OpenVR.IVRSystem_Version,
                    () => OpenVR.IsInterfaceVersionValid(OpenVR.IVRSystem_Version)))
                    throw new InvalidOperationException("SteamVR rejected " + OpenVR.IVRSystem_Version);
                IntPtr systemTable = GetTable(OpenVR.IVRSystem_Version);
                system = log.Call("Marshal " + OpenVR.IVRSystem_Version, () => new CVRSystem(systemTable));
                IntPtr compositorTable = GetTable(OpenVR.IVRCompositor_Version);
                compositor = log.Call("Marshal " + OpenVR.IVRCompositor_Version, () => new CVRCompositor(compositorTable));
                log.Write("Negotiated {0} and {1} function tables.", OpenVR.IVRSystem_Version, OpenVR.IVRCompositor_Version);
                if (!configureScene)
                    return;

                // The action manifest must precede even the first system event poll.
                if (enableMotion)
                    motion = MotionInput.Start(GetTable, AppDomain.CurrentDomain.BaseDirectory, log);

                log.Call("IVRCompositor.SetTrackingSpace " + Universe, () => compositor.SetTrackingSpace(Universe));
                if (log.Call<ETrackingUniverseOrigin>("IVRCompositor.GetTrackingSpace", compositor.GetTrackingSpace) != Universe)
                    throw new InvalidOperationException("SteamVR did not select the standing tracking universe.");
                log.Write("Tracking: {0}, metres, +Y up, forward -Z.", Universe);
                uint w = 0, h = 0;
                log.Call("IVRSystem.GetRecommendedRenderTargetSize", () => {
                    system.GetRecommendedRenderTargetSize(ref w, ref h);
                    return w + "x" + h;
                });
                Width = checked((int)w);
                Height = checked((int)h);
                log.Write("Headset: {0} | driver: {1}", Property(ETrackedDeviceProperty.Prop_ModelNumber_String),
                    Property(ETrackedDeviceProperty.Prop_TrackingSystemName_String));
                ETrackedPropertyError propertyError = ETrackedPropertyError.TrackedProp_Success;
                float refresh = log.Call("IVRSystem.GetFloatTrackedDeviceProperty DisplayFrequency",
                    () => system.GetFloatTrackedDeviceProperty(Hmd, ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref propertyError),
                    result => string.Format("{0} Hz, error={1}", result, propertyError));
                if (propertyError == ETrackedPropertyError.TrackedProp_Success && RigidPose.IsFinite(refresh) && refresh > 0)
                    log.Write("Reported headset refresh: {0:F2} Hz", refresh);
                else
                    log.Write("Headset refresh unavailable ({0}, value={1}).", propertyError, refresh);
                log.Write("Recommended eye dimensions: {0}x{1}", Width, Height);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal int Width { get; private set; }
        internal int Height { get; private set; }

        private IntPtr GetTable(string version)
        {
            string name = "FnTable:" + version;
            EVRInitError error = EVRInitError.None;
            IntPtr table = log.Call("VR_GetGenericInterface " + name, () => OpenVR.GetGenericInterface(name, ref error),
                result => string.Format("pointer=0x{0:X}, error={1} ({2})", result.ToInt64(), error, (int)error));
            if (table == IntPtr.Zero || error != EVRInitError.None)
                throw new InvalidOperationException("SteamVR did not supply " + name + " | " + error);
            return table;
        }

        internal EyeView ReadEye(EVREye eye, ProbeLog log)
        {
            RigidPose eyeToHead = RigidPose.FromOpenVr(log.Call("IVRSystem.GetEyeToHeadTransform " + eye,
                () => system.GetEyeToHeadTransform(eye)));
            const float near = 0.05f, far = 30f;
            float[] projection = log.Call("IVRSystem.GetProjectionMatrix " + eye,
                () => ReadProjection(eye, near, far), result => "OpenGL projection read");
            float l = 0, r = 0, t = 0, b = 0;
            log.Call("IVRSystem.GetProjectionRaw " + eye, () => system.GetProjectionRaw(eye, ref l, ref r, ref t, ref b));
            if (!eyeToHead.IsRigid || !(l < r && t < b) || !(projection[0] > 0 && projection[5] > 0)
                || Array.Exists(projection, value => !RigidPose.IsFinite(value)))
                throw new InvalidOperationException("Invalid eye calibration from SteamVR: " + eye);
            log.Write("{0} eye-to-head: X={1} Y={2} Z={3} offset(m)={4}", eye,
                eyeToHead.X, eyeToHead.Y, eyeToHead.Z, eyeToHead.Position);
            log.Write("{0} raw tangents L={1:F5} R={2:F5} T={3:F5} B={4:F5}; GL projection offsets={5:F5},{6:F5}; near/far={7}/{8} m",
                eye, l, r, t, b, projection[8], projection[9], near, far);
            return new EyeView(eyeToHead, projection);
        }

        internal float[] ReadProjection(EVREye eye, float near, float far)
        {
            return Projection.FromOpenVr(system.GetProjectionMatrix(eye, near, far));
        }

        internal bool QuitRequested()
        {
            bool originChanged;
            return QuitRequested(out originChanged);
        }

        internal bool QuitRequested(out bool originChanged, Action<EVREventType> focusEvent = null)
        {
            originChanged = false;
            var e = new VREvent_t();
            while (system.PollNextEvent(ref e, EventSize))
            {
                var type = (EVREventType)e.eventType;
                if (motion != null) motion.Observe(type);
                if (focusEvent != null && (type == EVREventType.VREvent_DashboardActivated ||
                    type == EVREventType.VREvent_DashboardDeactivated ||
                    type == EVREventType.VREvent_InputFocusChanged ||
                    type == EVREventType.VREvent_SceneApplicationChanged ||
                    type == EVREventType.VREvent_SceneApplicationStateChanged))
                    focusEvent(type);
                if (e.eventType == (uint)EVREventType.VREvent_StandingZeroPoseReset ||
                    e.eventType == (uint)EVREventType.VREvent_ChaperoneUniverseHasChanged)
                    originChanged = true;
                if (e.eventType == (uint)EVREventType.VREvent_Quit)
                {
                    system.AcknowledgeQuit_Exiting();
                    return true;
                }
            }
            return false;
        }

        internal MotionSample ReadMotion(uint processId, bool atTitle)
        {
            if (motion == null) return default(MotionSample);
            try
            {
                if (system.IsInputAvailable() && (!atTitle || SceneAcceptsGameplayInput(processId)))
                    return motion.Read();
            }
            catch (Exception error)
            {
                motion = null;
                log.Write("SteamVR motion polling disabled | {0}", error.Message);
            }
            return default(MotionSample);
        }

        internal EVRCompositorError WaitForPose(out RigidPose pose, out string tracking)
        {
            EVRCompositorError error = compositor.WaitGetPoses(poses, noGamePoses);
            pose = default(RigidPose);
            tracking = null;
            if (error == EVRCompositorError.None)
            {
                TrackedDevicePose_t hmd = poses[Hmd];
                if (hmd.bDeviceIsConnected && hmd.bPoseIsValid && hmd.eTrackingResult == ETrackingResult.Running_OK)
                {
                    pose = RigidPose.FromOpenVr(hmd.mDeviceToAbsoluteTracking);
                    if (!pose.IsRigid)
                        tracking = "Waiting for tracking: invalid pose matrix";
                }
                else
                    tracking = hmd.bDeviceIsConnected
                        ? "Waiting for tracking: invalid or degraded HMD pose" : "Waiting for tracking: HMD disconnected";
            }
            return error;
        }

        internal bool ReadyForTitleAnchor()
        {
            if (system.ShouldApplicationPause())
                return false;
            EDeviceActivityLevel activity = system.GetTrackedDeviceActivityLevel(Hmd);
            // Some drivers provide no activity classification. The title also requires
            // a short run of current, steady, forward-facing poses.
            return activity == EDeviceActivityLevel.k_EDeviceActivityLevel_UserInteraction ||
                activity == EDeviceActivityLevel.k_EDeviceActivityLevel_Unknown;
        }

        internal bool SceneAcceptsGameplayInput(uint processId)
        {
            uint scene = compositor.GetCurrentSceneFocusProcess();
            return !system.ShouldApplicationPause() && (scene == 0 || scene == processId);
        }

        internal EVRCompositorError Submit(EVREye eye, IntPtr texture)
        {
            var descriptor = new Texture_t {
                handle = texture, eType = ETextureType.OpenGL, eColorSpace = EColorSpace.Gamma
            };
            var bounds = new VRTextureBounds_t { uMax = 1, vMax = 1 };
            hasSubmitted = true;
            return compositor.Submit(eye, ref descriptor, ref bounds, EVRSubmitFlags.Submit_Default);
        }

        internal bool Clear()
        {
            if (hasSubmitted)
            {
                hasSubmitted = false;
                compositor.ClearLastSubmittedFrame();
                return true;
            }
            return false;
        }

        internal bool TryGetTiming(out Compositor_FrameTiming timing, uint framesAgo = 0)
        {
            timing = new Compositor_FrameTiming { m_nSize = TimingSize };
            return compositor.GetFrameTiming(ref timing, framesAgo);
        }

        internal int ReadRecentTimings(Compositor_FrameTiming[] timings)
        {
            timings[0].m_nSize = TimingSize;
            return (int)Math.Min((uint)timings.Length, compositor.GetFrameTimings(timings));
        }

        internal EVRCompositorError ReadPosePredictionIds(out uint render, out uint game)
        {
            render = game = 0;
            return compositor.GetLastPosePredictionIDs(ref render, ref game);
        }

        internal Compositor_CumulativeStats ReadCumulativeStats()
        {
            var stats = new Compositor_CumulativeStats();
            compositor.GetCumulativeStats(ref stats, CumulativeStatsSize);
            return stats;
        }

        internal void ReportCumulativeStats(ProbeLog log)
        {
            var stats = ReadCumulativeStats();
            log.Write("Compositor cumulative stats | pid={0} submits={1} presents={2} dropped={3} reprojected={4}",
                stats.m_nPid, stats.m_nNumFrameSubmits, stats.m_nNumFramePresents, stats.m_nNumDroppedFrames,
                stats.m_nNumReprojectedFrames);
        }

        private string Property(ETrackedDeviceProperty property)
        {
            var buffer = new StringBuilder(256);
            ETrackedPropertyError error = ETrackedPropertyError.TrackedProp_Success;
            log.Call("IVRSystem.GetStringTrackedDeviceProperty " + property,
                () => system.GetStringTrackedDeviceProperty(Hmd, property, buffer, (uint)buffer.Capacity, ref error),
                result => string.Format("length={0}, error={1}", result, error));
            return error == ETrackedPropertyError.TrackedProp_Success ? buffer.ToString() : "(unavailable: " + error + ")";
        }

        public void Dispose()
        {
            if (!initialized)
                return;
            initialized = false;
            motion = null;
            try { Clear(); }
            finally { log.Call("VR_ShutdownInternal", OpenVR.ShutdownInternal); }
        }

        internal struct EyeView
        {
            internal readonly RigidPose EyeToHead;
            internal readonly float[] Projection;

            internal EyeView(RigidPose eyeToHead, float[] projection)
            {
                EyeToHead = eyeToHead;
                Projection = projection;
            }
        }
    }
}
