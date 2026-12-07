using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Tianxia.Drawing;
using Wuwei.Animationery;
using Wuwei.Core;
using Wuwei.Drawing;
using Wuwei.Filing;
using Vector2f = Wuwei.Maths.Vector2f;
using Vector3f = Wuwei.Maths.Vector3f;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private sealed class HerbSmoke : IDisposable
        {
            private static readonly Type Herb = typeof(GameWorld).Assembly.GetType("Proteus.World.Herb", true);
            private static readonly Type HerbDefinition = typeof(GameWorld).Assembly.GetType("Proteus.World.WDBI_Herb", true);
            private static readonly TextureHandle Texture = new TextureHandle("herb-smoke");
            private static readonly FieldInfo Active = AccessTools.Field(typeof(GameVr), "active");
            private static readonly FieldInfo Eye = AccessTools.Field(typeof(GameVr), "eye");
            private static readonly FieldInfo TweakTime = AccessTools.Field(Herb, "mTweakTime");
            private static readonly FieldInfo TweakOutput = AccessTools.Field(Herb, "mTweakOut");
            private static readonly FieldInfo CamDir = AccessTools.Field(typeof(PlayerObject), "mCamDir");
            private static readonly FieldInfo Right = AccessTools.Field(typeof(PlayerObject), "mRightVec");
            private static readonly MethodInfo SwitchSeason = AccessTools.Method(Herb, "SetSpriteForSeason");
            private static readonly Vector3 Ground = new Vector3(4.5f, 4.5f, 0.125f);
            private static readonly Vector3 South = Ground - 0.75f * Vector3.UnitY;
            private static readonly ColorF Purple = new ColorF(0.65f, 0.3f, 0.75f, 1f);
            private static readonly ColorF Green = new ColorF(0.3f, 0.7f, 0.25f, 1f);
            private static readonly SampleException InjectedFailure = new SampleException();

            private sealed class SampleException : Exception { }

            private readonly GameVr game;
            private readonly GameTracking tracking;
            private readonly GameWorld world = Make<GameWorld>();
            private readonly PlayerObject player = Make<PlayerObject>();
            private readonly Camera camera = new Camera();
            private readonly WorldObject willowherb, reed;
            private readonly Harmony observer = new Harmony("ProteusVR.VRSmoke.HerbVertices");
            private Quad stock, stockTurn, stockTweak, stockGreen;
            private static Quad captured;
            private static bool failCapture;

            private sealed class Quad
            {
                internal Vector3[] Vertices;
                internal Vector2f[] Uvs;
                internal ColorF[] Colors;
                internal Vector3 Bottom { get { return (Vertices[2] + Vertices[3]) * 0.5f; } }
                internal Vector3 Right { get { return Vector3.Normalize(Vertices[2] - Vertices[3]); } }
            }

            internal HerbSmoke(GameVr game)
            {
                this.game = game;
                tracking = (GameTracking)AccessTools.Field(typeof(GameVr), "tracking").GetValue(game);
                Require(tracking.TryAnchor(RigidPose.Identity), "anchor herb fixture");
                var renderer = Make<TerrainRenderer>();
                Field(world, "mTxRenderer", renderer);
                Field(renderer, "mCamera", camera);
                Field(world, "mPlayer", player);
                Field(world, "mRNG", new WwRandom(29));
                var administrator = AccessTools.Field(typeof(GameWorld), "mDivineAdministrator");
                administrator.SetValue(world, Activator.CreateInstance(administrator.FieldType, true));
                Field(player, "mWorld", world);
                var palette = Make<ClutManager>();
                Field(palette, "mColourCacheValid", true);
                Field(palette, "mColourCache", new Dictionary<string, ColorF> { { "willow", Purple }, { "reed", Green } });
                Field(world, "mClutManagers", new[] { palette, palette, palette, palette });
                var vignette = Make<VignetteManager>();
                Field(vignette, "mSpriteScale", 1f);
                Field(world, "mVignetteManager", vignette);
                willowherb = Plant("willow", new Rectangle(128, 80, 16, 16), new Rectangle(128, 96, 16, 32));
                reed = Plant("reed", new Rectangle(128, 0, 16, 16), new Rectangle(128, 16, 16, 16));
                observer.Patch(AccessTools.DeclaredMethod(typeof(Batcher), "Draw",
                    new[] { typeof(long), typeof(Vector3f[]), typeof(Vector2f[]), typeof(ColorF[]) }),
                    prefix: new HarmonyMethod(typeof(HerbSmoke), "Observe"));
            }

            internal void CaptureStock()
            {
                View(South, 0.3f, RigidPose.Identity, Vector3.UnitY);
                stock = Draw(willowherb);
                stockGreen = Draw(reed);
                View(South, 0.3f, RigidPose.Identity, Vector3.UnitX);
                stockTurn = Draw(willowherb);
                Close(stock.Right, Vector3.UnitX, "stock herb uses the camera right axis");
                Close(stockTurn.Right, -Vector3.UnitY, "stock stationary yaw turns the herb quad");
                Close(stock.Bottom, Ground, "stock bottom anchor");
                View(South, 0.3f, RigidPose.Identity, Vector3.UnitY);
                Tweak(0.045f);
                stockTweak = Draw(willowherb);
                Tweak(0f);
            }

            internal void Verify()
            {
                Active.SetValue(null, game);
                try
                {
                    View(South, 0.3f, RigidPose.Identity, Vector3.UnitY);
                    Same(Draw(willowherb), stock, "unchanged flat purple herb vertices");
                    Same(Draw(reed), stockGreen, "unchanged flat green herb vertices");
                    Tweak(0.045f);
                    Same(Draw(willowherb), stockTweak, "unchanged flat animated sway corners");
                    Tweak(0f);
                    View(South, 0.3f, RigidPose.Identity, Vector3.UnitX);
                    Same(Draw(willowherb), stockTurn, "unchanged flat controller-yaw behavior");

                    View(South, 0.3f, RigidPose.Identity, Vector3.UnitY);
                    Quad initial = Stereo(willowherb);
                    Same(initial, stock, "matching avatar facing preserves original herb geometry");
                    Same(Stereo(reed), stockGreen, "both plant types use the same stock render path");
                    var yaw = new RigidPose(-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, Vector3.Zero);
                    var pitch = new RigidPose(Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY, Vector3.Zero);
                    var roll = new RigidPose(Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ, Vector3.Zero);
                    var lean = new RigidPose(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.2f, 0.35f, -0.2f));
                    foreach (Vector3 body in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY + Vector3.UnitZ,
                        Vector3.UnitY - Vector3.UnitZ })
                    {
                        View(South, 0.3f, RigidPose.Identity, body);
                        Same(Stereo(willowherb), initial, "stationary controller yaw and pitch leave herb corners fixed");
                    }
                    foreach (RigidPose head in new[] { yaw, pitch, roll, lean, yaw.Compose(pitch).Compose(roll).Compose(lean) })
                    {
                        View(South, 0.3f, head, Vector3.UnitY);
                        Same(Stereo(willowherb), initial, "tracked head motion changes the viewpoint only");
                    }
                    camera.Position = ToGameVector(Ground - 42f * Vector3.UnitY);
                    captured = null;
                    willowherb.Draw();
                    Require(captured == null, "stock tracked-camera distance culling still controls visibility");

                    foreach (float run in new[] { 0.9f, 0.15f, 0.75f })
                    {
                        View(Ground - run * Vector3.UnitY, 0.3f, RigidPose.Identity, Vector3.UnitY);
                        Same(Stereo(willowherb), initial, "approaching and retreating on the same bearing keeps the basis");
                    }
                    for (int step = 0; step < 8; ++step)
                    {
                        double angle = step * Math.PI / 4;
                        var toward = new Vector3((float)Math.Sin(angle), (float)Math.Cos(angle), 0);
                        View(Ground - 0.5f * toward, 0.3f, RigidPose.Identity, Vector3.UnitY);
                        Quad orbit = Stereo(willowherb);
                        Close(orbit.Right, Vector3.Cross(toward, Vector3.UnitZ), "orbit follows only the avatar bearing");
                        Close(orbit.Bottom, Ground, "orbit preserves the stock bottom anchor");
                        Close(orbit.Vertices[1] - orbit.Vertices[2], initial.Vertices[1] - initial.Vertices[2],
                            "orbit preserves the upright stock axis and height");
                    }
                    foreach (float elevation in new[] { -0.3f, 0.3f })
                        foreach (float eyeHeight in new[] { 0.15f, 0.3f, 0.5f })
                        {
                            View(South + elevation * Vector3.UnitZ, eyeHeight, pitch, Vector3.UnitY);
                            Same(Stereo(willowherb), initial, "slope, eye height and look-down view preserve world geometry");
                        }

                    var tile = Make<MapTile>();
                    Field(tile, "mMinorObjectInstantances", new List<WorldObject> { willowherb, reed });
                    var resolve = AccessTools.Method(typeof(PlayerObject), "ResolveCollisions");
                    Vector3 before = Ground - 0.01f * Vector3.UnitY, after = Ground + 0.01f * Vector3.UnitY;
                    object[] collision = { ToGameVector(before), ToGameVector(after), new List<MapTile> { tile } };
                    Require(!(bool)resolve.Invoke(player, collision) && ((Vector3f)collision[1]).Equals(ToGameVector(after)),
                        "the stock walking resolver permits travel through minor plants");
                    View(before, 0.3f, pitch, Vector3.UnitY);
                    Quad near = Stereo(willowherb);
                    View(Ground, 0.3f, pitch, Vector3.UnitY);
                    Quad over = Stereo(willowherb);
                    View(after, 0.3f, pitch, Vector3.UnitY);
                    Quad across = Stereo(willowherb);
                    Close(over.Right, Vector3.UnitX, "coincident herb bearing has a finite deterministic axis");
                    Close(across.Right, -near.Right, "opposite bearings retain the expected crossing reversal");
                    Close(across.Bottom, over.Bottom, "walking through keeps the stem at its original position");
                    Require(near.Uvs.SequenceEqual(across.Uvs), "walking through preserves ordered texture coordinates");
                    Vector3 up = Vector3.Normalize(over.Vertices[1] - over.Vertices[2]);
                    Require(Math.Abs(Vector3.Dot(Vector3.Cross(over.Right, up), Vector3.UnitZ)) < 1e-5f,
                        "directly overhead, the upright leaf plane is edge-on");

                    View(South, 0.3f, RigidPose.Identity, Vector3.UnitY);
                    var tweak = AccessTools.Method(Herb, "Tweak", new[] { typeof(float), typeof(float) });
                    tweak.Invoke(willowherb, new object[] { 0.05f, 0.7f });
                    AccessTools.Method(Herb, "UpdateTweak").Invoke(willowherb, new object[] { 0.14f });
                    float swayValue = (float)TweakOutput.GetValue(willowherb);
                    Quad sway = Stereo(willowherb);
                    Require(Math.Abs(swayValue) > 0.01f, "stock sway update produces nonzero motion");
                    Close(sway.Bottom - initial.Bottom, new Vector3(swayValue * 0.5f, 0, Math.Abs(swayValue)),
                        "stock sway amplitudes follow the avatar-facing axis");
                    Close(sway.Right, initial.Right, "sway uses the bearing to the unshifted anchor");
                    View(South, 0.3f, yaw.Compose(lean), -Vector3.UnitY);
                    Same(Stereo(willowherb), sway, "stationary head and controller motion preserve sway geometry");
                    Require(willowherb.Position.Equals(ToGameVector(Ground)), "both eyes restore the exact plant anchor");
                    failCapture = true;
                    try
                    {
                        Draw(willowherb);
                        throw new InvalidOperationException("Expected injected herb draw failure.");
                    }
                    catch (SampleException)
                    {
                        Require(willowherb.Position.Equals(ToGameVector(Ground)), "exception unwinds the temporary stock sway position");
                    }
                    finally { failCapture = false; }
                    Tweak(0f);

                    AccessTools.Method(Herb, "SetSummerBeatPulse").Invoke(willowherb, new object[] { 1f, 0f, false });
                    Quad pulse = Stereo(willowherb);
                    Require(Vector3.Distance(pulse.Vertices[2], pulse.Vertices[3]) >
                        Vector3.Distance(initial.Vertices[2], initial.Vertices[3]), "stock summer pulse enlarges the sprite");
                    Close(pulse.Right, initial.Right, "summer pulse leaves the heading intact");
                    Field(willowherb, "mSummerBeatPulse", 0f);
                    Field(world, "mWindBlowEffectScalar", 1f);
                    var windShuffle = AccessTools.Method(typeof(WorldObject), "CheckShuffleGraphics");
                    bool changedFrame = false;
                    for (int frame = 0; frame < 8 && !changedFrame; ++frame)
                    {
                        Field(willowherb, "mTimeUntilGraphicsShuffle", 0f);
                        windShuffle.Invoke(willowherb, new object[] { 1f / 60f });
                        Quad shuffled = Stereo(willowherb);
                        changedFrame = !shuffled.Uvs.SequenceEqual(initial.Uvs);
                        Require(shuffled.Vertices.SequenceEqual(initial.Vertices) && shuffled.Colors.SequenceEqual(initial.Colors),
                            "the stock wind shuffle changes the frame while preserving the plant basis");
                    }
                    Require(changedFrame, "the stock wind timer advances foliage frames");
                    Field(world, "mCurrentSeason", 1);
                    AccessTools.Method(Herb, "OnSeasonChange").Invoke(willowherb, null);
                    Quad summer = Stereo(willowherb);
                    Require(summer.Uvs[2].Y - summer.Uvs[0].Y == 32f && summer.Colors.SequenceEqual(initial.Colors),
                        "seasonal leaf frame and tint still reach the stock batcher");
                    Close(summer.Bottom, initial.Bottom, "seasonal swap preserves the bottom anchor");
                    Require(Vector3.Distance(summer.Vertices[1], summer.Vertices[2]) >
                        Vector3.Distance(initial.Vertices[1], initial.Vertices[2]), "seasonal frame dimensions remain authored");
                    Field(world, "mCurrentSeason", 3);
                    AccessTools.Method(Herb, "OnSeasonChange").Invoke(willowherb, null);
                    captured = null;
                    willowherb.Draw();
                    Require(captured == null, "winter-hidden willowherb emits no quad");

                    Console.WriteLine("Herb vertices: stock stationary turn 90 deg; VR stationary turn 0 deg; orbit 360 deg; " +
                        "direct minor-plant crossing reverses the bearing with no anchor movement; sway, wind and seasonal frames verified.");
                }
                finally
                {
                    Eye.SetValue(game, -1);
                    Active.SetValue(null, null);
                    tracking.Reset();
                }
            }

            public void Dispose()
            {
                observer.UnpatchAll(observer.Id);
            }

            private static T Make<T>() where T : class
            {
                return (T)FormatterServices.GetUninitializedObject(typeof(T));
            }

            private static void Field(object owner, string name, object value)
            {
                AccessTools.Field(owner.GetType(), name).SetValue(owner, value);
            }

            private WorldObject Plant(string key, Rectangle spring, Rectangle summer)
            {
                var plant = (WorldObject)FormatterServices.GetUninitializedObject(Herb);
                Field(plant, "mWorld", world);
                Field(plant, "mDrawDistance", 40f);
                Field(plant, "mBillboardResFactor", 4);
                Field(plant, "mColorName", key);
                Field(plant, "HideInSeasons", new bool[4]);
                plant.Position = ToGameVector(Ground);
                var definition = FormatterServices.GetUninitializedObject(HerbDefinition);
                Field(definition, "SoundCue", key);
                Field(definition, "mSeasonSprites", new Dictionary<int, AnimInitData>());
                Field(plant, "mInitData", definition);
                Field(plant, "mAnimationDictionary", new Dictionary<string, Animation>
                    { { "0", Frames(spring) }, { "1", Frames(summer) } });
                SwitchSeason.Invoke(plant, new object[] { 0 });
                return plant;
            }

            private static Animation Frames(Rectangle first)
            {
                var animation = new Animation();
                Field(animation, "mTextureHandle", Texture);
                var list = (ArrayList)AccessTools.Field(typeof(Animation), "mFrames").GetValue(animation);
                for (int i = 0; i < 4; ++i)
                    list.Add(new Frame { frame = new Rectangle(first.X + i * first.Width, first.Y, first.Width, first.Height) });
                return animation;
            }

            private void View(Vector3 feet, float height, RigidPose head, Vector3 body)
            {
                player.Position = ToGameVector(feet);
                Vector3 origin = GameTracking.AvatarEyeOrigin(feet, height);
                game.UpdateCanopyEye(origin);
                RigidPose centre = game.TrackWorldHead(head, origin, ToGameVector(body));
                camera.Position = ToGameVector(centre.Position);
                CamDir.SetValue(player, ToGameVector(-centre.Z));
                Right.SetValue(player, ToGameVector(Vector3.Cross(GameTracking.HorizontalForward(centre), Vector3.UnitZ)));
            }

            private void Tweak(float amount)
            {
                TweakTime.SetValue(willowherb, amount == 0f ? 0f : 1f);
                TweakOutput.SetValue(willowherb, amount);
                willowherb.Position = ToGameVector(Ground);
            }

            private Quad Stereo(WorldObject plant)
            {
                Eye.SetValue(game, 0);
                Quad left = Draw(plant);
                Eye.SetValue(game, 1);
                Same(Draw(plant), left, "both eyes receive identical herb corners, tint and UVs");
                return left;
            }

            private static Quad Draw(WorldObject plant)
            {
                captured = null;
                plant.Draw();
                Require(captured != null, "stock herb quad reaches the game batcher");
                return captured;
            }

            private static void Same(Quad actual, Quad expected, string label)
            {
                Require(actual.Vertices.SequenceEqual(expected.Vertices) &&
                    actual.Uvs.SequenceEqual(expected.Uvs) && actual.Colors.SequenceEqual(expected.Colors), label);
            }

            private static bool Observe(long __0, Vector3f[] __1, Vector2f[] __2, ColorF[] __3)
            {
                if (__0 != Texture.crc)
                    return true;
                if (failCapture)
                    throw InjectedFailure;

                Require(captured == null, "one stock quad per herb");
                captured = new Quad
                {
                    Vertices = __1.Select(vertex => new Vector3(vertex.X, vertex.Y, vertex.Z)).ToArray(),
                    Uvs = (Vector2f[])__2.Clone(),
                    Colors = (ColorF[])__3.Clone()
                };
                return false;
            }
        }
    }
}
