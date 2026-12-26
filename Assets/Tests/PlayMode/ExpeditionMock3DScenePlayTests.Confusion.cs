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
        public IEnumerator Confusion3D_ThreeAlliesDuringDefeat_RebuildsOnlyCurrentGenerations()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager.Instance.enabled = false;
            DeployFullBridgeGarrison();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D defeated = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            CharacterActor3D[] enemies = new[] { Find<CharacterActor3D>("Enemy vanguard A"),
                Find<CharacterActor3D>("Enemy vanguard B"), Find<CharacterActor3D>("Enemy marksman 1") };
            UIDocument doc = Find<UIDocument>("[PLACEHOLDER] 3D warning HUD");
            ExpeditionHud3D hud = doc.GetComponent<ExpeditionHud3D>();
            StatusEffectInfo info = new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 3f };
            ExpeditionSavePoint3D.PlaceKnight(defeated, knight.transform.position + Vector3.forward * 3.5f, Quaternion.identity);
            GameManager.Data.GetResources(defeated.Actor.Hash).currentHp = 1;
            Assert.IsTrue(PlayerProgression3DPlayTests.Strike(knight, defeated).isKill);
            for (int i = 0; i < enemies.Length; i++)
            {
                Vector3 position = knight.transform.position + Vector3.forward * 2f + Vector3.right * (i - 1);
                ExpeditionSavePoint3D.PlaceKnight(enemies[i], position, Quaternion.identity);
                int hash = enemies[i].Actor.Hash;
                Assert.IsTrue(GameManager.StatusEffects.Apply(hash, info, knight.Actor.Hash));
                Assert.IsTrue(GameManager.Data.GetFlags(hash).IsConfusedEnemy);
                Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(hash).Belong);
            }
            yield return null;
            Assert.AreEqual(1, CountLabels("撃破"));
            Assert.AreEqual(3, CountLabels());
            hud.enabled = false;
            hud.enabled = true;
            yield return null;
            Assert.AreEqual(3, CountLabels());
            GameManager.StatusEffects.Apply(enemies[0].Actor.Hash, info, knight.Actor.Hash);
            yield return null;
            Assert.AreEqual(3, CountLabels());
            GameManager.StatusEffects.Remove(enemies[0].Actor.Hash, StatusEffectId.Confusion);
            enemies[1].enabled = false;
            enemies[1].enabled = true;
            yield return null;
            Assert.AreEqual(1, CountLabels());
            GameManager.StatusEffects.Tick(3f);
            yield return null;
            Assert.AreEqual(0, CountLabels());

            int CountLabels(string caption = "混乱")
            {
                int count = 0;
                foreach (Label label in doc.rootVisualElement.Q("hud-reactions").Query<Label>().ToList())
                {
                    if (label.text == caption && label.style.display.value == DisplayStyle.Flex) { count++; }
                }
                return count;
            }
        }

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
