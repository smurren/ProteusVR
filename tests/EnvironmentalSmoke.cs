using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.Serialization;
using HarmonyLib;
using Proteus.Audio;
using Proteus.Game;
using Proteus.UI;
using Proteus.World;
using ProteusVR.OpenVrProbe;
using Wuwei.Animationery;
using Wuwei.Core;
using Vector3f = Wuwei.Maths.Vector3f;

namespace ProteusVR
{
    internal static partial class VrSmoke
    {
        private static T EnvironmentalObject<T>() where T : class
        {
            return (T)FormatterServices.GetUninitializedObject(typeof(T));
        }

        private static void EnvironmentalField(object instance, string name, object value)
        {
            AccessTools.Field(instance.GetType(), name).SetValue(instance, value);
        }

        private static void EnvironmentalLook(GameVr game, Vector3 direction)
        {
            // Identity standing anchor, body +X: tracking -X maps to world +Y,
            // +Y to world +Z, and -Z to world +X.
            Vector3 back = Vector3.Normalize(new Vector3(direction.Y, -direction.Z, direction.X));
            Vector3 right = Vector3.Cross(Vector3.UnitY, back);
            right = right.LengthSquared() < 0.0001f ? Vector3.UnitX : Vector3.Normalize(right);
            game.TrackWorldHead(new RigidPose(right, Vector3.Cross(back, right), back, Vector3.Zero),
                Vector3.Zero, Vector3f.UnitX);
        }

        private static void EnvironmentalClose(float actual, float expected, string name)
        {
            Require(Math.Abs(actual - expected) < 0.001f, name + " | actual=" + actual + ", expected=" + expected);
        }

