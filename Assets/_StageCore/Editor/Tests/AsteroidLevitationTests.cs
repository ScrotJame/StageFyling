using NUnit.Framework;
using StageFlying;
using StageFlying.VFX;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StageFlying.EditorTools.Tests
{
    public sealed class AsteroidLevitationTests
    {
        static void StepLevitation(AsteroidField field, float dt) => field.UpdateLevitation(dt);

        static void SetHands(bool leftTracked, float leftY, float leftVy, float leftCurl,
                             bool rightTracked, float rightY, float rightVy, float rightCurl)
        {
            HandsState.Valid = true;
            HandsState.Left = new HandInfo
            {
                Tracked = leftTracked,
                CurlKnown = true,
                Normalised = new Vector3(-0.3f, leftY, 0f),
                NormalisedVelocity = new Vector3(0f, leftVy, 0f),
                Curl = leftCurl,
            };
            HandsState.Right = new HandInfo
            {
                Tracked = rightTracked,
                CurlKnown = true,
                Normalised = new Vector3(0.3f, rightY, 0f),
                NormalisedVelocity = new Vector3(0f, rightVy, 0f),
                Curl = rightCurl,
            };
        }

        [TearDown]
        public void TearDown()
        {
            GestureBus.SetPose("");
            HandsState.Valid = false;
            HandsState.Left = default;
            HandsState.Right = default;
        }

        [Test]
        public void TwoCuppedPose_WithSoftCurl034_TriggersLiftWhenRaisingHands()
        {
            var go = new GameObject("TestAsteroids_PoseSoftCurl");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                GestureBus.SetPose("two_cupped");

                const float dt = 1f / 60f;
                float y = -0.35f;
                for (int i = 0; i < 30; i++)
                {
                    float vy = 0.6f;
                    y += vy * dt;
                    // Curl = 0.34 is inside gestures.yaml cupped [0.24..0.72] -> tracker sends two_cupped
                    SetHands(true, y, vy, 0.34f, true, y, vy, 0.35f);
                    StepLevitation(field, dt);
                }

                Assert.IsTrue(field.GestureActive, "Active two_cupped pose + upward hand raise must lift rocks even at soft curl 0.34");
                Assert.Greater(field.CurrentLevitation, 0.2f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PullUp_SurvivesBriefTwoFrameHandDropoutMidRaise()
        {
            var go = new GameObject("TestAsteroids_DropoutMidRaise");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                GestureBus.SetPose("two_cupped");

                const float dt = 1f / 60f;
                float y = -0.30f;
                // Raise for 10 frames (rise ~0.10)
                for (int i = 0; i < 10; i++)
                {
                    float vy = 0.6f;
                    y += vy * dt;
                    SetHands(true, y, vy, 0.50f, true, y, vy, 0.50f);
                    StepLevitation(field, dt);
                }

                // 3 frames of tracking flicker: left hand lost & pose temporarily dropped
                GestureBus.SetPose("cupped");
                for (int i = 0; i < 3; i++)
                {
                    float vy = 0.6f;
                    y += vy * dt;
                    SetHands(false, y, 0f, 0.50f, true, y, vy, 0.50f);
                    StepLevitation(field, dt);
                }

                // Resume remaining 8 frames (total rise ~0.21, post-dropout rise only ~0.08)
                GestureBus.SetPose("two_cupped");
                for (int i = 0; i < 8; i++)
                {
                    float vy = 0.6f;
                    y += vy * dt;
                    SetHands(true, y, vy, 0.50f, true, y, vy, 0.50f);
                    StepLevitation(field, dt);
                }

                Assert.IsTrue(field.GestureActive, "Brief 3-frame hand dropout mid-raise must not wipe _cupMinY and prevent lift");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ActiveLevitation_SurvivesBriefSignalFlickerWithoutDroppingRocks()
        {
            var go = new GameObject("TestAsteroids_HoldGrace");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                GestureBus.SetPose("two_cupped");

                const float dt = 1f / 60f;
                float y = -0.30f;
                for (int i = 0; i < 30; i++)
                {
                    float vy = 0.8f;
                    y = Mathf.Min(0.8f, y + vy * dt);
                    SetHands(true, y, vy, 0.55f, true, y, vy, 0.55f);
                    StepLevitation(field, dt);
                }
                Assert.IsTrue(field.GestureActive, "Precondition: levitation should be active after pull-up");

                // 5-frame (~83 ms) curl/pose flicker
                GestureBus.SetPose("open");
                for (int i = 0; i < 5; i++)
                {
                    SetHands(true, y, 0f, 0.15f, true, y, 0f, 0.55f);
                    StepLevitation(field, dt);
                }

                Assert.IsTrue(field.GestureActive, "Brief ~83 ms flicker while holding rocks must not immediately drop levitation");

                // Sustained open hands (> 0.5 s) MUST drop levitation cleanly
                for (int i = 0; i < 40; i++)
                {
                    SetHands(true, y, 0f, 0.10f, true, y, 0f, 0.10f);
                    StepLevitation(field, dt);
                }
                Assert.IsFalse(field.GestureActive, "Sustained open hands must release levitation");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RaisingHandsThenCuppingMidLift_StillTriggersLevitation()
        {
            var go = new GameObject("TestAsteroids_CupMidLift");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                const float dt = 1f / 60f;
                float y = -0.40f;

                // Start raising hands open for 15 frames (y: -0.40 -> -0.15)
                GestureBus.SetPose("open");
                for (int i = 0; i < 15; i++)
                {
                    float vy = 1.0f;
                    y += vy * dt;
                    SetHands(true, y, vy, 0.10f, true, y, vy, 0.10f);
                    StepLevitation(field, dt);
                }

                // Cup both hands near the top while finishing the lift (only +0.06 more rise, then hold still)
                GestureBus.SetPose("two_cupped");
                for (int i = 0; i < 10; i++)
                {
                    float vy = i < 4 ? 0.6f : 0f;
                    y += vy * dt;
                    SetHands(true, y, vy, 0.55f, true, y, vy, 0.55f);
                    StepLevitation(field, dt);
                }

                Assert.IsTrue(field.GestureActive, "Raising hands first and cupping near the top should still trigger levitation");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void StationaryCuppedHandsWithoutRaising_DoesNotPrematurelyLift()
        {
            var go = new GameObject("TestAsteroids_NoLiftWhenStill");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                GestureBus.SetPose("two_cupped");
                const float dt = 1f / 60f;
                for (int i = 0; i < 30; i++)
                {
                    SetHands(true, -0.20f, 0f, 0.50f, true, -0.20f, 0f, 0.50f);
                    StepLevitation(field, dt);
                }

                Assert.IsFalse(field.GestureActive, "Holding both hands cupped without lifting upward should stay armed, not lift");
                Assert.IsTrue(field.PullArmed, "Stationary cupped hands should remain pull-armed");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MainScene_AsteroidFieldHasAlignedCuppedThresholds()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity", OpenSceneMode.Additive);
            try
            {
                AsteroidField field = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    field = root.GetComponentInChildren<AsteroidField>(true);
                    if (field) break;
                }
                Assert.IsNotNull(field, "AsteroidField not found in Main_StageFlying_PoC_HDRP.unity");

                var so = new UnityEditor.SerializedObject(field);
                Vector2 curl = so.FindProperty("cuppedCurl").vector2Value;
                float pullH = so.FindProperty("liftPullHeight").floatValue;
                float pullS = so.FindProperty("liftPullSpeed").floatValue;
                Assert.LessOrEqual(curl.x, 0.30f, "cuppedCurl.x must cover tracker gestures.yaml cupped min");
                Assert.GreaterOrEqual(curl.y, 0.90f, "cuppedCurl.y must allow tight cupped hands while lifting");
                Assert.LessOrEqual(pullH, 0.12f, "liftPullHeight should be responsive for natural hand raises");
                Assert.LessOrEqual(pullS, 0.15f, "liftPullSpeed should be responsive for natural hand raises");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
