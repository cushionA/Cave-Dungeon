#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator BridgeEnemyMotion_MeleeAndBolt_ShowTheirPhasesAndHitReactionsOnTheModel()
        {
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            EncounterCombat3D bridge = _mock.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<EncounterCombat3D>(true))
                .Single(encounter => encounter.name == "East bridge battle");
            using SerializedObject battle = new SerializedObject(bridge);
            SerializedProperty roster = battle.FindProperty("initialCombatants");
            EncounterCombatant3D melee = null;
            EncounterCombatant3D shooter = null;
            int enemies = 0;
            for (int i = 0; i < roster.arraySize; i++)
            {
                EncounterCombatant3D combatant = (EncounterCombatant3D)roster.GetArrayElementAtIndex(i).objectReferenceValue;
                CharacterActor3D actor = combatant.Actor;
                if (actor.Definition.belong != CharacterBelong.Enemy) { continue; }
                enemies++;
                Assert.IsNotNull(actor.AnimationController, actor.name);
                Assert.AreSame(actor.VisualRoot, actor.AnimationController.transform);
                Assert.IsNotNull(actor.VisualRoot.Find("Body/Body").GetComponent<Renderer>(), actor.name);
                Assert.IsNull(actor.VisualRoot.GetComponentInChildren<Collider>(true), actor.name);
                if (combatant.Attack.attack3D.shape == AttackShape3D.Projectile)
                {
                    Assert.IsNotNull(actor.VisualRoot.Find("ShotAnchor"), actor.name);
                    if (shooter == null) { shooter = combatant; }
                }
                else if (melee == null) { melee = combatant; }
            }
            Assert.AreEqual(28, enemies);
            Assert.IsNotNull(melee);
            Assert.IsNotNull(shooter);
            yield return CheckBridgeMotion(melee);
            yield return CheckBridgeMotion(shooter);
        }

        private IEnumerator CheckBridgeMotion(EncounterCombatant3D combatant)
        {
            CharacterActor3D actor = combatant.Actor;
            GameManager.Actions.StopActor(actor.Actor.Hash);
            CharacterAnimationController playback = actor.AnimationController;
            Transform pivot = actor.VisualRoot.Find("Body");
            Quaternion rest = pivot.localRotation;
            Assert.IsTrue(GameManager.Actions.Execute3D(actor, combatant.Attack, out long action), actor.name);
            MotionInfo motion = combatant.Attack.GetMotion();
            yield return PresentAt(action, motion.preMotionDuration * 0.85f, AnimationPhase.Anticipation, playback);
            Quaternion windup = pivot.localRotation;
            Assert.Greater(Quaternion.Angle(rest, windup), 8f, actor.name);
            float recoveryStart = motion.preMotionDuration + motion.activeMotionDuration;
            yield return PresentAt(action, motion.preMotionDuration + motion.activeMotionDuration * 0.9f,
                AnimationPhase.Active, playback);
            Quaternion release = pivot.localRotation;
            Assert.Greater(Quaternion.Angle(windup, release), 15f, actor.name);
            yield return PresentAt(action, recoveryStart + motion.recoveryDuration * 0.8f,
                AnimationPhase.Recovery, playback);
            Assert.Less(Quaternion.Angle(rest, pivot.localRotation), Quaternion.Angle(rest, release), actor.name);

            GameManager.Actions.React(actor.Actor.Hash, HitReaction.Flinch);
            _execution.Tick(0.02f);
            GameManager.Actions.Present();
            yield return null;
            Assert.IsFalse(playback.HasMotion(action));
            Assert.Greater(Quaternion.Angle(rest, pivot.localRotation), 10f, actor.name);
            _execution.Tick(HitReactionLogic.k_FlinchDuration);
            GameManager.Actions.Present();
            yield return null;
            Assert.Less(Quaternion.Angle(rest, pivot.localRotation), k_PoseTolerance, actor.name);
        }
    }
}
#endif
