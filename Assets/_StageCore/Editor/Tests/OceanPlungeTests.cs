using NUnit.Framework;
using StageFlying;
using StageFlying.Show;
using StageFlying.VFX;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;

namespace StageFlying.EditorTools.Tests
{
    public sealed class OceanPlungeTests
    {
        [Test]
        public void MathPilot_DiveCycle_VisitsHighApexPlungesFastAndSwimsWide()
        {
            var go = new GameObject("TestPilot");
            try
            {
                var pilot = go.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.DiveAndSwimCycle;

                const float dt = 1f / 60f;
                float maxY = float.NegativeInfinity;
                float minDownwardNormSpeed = 0f;
                float minSwimX = float.PositiveInfinity;
                float maxSwimX = float.NegativeInfinity;

                Vector3 prev = pilot.SampleNormalised(0f);
                for (int i = 0; i < 60 * 30; i++)
                {
                    Vector3 p = pilot.SampleNormalised(dt);
                    Assert.GreaterOrEqual(p.x, -1.001f);
                    Assert.LessOrEqual(p.x, 1.001f);
                    Assert.GreaterOrEqual(p.y, -1.001f);
                    Assert.LessOrEqual(p.y, 1.001f);
                    Assert.GreaterOrEqual(p.z, -1.001f);
                    Assert.LessOrEqual(p.z, 1.001f);

                    if (p.y > maxY) maxY = p.y;
                    float vy = (p.y - prev.y) / dt;
                    if (prev.y >= 0f && p.y <= 0.15f && vy < minDownwardNormSpeed)
                        minDownwardNormSpeed = vy;

                    if (p.y < -0.05f)
                    {
                        if (p.x < minSwimX) minSwimX = p.x;
                        if (p.x > maxSwimX) maxSwimX = p.x;
                    }
                    prev = p;
                }

                Assert.Greater(maxY, 0.75f, "Expected aerial apex above y = 0.75");
                Assert.Less(minDownwardNormSpeed, -1.1f, "Expected fast downward plunge crossing surface");
                Assert.Less(minSwimX, -0.65f, "Expected wide horizontal swim to left");
                Assert.Greater(maxSwimX, 0.65f, "Expected wide horizontal swim to right");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MathPilot_TriggerPlungeNow_FromDeepWater_IsContinuousWithoutTeleport()
        {
            var go = new GameObject("TestPilotPlunge");
            try
            {
                var pilot = go.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.UnderwaterSwimOnly;

                const float dt = 1f / 60f;
                Vector3 pos = Vector3.zero;
                for (int i = 0; i < 120; i++)
                {
                    pos = pilot.SampleNormalised(dt);
                    if (pos.y < -0.4f) break;
                }
                Assert.Less(pos.y, -0.35f, "Precondition: start deep underwater");

                pilot.TriggerPlungeNow(pos);
                Assert.IsTrue(pilot.IsPrePlungeLift, "Expected pre-plunge lift flag while rising to apex");

                float maxStep = 0f;
                float peakY = pos.y;
                float minYAfterPeak = float.PositiveInfinity;
                bool passedPeak = false;
                Vector3 prev = pos;

                for (int i = 0; i < 60 * 3; i++)
                {
                    Vector3 cur = pilot.SampleNormalised(dt);
                    float step = Vector3.Distance(cur, prev);
                    if (step > maxStep) maxStep = step;
                    if (cur.y > peakY) peakY = cur.y;
                    if (peakY > 0.75f && cur.y < peakY - 0.1f) passedPeak = true;
                    if (passedPeak && cur.y < minYAfterPeak) minYAfterPeak = cur.y;
                    prev = cur;
                }

                Assert.LessOrEqual(maxStep, 0.12f, "Expected continuous lift/plunge without single-frame teleport spike");
                Assert.Greater(peakY, 0.75f, "Expected climb to high-dive apex");
                Assert.Less(minYAfterPeak, -0.3f, "Expected plunge deep below surface after apex");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VelocityAttitude_SteepPlungePitchesHeadFirst_WhileSpaceHoverStaysUpright()
        {
            float upright = 1f, yaw = 180f, bank = 0f;
            Quaternion diveRot = Quaternion.identity;
            for (int i = 0; i < 50; i++)
            {
                diveRot = PerformerMotion.ComputeVelocityAttitude(
                    Quaternion.identity, new Vector3(0.4f, -6.5f, 0.2f), 1f / 60f,
                    PerformerMotion.Attitude.Auto, true, 0.25f, 0.9f, new Vector2(0.65f, 0.9f),
                    45f, 82f, 0.25f, 60f, true, 22f,
                    ref upright, ref yaw, ref bank);
            }
            Vector3 diveFwd = diveRot * Vector3.forward;
            Assert.Less(diveFwd.y, -0.85f, "Expected head-first downward pitch (>58 deg) during steep plunge");

            upright = 0f; yaw = 0f; bank = 0f;
            Quaternion hoverRot = Quaternion.identity;
            for (int i = 0; i < 120; i++)
            {
                hoverRot = PerformerMotion.ComputeVelocityAttitude(
                    Quaternion.identity, Vector3.zero, 1f / 60f,
                    PerformerMotion.Attitude.Auto, true, 0.25f, 0.9f, new Vector2(0.65f, 0.9f),
                    45f, 82f, 0.25f, 60f, false, 22f,
                    ref upright, ref yaw, ref bank);
            }
            Vector3 hoverFwd = hoverRot * Vector3.forward;
            Assert.Greater(hoverFwd.y, 0.92f, "Expected upright posture when hovering gently in Space");
        }

        [Test]
        public void StageEnvironment_PlungeGlobals_SetAndClearCleanly()
        {
            var go = new GameObject("TestEnv");
            try
            {
                var env = go.AddComponent<StageEnvironment>();
                env.PlungeDirection = new Vector3(0.5f, 0.1f, 0.8f);
                env.PlungeIntensity = 0.85f;
                env.PlungeEnvelope = 0.9f;
                env.PushPlungeGlobals();

                Vector4 g = Shader.GetGlobalVector("_StagePlunge");
                Assert.AreEqual(0.85f, g.w, 1e-3f, "Expected _StagePlunge.w to carry PlungeIntensity");
                Assert.AreEqual(1f, new Vector3(g.x, g.y, g.z).magnitude, 1e-3f, "Expected normalized direction");

                env.ClearPlunge();
                env.PushPlungeGlobals();
                Vector4 cleared = Shader.GetGlobalVector("_StagePlunge");
                Assert.AreEqual(0f, cleared.w, 1e-4f, "Expected ClearPlunge to zero _StagePlunge.w");
                Assert.AreEqual(0f, env.PlungeEnvelope, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ParticleField_PlungeBurst_ClampsToUnitRange()
        {
            var go = new GameObject("TestParticles");
            try
            {
                var pf = go.AddComponent<ParticleField>();
                pf.PlungeBurst = 2.5f;
                Assert.AreEqual(1f, pf.PlungeBurst, 1e-4f);
                pf.PlungeBurst = -0.5f;
                Assert.AreEqual(0f, pf.PlungeBurst, 1e-4f);
                pf.PlungeBurst = 0.65f;
                Assert.AreEqual(0.65f, pf.PlungeBurst, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FishBoids_PlungeShockwaveAndSlipstream_WorkWithoutHandGesture()
        {
            var go = new GameObject("TestFish");
            try
            {
                var fish = go.AddComponent<FishBoids>();
                fish.Presence = 1f;
                fish.FollowSwimmerWhenNoGesture = true;
                GestureBus.SetPose("");
                PerformerState.Valid = true;
                PerformerState.Velocity = new Vector3(3.2f, -0.5f, 0f);
                PerformerState.Speed = PerformerState.Velocity.magnitude;

                fish.TriggerPlungeShockwave(0.9f);
                fish.UpdateGesture(0.15f);
                Assert.Greater(fish.FlowAmount, 0.3f, "Expected plunge shockwave scatter to activate FlowAmount");

                // After shockwave fades, fast horizontal/vertical swimming should drive slipstream without hand pose
                for (int i = 0; i < 40; i++) fish.UpdateGesture(0.1f);
                Assert.Greater(fish.FlowAmount, 0.3f, "Expected slipstream FollowFlight to stay active while swimming fast");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlungeController_FastDownwardCrossing_TriggersOceanImpactAndSightLineDir()
        {
            var root = new GameObject("TestPlungeRoot");
            var camGo = new GameObject("Cam_LED");
            try
            {
                camGo.transform.position = new Vector3(0f, 3.6f, -13f);
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var bubbles = root.AddComponent<ParticleField>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, bubbles, null, camGo.transform, null, null);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = true;
                ctrl.WaterSurfaceY = 3.8f;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(-4.2f, 4.3f, 0f);
                PerformerState.Velocity = new Vector3(0f, -0.5f, 0f);
                PerformerState.Speed = 0.5f;
                ctrl.StepSimulation(1f / 60f);
                Assert.IsFalse(ctrl.InOcean, "Precondition: start above sea surface");

                // Plunge steeply downward past 3.8m on the left side of stage
                PerformerState.Position = new Vector3(-4.2f, 3.5f, 0f);
                PerformerState.Velocity = new Vector3(0f, -6.5f, 0f);
                PerformerState.Speed = 6.5f;
                ctrl.StepSimulation(1f / 60f);

                Assert.IsTrue(ctrl.InOcean, "Expected fast downward crossing to enter Ocean");
                Assert.Greater(ctrl.PlungeEnvelope, 0.8f, "Expected high plunge burst envelope");
                Assert.Greater(bubbles.PlungeBurst, 0.6f, "Expected bubbles PlungeBurst driven");
                Assert.Less(env.PlungeDirection.x, -0.15f, "Expected sight-line projected impact on left side of backdrop");
                Assert.Greater(env.PlungeDirection.z, 0.8f, "Expected forward intersection behind performer");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_HorizontalSwimInHysteresisBand_DoesNotFlicker()
        {
            var root = new GameObject("TestPlungeHysteresis");
            try
            {
                var state = root.AddComponent<ShowSceneState>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, null, null, null, null, null, null);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = true;
                ctrl.WaterSurfaceY = 3.8f;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(0f, 4.3f, 0f);
                PerformerState.Velocity = new Vector3(0f, -0.5f, 0f);
                ctrl.StepSimulation(1f / 60f);

                // Plunge into ocean
                PerformerState.Position = new Vector3(0f, 3.3f, 0f);
                PerformerState.Velocity = new Vector3(0f, -5.5f, 0f);
                ctrl.StepSimulation(1f / 60f);
                Assert.IsTrue(ctrl.InOcean);

                // Decay initial envelope, then oscillate horizontally within [3.50, 4.15] (below exit ceiling 4.25)
                for (int i = 0; i < 180; i++)
                {
                    float y = 3.82f + 0.30f * Mathf.Sin(i * 0.2f);
                    PerformerState.Position = new Vector3(Mathf.Sin(i * 0.05f) * 4f, y, 0f);
                    PerformerState.Velocity = new Vector3(2.5f, 0.4f * Mathf.Cos(i * 0.2f), 0f);
                    ctrl.StepSimulation(1f / 60f);
                    Assert.IsTrue(ctrl.InOcean, "Swimming near surface inside hysteresis band must not flicker back to Space");
                }
                Assert.Less(ctrl.PlungeEnvelope, 0.05f, "Must not re-trigger splash while staying inside hysteresis band");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_DisableInteractiveMode_ClearsPlungeOverrides()
        {
            var root = new GameObject("TestPlungeReset");
            try
            {
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var bubbles = root.AddComponent<ParticleField>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, bubbles, null, null, null, null);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = true;
                ctrl.WaterSurfaceY = 3.8f;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(0f, 4.5f, 0f);
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(1f / 60f);

                PerformerState.Position = new Vector3(0f, 3.4f, 0f);
                PerformerState.Velocity = new Vector3(0f, -6f, 0f);
                ctrl.StepSimulation(1f / 60f);
                Assert.Greater(ctrl.PlungeEnvelope, 0.5f);

                ctrl.InteractiveMode = false;
                ctrl.StepSimulation(1f / 60f);
                Assert.AreEqual(0f, ctrl.PlungeEnvelope, 1e-4f);
                Assert.AreEqual(0f, bubbles.PlungeBurst, 1e-4f);
                Assert.AreEqual(0f, env.PlungeIntensity, 1e-4f);
                Assert.AreEqual(0f, state.portal, 1e-4f);
                Assert.AreEqual(0f, Shader.GetGlobalVector("_StagePlunge").w, 1e-4f,
                    "Disabling InteractiveMode must flush _StagePlunge.w = 0 to GPU immediately");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_MissingViewer_FallsBackSafelyWithoutNaN()
        {
            Vector3 dir = OceanPlungeController.ComputeBackdropImpactDirection(
                Vector3.zero, false, new Vector3(2f, 3.8f, 1f), new Vector3(0f, 4f, 0f), 45f);
            Assert.IsFalse(float.IsNaN(dir.x) || float.IsNaN(dir.y) || float.IsNaN(dir.z));
            Assert.AreEqual(1f, dir.magnitude, 1e-3f);
            Assert.Greater(dir.z, 0f);
        }

        [Test]
        public void MainScene_HasWiredMathPilotAndOceanPlungeController()
        {
            const string scenePath = "Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity";
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "Failed to open main scene");

            var motion = Object.FindFirstObjectByType<PerformerMotion>(FindObjectsInactive.Include);
            var pilot = Object.FindFirstObjectByType<MathFlightPilot>(FindObjectsInactive.Include);
            var plunge = Object.FindFirstObjectByType<OceanPlungeController>(FindObjectsInactive.Include);
            var panel = Object.FindFirstObjectByType<LiveControlPanel>(FindObjectsInactive.Include);

            Assert.IsNotNull(motion, "PerformerMotion missing");
            Assert.IsNotNull(pilot, "MathFlightPilot missing in main scene");
            Assert.IsNotNull(plunge, "OceanPlungeController missing in main scene");
            Assert.IsNotNull(panel, "LiveControlPanel missing");
            Assert.IsTrue(plunge.InteractiveMode, "Expected InteractiveMode enabled by default on this branch");
            Assert.AreSame(pilot, motion.Pilot, "Expected PerformerMotion.pilot wired to MathFlightPilot");

            var soPanel = new SerializedObject(panel);
            Assert.IsNotNull(soPanel.FindProperty("plunge")?.objectReferenceValue, "LiveControlPanel.plunge not wired");
            Assert.IsNotNull(soPanel.FindProperty("flightPilot")?.objectReferenceValue, "LiveControlPanel.flightPilot not wired");
            var soPlunge = new SerializedObject(plunge);
            Assert.IsNotNull(soPlunge.FindProperty("timecodeSync")?.objectReferenceValue, "OceanPlungeController.timecodeSync not wired");
        }

        [Test]
        public void PlungeController_WithShowTimecodeSync_HoldsDirectorPausedWithoutFight()
        {
            var go = new GameObject("TestSyncHold");
            try
            {
                var state = go.AddComponent<ShowSceneState>();
                var director = go.AddComponent<PlayableDirector>();
                var timeline = AssetDatabase.LoadAssetAtPath<PlayableAsset>("Assets/_Show/TL_Show_60s.playable");
                Assert.IsNotNull(timeline, "Precondition: TL_Show_60s.playable exists");
                director.playableAsset = timeline;
                director.Play();
                Assert.AreEqual(PlayState.Playing, director.state);

                var sync = go.AddComponent<ShowTimecodeSync>();
                var soSync = new SerializedObject(sync);
                soSync.FindProperty("director").objectReferenceValue = director;
                soSync.ApplyModifiedPropertiesWithoutUndo();

                var ctrl = go.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, director, null, null, null, null, null, null, sync);
                ctrl.InteractiveMode = true;

                // Simulate Update (PlungeController) + LateUpdate (ShowTimecodeSync) over several frames
                for (int i = 0; i < 5; i++)
                {
                    ctrl.StepSimulation(1f / 60f);
                    sync.StepSync();
                    Assert.IsTrue(sync.ExternalHold, "ShowTimecodeSync must be held while InteractiveMode is active");
                    Assert.AreEqual(PlayState.Paused, director.state, "PlayableDirector must stay paused without fighting ShowTimecodeSync");
                }

                // Toggling InteractiveMode off releases hold and resumes director
                ctrl.InteractiveMode = false;
                ctrl.StepSimulation(1f / 60f);
                sync.StepSync();
                Assert.IsFalse(sync.ExternalHold);
                Assert.AreEqual(PlayState.Playing, director.state);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MathPilot_SwitchPatternMidFlight_IsContinuousWithoutTeleport()
        {
            var go = new GameObject("TestPatternSwitch");
            try
            {
                var pilot = go.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.DiveAndSwimCycle;
                const float dt = 1f / 60f;
                Vector3 pos = Vector3.zero;
                // Step to apex (~6.8 s, high in Space)
                for (int i = 0; i < 60 * 7 - 12; i++) pos = pilot.SampleNormalised(dt);
                Assert.Greater(pos.y, 0.7f, "Precondition: high in Space before switching pattern");

                pilot.CurrentPattern = MathFlightPilot.Pattern.UnderwaterSwimOnly;
                float maxStep = 0f;
                Vector3 prev = pos;
                for (int i = 0; i < 60; i++)
                {
                    Vector3 cur = pilot.SampleNormalised(dt);
                    maxStep = Mathf.Max(maxStep, Vector3.Distance(cur, prev));
                    prev = cur;
                }
                Assert.LessOrEqual(maxStep, 0.12f, "Switching pattern mid-flight must blend smoothly without a teleport spike");
                Assert.Less(prev.y, -0.05f, "Expected smooth arrival into underwater swim band");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlungeController_PlungeIntensity_DecaysSmoothlyWithEnvelope()
        {
            var root = new GameObject("TestDecay");
            try
            {
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, null, null, null, null, null);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = true;
                ctrl.WaterSurfaceY = 3.8f;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(0f, 4.4f, 0f);
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(1f / 60f);

                PerformerState.Position = new Vector3(0f, 3.4f, 0f);
                PerformerState.Velocity = new Vector3(0f, -6.5f, 0f);
                ctrl.StepSimulation(1f / 60f);
                float peakIntensity = env.PlungeIntensity;
                Assert.Greater(peakIntensity, 0.7f);

                // Step ~1.2 s: intensity must decay smoothly rather than staying pinned flat at peak
                for (int i = 0; i < 72; i++) ctrl.StepSimulation(1f / 60f);
                Assert.Less(env.PlungeIntensity, peakIntensity * 0.45f,
                    "PlungeIntensity should decay smoothly with envelope rather than snapping after 2.9s");
                Assert.Greater(env.PlungeIntensity, 0.05f, "Decay should still be smooth, not instant zero");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LiveControlPanel_TriggerPlunge_ForcesMathPilot()
        {
            var go = new GameObject("TestPanelMathForce");
            try
            {
                var motion = go.AddComponent<PerformerMotion>();
                var pilot = go.AddComponent<MathFlightPilot>();
                var plunge = go.AddComponent<OceanPlungeController>();
                var panel = go.AddComponent<LiveControlPanel>();

                var soPanel = new SerializedObject(panel);
                soPanel.FindProperty("performer").objectReferenceValue = motion;
                soPanel.FindProperty("flightPilot").objectReferenceValue = pilot;
                soPanel.FindProperty("plunge").objectReferenceValue = plunge;
                soPanel.ApplyModifiedPropertiesWithoutUndo();

                var soPlunge = new SerializedObject(plunge);
                soPlunge.FindProperty("pilot").objectReferenceValue = pilot;
                soPlunge.ApplyModifiedPropertiesWithoutUndo();

                motion.Source = PerformerMotion.FlightSource.Auto;
                plunge.InteractiveMode = false;

                panel.TriggerInstantPlunge();
                Assert.IsTrue(plunge.InteractiveMode, "Plunge button must activate InteractiveMode");
                Assert.AreEqual(PerformerMotion.FlightSource.MathPilot, motion.Source,
                    "Plunge [P] must force MathPilot so it works even when an OSC tracker is running");
                Assert.IsTrue(pilot.IsPrePlungeLift);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PerformerMotion_FreeSwimIgnoresOsc_EvenWhenTrackerLive()
        {
            Assert.IsTrue(PerformerMotion.ShouldUseMathPilot(
                PerformerMotion.FlightSource.MathPilot, trackerLive: true, hasPilot: true, inOcean: false, freeSwimIgnoresOsc: true),
                "MathPilot source must always ignore OSC tracker");
            Assert.IsTrue(PerformerMotion.ShouldUseMathPilot(
                PerformerMotion.FlightSource.Auto, trackerLive: true, hasPilot: true, inOcean: true, freeSwimIgnoresOsc: true),
                "Auto source must use MathPilot while swimming in Ocean even when OSC tracker is live");
            Assert.IsFalse(PerformerMotion.ShouldUseMathPilot(
                PerformerMotion.FlightSource.Auto, trackerLive: true, hasPilot: true, inOcean: false, freeSwimIgnoresOsc: true),
                "Auto source in Space still allows live OSC tracker");

            const string scenePath = "Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity";
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var motion = Object.FindFirstObjectByType<PerformerMotion>(FindObjectsInactive.Include);
            Assert.AreEqual(PerformerMotion.FlightSource.MathPilot, motion.Source,
                "Main scene PerformerMotion should default to MathPilot so swimming is completely free even with OSC tracker running");
        }

        [Test]
        public void FishBoids_WhenAutonomousSwim_StillReceivesHandTrackerPosesAndSwipes()
        {
            var go = new GameObject("TestFishWithHand");
            try
            {
                var fish = go.AddComponent<FishBoids>();
                fish.Presence = 1f;
                fish.FollowSwimmerWhenNoGesture = true;
                PerformerState.Valid = true;
                PerformerState.AutonomousSwim = true;
                PerformerState.Velocity = new Vector3(0.2f, 0f, 0f);
                PerformerState.Speed = 0.2f;

                // Hand tracker pose 'fist' must still drive fish gather even while performer swims autonomously
                GestureBus.SetPose("fist");
                for (int i = 0; i < 15; i++) fish.UpdateGesture(0.05f);
                Assert.Greater(fish.RingAmount, 0.3f, "Hand tracker 'fist' pose must still control fish objects during autonomous swim");

                // Hand tracker event 'swipe2' must still drive fish flow
                GestureBus.SetPose("");
                fish.HandleGestureEvent(new GestureEvent("swipe2", Vector3.right, 1.0));
                for (int i = 0; i < 10; i++) fish.UpdateGesture(0.05f);
                Assert.Greater(fish.FlowAmount, 0.3f, "Hand tracker 'swipe2' event must still control fish objects during autonomous swim");
            }
            finally
            {
                GestureBus.SetPose("");
                PerformerState.Valid = false;
                PerformerState.AutonomousSwim = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PlungeController_ManualMode_DoesNotSwitchToOceanOnNormalMoonDescent()
        {
            var root = new GameObject("TestMoonStay");
            try
            {
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, null, null, null, null, null);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = false;
                ctrl.WaterSurfaceY = 3.8f;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(0f, 5.0f, 0f);
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(1f / 60f);
                Assert.IsFalse(ctrl.InOcean, "Precondition: start in Space/Moon");

                // Drop steeply down near moon ground WITHOUT pressing the switch-to-ocean button
                PerformerState.Position = new Vector3(0f, 1.5f, 0f);
                PerformerState.Velocity = new Vector3(0f, -6.5f, 0f);
                ctrl.StepSimulation(1f / 60f);

                Assert.IsFalse(ctrl.InOcean, "Descending on Moon must NOT switch to Ocean unless button was triggered");
                Assert.AreEqual(0f, ctrl.PlungeEnvelope, 1e-4f, "No ocean splash should fire during normal Moon movement");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_ButtonTriggeredPlunge_SwitchesToOceanAndStaysUnderwater()
        {
            var root = new GameObject("TestButtonPlunge");
            try
            {
                var mapper = root.AddComponent<StageCoordinateMapper>();
                var pilot = root.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.SpaceFlightOnly;
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var bubbles = root.AddComponent<ParticleField>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, bubbles, null, null, null, pilot);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = false;
                ctrl.WaterSurfaceY = 3.8f;

                const float dt = 1f / 60f;
                PerformerState.Valid = true;
                Vector3 prevPos = mapper.NormalisedToWorld(pilot.SampleNormalised(0f));
                PerformerState.Position = prevPos;
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(dt);
                Assert.IsFalse(ctrl.InOcean, "Should start in Space/Moon");

                // Click dedicated button to switch to Ocean with plunge action
                ctrl.RequestPlungeToOcean();

                bool sawPlungeBurst = false;
                for (int i = 0; i < 60 * 5; i++)
                {
                    Vector3 curPos = mapper.NormalisedToWorld(pilot.SampleNormalised(dt));
                    PerformerState.Velocity = (curPos - prevPos) / dt;
                    PerformerState.Speed = PerformerState.Velocity.magnitude;
                    PerformerState.Position = curPos;
                    prevPos = curPos;
                    ctrl.StepSimulation(dt);
                    if (ctrl.PlungeEnvelope > 0.7f) sawPlungeBurst = true;
                }

                Assert.IsTrue(sawPlungeBurst, "Button-triggered switch to Ocean must execute high-speed plunge burst");
                Assert.IsTrue(ctrl.InOcean, "Environment must now be Ocean");
                Assert.AreEqual(MathFlightPilot.Pattern.UnderwaterSwimOnly, pilot.CurrentPattern,
                    "After plunge completes, performer should swim freely underwater without auto-returning to Space");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_ButtonTriggeredReturn_SwitchesBackToSpaceAndStays()
        {
            var root = new GameObject("TestButtonReturn");
            try
            {
                var mapper = root.AddComponent<StageCoordinateMapper>();
                var pilot = root.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.UnderwaterSwimOnly;
                var state = root.AddComponent<ShowSceneState>();
                var env = root.AddComponent<StageEnvironment>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, env, null, null, null, null, pilot);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = false;
                ctrl.WaterSurfaceY = 3.8f;

                const float dt = 1f / 60f;
                PerformerState.Valid = true;
                Vector3 prevPos = mapper.NormalisedToWorld(pilot.SampleNormalised(0f));
                PerformerState.Position = prevPos;
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(dt);
                Assert.IsTrue(ctrl.InOcean, "Precondition: start underwater");

                // Click dedicated button to return to Moon/Space
                ctrl.RequestReturnToSpace();
                for (int i = 0; i < 60 * 3; i++)
                {
                    Vector3 curPos = mapper.NormalisedToWorld(pilot.SampleNormalised(dt));
                    PerformerState.Velocity = (curPos - prevPos) / dt;
                    PerformerState.Speed = PerformerState.Velocity.magnitude;
                    PerformerState.Position = curPos;
                    prevPos = curPos;
                    ctrl.StepSimulation(dt);
                }

                Assert.IsFalse(ctrl.InOcean, "Environment must return to Space/Moon after button press");
                Assert.AreEqual(MathFlightPilot.Pattern.SpaceFlightOnly, pilot.CurrentPattern,
                    "Performer should stay soaring in Space/Moon after returning");
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                PerformerState.Speed = 0f;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlungeController_InSpaceMoon_HasZeroFishBubblesAndGodRays()
        {
            var root = new GameObject("TestNoFishOnMoon");
            try
            {
                var pilot = root.AddComponent<MathFlightPilot>();
                pilot.CurrentPattern = MathFlightPilot.Pattern.SpaceFlightOnly;
                var state = root.AddComponent<ShowSceneState>();
                var ctrl = root.AddComponent<OceanPlungeController>();
                ctrl.ConfigureForRuntime(state, null, null, null, null, null, null, pilot);
                ctrl.InteractiveMode = true;
                ctrl.AutoSwitchByAltitude = false;

                PerformerState.Valid = true;
                PerformerState.Position = new Vector3(0f, 5.2f, 0f);
                PerformerState.Velocity = Vector3.zero;
                ctrl.StepSimulation(1f / 60f);

                Assert.IsFalse(ctrl.InOcean);
                Assert.AreEqual(0f, state.oceanMix, 1e-4f);
                Assert.AreEqual(0f, state.fishPresence, 1e-4f, "Fish must NOT appear on the Moon (fishPresence must be 0)");
                Assert.AreEqual(0f, state.bubblePresence, 1e-4f, "Bubbles must NOT appear on the Moon");
                Assert.AreEqual(0f, state.rayPresence, 1e-4f, "Underwater god rays must NOT appear on the Moon");
                Assert.AreEqual(1f, state.moonPresence, 1e-4f);
                Assert.AreEqual(1f, state.asteroidPresence, 1e-4f);
            }
            finally
            {
                PerformerState.Valid = false;
                PerformerState.Velocity = Vector3.zero;
                Object.DestroyImmediate(root);
            }
        }
    }
}
