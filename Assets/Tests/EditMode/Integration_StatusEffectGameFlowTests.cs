using NUnit.Framework;
using R3;
using Game.Core;
using UnityEngine;

namespace Game.Tests.EditMode
{
    [TestFixture]
    public class Integration_StatusEffectGameFlowTests
    {
        private SoACharaDataDic _data;
        private GameEvents _events;
        private StatusEffectManager _statusManager;

        private const int k_TargetHash = 1;

        [SetUp]
        public void SetUp()
        {
            _data = new SoACharaDataDic(4);
            _events = new GameEvents();
            _statusManager = new StatusEffectManager();

            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 100,
                maxHp = 100,

                level = 5
            };
            CombatStats combat = new CombatStats
            {
                attack = new ElementalStatus { slash = 30, fire = 12 },
                defense = new ElementalStatus { slash = 15, fire = 8, dark = -2 },
                guardStats = new GuardStats { statusCut = 0f }
            };
            CharacterFlags flags = CharacterFlags.Pack(
                CharacterBelong.Ally, CharacterFeature.Player, AbilityFlag.None);

            _data.Add(k_TargetHash, vitals, combat, flags, default);
        }

        [TearDown]
        public void TearDown()
        {
            _events.Dispose();
            _data.Dispose();
        }

        [Test]
        public void Expiry_AllAffectedSummariesAndFactionsAreCurrentBeforeFirstNotification()
        {
            ActorRegistry actors = new ActorRegistry();
            using GameEvents events = new GameEvents(actors);
            using StatusEffectSystem system = new StatusEffectSystem(_data, events, actors);
            actors.Register(k_TargetHash);
            system.Register(k_TargetHash);
            system.Apply(k_TargetHash, new StatusEffectInfo { effect = StatusEffectId.SpeedUp, duration = 2f });
            for (int hash = 2; hash <= 3; hash++)
            {
                _data.Add(hash, _data.GetVitals(k_TargetHash), default,
                    CharacterFlags.Pack(CharacterBelong.Enemy, CharacterFeature.Minion, AbilityFlag.None), default);
                actors.Register(hash);
                system.Register(hash);
                Assert.IsTrue(system.Apply(hash, new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 6f }));
            }

            int notifications = 0;
            bool consistent = true;
            using System.IDisposable subscription = events.OnCombatFactionChanged.Subscribe(actor =>
            {
                notifications++;
                for (int hash = 2; hash <= 3; hash++)
                {
                    consistent &= !_data.GetFlags(hash).IsConfusedEnemy
                        && !_data.GetStatusEffects(hash).IsActive(StatusEffectId.Confusion)
                        && system.Store.GetRemainingTime(hash, StatusEffectId.Confusion) == 0f;
                }
            });

