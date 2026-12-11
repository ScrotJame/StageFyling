using NUnit.Framework;
using StageFlying;
using StageFlying.Cameras;
using StageFlying.VFX;
using UnityEditor;
using UnityEngine;

namespace StageFlying.EditorTools.Tests
{
    public sealed class ProjectorModeTests
    {
        static void SetRaisingHands(float y, float vy, bool curlKnown, float curl)
        {
            HandsState.Valid = true;
            HandsState.Left = new HandInfo
            {
                Tracked = true, CurlKnown = curlKnown, Curl = curl,
                Normalised = new Vector3(-0.2f, y, 0f), NormalisedVelocity = new Vector3(0f, vy, 0f),
            };
            HandsState.Right = new HandInfo
            {
                Tracked = true, CurlKnown = curlKnown, Curl = curl,
                Normalised = new Vector3(0.2f, y, 0f), NormalisedVelocity = new Vector3(0f, vy, 0f),
            };
        }

        static void RaiseHands(AsteroidField field, bool curlKnown, float curl)
        {
            const float dt = 1f / 60f;
            float y = -0.4f;
            for (int i = 0; i < 40; i++)
            {
                y += 0.6f * dt;
                SetRaisingHands(y, 0.6f, curlKnown, curl);
                field.UpdateLevitation(dt);
            }
        }

        static Camera MakeCamera(out GameObject go)
        {
            go = new GameObject("PM_Test_Cam");
            go.transform.position = new Vector3(0f, 4f, -12f);
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 40f;
            cam.aspect = 16f / 9f;
            return cam;
        }

        [TearDown]
        public void TearDown()
        {
            GestureBus.SetPose("");
            HandsState.Valid = false;
            HandsState.Left = default;
            HandsState.Right = default;
        }

        // ------------------------------------------------------------ curl = -1 (Task 5)

