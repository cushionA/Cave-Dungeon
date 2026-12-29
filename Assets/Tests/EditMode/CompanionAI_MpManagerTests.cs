using NUnit.Framework;
using Game.Core;
using System.Collections.Generic;

namespace Game.Tests.EditMode
{
    public class CompanionAI_MpManagerTests
    {
        private sealed class World : IExecutionWorld
        {
            public readonly Dictionary<int, ActionActorState> actors = new Dictionary<int, ActionActorState>();
            public bool TryGetActor(int hash, out ActionActorState actor) => actors.TryGetValue(hash, out actor);
            public void CommitActor(int hash, in ActionActorState actor) => actors[hash] = actor;
        }

        private const int k_Owner = 1;
        private World _world;

        [SetUp]
        public void SetUp()
        {
            _world = new World();
            _world.actors.Add(k_Owner, new ActionActorState { resources = new CharacterResources { currentMp = 100 }, maxMp = 100 });
        }

        private CompanionMpSettings DefaultSettings()
        {
            return new CompanionMpSettings
            {
                baseRecoveryRate = 5f,
                mpRecoverActionRate = 10f,
                vanishRecoveryMultiplier = 1.3f,
                maxReserveMp = 100
            };
        }

        [Test]
        public void MpManager_ReserveFollowsSlotThroughFullEmptyAndLegacyLoads()
        {
            using var core = new GameManagerCore();
            using var mp = new CompanionMpManager(_world, k_Owner, 100, DefaultSettings(), core.CompanionReserve);
            Assert.IsNotNull(core.Saves.Save(0));
            mp.ConsumeMp(100f);
            mp.Tick(30f);
            Assert.Zero(mp.ReserveMp);
            Assert.IsNotNull(core.Saves.Save(1));
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(100f, mp.ReserveMp);
            Assert.IsTrue(core.Saves.Load(1));
            Assert.Zero(mp.ReserveMp);

            SaveSlotData legacy = core.Saves.Save(2);
            Assert.IsTrue(legacy.entries.Remove(core.CompanionReserve.SaveId));
            Assert.IsTrue(core.Saves.Load(2));
            Assert.AreEqual(100f, mp.ReserveMp);
            Assert.IsTrue(core.Saves.Load(1));
            Assert.Zero(mp.ReserveMp);
        }

        [Test]
        public void MpManager_Initialize_FullMp()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());