        private static void TestEnvironmentalInteractions(GameVr game)
        {
            var world = EnvironmentalObject<GameWorld>();
            var player = EnvironmentalObject<PlayerObject>();
            EnvironmentalField(world, "mPlayer", player);
            EnvironmentalField(player, "mWorld", world);
            EnvironmentalField(player, "mAheadVec", Vector3f.UnitX);
            EnvironmentalField(player, "mCamDir", Vector3f.UnitX);
            EnvironmentalField(world, "mCurrentSeason", 2);
            EnvironmentalField(world, "mDivineAdministrator", new DivineAdministrator());
            EnvironmentalField(world, "mRNG", new WwRandom(1));

            // Stock cue scoring with silent, asset-free looping elements, as in the sun fixture.
            var audio = EnvironmentalObject<Manager>();
            var sets = new Dictionary<string, ElementSet>();
            var loops = new Dictionary<string, LoopingElement>();
            foreach (string name in new[] { "aurora", "aurora_lookup", "meteor", "meteor_bg" })
            {
                var loop = EnvironmentalObject<LoopingElement>();
                var set = new ElementSet();
                AccessTools.Method(typeof(ElementSet), "Add").Invoke(set, new object[] { loop });
                sets.Add(name, set);
                loops.Add(name, loop);
            }
            EnvironmentalField(audio, "mEnabled", true);
            EnvironmentalField(audio, "mElements", sets);
            EnvironmentalField(world, "mAudioManagers", new Manager[] { null, null, audio, null });
            var score = AccessTools.Field(typeof(LoopingElement), "mCurrentCueScore");
            Action clearCues = () => { foreach (var loop in loops.Values) score.SetValue(loop, 0f); };
            Func<string, float> cue = name => (float)score.GetValue(loops[name]);

            var tracking = (GameTracking)AccessTools.Field(typeof(GameVr), "tracking").GetValue(game);
            var active = AccessTools.Field(typeof(GameVr), "active");
            var tilt = AccessTools.PropertySetter(typeof(WorldObject), "HeadTiltAngle");
            try
            {
                active.SetValue(null, game);
                Require(tracking.TryAnchor(RigidPose.Identity), "environment fixture tracking anchor");

                // The original aurora mixes two loops using its stock internal pitch scale.
                var aurora = EnvironmentalObject<Aurora>();
                EnvironmentalField(aurora, "mWorld", world);
                var auroraCues = AccessTools.Method(typeof(Aurora), "DoAudioCues");
                Action<Vector3, float> expectAurora = (direction, lookup) =>
                {
                    EnvironmentalLook(game, direction);
                    clearCues();
                    auroraCues.Invoke(aurora, new object[] { 0.8f, 0.01f });
                    EnvironmentalClose(cue("aurora_lookup"), 0.8f * lookup, "aurora lookup cue");
                    EnvironmentalClose(cue("aurora"), 0.8f * (1f - 0.5f * lookup), "aurora base cue");
                };
                tilt.Invoke(player, new object[] { 1.5f });
                expectAurora(Vector3.UnitX, 0);
                tilt.Invoke(player, new object[] { -1.5f });
                expectAurora(new Vector3(1, 0, (float)Math.Atan(0.75f)), 0.5f);
                expectAurora(Vector3.UnitZ, 1);
                var interactionPitch = AccessTools.Method(typeof(GameVr), "InteractionPitch");
                EnvironmentalClose((float)interactionPitch.Invoke(null, new object[] { player }), 1.57f, "original maximum pitch at zenith");
                expectAurora(-Vector3.UnitZ, 0);
                EnvironmentalClose((float)interactionPitch.Invoke(null, new object[] { player }), -1.5f, "original minimum pitch at nadir");
                expectAurora(new Vector3(0.00001f, 0, 1), 1);

                TestMeteorDirection(game, world, player, clearCues, cue);

                var guide = (WorldObject)FormatterServices.GetUninitializedObject(typeof(GameWorld).Assembly.GetType("Proteus.World.GuideThing", true));
                EnvironmentalField(guide, "mWorld", world);
                guide.Position = new Vector3f(0, 3, 0);
                var guideLook = AccessTools.Method(guide.GetType(), "CalcPlayerLookFactor");
                var vignette = EnvironmentalObject<VignetteManager>();
                EnvironmentalField(vignette, "mWorld", world);
                var volume = AccessTools.Method(typeof(VignetteManager), "GetLookAtVolume");
                Type mode = volume.GetParameters()[5].ParameterType;
                Func<int, Vector3f, float> vignetteVolume = (directional, target) => (float)volume.Invoke(vignette,
                    new object[] { target, 1f, 5f, 1f, 0f, Enum.ToObject(mode, directional) });
                EnvironmentalLook(game, Vector3.UnitY + Vector3.UnitZ);
                EnvironmentalClose((float)guideLook.Invoke(guide, null), 1, "guide follows horizontal head bearing despite pitch and body heading");
                EnvironmentalClose(vignetteVolume(1, guide.Position), 0.5f, "vignette looking toward retains distance response");
                EnvironmentalClose(vignetteVolume(2, guide.Position), 0, "vignette look-away rejects looking toward");
                EnvironmentalClose(vignetteVolume(0, guide.Position), 0.5f, "proximity-only vignette");
                EnvironmentalClose(vignetteVolume(1, new Vector3f(0, 6, 0)), 0, "vignette outer distance");
                EnvironmentalLook(game, -Vector3.UnitY);
                EnvironmentalClose((float)guideLook.Invoke(guide, null), 0, "guide looking away");
                EnvironmentalClose(vignetteVolume(1, guide.Position), 0, "vignette looking away");
                EnvironmentalClose(vignetteVolume(2, guide.Position), 0.5f, "vignette look-away retains distance response");
                EnvironmentalClose(vignetteVolume(0, guide.Position), 0.5f, "proximity-only mode independent of gaze");
                EnvironmentalLook(game, Vector3.UnitZ);
                EnvironmentalClose((float)guideLook.Invoke(guide, null), 0.5f, "guide stable at vertical view");
                EnvironmentalClose(vignetteVolume(1, guide.Position), 0, "vignette stable at vertical view");

                TestTrackedTowerTravel(game, world, player);
                active.SetValue(null, game);
                AccessTools.Method(typeof(GameVr), "UpdatePostfix").Invoke(null, new object[] { 0L });
                EnvironmentalClose((float)guideLook.Invoke(guide, null), 0.5f, "lost tracking uses stock guide direction");
                EnvironmentalLook(game, Vector3.UnitY);
                active.SetValue(null, null);
                EnvironmentalClose((float)guideLook.Invoke(guide, null), 0.5f, "flat guide direction unchanged");
                Console.WriteLine("Headset-directed environmental interaction checks passed.");
            }
            finally
            {
                active.SetValue(null, game);
                AccessTools.Method(typeof(GameVr), "UpdatePostfix").Invoke(null, new object[] { 0L });
                tracking.Reset();
                EnvironmentalField(game, "gameplayBlocked", false);
                active.SetValue(null, null);
            }
        }

