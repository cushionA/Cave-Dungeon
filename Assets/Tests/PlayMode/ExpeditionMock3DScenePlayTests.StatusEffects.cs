#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private static readonly int[] s_StatusCooperationIds = { 4241, 4242 };

        [UnityTest]
        public IEnumerator Status3D_Expedition_SilencePreventsSisterSupportUntilRemoved(
            [ValueSource(nameof(s_StatusCooperationIds))] int itemId)
            => CheckSupportTarget(itemId, null);

        [UnityTest]
        public IEnumerator Status3D_SupportDetailAndRecipient_TargetSister(
            [ValueSource(nameof(s_StatusCooperationIds))] int itemId)
            => CheckSupportTarget(itemId, CooperationTarget.Sister);

        [UnityTest]
        public IEnumerator Status3D_SupportDetailAndRecipient_TargetKnight(
            [ValueSource(nameof(s_StatusCooperationIds))] int itemId)
            => CheckSupportTarget(itemId, CooperationTarget.Knight);

        private IEnumerator CheckSupportTarget(int itemId, CooperationTarget? primary)
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CompanionController3D companion = sister.GetComponent<CompanionController3D>();
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TryEquipCooperation(itemId));
            if (primary.HasValue)
            {
                Assert.IsTrue(GameManager.CombatLoadout.TrySetCooperationStep(0, new CooperationTargetStep
                {
                    primary = primary.Value,
                    backup = primary == CooperationTarget.Sister ? CooperationTarget.Knight : CooperationTarget.Sister,
                }));
            }
            else { Assert.AreEqual(0, GameManager.CombatLoadout.CooperationStepCount); }
            string detail = ExpeditionEquipmentDescription.FromLoadout(loadout, ItemCategory.CompanionMagic, itemId);
            Assert.That(detail, Does.Contain("選択した味方").And.Contain("未設定時は騎士"));
            Assert.That(detail, Does.Contain(itemId == 4241 ? "防御力を2秒間1.4倍" : "攻撃力を2秒間1.25倍"));
            int caster = sister.Actor.Hash;
            int target = primary == CooperationTarget.Sister ? caster : knight.Actor.Hash;
            StatusEffectId effect = itemId == 4241 ? StatusEffectId.DefenseUp : StatusEffectId.AttackUp;
            Assert.IsTrue(GameManager.StatusEffects.Apply(caster,
                new StatusEffectInfo { effect = StatusEffectId.Silence, duration = 2f }));
            float mp = GameManager.Data.GetVitals(caster).currentMp;
            Assert.IsFalse(companion.TryCooperate(knight));
            Assert.AreEqual(mp, GameManager.Data.GetVitals(caster).currentMp);
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(target, effect));
            Assert.IsTrue(GameManager.StatusEffects.Remove(caster, StatusEffectId.Silence));

            bool cast = false;
            for (int i = 0; i < 100 && !cast; i++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                cast = companion.TryCooperate(knight);
                if (!cast) { yield return new WaitForFixedUpdate(); }
            }
            Assert.IsTrue(cast);
            Assert.IsTrue(GameManager.StatusEffects.Store.TryGetEffect(target, effect, out ActiveEffect buff));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(target == caster ? knight.Actor.Hash : caster, effect));
            Assert.AreEqual(sister.Actor, buff.sourceRef);
            Assert.AreEqual(1, buff.maxStack);
            Assert.AreEqual(2f, buff.duration);
            CharacterStatusEffects active = GameManager.Data.GetStatusEffects(target);
            Assert.AreEqual(itemId == 4241 ? 1.4f : 1f, active.DefenseMultiplier, 0.0001f);
            Assert.AreEqual(itemId == 4242 ? 1.25f : 1f, active.AttackMultiplier, 0.0001f);
            GameManager.StatusEffects.Tick(buff.duration);
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(target).DefenseMultiplier);
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(target).AttackMultiplier);
        }

        [UnityTest]
        public IEnumerator Status3D_Expedition_SamePoisonUsesDrillOpponentHpAndSisterMp()
        {
            const string species = "goblin-engineer";
            const string completion = "test.mine-survey.report";
            yield return LoadMock(makeActive: true);
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(completion,
                new[] { new ExpeditionAidUnlocks.Completion(completion, species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            ExpeditionReinforcementDrill3D drill = Find<ExpeditionReinforcementDrill3D>("Reinforcement drill");
            drill.Open();
            Assert.IsTrue(drill.GetComponent<EncounterGoal3D>().IsRunning);
            yield return new WaitForFixedUpdate();

            int enemy = opponent.Actor.Hash;
            int companion = sister.Actor.Hash;
            CharacterVitals beforeEnemy = GameManager.Data.GetVitals(enemy);
            CharacterVitals beforeSister = GameManager.Data.GetVitals(companion);
            var poison = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 0.125f, tickInterval = 0.125f, tickDamage = 3f,
            };
            Assert.IsTrue(GameManager.StatusEffects.Apply(enemy, poison, companion));
            Assert.IsTrue(GameManager.StatusEffects.Apply(companion, poison, enemy));
            GameManager.Instance.SimulationTick(poison.duration, Time.time);
            Assert.AreEqual(beforeEnemy.currentHp - 3, GameManager.Data.GetVitals(enemy).currentHp);
            Assert.AreEqual(beforeEnemy.currentMp, GameManager.Data.GetVitals(enemy).currentMp);
            Assert.AreEqual(beforeSister.currentHp, GameManager.Data.GetVitals(companion).currentHp);
            Assert.AreEqual(beforeSister.currentMp - 3f, GameManager.Data.GetVitals(companion).currentMp);
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(enemy, poison.effect));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(companion, poison.effect));
        }
    }
}
#endif