            for (int step = 1; step <= 300; step++)
            {
                system.Tick(0.02f);
                Assert.AreEqual(step < 100, _data.GetStatusEffects(k_TargetHash).IsActive(StatusEffectId.SpeedUp));
                Assert.AreEqual(step < 300, _data.GetFlags(2).IsConfusedEnemy);
                Assert.AreEqual(step < 300, system.Store.GetRemainingTime(3, StatusEffectId.Confusion) > 0f);
            }
            Assert.AreEqual(2, notifications);
            Assert.IsTrue(consistent);
        }

        [Test]
        public void Expiry_WhenPreviousCallbackReusesOtherTarget_DoesNotNotifyItsReplacement()
        {
            ActorRegistry actors = new ActorRegistry();
            using GameEvents events = new GameEvents(actors);
            using StatusEffectSystem system = new StatusEffectSystem(_data, events, actors);
            _data.Add(2, _data.GetVitals(k_TargetHash), default, _data.GetFlags(k_TargetHash), default);
            for (int hash = 1; hash <= 2; hash++)
            {
                actors.Register(hash);
                system.Register(hash);
                system.Apply(hash, new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 1f });
            }
            int expired = 0;
            int replaced = 0;
            using System.IDisposable subscription = events.OnStatusEffectChanged.Subscribe(change =>
            {
                if (change.kind != StatusEffectChangeKind.Expired || ++expired != 1) { return; }
                replaced = 3 - change.targetHash;
                system.Unregister(replaced);
                actors.Unregister(replaced);
                actors.Register(replaced);
                system.Register(replaced);
                system.Apply(replaced, new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 2f });
            });
            system.Tick(1f);
            Assert.AreEqual(1, expired);
            Assert.AreEqual(2f, system.Store.GetRemainingTime(replaced, StatusEffectId.Freeze));
        }

        [Test]
        public void ClearAll_StopsPublishingOldChangesIfFirstNotificationReplacesTheActor()
        {
            ActorRegistry actors = new ActorRegistry();
            actors.Register(k_TargetHash);
            using GameEvents events = new GameEvents(actors);
            using StatusEffectSystem system = new StatusEffectSystem(_data, events, actors);
            system.Register(k_TargetHash);
            system.Apply(k_TargetHash, new StatusEffectInfo { effect = StatusEffectId.Poison, duration = 1f });
            system.Apply(k_TargetHash, new StatusEffectInfo { effect = StatusEffectId.Burn, duration = 1f });
            int cleared = 0;
            using System.IDisposable subscription = events.OnStatusEffectChanged.Subscribe(change =>
            {
                if (change.kind != StatusEffectChangeKind.Cleared || ++cleared != 1) { return; }
                system.Unregister(k_TargetHash);
                actors.Unregister(k_TargetHash);
                actors.Register(k_TargetHash);
                system.Register(k_TargetHash);
                system.Apply(k_TargetHash, new StatusEffectInfo { effect = StatusEffectId.Burn, duration = 3f });
            });
            system.ClearAll(k_TargetHash);
            Assert.AreEqual(1, cleared);
            Assert.AreEqual(3f, system.Store.GetRemainingTime(k_TargetHash, StatusEffectId.Burn));
        }

        [Test]
        public void Tick_DamageNotificationCannotReplaceRemainingPeriodicDamage()
        {
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            StatusEffectInfo poison = new StatusEffectInfo
                { effect = StatusEffectId.Poison, tickInterval = 1f, duration = 2f, tickDamage = 5f };
            system.Apply(k_TargetHash, poison, 11);
            system.Apply(k_TargetHash, poison, 12);
            int damages = 0;
            using System.IDisposable subscription = _events.OnDamageDealt.Subscribe(hit =>
            {
                if (++damages == 1) { system.Tick(0.25f); }
            });
            system.Tick(1f);
            Assert.AreEqual(2, damages);
            Assert.AreEqual(90, _data.GetVitals(k_TargetHash).currentHp);
            Assert.AreEqual(1f, system.Store.GetRemainingTime(k_TargetHash, StatusEffectId.Poison));
        }

        [Test]
        public void StatusEffectSystem_ApplyAndExpire_UpdatesSharedStateBeforeNotifications()
        {
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            int changes = 0;
            using System.IDisposable subscription = _events.OnStatusEffectChanged.Subscribe(change =>
            {
                changes++;
                bool active = _data.GetStatusEffects(k_TargetHash).IsActive(change.effectId);
                Assert.AreEqual(change.kind == StatusEffectChangeKind.Applied, active);
            });

            system.Apply(k_TargetHash, new StatusEffectInfo
            {
                effect = StatusEffectId.SpeedUp, duration = 1f, modifier = 0.5f
            });

            Assert.AreEqual(1.5f, _data.GetStatusEffects(k_TargetHash).MoveSpeedMultiplier, 0.001f);
            system.Tick(2f);
            Assert.AreEqual(1f, _data.GetStatusEffects(k_TargetHash).MoveSpeedMultiplier, 0.001f);
            Assert.AreEqual(2, changes);
        }

        [TestCase(StatusEffectId.AttackUp, StatusEffectChangeKind.Removed)]
        [TestCase(StatusEffectId.DefenseUp, StatusEffectChangeKind.Expired)]
        public void CombatSummary_StatusEffectNotifications_MatchUnmodifiedCombatStats(StatusEffectId effectId,
            StatusEffectChangeKind endKind)
        {
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            int changes = 0;
            using System.IDisposable subscription = _events.OnStatusEffectChanged.Subscribe(change =>
            {
                bool applied = changes++ == 0;
                Assert.AreEqual(k_TargetHash, change.targetHash);
                Assert.AreEqual(effectId, change.effectId);
                Assert.AreEqual(applied ? StatusEffectChangeKind.Applied : endKind, change.kind);

                CharacterStatusEffects effects = _data.GetStatusEffects(k_TargetHash);
                Assert.AreEqual(applied && effectId == StatusEffectId.AttackUp ? 1.5f : 1f, effects.AttackMultiplier);
                Assert.AreEqual(applied && effectId == StatusEffectId.DefenseUp ? 1.5f : 1f, effects.DefenseMultiplier);

                CombatStats stats = _data.GetCombatStats(k_TargetHash);
                ActorCombatSummary summary = _data.GetActorCombatSummary(k_TargetHash);
                Assert.AreEqual(42, summary.AttackPower);
                Assert.AreEqual(21, summary.DefensePower);
                Assert.AreEqual(stats.attack.Total, summary.AttackPower);
                Assert.AreEqual(stats.defense.Total, summary.DefensePower);
                Assert.AreEqual(Element.Strike | Element.Pierce | Element.Thunder | Element.Light | Element.Dark,
                    summary.WeakPoints);
            });

            Assert.IsTrue(system.Apply(k_TargetHash, new StatusEffectInfo
            {
                effect = effectId, duration = 1f, modifier = 0.5f,
            }));
            if (endKind == StatusEffectChangeKind.Removed)
            {
                Assert.IsTrue(system.Remove(k_TargetHash, effectId));
            }
            else
            {
                system.Tick(2f);
            }
            Assert.AreEqual(2, changes);
        }

        [Test]
        public void StatusEffectSystem_LethalTick_ClampsHpAndEmitsDeathOnce()
        {
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            int deaths = 0;
            using System.IDisposable subscription = _events.OnCharacterDeath.Subscribe(_ => deaths++);
            system.Apply(k_TargetHash, new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 10f, tickDamage = 200f, tickInterval = 1f
            });

            system.Tick(1f);
            system.Tick(1f);

            Assert.AreEqual(0, _data.GetVitals(k_TargetHash).currentHp);
            Assert.AreEqual(ActState.Dead, _data.GetFlags(k_TargetHash).ActState);
            Assert.AreEqual(0, _data.GetStatusEffects(k_TargetHash).ActiveCount);
            Assert.AreEqual(1, deaths);
        }

        [TestCase(25f, 100, 75, 75)]
        [TestCase(200f, 100, 0, 0)]
        [TestCase(25f, 0, 75, 0)]
        public void StatusEffectSystem_DamageTick_PublishesSynchronizedHpRatio(float damage, int maxHp,
            int expectedHp, int expectedRatio)
        {
            _data.GetVitalLimits(k_TargetHash).maxHp = maxHp;
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            int notifications = 0;
            using System.IDisposable subscription = _events.OnDamageDealt.Subscribe(change =>
            {
                notifications++;
                Assert.AreEqual(100 - expectedHp, change.result.hpLost);
                Assert.AreEqual(maxHp, change.result.defenderMaxHp);
                Assert.AreEqual(expectedHp, _data.GetVitals(k_TargetHash).currentHp);
                Assert.AreEqual(expectedRatio, _data.GetVitals(k_TargetHash).hpRatio);
            });
            system.Apply(k_TargetHash, new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 10f, tickDamage = damage, tickInterval = 1f
            });

            system.Tick(1f);

            Assert.AreEqual(1, notifications);
            Assert.AreEqual(expectedRatio, _data.GetVitals(k_TargetHash).hpRatio);
        }

        [Test]
        public void StatusEffectSystem_RemoveAndReuseHash_DoesNotRetainPreviousEffects()
        {
            using StatusEffectSystem system = new StatusEffectSystem(_data, _events);
            system.Register(k_TargetHash);
            system.Apply(k_TargetHash, new StatusEffectInfo
            {
                effect = StatusEffectId.AttackUp, duration = 10f, modifier = 0.5f
            });
            system.Unregister(k_TargetHash);
            _data.Remove(k_TargetHash);
            _data.Add(k_TargetHash, new CharacterVitals { currentHp = 100 }, default, default, default);
            system.Register(k_TargetHash);

            Assert.AreEqual(0, _data.GetStatusEffects(k_TargetHash).ActiveCount);
            Assert.AreEqual(1f, _data.GetStatusEffects(k_TargetHash).AttackMultiplier);
        }

        [Test]
        public void StatusEffectGameFlow_AccumulateThenApply_ReducesHpViaTick()
        {
            // Arrange
            StatusEffectInfo poisonInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison,
                accumulateValue = 60f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };

            bool eventFired = false;
            _events.OnStatusEffectApplied.Subscribe(e => eventFired = true);

            // Act: 1ヒット目 → 60蓄積（閾値100未満）
            bool triggered1 = _statusManager.Accumulate(poisonInfo, 0f);
            Assert.IsFalse(triggered1);
            Assert.IsFalse(_statusManager.IsActive(StatusEffectId.Poison));

            // 2ヒット目 → 120蓄積 > 100 → 発症
            bool triggered2 = _statusManager.Accumulate(poisonInfo, 0f);
            Assert.IsTrue(triggered2);
            Assert.IsTrue(_statusManager.IsActive(StatusEffectId.Poison));

            // イベント発火
            _events.FireStatusEffectApplied(k_TargetHash, StatusEffectId.Poison);
            Assert.IsTrue(eventFired);

            // Tick 2秒 → tickDamage=5 → HP=95
            int tickDmg = _statusManager.Tick(2f);
            ref CharacterResources vitals = ref _data.GetResources(k_TargetHash);
            vitals.currentHp -= tickDmg;

            Assert.AreEqual(5, tickDmg);
            Assert.AreEqual(95, vitals.currentHp);
        }

        [Test]
        public void StatusEffectGameFlow_DecayRemovesEffect_RestoresNormalState()
        {
            // Arrange: 毒発症（duration=10秒）
            StatusEffectInfo poisonInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison,
                accumulateValue = 100f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };
            _statusManager.Accumulate(poisonInfo, 0f);
            Assert.IsTrue(_statusManager.IsActive(StatusEffectId.Poison));
            Assert.AreEqual(1, _statusManager.ActiveCount);

            // Act: 10秒経過 → 効果終了
            _statusManager.Tick(10f);

            // Assert: 効果消滅
            Assert.AreEqual(0, _statusManager.ActiveCount);

            // さらにTick → ダメージなし
            int tickDmg = _statusManager.Tick(2f);
            Assert.AreEqual(0, tickDmg);
        }

        [Test]
        public void StatusEffectGameFlow_ResistanceReducesAccumulation_DelaysTrigger()
        {
            // Arrange: 蓄積60/hit, 耐性0.5 → 実効30/hit, 閾値100到達に4ヒット必要
            StatusEffectInfo poisonInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison,
                accumulateValue = 60f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };
            float statusCut = 0.5f; // 60 * (1-0.5) = 30/hit

            // Act: 3ヒット → 90蓄積（未発症）
            _statusManager.Accumulate(poisonInfo, statusCut);
            _statusManager.Accumulate(poisonInfo, statusCut);
            bool triggered3 = _statusManager.Accumulate(poisonInfo, statusCut);
            Assert.IsFalse(triggered3);
            Assert.IsFalse(_statusManager.IsActive(StatusEffectId.Poison));

            // 4ヒット目 → 120蓄積 > 100 → 発症
            bool triggered4 = _statusManager.Accumulate(poisonInfo, statusCut);
            Assert.IsTrue(triggered4);
            Assert.IsTrue(_statusManager.IsActive(StatusEffectId.Poison));
        }

        [Test]
        public void StatusEffectGameFlow_ThreeSimultaneousEffects_AllTick()
        {
            // Arrange: 3種同時発症
            StatusEffectInfo poisonInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison,
                accumulateValue = 100f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };
            StatusEffectInfo burnInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Burn,
                accumulateValue = 100f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };
            StatusEffectInfo bleedInfo = new StatusEffectInfo
            {
                effect = StatusEffectId.Bleed,
                accumulateValue = 100f,
                duration = 10f,
                tickDamage = 5f,
                tickInterval = 2f,
                modifier = 0f,
                maxStack = 0
            };

            Assert.IsTrue(_statusManager.Accumulate(poisonInfo, 0f));
            Assert.IsTrue(_statusManager.Accumulate(burnInfo, 0f));
            Assert.IsTrue(_statusManager.Accumulate(bleedInfo, 0f));
            Assert.AreEqual(3, _statusManager.ActiveCount);

            // Act: 2秒Tick → 3種 × 5 = 15
            int totalTickDmg = _statusManager.Tick(2f);
            ref CharacterResources vitals = ref _data.GetResources(k_TargetHash);
            vitals.currentHp -= totalTickDmg;

            // Assert
            Assert.AreEqual(15, totalTickDmg);
            Assert.AreEqual(85, vitals.currentHp);
        }
    }
}