        private static void TestMeteorDirection(GameVr game, GameWorld world, PlayerObject player,
            Action clearCues, Func<string, float> cue)
        {
            var sphere = EnvironmentalObject<CelestialSphere>();
            EnvironmentalField(sphere, "mWorld", world);
            var dispenser = EnvironmentalObject<MeteorDispenser>();
            EnvironmentalField(dispenser, "mCelSphere", sphere);
            var meteor = EnvironmentalObject<Meteor>();
            EnvironmentalField(dispenser, "mMeteors", new[] { meteor });
            EnvironmentalField(meteor, "mSpawned", true);
            EnvironmentalField(meteor, "mPeakBrightness", 1f);
            EnvironmentalField(meteor, "mCurrentBrightness", 0.5f);
            EnvironmentalField(meteor, "mFadeOutAlpha", 1f);
            var trailField = AccessTools.Field(typeof(Meteor), "mTrail");
            Array trail = Array.CreateInstance(trailField.FieldType.GetElementType(), 1);
            object point = Activator.CreateInstance(trail.GetType().GetElementType());
            Vector3 direction = Vector3.Normalize(Vector3.UnitY + Vector3.UnitZ);
            EnvironmentalField(point, "mBrightness", 1f);
            EnvironmentalField(point, "mPos", ToGameVector(direction));
            trail.SetValue(point, 0);
            trailField.SetValue(meteor, trail);
            EnvironmentalField(meteor, "mCurrentTrailIndex", 1);
            EnvironmentalField(meteor, "mPos", ToGameVector(direction));

            // A stationary, fading trail at midnight. Run the real dispenser, visibility
            // calculation, night gating and cue dispatch without spawning random meteors.
            var update = AccessTools.Method(typeof(MeteorDispenser), "Update");
            Action<Vector3, float> expect = (look, expected) =>
            {
                EnvironmentalLook(game, look);
                clearCues();
                update.Invoke(dispenser, new object[] { 0f });
                EnvironmentalClose(cue("meteor"), expected, "original meteor directional cue");
            };
            expect(direction, 1);
            EnvironmentalField(player, "mCamDir", ToGameVector(direction));
            expect(-direction, 0.5f);
            // Same horizontal bearing, lower elevation: full 3D dot product is required.
            expect(Vector3.UnitY, 0.5f + 0.5f * ((float)Math.Sqrt(0.5) - 0.7f) / 0.14f);
            EnvironmentalField(sphere, "mCurrentHour", 12f);
            var showerField = AccessTools.Field(typeof(MeteorDispenser), "mShowerInfo");
            object shower = showerField.GetValue(dispenser);
            var noon = new Proteus.World.Time(0, 12f);
            EnvironmentalField(shower, "mStart", noon);
            EnvironmentalField(shower, "mEnd", noon);
            showerField.SetValue(dispenser, shower);
            expect(direction, 0);
        }

        private static bool StandInTowerAnimation(ref Animation __result)
        {
            __result = EnvironmentalObject<Animation>();
            return false;
        }

        private static bool StandInTowerTerrainTeleport(PlayerObject __instance, Vector3f __0)
        {
            // Keep the original travel selection, offsets and latch; the asset-free fixture
            // has no terrain or cloud system to perform the final repositioning callbacks.
            __instance.Position = __0;
            return false;
        }

