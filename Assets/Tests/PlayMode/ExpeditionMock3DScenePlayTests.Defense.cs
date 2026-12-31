#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private static readonly (int count, float step, bool back, bool active)[] s_GuardAttackBoundary =
        {
            (1, 0.2999f, false, true),
            (1, 0.2999f, true, true),
            (1, 0.3f, false, false),
            (3, 0.1f, false, false),
            (15, 0.02f, false, false),
            (15, 0.02f, true, false),
            (30, 0.01f, false, false),
        };

        [UnityTest]
        public IEnumerator CombatBoundary_GuardAttackProtectionEndsWithActivePhase(
            [ValueSource(nameof(s_GuardAttackBoundary))] (int count, float step, bool back, bool active) sample)
        {
            yield return LoadDefenseDrill();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            DamageData hit = DefenseDrillHit(caster, knight);
            hit.feature |= AttackFeature.JustGuardImmune;
            if (sample.back) { hit.knockbackForce = new Vector2(8f, 2f); }
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.Execute3D(knight,
                knight.GetComponent<PlayerCombatLoadout3D>().ResolveGuardAttack(), out long id));
            for (int i = 0; i < sample.count; i++) { actions.Execution.Tick(sample.step); }

            int hash = knight.Actor.Hash;
            Assert.IsTrue(actions.Execution.TryGetInstance(id, out ActionExecution state));
            Assert.AreEqual(sample.active ? AnimationPhase.Active : AnimationPhase.Recovery, state.phase);
            ActionEffectProcessor.EffectState effects = actions.Execution.EvaluateEffects(hash);
            Assert.AreEqual(sample.active, effects.hasGuardPoint);
            Assert.AreEqual(sample.active, effects.hasGuardAttackEffect);
            Assert.AreEqual(sample.active, effects.hasSuperArmor);
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            GameManager.Data.GetResources(hash).currentStamina = 30f;
            Vector3 origin = knight.Body.bounds.center + knight.Motor.Facing * (sample.back ? -2f : 2f);
            DamageResult result = knight.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, origin);
            Assert.AreEqual(sample.active && !sample.back ? GuardResult.Guarded : GuardResult.NoGuard, result.guardResult);
            HitReaction unprotected = sample.back ? HitReaction.Knockback : HitReaction.Flinch;
            Assert.AreEqual(sample.active ? HitReaction.None : unprotected, result.hitReaction);
        }

        private IEnumerator LoadDefenseDrill()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            GameManager.Instance.enabled = false;
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(knight.GetComponent<PlayerCombatLoadout3D>().TryEquipShield(4231));
        }

        private static DamageData DefenseDrillHit(CharacterActor3D attacker, CharacterActor3D defender)
        {
            var motion = new AttackMotionData
            {
                motionValue = 1f, attackElement = Element.Slash, armorBreakValue = 4f,
                guardDamage = 10f + GameManager.Data.GetCombatStats(defender.Actor.Hash).guardStats.guardStrength,
                justGuardResistance = 50f,
            };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(attacker.Actor.Hash, motion, new ElementalStatus { slash = 10 },
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData hit = CombatDataHelper.BuildDamageData(attacker.Actor.Hash, defender.Actor.Hash, motion, context.AttackStats);
            context.ApplyTo(ref hit, defender.Actor);
            return hit;
        }

        [UnityTest]
        public IEnumerator DefenseDrill_ContactFeedback_OnlySignalsANewGuardWindow()
        {
            yield return LoadDefenseDrill();
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            int owner = knight.Actor.Hash;
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.TrySetGuarding(owner, true, out long guard));
            Assert.IsTrue(actions.TrySetGuarding(owner, true, out long held));
            Assert.AreEqual(guard, held);
            Assert.AreEqual(1, ContactVoices().Length);
            AudioClip ready = ContactVoices().Single().clip;
            Assert.LessOrEqual(ready.length, .15f);
            Assert.AreSame(knight.Definition.justGuardReady.sound, ready);
            ParticleSystem glow = ContactFlashes().Single();
            Assert.IsTrue(glow.isPlaying);
            Assert.IsFalse(glow.main.useUnscaledTime, "受付の光はガードと同じ時間で進む");
            Assert.AreEqual(GuardJudgmentLogic.k_JustGuardWindow, glow.main.startLifetime.constant, .001f);
            Assert.AreEqual(1f, Time.timeScale);

            actions.Execution.Tick(.25f);
            Assert.IsTrue(actions.TrySetGuarding(owner, true, out held));
            Assert.AreEqual(guard, held);
            Assert.AreEqual(1, ContactVoices().Length);
            Assert.IsTrue(actions.TrySetGuarding(owner, false, out _));
            Assert.IsTrue(actions.TrySetGuarding(owner, true, out long next));
            Assert.AreNotEqual(guard, next);
            Assert.AreEqual(2, ContactVoices().Length);
            Assert.IsTrue(ContactVoices().All(v => v.clip == ready));
            Assert.AreEqual(2, ContactFlashes().Length);
            actions.TrySetGuarding(owner, false, out _);
            CombatStats stats = GameManager.Data.GetCombatStats(owner);
            stats.guardStats.guardDirection = GuardDirection.None;
            GameManager.Data.SetCombatStats(owner, stats);
            Assert.IsFalse(actions.TrySetGuarding(owner, true, out _));
            Assert.AreEqual(2, ContactVoices().Length);
            Assert.AreEqual(2, ContactFlashes().Length);
        }

        [UnityTest]
        public IEnumerator DefenseDrill_JustGuard_OnlyReguardSkipsStartupAndSignalsAtTheActualWindow()
        {
            yield return LoadDefenseDrill();
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            int owner = knight.Actor.Hash;
            CombatStats stats = GameManager.Data.GetCombatStats(owner);
            stats.guardStats.justGuardStartTime = .25f;
            stats.guardStats.justGuardDuration = .0625f;
            GameManager.Data.SetCombatStats(owner, stats);
            GameActionRuntime actions = GameManager.Actions;
            DamageReceiver receiver = knight.GetComponent<DamageReceiver>();
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            DamageData hit = DefenseDrillHit(caster, knight);
            AudioClip ready = knight.Definition.justGuardReady.sound;
            int Signals() => ContactVoices().Count(voice => voice.clip == ready);
            GuardResult Block() => receiver.ReceiveDamage3D(hit, front).guardResult;
            void Advance(float delta)
            {
                actions.Execution.Tick(delta);
                actions.Tick();
            }

            receiver.SetGuarding(true);
            Assert.AreEqual(0, Signals());
            Assert.AreEqual(GuardResult.Guarded, Block());
            Advance(.25f);
            Assert.AreEqual(1, Signals());
            Assert.AreEqual(GuardResult.JustGuard, Block());
            Advance(.08f);
            receiver.SetGuarding(true);
            Assert.AreEqual(1, Signals());
            Assert.AreEqual(GuardResult.Guarded, Block());

            receiver.SetGuarding(false);
            receiver.SetGuarding(true);
            Assert.AreEqual(2, Signals());
            Assert.AreEqual(GuardResult.JustGuard, Block());
            Advance(.25f);
            Assert.AreEqual(GuardResult.Guarded, Block());
            Assert.AreEqual(2, Signals());
            receiver.SetGuarding(false);
            receiver.SetGuarding(true);
            Assert.AreEqual(3, Signals(), "再成功で次の補正を得る");
            receiver.SetGuarding(false);
            receiver.SetGuarding(true);
            Assert.AreEqual(3, Signals(), "空振りした構えの次は発生を待つ");
            Assert.AreEqual(GuardResult.Guarded, Block());
            receiver.SetGuarding(false);
            Advance(.25f);
            Assert.AreEqual(3, Signals(), "発生前に解除した構えの合図は残さない");
        }

        [UnityTest]
        public IEnumerator DefenseDrill_ContactFeedback_JustGuardStopsBrieflyAndRespectsPause()
        {
            yield return LoadDefenseDrill();
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            DamageReceiver receiver = knight.GetComponent<DamageReceiver>();
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            DamageData hit = DefenseDrillHit(caster, knight);
            float scale = Time.timeScale;
            try
            {
                Time.timeScale = .5f;
                receiver.SetGuarding(true);
                hit.feature |= AttackFeature.JustGuardImmune;
                Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(hit, front).guardResult);
                Assert.AreEqual(.5f, Time.timeScale);

                hit.feature &= ~AttackFeature.JustGuardImmune;
                Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, front).guardResult);
                Assert.AreEqual(0f, Time.timeScale);
                Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, front).guardResult);
                Assert.AreEqual(2, ContactFlashes().Count(p => p.main.useUnscaledTime), "成功の火花は停止中も進む");
                yield return new WaitForSecondsRealtime(.12f);
                yield return null;
                Assert.AreEqual(.5f, Time.timeScale);

                Time.timeScale = 0f;
                Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, front).guardResult);
                yield return new WaitForSecondsRealtime(.12f);
                Assert.AreEqual(0f, Time.timeScale, "既存のポーズを解除しない");

                Time.timeScale = .5f;
                Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, front).guardResult);
                Assert.AreEqual(0f, Time.timeScale);
                _mock.GetRootGameObjects().Single(o => o.name == "[Attack Presentation 3D]").SetActive(false);
                Assert.AreEqual(.5f, Time.timeScale, "シーンの演出終了時に停止が残らない");
            }
            finally { Time.timeScale = scale; }
        }

        [UnityTest]
        public IEnumerator DefenseDrill_ContactFeedback_DistinguishesGuardDamageAndJustGuard()
        {
            yield return LoadDefenseDrill();
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            DamageReceiver receiver = knight.GetComponent<DamageReceiver>();
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            DamageData hit = DefenseDrillHit(caster, knight);
            receiver.SetGuarding(true);
            AudioClip ready = ContactVoices().Single().clip;
            ParticleSystem glow = ContactFlashes().Single();
            DamageData invalid = hit;
            invalid.defenderRef = caster.Actor;
            receiver.ReceiveDamage3D(invalid, front);
            Assert.AreSame(ready, ContactVoices().Single().clip);

            hit.feature |= AttackFeature.JustGuardImmune;
            Assert.AreEqual(GuardResult.Guarded, receiver.ReceiveDamage3D(hit, front).guardResult);
            AudioClip block = ContactVoices().Single(voice => voice.clip != ready).clip;
            Assert.AreSame(glow, ContactFlashes().Single());
            hit.feature &= ~AttackFeature.JustGuardImmune;
            hit.isProjectile = true;
            AttackPresentationCue cue = new(null, block);
            Assert.AreEqual(GuardResult.JustGuard,
                receiver.ReceiveProjectileDamage3D(hit, front, _mock.GetPhysicsScene(), cue).guardResult);
            Assert.AreEqual(3, ContactVoices().Length, "攻撃側の音と重ねない");
            AudioClip deflect = ContactVoices().Single(voice => voice.clip != block && voice.clip != ready).clip;
            ParticleSystem flash = ContactFlashes().Single(p => p != glow);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsFalse(flash.main.loop);
            Assert.IsTrue(flash.isPlaying);

            receiver.SetGuarding(false);
            hit.isProjectile = false;
            Assert.Greater(receiver.ReceiveDamage3D(hit, front).totalDamage, 0);
            AudioSource[] voices = ContactVoices();
            Assert.AreEqual(4, voices.Length);
            Assert.IsTrue(voices.Any(voice => voice.clip != block && voice.clip != ready && voice.clip != deflect));
            Assert.AreEqual(2, ContactFlashes().Length);
            yield return new WaitForSeconds(.45f);
            Assert.IsFalse(flash.IsAlive());
        }

        [UnityTest]
        public IEnumerator DefenseDrill_ContactFeedback_FollowsTheShieldAndTwoHandedWeapon()
        {
            yield return LoadDefenseDrill();
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            DamageReceiver receiver = knight.GetComponent<DamageReceiver>();
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;

            void Block()
            {
                receiver.SetGuarding(true);
                DamageData hit = DefenseDrillHit(caster, knight);
                Assert.AreEqual(GuardResult.JustGuard, receiver.ReceiveDamage3D(hit, front).guardResult);
                receiver.SetGuarding(false);
            }

            Block();
            GameManager.Inventory.Add(4232, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipShield(4232));
            Block();
            Assert.IsTrue(loadout.TrySwitchGrip(knight.Actor));
            Block();
            Assert.AreEqual(4, ContactVoices().Select(source => source.clip).Distinct().Count());
            Assert.AreEqual(4, ContactFlashes().Select(flash => flash.main.startColor.color).Distinct().Count());
        }

        private AudioSource[] ContactVoices() => _mock.GetRootGameObjects()
            .Where(root => root.name == "[Attack Presentation 3D]")
            .SelectMany(root => root.GetComponentsInChildren<AudioSource>()).Where(voice => voice.clip != null).ToArray();

        private ParticleSystem[] ContactFlashes() => _mock.GetRootGameObjects()
            .Where(root => root.name == "[Attack Presentation 3D]")
            .SelectMany(root => root.GetComponentsInChildren<ParticleSystem>()).ToArray();

        [UnityTest]
        public IEnumerator DefenseDrill_SisterBarrierDuringCooperationUsesOnlyMpFromAnyDirection()
        {
            yield return LoadDefenseDrill();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var enemy = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            int hash = sister.Actor.Hash;
            Assert.IsTrue(knight.GetComponent<PlayerCombatLoadout3D>().TryEquipCooperation(4241));
            Assert.IsTrue(sister.GetComponent<CompanionController3D>().TryCooperate(knight));
            var execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(hash, out ActionExecution cast));
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);

            var receiver = sister.GetComponent<DamageReceiver>();
            var hit = DefenseDrillHit(enemy, sister);
            hit.guardDamage = 6f + GameManager.Data.GetCombatStats(hash).guardStats.guardStrength;
            var before = GameManager.Data.GetVitals(hash);
            int count = 0;
            foreach (Vector3 from in new[] { sister.Motor.Facing, -sister.Motor.Facing, sister.transform.right })
            {
                DamageResult result = receiver.ReceiveDamage3D(hit, sister.Body.bounds.center + from);
                Assert.AreEqual(GuardResult.Guarded, result.guardResult);
                Assert.AreEqual(HitReaction.None, result.hitReaction);
                Assert.AreEqual(6f, result.guardDamage);
                CharacterVitals after = GameManager.Data.GetVitals(hash);
                count++;
                Assert.AreEqual(before.currentMp - 6f * count, after.currentMp);
                Assert.AreEqual(before.currentStamina, after.currentStamina);
                Assert.AreEqual(before.currentHp, after.currentHp);
                Assert.IsTrue(execution.TryGetInstance(cast.instanceId, out _));
            }
        }

        [UnityTest]
        public IEnumerator DefenseDrill_EnemyArmorOverkillDoesNotCancelNextActionsArmor()
        {
            yield return LoadDefenseDrill();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            var receiver = caster.GetComponent<DamageReceiver>();
            int hash = caster.Actor.Hash;
            GameManager.Data.GetVitalLimits(hash).maxHp = 500;
            GameManager.Data.GetResources(hash).currentHp = 500;
            GameManager.Data.GetVitalLimits(hash).maxArmor = 8f;
            GameManager.Data.GetResources(hash).currentArmor = 8f;
            DamageData light = DefenseDrillHit(knight, caster);
            Vector3 front = caster.Body.bounds.center + caster.Motor.Facing;
            DamageResult first = receiver.ReceiveDamage3D(light, front);
            Assert.Greater(first.totalDamage, 0);
            Assert.AreEqual(0f, first.guardDamage);
            Assert.AreEqual(4f, first.armorDamage);
            Assert.AreEqual(4f, GameManager.Data.GetVitals(hash).currentArmor);
            Assert.AreEqual(HitReaction.None, first.hitReaction);

            DamageData heavy = light;
            heavy.armorBreakValue = 40f;
            DamageResult broken = receiver.ReceiveDamage3D(heavy, front);
            Assert.AreEqual(Mathf.FloorToInt(first.totalDamage * HpArmorLogic.k_ArmorBreakBonusMult), broken.totalDamage);
            Assert.AreEqual(HitReaction.None, broken.hitReaction);
            Assert.AreEqual(4f, broken.armorDamage);
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentArmor);

            receiver.SetActionEffects(new[]
            {
                new ActionEffect { type = ActionEffectType.Armor, value = 8f, duration = 0.5f },
            });
            DamageResult protectedHit = receiver.ReceiveDamage3D(light, front);
            Assert.AreEqual(HitReaction.None, protectedHit.hitReaction);
            Assert.AreEqual(4f, protectedHit.actionArmorDamage);
            Assert.AreEqual(4f, GameManager.Actions.Execution.EvaluateEffects(hash).actionArmorValue);
            DamageResult interrupted = receiver.ReceiveDamage3D(light, front);
            Assert.AreEqual(HitReaction.Flinch, interrupted.hitReaction);
            Assert.AreEqual(4f, interrupted.actionArmorDamage);
            Assert.AreEqual(0f, GameManager.Actions.Execution.EvaluateEffects(hash).actionArmorValue);
        }

        [UnityTest]
        public IEnumerator DefenseDrill_JustGuardRecoversAndReducesOnlyTheMeleeAttackersArmor()
        {
            yield return LoadDefenseDrill();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            int hash = knight.Actor.Hash;
            GameManager.Data.GetVitalLimits(hash).maxArmor = 40f;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            GameManager.Data.GetResources(hash).currentStamina = 20f;
            int hp = GameManager.Data.GetVitals(hash).currentHp;
            int source = caster.Actor.Hash;
            ActState sourceState = GameManager.Data.GetFlags(source).ActState;
            GameManager.Data.GetVitalLimits(source).maxArmor = 8f;
            GameManager.Data.GetResources(source).currentArmor = 8f;
            GameManager.Data.GetDefenseState(source).armorRecoveryDelay = 1f;
            int sourceHp = GameManager.Data.GetResources(source).currentHp;
            DamageData hit = DefenseDrillHit(caster, knight);
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            var receiver = knight.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            DamageResult melee = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.JustGuard, melee.guardResult);
            Assert.AreEqual(0f, melee.armorDamage);
            Assert.AreEqual(10f, GameManager.Data.GetVitals(hash).currentArmor);
            Assert.AreEqual(6f, GameManager.Data.GetResources(source).currentArmor);
            Assert.AreEqual(1f, GameManager.Data.GetDefenseState(source).armorRecoveryTimer);
            Assert.AreEqual(35f, GameManager.Data.GetVitals(hash).currentStamina);
            Assert.AreEqual(sourceState, GameManager.Data.GetFlags(caster.Actor.Hash).ActState);

            GameManager.Actions.Execution.Tick(0.25f);
            GameManager.Actions.Tick();
            Assert.Greater(GameManager.Data.GetDefenseState(hash).guardElapsedTime, GuardJudgmentLogic.k_JustGuardWindow);
            receiver.SetGuarding(false);
            receiver.SetGuarding(true);
            hit.isProjectile = true;
            DamageResult projectile = receiver.ReceiveProjectileDamage3D(hit, front, _mock.GetPhysicsScene());
            Assert.AreEqual(GuardResult.JustGuard, projectile.guardResult);
            Assert.AreEqual(0f, projectile.armorDamage);
            Assert.AreEqual(20f, GameManager.Data.GetVitals(hash).currentArmor);
            Assert.AreEqual(6f, GameManager.Data.GetResources(source).currentArmor);
            Assert.AreEqual(sourceHp, GameManager.Data.GetResources(source).currentHp);
            Assert.AreEqual(50f, GameManager.Data.GetVitals(hash).currentStamina);
            Assert.AreEqual(hp, GameManager.Data.GetVitals(hash).currentHp);
            Assert.AreEqual(sourceState, GameManager.Data.GetFlags(caster.Actor.Hash).ActState);
        }

        [UnityTest]
        public IEnumerator DefenseDrill_ExactStaminaHoldsButOneShortBreaksAndRecovers()
        {
            yield return LoadDefenseDrill();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            int hash = knight.Actor.Hash;
            var receiver = knight.GetComponent<DamageReceiver>();
            DamageData hit = DefenseDrillHit(caster, knight);
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            receiver.SetGuarding(true);
            GameManager.Actions.Execution.Tick(0.25f);
            GameManager.Actions.Tick();
            GameManager.Data.GetResources(hash).currentStamina = 10f;
            DamageResult held = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.Guarded, held.guardResult);
            Assert.AreEqual(HitReaction.None, held.hitReaction);
            Assert.AreEqual(10f, held.guardDamage);
            Assert.AreEqual(0f, GameManager.Data.GetVitals(hash).currentStamina);

            GameManager.Data.GetResources(hash).currentStamina = 9f;
            DamageResult broken = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.GuardBreak, broken.guardResult);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(HitReaction.GuardBreak, broken.hitReaction);
            Assert.AreEqual(9f, broken.guardDamage);
            Assert.AreEqual(ActState.GuardBroken, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsFalse(GameManager.Data.GetDefenseState(hash).isGuarding);
            GameManager.Actions.Execution.Tick(HitReactionLogic.k_GuardBreakStunDuration - 0.125f);
            Assert.AreEqual(ActState.GuardBroken, GameManager.Data.GetFlags(hash).ActState);
            GameManager.Actions.Execution.Tick(0.125f);
            Assert.AreEqual(ActState.Neutral, GameManager.Data.GetFlags(hash).ActState);
            Assert.IsTrue(GameManager.Actions.TrySetGuarding(hash, true, out _));
        }

        [UnityTest]
        public IEnumerator DefenseDrill_GuardAttackProtectsOnlyThroughActivePhaseAndShieldTechniqueCanFlinch()
        {
            yield return LoadDefenseDrill();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            var receiver = knight.GetComponent<DamageReceiver>();
            var loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            int hash = knight.Actor.Hash;
            Vector3 front = knight.Body.bounds.center + knight.Motor.Facing;
            DamageData hit = DefenseDrillHit(caster, knight);
            hit.armorBreakValue = 0f;
            GameActionRuntime actions = GameManager.Actions;
            Assert.IsTrue(actions.Execute3D(knight, loadout.ResolveGuardAttack(), out long id));
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            GameManager.Data.GetResources(hash).currentStamina = 1f;
            Assert.IsTrue(actions.Execution.TryGetInstance(id, out ActionExecution start));
            Assert.AreEqual(AnimationPhase.Anticipation, start.phase);
            DamageResult held = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.Guarded, held.guardResult);
            Assert.AreEqual(1f, held.guardDamage);
            Assert.AreEqual(HitReaction.None, held.hitReaction);

            actions.Execution.Tick(0.15f);
            Assert.IsTrue(actions.Execution.TryGetInstance(id, out ActionExecution active));
            Assert.AreEqual(AnimationPhase.Active, active.phase);
            DamageData unblockable = hit;
            unblockable.feature |= AttackFeature.Unguardable;
            DamageResult armored = receiver.ReceiveDamage3D(unblockable, front);
            Assert.AreEqual(GuardResult.NoGuard, armored.guardResult);
            Assert.Greater(armored.totalDamage, 0);
            Assert.AreEqual(HitReaction.None, armored.hitReaction);

            actions.Execution.Tick(0.2f);
            Assert.IsTrue(actions.Execution.TryGetInstance(id, out ActionExecution recovery));
            Assert.AreEqual(AnimationPhase.Recovery, recovery.phase);
            DamageResult interrupted = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.NoGuard, interrupted.guardResult);
            Assert.AreEqual(HitReaction.Flinch, interrupted.hitReaction);
            Assert.IsFalse(actions.Execution.TryGetInstance(id, out _));

            actions.Execution.Tick(HitReactionLogic.k_FlinchDuration + 0.01f);
            GameManager.Data.GetResources(hash).currentStamina = 30f;
            GameManager.Data.GetResources(hash).currentArmor = 0f;
            Assert.IsTrue(actions.Execute3D(knight, loadout.ResolveTechnique(knight.Actor), out long bash));
            DamageResult exposed = receiver.ReceiveDamage3D(hit, front);
            Assert.AreEqual(GuardResult.NoGuard, exposed.guardResult);
            Assert.AreEqual(HitReaction.Flinch, exposed.hitReaction);
            Assert.IsFalse(actions.Execution.TryGetInstance(bash, out _));
        }
    }
}
#endif
