using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;
using Tianxia.Drawing;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Filing;
using Vector2f = Wuwei.Maths.Vector2f;
using Vector3f = Wuwei.Maths.Vector3f;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private static void TestCloudDraw(GameVr game)
        {
            const float eyeLevel = 0.30f;
            var position = new Vector3(4f, 5f, 0.2f);
            var cloudCentre = new Vector3(4f, 6f, 1.5f);
            var cloudTint = new ColorF(0.9f, 0.8f, 0.7f, 0.65f);
            var fixture = new CloudScene(position, cloudCentre, cloudTint);
            var tracking = new GameTracking();
            Require(tracking.TryAnchor(RigidPose.Identity), "cloud fixture tracking anchor");
            Vector3 avatarEye = GameTracking.AvatarEyeOrigin(position, eyeLevel);
            FieldInfo origin = AccessTools.Field(typeof(GameVr), "cloudEyeOrigin");
            FieldInfo active = AccessTools.Field(typeof(GameVr), "active");
            FieldInfo eye = AccessTools.Field(typeof(GameVr), "eye");
            var observer = new Harmony("ProteusVR.VRSmoke.CloudVertices");
            observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Draw",
                new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) }),
                prefix: new HarmonyMethod(typeof(VrSmoke), "RecordBillboardQuad"));
            observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Flush", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(VrSmoke), "SkipCloudFlush"));
            try
            {
                RigidPose standing = tracking.HeadInWorld(RigidPose.Identity, avatarEye, Vector3.UnitY);
                var flat = fixture.Draw(standing);
                Close(CloudCentre(flat[0].Item1), cloudCentre, "stock cloud has a world-space centre");
                Require(flat[0].Item3.All(color => color.Equals(cloudTint)), "stock cloud palette and alpha");
                float flatWidth = Vector3.Distance(flat[0].Item1[0], flat[0].Item1[1]);
                Require(flatWidth < 1.9f, "close cloud invokes stock distance shrink");

                var scenarios = new[] {
                    Tuple.Create("head yaw", MakeCloudPose(0.48f, 0, 0, Vector3.Zero), Vector3.UnitY),
                    Tuple.Create("head pitch and roll", MakeCloudPose(0, 0.41f, 0.30f, Vector3.Zero), Vector3.UnitY),
                    Tuple.Create("head translation", MakeCloudPose(0, 0, 0, new Vector3(0.42f, 0.22f, -0.32f)), Vector3.UnitY),
                    Tuple.Create("controller yaw", RigidPose.Identity, Vector3.UnitX)
                };
                active.SetValue(null, game);
                origin.SetValue(game, ToGameVector(avatarEye));
                eye.SetValue(game, 0);
                var reference = fixture.Draw(standing);
                MatchCloud(reference[0], flat[0], "VR on-axis flat reference");
                MatchCloud(reference[1], flat[1], "rain at the same camera pose");

                var wrapped = new CloudScene(position, cloudCentre + new Vector3(20, -20, 0), cloudTint);
                eye.SetValue(game, -1);
                wrapped.Draw(standing, 0);
                for (int e = 0; e < 2; e++)
                {
                    eye.SetValue(game, e);
                    var local = wrapped.Draw(standing);
                    MatchCloud(local[0], reference[0], "periodic cloud position and shrink for each eye");
                    MatchCloud(local[1], reference[1], "periodic rain position for each eye");
                }
                FieldInfo view = AccessTools.Field(typeof(GameVr), "inverseEye");
                object savedView = view.GetValue(game);
                try
                {
                    view.SetValue(game, RigidPose.Identity);
                    wrapped.Draw(standing); // The cloud centre is 1.5 units behind the eye.
                    view.SetValue(game, new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 2f * Vector3.UnitZ));
                    wrapped.Draw(standing, 0);
                }
                finally { view.SetValue(game, savedView); }
                eye.SetValue(game, -1);
                wrapped.Draw(standing, 0);

                foreach (var scenario in scenarios)
                {
                    RigidPose tracked = tracking.HeadInWorld(scenario.Item2, avatarEye, scenario.Item3);
                    eye.SetValue(game, -1);
                    var previous = fixture.Draw(tracked);
                    float oldMotion = Vector3.Distance(previous[0].Item1[0], flat[0].Item1[0]);
                    if (scenario.Item1 != "head pitch and roll")
                        Require(oldMotion > 0.01f, "previous cloud world corner moves with " + scenario.Item1);
                    else
                        MatchCloud(previous[0], flat[0], "stock geometry ignores pure pitch and roll at fixed yaw");

                    eye.SetValue(game, 0);
                    var left = fixture.Draw(tracked);
                    eye.SetValue(game, 1);
                    var right = fixture.Draw(tracked);
                    MatchCloud(left[0], reference[0], "shared cloud geometry with " + scenario.Item1);
                    MatchCloud(right[0], left[0], "paired cloud vertices with " + scenario.Item1);
                    MatchCloud(right[1], previous[1], "rain uses stock camera inputs with " + scenario.Item1);
                    Vector3 point = right[0].Item1[0];
                    Vector3 leftPoint = ViewCloudPoint(tracked, -0.032f, point);
                    Vector3 rightPoint = ViewCloudPoint(tracked, 0.032f, point);
                    Close(leftPoint - rightPoint, Vector3.UnitX * (0.064f * GameTracking.UnitsPerMetre),
                        "shared world corner retains real stereo parallax");
                    Require(Vector3.Distance(leftPoint, ViewCloudPoint(standing, -0.032f, point)) > 0.01f,
                        "view of the shared corner responds to " + scenario.Item1);
                    Console.WriteLine("Cloud vertices | {0} | previous corner delta {1:F5} | corrected delta {2:F5}",
                        scenario.Item1, oldMotion, Vector3.Distance(flat[0].Item1[0], right[0].Item1[0]));
                }

                position += new Vector3(0.5f, -0.45f, 0.15f);
                fixture.Player.Position = ToGameVector(position);
                avatarEye = GameTracking.AvatarEyeOrigin(position, eyeLevel);
                origin.SetValue(game, ToGameVector(avatarEye));
                RigidPose walked = tracking.HeadInWorld(RigidPose.Identity, avatarEye, Vector3.UnitX);
                var moved = fixture.Draw(walked);
                Close(CloudCentre(moved[0].Item1), cloudCentre, "avatar movement keeps the simulated cloud centre");
                Vector3 edge = moved[0].Item1[1] - moved[0].Item1[0];
                Require(Math.Abs(edge.Y) > 0.1f && edge.Length() > flatWidth + 0.05f, "avatar movement changes cloud yaw and shrink");
                Require(moved[0].Item2.SequenceEqual(flat[0].Item2), "avatar movement retains the selected cloud UVs");

                fixture.AdvanceWind();
                var wind = fixture.Draw(walked);
                Close(CloudCentre(wind[0].Item1), cloudCentre + 0.2f * Vector3.UnitX, "stock wind advects the actual quad");
                fixture.SetStratus(false);
                Require(fixture.Draw(walked, 0).Length == 0, "stock weather flag hides the stratus draw");
                fixture.SetStratus(true);
                fixture.SetCloudFrame(2);
                var frame = fixture.Draw(walked);
                Require(!frame[0].Item2.SequenceEqual(wind[0].Item2), "stock sprite frame selects new atlas UVs");
                Close(frame[0].Item1[0], wind[0].Item1[0], "atlas change keeps the cloud geometry");
                Require(frame[0].Item3.SequenceEqual(wind[0].Item3), "wind and atlas change preserve tint and alpha");

                // Both horizontal axes remain finite when the sprite is directly overhead.
                origin.SetValue(game, ToGameVector(cloudCentre + new Vector3(0.2f, 0f, -1f)));
                var overhead = fixture.Draw(walked);
                Require(overhead[0].Item1.All(vertex => RigidPose.IsFinite(vertex.X) &&
                    RigidPose.IsFinite(vertex.Y) && RigidPose.IsFinite(vertex.Z)), "overhead cloud has finite corners");
                Require(Vector3.Distance(overhead[0].Item1[0], overhead[0].Item1[2]) > 0.1f, "overhead cloud retains area");

                origin.SetValue(game, ToGameVector(avatarEye));
                fixture.SetCloudCentre(avatarEye + new Vector3(0, 9.5f, 0.8f));
                var outer = fixture.Draw(walked);
                var leaned = tracking.HeadInWorld(MakeCloudPose(0, 0, 0, new Vector3(0, 0, -0.5f)),
                    avatarEye, Vector3.UnitX);
                MatchCloud(fixture.Draw(leaned)[0], outer[0], "head translation leaves the outer height fade fixed");
                eye.SetValue(game, -1);
                var flatOuter = fixture.Draw(walked);
                var flatLeaned = fixture.Draw(leaned);
                Require(Vector3.Distance(flatOuter[0].Item1[0], flatLeaned[0].Item1[0]) > 0.01f,
                    "stock camera distance changes the outer cloud geometry");

                var flatWithHooks = fixture.Draw(walked);
                active.SetValue(null, null);
                var stock = fixture.Draw(walked);
                MatchCloud(flatWithHooks[0], stock[0], "flat draw ignores inactive VR");
                MatchCloud(flatWithHooks[1], stock[1], "flat rain ignores inactive VR");
                Console.WriteLine("Cloud vertices passed | avatar movement, real stereo depth, stock wind, weather, atlas, rain and flat draw.");
            }
            finally
            {
                eye.SetValue(game, -1);
                active.SetValue(null, null);
                observer.UnpatchAll(observer.Id);
            }
        }

        private static bool SkipCloudFlush() { return false; }

        private static bool cloudHoleBlendSeen;

        private static void TestCloudHoleBlending(ProbeLog log)
        {
            var active = AccessTools.Field(typeof(GameVr), "active");
            var eye = AccessTools.Field(typeof(GameVr), "eye");
            var observer = new Harmony("ProteusVR.VRSmoke.CloudHoleBlend");
            observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Flush", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(VrSmoke), "ObserveCloudHoleBlend"));
            bool original = Gl.glIsEnabled(Gl.GL_BLEND);
            try
            {
                using (var game = new GameVr(new ProbeLog("VrCloudHoleBlend.log"), 1f))
                {
                    active.SetValue(null, game);
                    Gl.glDisable(Gl.GL_BLEND);
                    GameVr.FlushCloudHoles(Batcher.Instance);
                    Require(!cloudHoleBlendSeen && !Gl.glIsEnabled(Gl.GL_BLEND), "flat cloud flush keeps its inherited state");
                    for (int index = 0; index < 2; index++)
                    {
                        eye.SetValue(game, index);
                        GameVr.FlushCloudHoles(Batcher.Instance);
                        Require(cloudHoleBlendSeen && !Gl.glIsEnabled(Gl.GL_BLEND), "cloud holes blend within each eye flush");
                    }
                    Gl.glEnable(Gl.GL_BLEND);
                    GameVr.FlushCloudHoles(Batcher.Instance);
                    Require(cloudHoleBlendSeen && Gl.glIsEnabled(Gl.GL_BLEND), "cloud flush preserves existing blending");
                }
                log.Write("Cloud hole blend state passed for both eyes and flat drawing.");
            }
            finally
            {
                active.SetValue(null, null);
                if (original) Gl.glEnable(Gl.GL_BLEND);
                else Gl.glDisable(Gl.GL_BLEND);
                observer.UnpatchAll(observer.Id);
            }
        }

        private static bool ObserveCloudHoleBlend()
        {
            cloudHoleBlendSeen = Gl.glIsEnabled(Gl.GL_BLEND);
            return false;
        }

        private static Vector3 CloudCentre(Vector3[] corners) { return (corners[0] + corners[2]) / 2; }

        private static RigidPose MakeCloudPose(float yaw, float pitch, float roll, Vector3 displacement)
        {
            Quaternion rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);
            return new RigidPose(Vector3.Transform(Vector3.UnitX, rotation), Vector3.Transform(Vector3.UnitY, rotation),
                Vector3.Transform(Vector3.UnitZ, rotation), displacement);
        }

        private static Vector3 ViewCloudPoint(RigidPose head, float eyeOffset, Vector3 worldPoint)
        {
            var offset = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX * eyeOffset);
            var view = GameTracking.EyeInWorld(head, offset).Inverse();
            return view.Direction(worldPoint) + view.Position;
        }

        private static void MatchCloud(Tuple<Vector3[], Vector2f[], ColorF[]> actual,
            Tuple<Vector3[], Vector2f[], ColorF[]> expected, string message)
        {
            for (int i = 0; i < 4; i++)
                Close(actual.Item1[i], expected.Item1[i], message);
            Require(actual.Item2.SequenceEqual(expected.Item2) && actual.Item3.SequenceEqual(expected.Item3), message);
        }

        private sealed class CloudScene
        {
            private static readonly Type LayerType = typeof(GameWorld).Assembly.GetType("Proteus.World.CloudLayer", true);
            private static readonly Type SpriteType = AccessTools.Inner(LayerType, "Sprite");
            private readonly object layer = FormatterServices.GetUninitializedObject(LayerType);
            private readonly Camera camera = new Camera();
            private readonly object cloud;
            internal readonly PlayerObject Player = (PlayerObject)FormatterServices.GetUninitializedObject(typeof(PlayerObject));

            internal CloudScene(Vector3 avatar, Vector3 centre, ColorF tint)
            {
                var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld));
                var realtimeCamera = FormatterServices.GetUninitializedObject(
                    typeof(GameWorld).Assembly.GetType("Proteus.World.RealtimeGameCamera", true));
                Set(realtimeCamera, "mTxCamera", camera);
                Set(world, "mRtGameCamera", realtimeCamera);
                Set(world, "mPlayer", Player);
                Set(world, "mRNG", new WwRandom(17));
                Player.Position = ToGameVector(avatar);
                var palette = (ClutManager)FormatterServices.GetUninitializedObject(typeof(ClutManager));
                Set(palette, "mColourCacheValid", true);
                Set(palette, "mColourCache", new Dictionary<string, ColorF> { { "below", tint }, { "above", ColorF.White } });
                Set(world, "mClutManagers", new[] { palette });
                Set(world, "mCurrentGeneralTintColor", ColorF.White);
                Set(layer, "mWorld", world);
                Set(layer, "mAvgHeight", centre.Z);
                Set(layer, "mHeightRange", 0.5f);
                Set(layer, "mBillboardCloudAreaRadius", 10f);
                Set(layer, "mCloudColorFromBelow", "below");
                Set(layer, "mCloudColorFromAbove", "above");
                Set(layer, "mTextureHandle", new TextureHandle("cloud-smoke"));
                Set(layer, "mFullLayer", true);
                FieldInfo holes = AccessTools.Field(LayerType, "mHoles");
                holes.SetValue(layer, Activator.CreateInstance(holes.FieldType));
                SetStratus(true);
                cloud = AddSprite("mClouds", true, centre, 1);
                Set(cloud, "mSpriteEaseSize", 1f);
                object rain = AddSprite("mRaindrops", false, centre - Vector3.UnitZ, 4);
                Set(rain, "TempVisFlag", true);
            }

            internal Tuple<Vector3[], Vector2f[], ColorF[]>[] Draw(RigidPose pose, int count = 2)
            {
                camera.Position = ToGameVector(pose.Position);
                Vector3 heading = GameTracking.HorizontalForward(pose);
                Set(Player, "mRightVec", ToGameVector(Vector3.Cross(heading, Vector3.UnitZ)));
                var quads = CaptureBillboards(AccessTools.Method(LayerType, "Render"), layer, null);
                Require(quads.Length == count, "stock cloud layer emits expected cloud and rain batcher quads");
                return quads;
            }

            internal void SetStratus(bool enabled)
            {
                AccessTools.PropertySetter(LayerType, "Stratus").Invoke(layer, new object[] { enabled });
            }

            internal void AdvanceWind()
            {
                Set(layer, "mWindDir", new Vector2f(1f, 0f));
                Set(layer, "mWindSpeed", 0.2f);
                AccessTools.Method(LayerType, "UpdateClouds").Invoke(layer, new object[] { 1f });
            }

            internal void SetCloudFrame(int frame)
            {
                AccessTools.PropertySetter(SpriteType, "Frame").Invoke(cloud, new object[] { frame });
            }

            internal void SetCloudCentre(Vector3 centre) { Set(cloud, "mPos", ToGameVector(centre)); }

            private object AddSprite(string fieldName, bool isCloud, Vector3 centre, int frame)
            {
                var constructor = AccessTools.Constructor(SpriteType, new[] { typeof(bool), typeof(Vector3f), typeof(int) });
                var sprite = constructor.Invoke(new object[] { isCloud, ToGameVector(centre), frame });
                var field = AccessTools.Field(LayerType, fieldName);
                var list = (IList)Activator.CreateInstance(field.FieldType);
                list.Add(sprite);
                field.SetValue(layer, list);
                return sprite;
            }

            private static void Set(object instance, string field, object value)
            {
                AccessTools.Field(instance.GetType(), field).SetValue(instance, value);
            }
        }
    }
}
