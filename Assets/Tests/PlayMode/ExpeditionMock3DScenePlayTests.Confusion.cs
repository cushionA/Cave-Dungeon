#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator Confusion3D_HudShowsTemporaryAllyAndBridgeStrikeCanHitFormerPartner()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager.Instance.enabled = false;
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D guard = Find<CharacterActor3D>("Enemy vanguard A");
            CharacterActor3D partner = Find<CharacterActor3D>("Enemy vanguard B");
            VisualElement root = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD").rootVisualElement;
            Vector3 center = knight.transform.position + Vector3.forward * 2f;
            ExpeditionSavePoint3D.PlaceKnight(guard, center + Vector3.left * 0.65f, Quaternion.LookRotation(Vector3.right));
            ExpeditionSavePoint3D.PlaceKnight(partner, center + Vector3.right * 0.65f, Quaternion.LookRotation(Vector3.right));
            int owner = guard.Actor.Hash;
            Assert.IsTrue(GameManager.StatusEffects.Apply(owner,
                new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 3f }, knight.Actor.Hash));
            yield return null;
            Label label = root.Q<Label>("hud-reaction-0");
            Assert.IsNotNull(label);
            Assert.AreEqual("混乱", label.text);
            Assert.AreEqual(DisplayStyle.Flex, label.style.display.value);
            int before = GameManager.Data.GetVitals(partner.Actor.Hash).currentHp;
            AttackInfo strike = guard.GetComponent<EncounterCombatant3D>().Attack;
            Assert.IsTrue(GameManager.Actions.Execute3D(guard, strike, partner.Actor, out _));
            GameManager.Actions.Execution.Tick(strike.GetMotion().preMotionDuration + 0.01f);
            Assert.Less(GameManager.Data.GetVitals(partner.Actor.Hash).currentHp, before);
            GameManager.StatusEffects.Tick(3f);
            yield return null;
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(owner).Belong);
            Assert.AreEqual(DisplayStyle.None, label.style.display.value);
        }
    }
}
#endif