        [Test]
        public void CurlUnknown_TwoCuppedPose_StillLiftsRocks()
        {
            var go = new GameObject("PM_Test_AsteroidPose");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                GestureBus.SetPose("two_cupped");
                RaiseHands(field, curlKnown: false, curl: 0f);
                Assert.IsTrue(field.GestureActive, "two_cupped pose + raised hands must lift rocks without curl");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CurlUnknown_NoPose_IgnoresCurlValue()
        {
            var go = new GameObject("PM_Test_AsteroidNoPose");
            try
            {
                var field = go.AddComponent<AsteroidField>();
                // A stale "cupped-looking" curl must not count when the tracker says it cannot measure curl.
                RaiseHands(field, curlKnown: false, curl: 0.5f);
                Assert.IsFalse(field.GestureActive);
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ------------------------------------------------------------ screen mapping (Task 6)

        [Test]
        public void ProjectorMapping_EdgesLandOnViewportEdges()
        {
            var stageGo = new GameObject("PM_Test_Stage");
            var cam = MakeCamera(out var camGo);
            try
            {
                var mapper = stageGo.AddComponent<StageCoordinateMapper>();
                mapper.projectorCamera = cam;
                mapper.projectorDepth = 12.5f;
                mapper.projectorMode = true;
                foreach (var n in new[] { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, -1), Vector2.zero })
                {
                    Vector3 v = cam.WorldToViewportPoint(mapper.NormalisedToWorld(new Vector3(n.x, n.y, 0.7f)));
                    Assert.AreEqual(n.x * 0.5f + 0.5f, v.x, 0.005f, $"x for {n}");
                    Assert.AreEqual(n.y * 0.5f + 0.5f, v.y, 0.005f, $"y for {n}");
                    Assert.AreEqual(12.5f, v.z, 0.01f, "depth ignores normalised z");
                }
                Vector3 local = mapper.NormalisedToLocal(new Vector3(1f, 1f, 0f));
                Assert.That(Vector3.Distance(stageGo.transform.TransformPoint(local),
                                             mapper.NormalisedToWorld(new Vector3(1f, 1f, 0f))), Is.LessThan(1e-3f));
            }
            finally { Object.DestroyImmediate(stageGo); Object.DestroyImmediate(camGo); }
        }

        [Test]
        public void ProjectorMapping_ClampsAtProjectorLimit()
        {
            var stageGo = new GameObject("PM_Test_Stage");
            var cam = MakeCamera(out var camGo);
            try
            {
                var mapper = stageGo.AddComponent<StageCoordinateMapper>();
                mapper.projectorCamera = cam;
                mapper.projectorDepth = 12.5f;
                mapper.projectorMode = true;
                Vector3 v = cam.WorldToViewportPoint(mapper.NormalisedToWorld(new Vector3(1.5f, -1.5f, 0f)));
                Assert.AreEqual(StageCoordinateMapper.ProjectorLimit * 0.5f + 0.5f, v.x, 0.005f);
                Assert.AreEqual(-StageCoordinateMapper.ProjectorLimit * 0.5f + 0.5f, v.y, 0.005f);
            }
            finally { Object.DestroyImmediate(stageGo); Object.DestroyImmediate(camGo); }
        }

        [Test]
        public void ProjectorModeOff_KeepsStageFormula()
        {
            var stageGo = new GameObject("PM_Test_Stage");
            try
            {
                var mapper = stageGo.AddComponent<StageCoordinateMapper>(); // 12 x 8 x 6 m, margin 0.5
                Assert.That(Vector3.Distance(mapper.NormalisedToLocal(new Vector3(1f, 1f, 1f)), new Vector3(5.5f, 7.5f, 2.5f)), Is.LessThan(1e-4f));
                Assert.That(Vector3.Distance(mapper.NormalisedToLocal(new Vector3(-1f, -1f, -1f)), new Vector3(-5.5f, 0.5f, -2.5f)), Is.LessThan(1e-4f));
                Assert.That(Vector3.Distance(mapper.NormalisedToLocal(Vector3.zero), new Vector3(0f, 4f, 0f)), Is.LessThan(1e-4f));
            }
            finally { Object.DestroyImmediate(stageGo); }
        }

        // ------------------------------------------------------------ ProjectorMode (Task 7)

        [Test]
        public void ProjectAlongView_ScalesPointOntoDepth()
        {
            Vector3 p = AsteroidField.ProjectAlongView(Vector3.zero, Vector3.forward, new Vector3(1f, 2f, 10f), 20f);
            Assert.That(Vector3.Distance(p, new Vector3(2f, 4f, 20f)), Is.LessThan(1e-4f));
        }

        [Test]
        public void Apply_SwitchesMapperRigPerformerAndHidesProxy()
        {
            var root = new GameObject("PM_Test_Root");
            var cam = MakeCamera(out var camGo);
            camGo.transform.SetParent(root.transform, true);
            camGo.transform.position = new Vector3(0f, 0f, -12f); // looks +Z at the stage plane z = 0
            try
            {
                var stage = new GameObject("Stage");
                stage.transform.SetParent(root.transform, false);
                var mapper = stage.AddComponent<StageCoordinateMapper>();

                var rig = new GameObject("Rig").AddComponent<StageCameraRig>();
                rig.transform.SetParent(root.transform, false);
                var rso = new SerializedObject(rig);
                rso.FindProperty("ledCamera").objectReferenceValue = cam;
                rso.FindProperty("stage").objectReferenceValue = stage.transform;
                rso.ApplyModifiedPropertiesWithoutUndo();
                rig.FollowPerformerDepth = true;

                var performer = new GameObject("Performer").AddComponent<PerformerMotion>();
                performer.transform.SetParent(root.transform, false);
                var proxy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                proxy.transform.SetParent(root.transform, false);
                var cable = new GameObject("CableRig");
                cable.transform.SetParent(root.transform, false);
                var asteroids = new GameObject("Asteroids").AddComponent<AsteroidField>();
                asteroids.transform.SetParent(root.transform, false);

                var pm = root.AddComponent<ProjectorMode>();
                pm.Configure(mapper, rig, performer, new[] { proxy.GetComponent<Renderer>() }, new[] { cable }, asteroids);
                pm.Apply();
                try
                {
                    Assert.IsTrue(ProjectorMode.Active);
                    Assert.IsTrue(mapper.projectorMode);
                    Assert.AreSame(cam, mapper.projectorCamera);
                    Assert.AreEqual(12.5f, mapper.projectorDepth, 0.01f, "flight plane (12 m) + 0.5 m");
                    Assert.IsFalse(rig.FollowPerformerDepth);
                    Assert.AreEqual(PerformerMotion.FlightSource.TrackerOnly, performer.Source);
                    Assert.IsFalse(proxy.GetComponent<Renderer>().enabled);
                    Assert.IsFalse(cable.activeSelf);
                    Assert.IsTrue(asteroids.UseViewRayHands);
                }
                finally { pm.Revert(); }
                Assert.IsFalse(ProjectorMode.Active);
                Assert.IsFalse(mapper.projectorMode);
                Assert.IsTrue(proxy.GetComponent<Renderer>().enabled);
                Assert.IsTrue(cable.activeSelf);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
