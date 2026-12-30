#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionSummonDeployment3DPlayTests
    {
        [UnityTest]
        public IEnumerator SummonVisual_WhenRigReturns_ResetsAndReplaysOnANewActor()
        {
            Mesh mesh = new Mesh();
            AnimationClip clip = new AnimationClip();
            try
            {
                GameObject rig = CreateSkinnedModel(mesh);
                _deployment.ConfigureForTest(new[]
                {
                    new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab, rig)
                }, _positions, Physics.DefaultRaycastLayers);
                Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
                AttackInfo attack = CreateJointMotion(clip);

                CharacterActor3D first = DeployScout();
                SkinnedMeshRenderer skin = first.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.IsNotNull(skin);
                CharacterAnimationController playback = first.AnimationController;
                Assert.IsNotNull(playback);
                Assert.AreSame(first.VisualRoot, playback.transform);
                Assert.AreSame(skin.rootBone, first.VisualRoot.Find("Joint"));
                Assert.AreNotSame(rig.transform, first.VisualRoot);
                yield return PlayAndCheckPose(first, attack, skin.rootBone);

                playback.Bridge.SetTrigger("OldTrigger");
                playback.Bridge.SetFloat("Speed", 10f);
                _deployment.DismissAll();
                Assert.IsNull(first.AnimationController);
                Assert.IsNull(first.VisualRoot);
                Assert.IsFalse(playback.HasActiveGraph);
                Assert.IsFalse(playback.gameObject.activeInHierarchy);

                CharacterActor3D next = DeployScout();
                Assert.AreNotSame(first, next);
                Assert.AreSame(playback, next.AnimationController);
                Assert.AreSame(skin, next.GetComponentInChildren<SkinnedMeshRenderer>());
                Assert.AreEqual(0, playback.ActiveMotionCount);
                Assert.AreEqual(AnimationPhase.Neutral, playback.Bridge.CurrentState.currentPhase);
                Assert.IsFalse(playback.Bridge.ConsumeTrigger("OldTrigger"));
                Assert.AreEqual(0f, playback.Bridge.GetFloat("Speed"));
                Assert.AreEqual(0f, skin.rootBone.localPosition.x, 0.001f);
                yield return PlayAndCheckPose(next, attack, skin.rootBone);

                _deployment.DismissAll();
                skin.sharedMesh = null;
                CharacterActor3D replacement = DeployScout();
                SkinnedMeshRenderer clean = replacement.GetComponentInChildren<SkinnedMeshRenderer>();
                Assert.AreNotSame(skin, clean);
                Assert.AreSame(mesh, clean.sharedMesh);
                yield return null;
                Assert.IsTrue(skin == null);
            }
            finally
            {
                _deployment.DismissAll();
                Object.Destroy(mesh);
                Object.Destroy(clip);
            }
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenRigOverridesAnAuthoredSlot_ResetsAnimatorAndChecksMaterials()
        {
            Mesh mesh = new Mesh();
            try
            {
                GameObject rig = CreateSkinnedModel(mesh);
                Animator original = rig.GetComponent<Animator>();
                original.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                    "Assets/Animations/ExpeditionMock3D/PLACEHOLDER_ExpeditionBody3D_Controller.controller");
                original.keepAnimatorStateOnDisable = true;
                rig.AddComponent<CharacterAnimationController>();
                Transform anchor = NewObject("ShotAnchor", Vector3.up).transform;
                anchor.SetParent(rig.transform, false);
                CharacterActor3D template = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/MyAsset/Data/PLACEHOLDER_DrillEngineer3D.prefab").GetComponent<CharacterActor3D>();
                _deployment.ConfigureForTest(new[]
                {
                    new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", template, rig)
                }, _positions, Physics.DefaultRaycastLayers);
                Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
                CharacterActor3D first = DeployScout();
                Animator active = first.AnimationController.GetComponent<Animator>();
                Assert.AreSame(first.VisualRoot, active.transform);
                Assert.AreEqual(1, first.GetComponentsInChildren<Animator>().Length);
                Assert.AreEqual(1, active.GetComponents<CharacterAnimationController>().Length);
                Assert.AreEqual(Vector3.up, first.VisualRoot.Find("ShotAnchor").localPosition);
                active.SetFloat("Speed", 9f);
                Assert.AreEqual(9f, active.GetFloat("Speed"));
                _deployment.DismissAll();

                CharacterActor3D second = DeployScout();
                Assert.AreSame(active, second.AnimationController.GetComponent<Animator>());
                Assert.AreEqual(0f, active.GetFloat("Speed"));
                SkinnedMeshRenderer skin = second.GetComponentInChildren<SkinnedMeshRenderer>();
                string materialPath = AssetDatabase.GUIDToAssetPath("971e97eaa0cafc0429d037219403f189");
                skin.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                Assert.IsNotNull(skin.sharedMaterial);
                _deployment.DismissAll();
                Assert.AreNotSame(skin, DeployScout().GetComponentInChildren<SkinnedMeshRenderer>());
                yield return null;
                Assert.IsTrue(skin == null);
            }
            finally
            {
                _deployment.DismissAll();
                Object.Destroy(mesh);
            }
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenStaticModelHasItsOwnShotAnchor_PreservesTheBodyClipAndUsesTheModelAnchor()
        {
            CharacterActor3D template = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/MyAsset/Data/PLACEHOLDER_DrillEngineer3D.prefab").GetComponent<CharacterActor3D>();
            GameObject body = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/MyAsset/Data/GoblinEngineer3D/Body.prefab"));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(body, _room);
            body.name = "Body";
            Transform anchor = NewObject("ShotAnchor", Vector3.right).transform;
            anchor.SetParent(body.transform, false);
            body.SetActive(false);
            _deployment.ConfigureForTest(new[]
            {
                new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", template, body)
            }, _positions, Physics.DefaultRaycastLayers);
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            CharacterActor3D unit = DeployScout();
            Transform display = unit.AnimationController.transform.Find("Body");
            Assert.IsNotNull(display);
            Assert.AreSame(display.Find("ShotAnchor"), unit.VisualRoot.Find("ShotAnchor"));
            _deployment.DismissAll();
            Assert.AreSame(display, DeployScout().VisualRoot);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenASecondAnimatorRetainsState_RecreatesTheWholeModel()
        {
            Mesh mesh = new Mesh();
            try
            {
                GameObject rig = CreateSkinnedModel(mesh);
                Animator accessory = rig.transform.Find("Skin").gameObject.AddComponent<Animator>();
                accessory.keepAnimatorStateOnDisable = true;
                _deployment.ConfigureForTest(new[]
                {
                    new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab, rig)
                }, _positions, Physics.DefaultRaycastLayers);
                Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
                Transform first = DeployScout().VisualRoot;
                _deployment.DismissAll();
                Assert.AreNotSame(first, DeployScout().VisualRoot);
                yield return null;
                Assert.IsTrue(first == null);
            }
            finally
            {
                _deployment.DismissAll();
                Object.Destroy(mesh);
            }
        }

        private CharacterActor3D DeployScout()
        {
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            Assert.AreEqual(1, _summons.Count);
            return GetUnit(_summons[0].Actor);
        }

        private GameObject CreateSkinnedModel(Mesh mesh)
        {
            GameObject rig = NewObject("Scout model", Vector3.zero);
            rig.SetActive(false);
            rig.AddComponent<Animator>();
            Transform joint = NewObject("Joint", Vector3.zero).transform;
            joint.SetParent(rig.transform, false);
            GameObject model = NewObject("Skin", Vector3.zero);
            model.transform.SetParent(rig.transform, false);
            SkinnedMeshRenderer renderer = model.AddComponent<SkinnedMeshRenderer>();
            BoneWeight weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = new[] { weight, weight, weight };
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { joint };
            renderer.rootBone = joint;
            return rig;
        }

        private AttackInfo CreateJointMotion(AnimationClip clip)
        {
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Joint", typeof(Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0f, 0f, 1f, 1f));
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            _assets.Add(motion);
            motion.info = new MotionInfo { preMotionDuration = 1f, activeMotionDuration = 0.2f, preMotionClip = clip };
            motion.blendDuration = 0f;
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            _assets.Add(attack);
            attack.motion = motion;
            attack.damageMultiplier = 1f;
            attack.attackElement = Element.Slash;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee, localCenter = Vector3.forward, halfExtents = Vector3.one,
                targetLayers = LayerMask.GetMask("Enemy"),
            };
            return attack;
        }

        private static IEnumerator PlayAndCheckPose(CharacterActor3D actor, AttackInfo attack, Transform joint)
        {
            Assert.IsTrue(GameManager.Actions.Execute3D(actor, attack, out long instance));
            GameManager.Actions.Execution.Tick(0.5f);
            GameManager.Actions.Present();
            yield return null;
            yield return null;
            Assert.IsTrue(actor.AnimationController.HasMotion(instance));
            Assert.AreEqual(0.5f, joint.localPosition.x, 0.01f);
        }
    }
}
#endif