        private static void TestTrackedTowerTravel(GameVr game, GameWorld world, PlayerObject player)
        {
            var fixture = new Harmony("ProteusVR.EnvironmentalTowerFixture");
            try
            {
                fixture.Patch(AccessTools.Method(typeof(Animation), "FromInitData", new[] { typeof(AnimInitData) }),
                    prefix: new HarmonyMethod(typeof(VrSmoke), "StandInTowerAnimation"));
                Type broch = typeof(GameWorld).Assembly.GetType("Proteus.World.Broch", true);
                var first = (WorldObject)FormatterServices.GetUninitializedObject(broch);
                var second = (WorldObject)FormatterServices.GetUninitializedObject(broch);
                fixture.UnpatchAll(fixture.Id);
                fixture.Patch(AccessTools.Method(typeof(PlayerObject), "Teleport", new[] { typeof(Vector3f), typeof(float), typeof(float) }),
                    prefix: new HarmonyMethod(typeof(VrSmoke), "StandInTowerTerrainTeleport"));
                first.Position = new Vector3f(0, 0.5f, 0);
                second.Position = new Vector3f(10, 0.5f, 0);
                var firstTile = EnvironmentalObject<MapTile>();
                var secondTile = EnvironmentalObject<MapTile>();
                EnvironmentalField(firstTile, "mMajorObjectInstance", first);
                EnvironmentalField(secondTile, "mMajorObjectInstance", second);
                var manager = EnvironmentalObject<InterestingObjectManager>();
                EnvironmentalField(manager, "mWorld", world);
                var towers = new List<WorldObject> { first };
                EnvironmentalField(manager, "mObjects", new Dictionary<SpecialObjectType, List<WorldObject>> { { SpecialObjectType.TownBlock, towers } });
                EnvironmentalField(world, "mInterestingObjectManager", manager);
                var check = AccessTools.Method(typeof(PlayerObject), "CheckTowerTeleport", new[] { typeof(WorldObject) });
                var travel = AccessTools.Method(typeof(PlayerObject), "DoTowerTeleport");
                var latch = AccessTools.Field(typeof(PlayerObject), "mDoneTeleport");
                Func<bool> eligible = () => (bool)check.Invoke(player, new object[] { first });
                Action<List<MapTile>> attempt = tiles => travel.Invoke(player, new object[] { tiles });
                var tilesA = new List<MapTile> { firstTile };
                var tilesB = new List<MapTile> { secondTile };
                var noTowers = new List<MapTile>();
                var input = AccessTools.Field(typeof(GameVr), "inputAllowed");
                var ui = EnvironmentalObject<GameUi>();
                var state = EnvironmentalObject<GameState_RtGame>();
                EnvironmentalField(state, "mUI", ui);
                var uiState = AccessTools.Field(typeof(GameUi), "mState");
                var update = AccessTools.Method(typeof(GameVr), "UpdatePrefix");
                Action<int, bool> focus = (menu, allowed) =>
                {
                    input.SetValue(game, allowed);
                    uiState.SetValue(ui, Enum.ToObject(uiState.FieldType, menu));
                    update.Invoke(null, new object[] { state, null });
                };
                focus(0, true);
                player.Position = Vector3f.Zero;
                AccessTools.PropertySetter(typeof(WorldObject), "HeadTiltAngle").Invoke(player, new object[] { 1.5f });
                EnvironmentalLook(game, Vector3.UnitY);
                Require(eligible(), "tower accepts tracked bearing and level pitch despite stock pitch and body heading");
                EnvironmentalLook(game, new Vector3(0, 1, (float)Math.Atan(0.24)));
                Require(eligible(), "tower accepts original near-level pitch cone");
                EnvironmentalLook(game, new Vector3(0, 1, (float)Math.Atan(0.26)));
                Require(!eligible(), "tower rejects original pitch limit");
                EnvironmentalLook(game, -Vector3.UnitZ);
                Require(!eligible(), "tower rejects looking down");
                EnvironmentalLook(game, Vector3.UnitZ);
                Require(!eligible(), "tower rejects looking up");
                EnvironmentalLook(game, Vector3.UnitX);
                Require(!eligible(), "tower rejects looking away");
                EnvironmentalLook(game, Vector3.UnitY);
                first.Position = new Vector3f(0, 0.8f, 0);
                Require(!eligible(), "tower distance limit");
                first.Position = new Vector3f(0.35f, 0.35f, 0);
                EnvironmentalLook(game, Vector3.UnitX + Vector3.UnitY);
                Require(!eligible(), "tower requires original horizontal coordinate alignment");
                first.Position = new Vector3f(0, 0.5f, 0);
                EnvironmentalLook(game, Vector3.UnitY);
                attempt(tilesA);
                Require(player.Position.X == 0 && (bool)latch.GetValue(player), "unpaired tower cannot move the avatar");
                attempt(noTowers);
                towers.Add(second);
                EnvironmentalField(player, "mFloatUpwardsMinZ", 1f);
                attempt(tilesA);
                Require(player.Position.X == 0 && !(bool)latch.GetValue(player), "floating player cannot travel");
                EnvironmentalField(player, "mFloatUpwardsMinZ", 0f);
                focus(1, true);
                attempt(tilesA);
                Require(player.Position.X == 0 && !(bool)latch.GetValue(player), "menu cannot initiate tower travel");
                focus(0, false);
                attempt(tilesA);
                Require(player.Position.X == 0 && !(bool)latch.GetValue(player), "dashboard or focus loss cannot initiate tower travel");
                focus(0, true);
                AccessTools.Method(typeof(GameVr), "UpdatePostfix").Invoke(null, new object[] { 0L });
                attempt(tilesA);
                Require(player.Position.X == 0 && !(bool)latch.GetValue(player), "missing tracked direction cannot initiate tower travel");
                EnvironmentalLook(game, Vector3.UnitY);
                attempt(tilesA);
                Require(player.Position.X == 10 && (bool)latch.GetValue(player), "paired tower travel preserves the stock offset and latch");
                attempt(tilesB);
                Require(player.Position.X == 10, "latched arrival cannot immediately return");
                EnvironmentalLook(game, -Vector3.UnitY);
                for (int menu = 1; menu <= 3; menu++)
                {
                    focus(menu, true);
                    attempt(tilesB);
                    Require((bool)latch.GetValue(player), "menu transition preserves tower latch");
                }
                focus(0, false);
                attempt(tilesB);
                Require((bool)latch.GetValue(player), "dashboard or focus interruption preserves tower latch");
                focus(0, true);
                AccessTools.Method(typeof(GameVr), "UpdatePostfix").Invoke(null, new object[] { 0L });
                attempt(noTowers);
                Require((bool)latch.GetValue(player), "tracking interruption preserves tower latch");
                EnvironmentalLook(game, Vector3.UnitY);
                attempt(tilesB);
                Require(player.Position.X == 10, "tracking recovery does not bounce to the previous tower");
                EnvironmentalLook(game, -Vector3.UnitY);
                attempt(tilesB);
                Require(!(bool)latch.GetValue(player), "ordinary eligible looking away releases latch");
                EnvironmentalLook(game, Vector3.UnitY);
                attempt(tilesB);
                Require(player.Position.X == 0 && (bool)latch.GetValue(player), "deliberate return travel remains available");
                var active = AccessTools.Field(typeof(GameVr), "active");
                active.SetValue(null, null);
                EnvironmentalField(player, "mAheadVec", Vector3f.UnitY);
                AccessTools.PropertySetter(typeof(WorldObject), "HeadTiltAngle").Invoke(player, new object[] { 0f });
                attempt(noTowers);
                attempt(tilesA);
                Require(player.Position.X == 10, "flat tower travel still uses stock direction and latch");
                active.SetValue(null, game);
                EnvironmentalField(player, "mAheadVec", Vector3f.UnitX);
                player.Position = Vector3f.Zero;
            }
            finally { fixture.UnpatchAll(fixture.Id); }
        }
    }
}