            Assert.AreEqual(100f, mgr.CurrentMp, 0.01f);
            Assert.AreEqual(100f, mgr.MaxMp, 0.01f);
            Assert.AreEqual(50, mgr.ReserveMp);
            Assert.IsFalse(mgr.IsVanished);
            Assert.IsFalse(mgr.IsRecovering);
        }

        [Test]
        public void MpManager_ConsumeMp_ReducesCurrent()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());

            float consumed = mgr.ConsumeMp(30f);

            Assert.AreEqual(30f, consumed, 0.01f);
            Assert.AreEqual(70f, mgr.CurrentMp, 0.01f);
        }

        [TestCase(19.5f, 100, 0.25f, 19.25f, 19)]
        [TestCase(40f, 100, 100f, 0f, 0)]
        [TestCase(0f, 0, 1f, 0f, 0)]
        public void MpManager_ConsumeMp_UpdatesSharedRatio(float currentMp, int maxMp,
            float cost, float expectedMp, int expectedRatio)
        {
            ActionActorState actor = _world.actors[k_Owner];
            actor.resources.currentMp = currentMp;
            actor.maxMp = maxMp;
            _world.actors[k_Owner] = actor;
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());

            mgr.ConsumeMp(cost);

            Assert.AreEqual(expectedMp, _world.actors[k_Owner].resources.currentMp);
            Assert.AreEqual(expectedRatio, _world.actors[k_Owner].MpRatio);
        }

        [Test]
        public void MpManager_VanishAndReturn_PublishSynchronizedSharedRatios()
        {
            ActionActorState actor = _world.actors[k_Owner];
            actor.resources.currentMp = 0f;
            _world.actors[k_Owner] = actor;
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 100, DefaultSettings());
            int vanished = 0;
            int returned = 0;
            mgr.OnVanish += () =>
            {
                vanished++;
                Assert.AreEqual(0, _world.actors[k_Owner].MpRatio);
            };
            mgr.OnReturn += () =>
            {
                returned++;
                Assert.AreEqual(100, _world.actors[k_Owner].MpRatio);
            };

            mgr.Tick(8f);

            Assert.AreEqual(1, vanished);
            Assert.AreEqual(0, returned);
            Assert.AreEqual(52f, mgr.CurrentMp);
            Assert.AreEqual(52, _world.actors[k_Owner].MpRatio);
            Assert.AreEqual(100f, mgr.CurrentMp + mgr.ReserveMp);

            mgr.Tick(8f);
            mgr.Tick(1f);
            Assert.AreEqual(1, returned);
            Assert.AreEqual(100f, mgr.CurrentMp);
            Assert.AreEqual(0f, mgr.ReserveMp);
        }

        [Test]
        public void MpManager_ConsumeMp_WhenInsufficient_ConsumesRemaining()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ConsumeMp(80f);

            float consumed = mgr.ConsumeMp(30f);

            Assert.AreEqual(20f, consumed, 0.01f);
            Assert.AreEqual(0f, mgr.CurrentMp, 0.01f);
        }

        [Test]
        public void MpManager_SharedVanishState_IsCommittedBeforeVanishAndReturnNotifications()
        {
            ActionActorState actor = _world.actors[k_Owner];
            actor.resources.currentMp = 0f;
            _world.actors[k_Owner] = actor;
            using CompanionMpManager manager = new CompanionMpManager(_world, k_Owner, 100, DefaultSettings());
            int vanished = 0;
            int returned = 0;
            manager.OnVanish += () =>
            {
                Assert.IsTrue(_world.actors[k_Owner].flags.IsVanished);
                vanished++;
            };
            manager.OnReturn += () =>
            {
                Assert.IsFalse(_world.actors[k_Owner].flags.IsVanished);
                returned++;
            };

            manager.Tick(0f);
            Assert.IsTrue(manager.IsVanished);
            manager.Tick(16f);

            Assert.IsFalse(manager.IsVanished);
            Assert.AreEqual(1, vanished);
            Assert.AreEqual(1, returned);
        }

        [Test]
        public void MpManager_ExternalSharedVanishState_IsTheOnlyPresenceAuthority()
        {
            using CompanionMpManager manager = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            ActionActorState actor = _world.actors[k_Owner];
            actor.flags.IsVanished = true;
            _world.actors[k_Owner] = actor;
            Assert.IsTrue(manager.IsVanished);
            Assert.AreEqual(0f, manager.ConsumeMp(10f));

            actor.flags.IsVanished = false;
            _world.actors[k_Owner] = actor;
            Assert.IsFalse(manager.IsVanished);
            Assert.AreEqual(10f, manager.ConsumeMp(10f));
        }

        [Test]
        public void MpManager_ConsumeMp_ZeroOrNegative_ReturnsZero()
        {
            ActionActorState actor = _world.actors[k_Owner];
            _world.actors[k_Owner] = actor;
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());

            Assert.AreEqual(0f, mgr.ConsumeMp(0f));
            Assert.AreEqual(0f, mgr.ConsumeMp(-5f));
            Assert.AreEqual(100f, mgr.CurrentMp, 0.01f);
            Assert.AreEqual(100, _world.actors[k_Owner].MpRatio);
        }

        [Test]
        public void MpManager_ApplyBarrierDamage_TriggersVanish_WhenMpZero()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            bool vanished = false;
            mgr.OnVanish += () => vanished = true;

            mgr.ApplyBarrierDamage(100f);

            Assert.IsTrue(vanished);
            Assert.IsTrue(mgr.IsVanished);
            Assert.AreEqual(0f, mgr.CurrentMp, 0.01f);
        }

        [Test]
        public void MpManager_ApplyBarrierDamage_NoVanish_WhenMpRemains()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            bool vanished = false;
            mgr.OnVanish += () => vanished = true;

            mgr.ApplyBarrierDamage(50f);

            Assert.IsFalse(vanished);
            Assert.IsFalse(mgr.IsVanished);
            Assert.AreEqual(50f, mgr.CurrentMp, 0.01f);
        }

        [Test]
        public void MpManager_Tick_RecoversMp_FromReserve()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ConsumeMp(50f); // currentMP = 50

            mgr.Tick(1f); // baseRecoveryRate=5 → +5

            Assert.AreEqual(55f, mgr.CurrentMp, 0.5f);
            Assert.IsTrue(mgr.ReserveMp < 50); // reserve consumed
        }

        [Test]
        public void MpManager_Tick_NoRecovery_WhenReserveEmpty()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 0, DefaultSettings());
            mgr.ConsumeMp(50f);

            mgr.Tick(1f);

            Assert.AreEqual(50f, mgr.CurrentMp, 0.01f);
        }

        [Test]
        public void MpManager_MpRecoveryAction_IncreasesRate()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 100, DefaultSettings());
            mgr.ConsumeMp(80f); // currentMP = 20

            mgr.StartMpRecovery();
            Assert.IsTrue(mgr.IsRecovering);

            mgr.Tick(1f); // (5 + 10) * 1 = 15

            Assert.AreEqual(35f, mgr.CurrentMp, 0.5f);
        }

        [TestCase(2, 50f, 52f)]
        [TestCase(20, 98f, 100f)]
        public void SisterRecovery_FillingEitherLimitEndsFocus(int reserve, float start, float expected)
        {
            var mp = new CompanionMpManager(_world, k_Owner, reserve, DefaultSettings());
            mp.ConsumeMp(100f - start);
            mp.StartMpRecovery();
            Assert.IsTrue(mp.IsRecovering);
            mp.Tick(1f);
            Assert.AreEqual(expected, mp.CurrentMp);
            Assert.AreEqual(reserve - 2f, mp.ReserveMp);
            Assert.IsFalse(mp.IsRecovering);
            mp.StartMpRecovery();
            Assert.IsFalse(mp.IsRecovering);
        }

        [Test]
        public void SisterRecovery_OnlyAcceleratesBeforeTimeoutAndUntilHit()
        {
            using var mp = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mp.ConsumeMp(40f);
            mp.StartMpRecovery(.25f);
            mp.Tick(1f);
            Assert.IsFalse(mp.IsRecovering);
            Assert.AreEqual(67.5f, mp.CurrentMp, .001f);
            Assert.AreEqual(42.5f, mp.ReserveMp, .001f);
            mp.StartMpRecovery();
            mp.ApplyBarrierDamage(2f);
            Assert.IsFalse(mp.IsRecovering);
            mp.Tick(1f);
            Assert.AreEqual(70.5f, mp.CurrentMp, .001f);
        }

        [Test]
        public void MpManager_StopMpRecovery_StopsAcceleration()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 100, DefaultSettings());
            mgr.ConsumeMp(80f);
            mgr.StartMpRecovery();
            mgr.StopMpRecovery();

            Assert.IsFalse(mgr.IsRecovering);

            mgr.Tick(1f); // baseRecoveryRate=5 only

            Assert.AreEqual(25f, mgr.CurrentMp, 0.5f);
        }

        [Test]
        public void MpManager_VanishState_SkipsConsume()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ApplyBarrierDamage(100f);
            Assert.IsTrue(mgr.IsVanished);

            float consumed = mgr.ConsumeMp(10f);

            Assert.AreEqual(0f, consumed);
        }

        [Test]
        public void MpManager_VanishState_RecoveriesWithMultiplier()
        {
            CompanionMpSettings settings = DefaultSettings();
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 100, settings);
            mgr.ApplyBarrierDamage(100f);

            mgr.Tick(1f); // 5 * 1.3 = 6.5

            Assert.AreEqual(6.5f, mgr.CurrentMp, 0.5f);
        }

        [TestCase(100, 100f)]
        [TestCase(30, 30f)]
        [TestCase(3, 10f)]
        [TestCase(0, 10f)]
        public void MpManager_Return_WaitsForFullRecoveryTimeRegardlessOfReserve(int reserve, float expectedMp)
        {
            CompanionMpSettings settings = DefaultSettings();
            settings.vanishRecoveryMultiplier = 1.2f;
            using CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, reserve, settings);
            mgr.ApplyBarrierDamage(100f);

            int returns = 0;
            mgr.OnReturn += () => returns++;
            mgr.Tick(16.66f);
            Assert.IsTrue(mgr.IsVanished);
            Assert.AreEqual(0, returns);

            mgr.Tick(0.01f);
            Assert.IsFalse(mgr.IsVanished);
            Assert.AreEqual(expectedMp, mgr.CurrentMp, 0.001f);
            Assert.AreEqual(0f, mgr.ReserveMp, 0.001f);
            Assert.AreEqual(1, returns);
        }

        [Test]
        public void MpManager_RestoreReserveMp_ClampsToMax()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 80, DefaultSettings());

            mgr.RestoreReserveMp(50);

            Assert.AreEqual(100, mgr.ReserveMp);
        }

        [Test]
        public void MpManager_RestoreReserveMp_NegativeAmount_NoEffect()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());

            mgr.RestoreReserveMp(-10);

            Assert.AreEqual(50, mgr.ReserveMp);
        }

        [Test]
        public void MpManager_VanishState_StopsMpRecoveryAction()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ConsumeMp(1f);
            mgr.StartMpRecovery();
            Assert.IsTrue(mgr.IsRecovering);

            mgr.ApplyBarrierDamage(100f);

            Assert.IsFalse(mgr.IsRecovering);
        }

        [Test]
        public void MpManager_StartMpRecovery_WhenVanished_DoesNotStart()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ApplyBarrierDamage(100f);

            mgr.StartMpRecovery();

            Assert.IsFalse(mgr.IsRecovering);
        }

        [Test]
        public void MpManager_FixedStepReturns_TransferExactlyThreeAndAHalfBars()
        {
            _world.actors[k_Owner] = new ActionActorState { resources = new CharacterResources { currentMp = 50f }, maxMp = 50 };
            CompanionMpSettings settings = new CompanionMpSettings
            {
                baseRecoveryRate = 2f, vanishRecoveryMultiplier = 1.2f, maxReserveMp = 175,
            };
            using CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 175, settings);
            foreach (int reserve in new[] { 125, 75, 25, 0 })
            {
                mgr.ApplyBarrierDamage(50f);
                for (int tick = 0; tick < 1042; tick++) { mgr.Tick(0.02f); }
                Assert.IsFalse(mgr.IsVanished);
                Assert.AreEqual(reserve, mgr.ReserveMp);
                Assert.AreEqual(reserve == 0 ? 25f : 50f, mgr.CurrentMp);
            }

            mgr.ApplyBarrierDamage(25f);
            Assert.IsTrue(mgr.IsVanished);
        }

        [Test]
        public void MpManager_Tick_ReserveToCurrentTransfer_PreservesTotalMp()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 50, DefaultSettings());
            mgr.ConsumeMp(50f); // currentMP=50, reserveMP=50, total=100

            float initialTotal = mgr.CurrentMp + mgr.ReserveMp;
            Assert.AreEqual(100f, initialTotal, 0.01f);

            for (int i = 0; i < 500; i++)
            {
                mgr.Tick(0.01f);
            }

            float finalTotal = mgr.CurrentMp + mgr.ReserveMp;
            Assert.That(finalTotal, Is.EqualTo(initialTotal).Within(0.001f),
                "細かいTickで reserve→current 転送時に MP 総和が消失してはならない");
        }

        [Test]
        public void MpManager_VanishedWithEmptyReserve_RecoversTenPercentAndReturns()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 0, DefaultSettings());
            int returned = 0;
            mgr.OnReturn += () => returned++;
            mgr.ApplyBarrierDamage(100f);

            mgr.Tick(1f); // 5 * 1.3 = 6.5

            Assert.IsTrue(mgr.IsVanished);
            Assert.AreEqual(6.5f, mgr.CurrentMp, 0.001f);

            mgr.Tick(1f);

            Assert.IsTrue(mgr.IsVanished);
            Assert.AreEqual(10f, mgr.CurrentMp, 0.001f);
            mgr.Tick(14f);
            Assert.AreEqual(1, returned);
            Assert.IsFalse(mgr.IsVanished);
            Assert.AreEqual(10f, mgr.CurrentMp, 0.001f, "枯渇時の復帰MPで止め、復帰閾値までは無償で回復しない");
            Assert.AreEqual(0f, mgr.ReserveMp);
        }

        [Test]
        public void MpManager_ReserveRunsOutAboveTenPercent_ReturnsWithoutFreeRecovery()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 20, DefaultSettings());
            bool returned = false;
            mgr.OnReturn += () => returned = true;
            mgr.ApplyBarrierDamage(100f);

            mgr.Tick(4f);
            Assert.IsTrue(mgr.IsVanished);
            mgr.Tick(12f);

            Assert.IsTrue(returned);
            Assert.AreEqual(20f, mgr.CurrentMp, 0.001f);
            Assert.AreEqual(0f, mgr.ReserveMp);
        }

        [Test]
        public void MpManager_EmptyReserve_RepeatsVanishAndReturnWithoutCreatingReserve()
        {
            CompanionMpManager mgr = new CompanionMpManager(_world, k_Owner, 0, DefaultSettings());
            int vanished = 0;
            int returned = 0;
            mgr.OnVanish += () => vanished++;
            mgr.OnReturn += () => returned++;

            for (int round = 0; round < 3; round++)
            {
                mgr.ApplyBarrierDamage(1000f);
                Assert.AreEqual(0f, mgr.CurrentMp);
                mgr.Tick(2f);
                Assert.IsTrue(mgr.IsVanished);
                mgr.Tick(14f);
                Assert.IsFalse(mgr.IsVanished);
                Assert.AreEqual(10f, mgr.CurrentMp, 0.001f);
            }

            Assert.AreEqual(3, vanished);
            Assert.AreEqual(3, returned);
            Assert.AreEqual(0f, mgr.ReserveMp);

            mgr.Tick(10f); // 消滅していなければ、reserveなしでは回復しない
            Assert.AreEqual(10f, mgr.CurrentMp, 0.001f);
        }

        [TestCase(0f, 0.1f)]
        [TestCase(0.2f, 0.2f)]
        [TestCase(1.5f, 1f)]
        public void MpSettings_ExhaustedReturnRatio_DefaultsToTenPercentAndCapsAtFullMp(
            float configured, float expected)
        {
            CompanionMpSettings settings = new CompanionMpSettings
            {
                exhaustedReturnRatio = configured,
            };

            Assert.AreEqual(expected, settings.ResolveExhaustedReturnRatio(), 0.0001f);
        }
    }
}
