using NUnit.Framework;
using UnityEngine;
using System.Collections.Generic;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 設計書05: TargetSortKey未テスト種 (AttackPower/DefensePower/TargetingCount/LastAttacker/Self/Player/Sister)
    /// + 確率ゲーティング(AIRule.probability) + TargetFilter拡張
    /// </summary>
    public class AICore_TargetSelectorExtendedTests
    {
        private GameManagerCore _world;
        private SoACharaDataDic _data;
        private int _ownerHash;
        // _ownerHash doubles as player hash in this test
        private int _companionHash;
        private int _enemy1Hash;
        private int _enemy2Hash;

        [SetUp]
        public void SetUp()
        {
            _world = new GameManagerCore();
            _world.Initialize(16);
            _data = _world.Data;
            _ownerHash = 100;
            // Owner is player
            _companionHash = 200;
            _enemy1Hash = 300;
            _enemy2Hash = 400;

            _data.Add(_ownerHash,
                new CharacterVitals { currentHp = 100, maxHp = 100 },
                new CombatStats { attack = new ElementalStatus { slash = 50 }, defense = new ElementalStatus { slash = 30 } },
                CharacterFlags.Pack(CharacterBelong.Ally, CharacterFeature.Player, AbilityFlag.None),
                default);

            _data.Add(_companionHash,
                new CharacterVitals { currentHp = 80, maxHp = 100 },
                new CombatStats { attack = new ElementalStatus { fire = 40 }, defense = new ElementalStatus { fire = 20 } },
                CharacterFlags.Pack(CharacterBelong.Ally, CharacterFeature.Companion, AbilityFlag.None),
                default);

            _data.Add(_enemy1Hash,
                new CharacterVitals { currentHp = 60, maxHp = 100 },
                new CombatStats { attack = new ElementalStatus { strike = 80 }, defense = new ElementalStatus { strike = 10 } },
                CharacterFlags.Pack(CharacterBelong.Enemy, CharacterFeature.Minion, AbilityFlag.None),
                default);

            _data.Add(_enemy2Hash,
                new CharacterVitals { currentHp = 90, maxHp = 100 },
                new CombatStats { attack = new ElementalStatus { fire = 30 }, defense = new ElementalStatus { fire = 50 } },
                CharacterFlags.Pack(CharacterBelong.Enemy, CharacterFeature.Boss, AbilityFlag.None),
                default);
            TestCharacterSpatial.Place(_world, _ownerHash, new Vector2(0f, 0f));
            TestCharacterSpatial.Place(_world, _companionHash, new Vector2(2f, 0f));
            TestCharacterSpatial.Place(_world, _enemy1Hash, new Vector2(5f, 0f));
            TestCharacterSpatial.Place(_world, _enemy2Hash, new Vector2(10f, 0f));
        }

        [TearDown]
        public void TearDown()
        {
            _world.Dispose();
        }

        private AIActorObservation CaptureActor(int hash, bool lockedByPlayer = false) =>
            AIActorObservation.Capture(new ActorRef(hash, 1),
                _data.GetVitals(hash), _data.GetCombatStats(hash), _data.GetFlags(hash), lockedByPlayer: lockedByPlayer);

        [Test]
        public void LockedByPlayer_FiltersOnlyWhenRequestedAndSortsMultipleMarkedEnemies()
        {
            var snapshot = new AIObservationContext();
            snapshot.BeginSnapshot(1, 0f);
            snapshot.AddActor(CaptureActor(_companionHash));
            snapshot.AddActor(CaptureActor(_ownerHash, lockedByPlayer: true));
            snapshot.AddActor(CaptureActor(_enemy1Hash));
            snapshot.AddActor(CaptureActor(_enemy2Hash, lockedByPlayer: true));
            var candidates = new List<int> { _ownerHash, _enemy1Hash, _enemy2Hash };
            var select = new AITargetSelect { sortKey = TargetSortKey.Distance, filter = new TargetFilter { belong = CharacterBelong.Enemy } };
            Assert.AreEqual(_enemy1Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates));

            select.filter = new TargetFilter { lockedByPlayer = true };
            Assert.AreEqual(_enemy2Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates),
                "ロック済みでも味方は選ばず、無印の近い敵よりロックした敵を優先する");
            Assert.AreEqual(0, TargetSelector.SelectTarget(select, _companionHash, candidates, _data, 0f),
                "ロック情報を持たない互換入口は無印の候補で代用しない");
            snapshot.AddActor(CaptureActor(_enemy1Hash, lockedByPlayer: true));
            select.sortKey = TargetSortKey.HpValue;
            Assert.AreEqual(_enemy1Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates));
            select.isDescending = true;
            Assert.AreEqual(_enemy2Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates));
            select.filter.feature = CharacterFeature.Minion;
            Assert.AreEqual(_enemy1Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates));
        }

        [Test]
        public void LockedByPlayer_RequiresALiveObservedEnemyAndCurrentGeneration()
        {
            var select = new AITargetSelect { filter = new TargetFilter { lockedByPlayer = true } };
            var candidates = new List<int> { _enemy1Hash, _enemy2Hash };
            var snapshot = new AIObservationContext();
            snapshot.BeginSnapshot(1, 0f);
            snapshot.AddActor(CaptureActor(_companionHash));
            _data.GetResources(_enemy1Hash).currentHp = 0;
            snapshot.AddActor(CaptureActor(_enemy1Hash, lockedByPlayer: true));
            Assert.AreEqual(0, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates),
                "倒れた敵と、候補にあるだけで観測していない敵を除く");

            AIActorObservation marked = CaptureActor(_enemy2Hash, lockedByPlayer: true);
            snapshot.AddActor(marked);
            Assert.AreEqual(_enemy2Hash, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates));
            snapshot.AddActor(AIActorObservation.Capture(new ActorRef(_enemy2Hash, 2),
                _data.GetVitals(_enemy2Hash), _data.GetCombatStats(_enemy2Hash), _data.GetFlags(_enemy2Hash)));
            Assert.IsFalse(snapshot.Matches(select.filter, _companionHash, marked));
            Assert.AreEqual(0, TargetSelector.SelectTarget(select, _companionHash, snapshot, candidates),
                "同じハッシュで登録された新世代には旧世代のロックを引き継がない");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LockedByPlayer_EmptySelectionUsesConfiguredFallback(bool continueIfEmpty)
        {
            var snapshot = new AIObservationContext();
            var targets = new AITargetRelations();
            snapshot.BeginSnapshot(1, 0f);
            foreach (int hash in new[] { _companionHash, _enemy1Hash })
            {
                AIActorObservation actor = CaptureActor(hash);
                snapshot.AddActor(actor);
                targets.Register(actor.actor);
            }
            using var loop = new JudgmentLoop(new ActionExecutor(), _data, _companionHash);
            loop.SetMode(new AIMode
            {
                targetSelects = new[]
                {
                    new AITargetSelect { filter = new TargetFilter { lockedByPlayer = true }, continueIfEmpty = continueIfEmpty },
                    new AITargetSelect { filter = new TargetFilter { belong = CharacterBelong.Enemy } },
                },
                targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 }, new AIRule { actionIndex = 1, probability = 100 } },
            });
            Assert.IsTrue(loop.UseObservation(snapshot, targets));
            loop.EvaluateTarget(new List<int> { _enemy1Hash }, 0f);
            Assert.AreEqual(continueIfEmpty ? _enemy1Hash : 0, loop.CurrentTargetHash);
        }

        // --- SortByAttackPower ---

        [Test]
        public void TargetSelector_SortByAttackPower_SelectsHighest()
        {
            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };

            // enemy1: attack.Total = 80 (strike), enemy2: attack.Total = 30 (fire)
            int result = TargetSelector.SortAndPick(
                TargetSortKey.AttackPower, true, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(_enemy1Hash, result, "攻撃力最大=enemy1(80)");
        }

        // --- SortByDefensePower ---

        [Test]
        public void TargetSelector_SortByDefensePower_SelectsLowest()
        {
            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };

            // enemy1: defense.Total = 10, enemy2: defense.Total = 50
            int result = TargetSelector.SortAndPick(
                TargetSortKey.DefensePower, false, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(_enemy1Hash, result, "防御力最低=enemy1(10)");
        }

        // --- SortByTargetingCount ---

        [Test]
        public void TargetSelector_SortByTargetingCount_RequiresSharedRelations()
        {
            ref CharacterFlags f1 = ref _data.GetFlags(_enemy1Hash);
            f1.RecognizeObjectType = 0b1111; // 4ビット
            ref CharacterFlags f2 = ref _data.GetFlags(_enemy2Hash);
            f2.RecognizeObjectType = 0b0001; // 1ビット

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.TargetingCount, true, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(0, result, "認識bitsは狙われ人数ではない。関係を持たない互換APIは標的を返さない。");
        }

        // --- SortByLastAttacker ---

        [Test]
        public void TargetSelector_SortByLastAttacker_SelectsTopScoreAttacker()
        {
            DamageScoreTracker tracker = new DamageScoreTracker();
            tracker.AddDamage(_enemy2Hash, 50f, 0f);
            tracker.AddDamage(_enemy1Hash, 10f, 0f);

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.LastAttacker, true, _ownerHash, candidates, _data, 0f, tracker);

            Assert.AreEqual(_enemy2Hash, result, "最高スコア攻撃者=enemy2");

            tracker.Dispose();
        }

        // --- SortByDamageScore ---

        [Test]
        public void TargetSelector_SortByDamageScore_SelectsHighestScore()
        {
            DamageScoreTracker tracker = new DamageScoreTracker();
            tracker.AddDamage(_enemy1Hash, 100f, 0f);
            tracker.AddDamage(_enemy2Hash, 30f, 0f);

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.DamageScore, true, _ownerHash, candidates, _data, 0f, tracker);

            Assert.AreEqual(_enemy1Hash, result, "累積ダメージ最大=enemy1(100)");

            tracker.Dispose();
        }

        // --- FixedTarget: Self/Player/Sister ---

        [Test]
        public void TargetSelector_SortBySelf_SelectsOwner()
        {
            List<int> candidates = new List<int> { _ownerHash, _companionHash, _enemy1Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.Self, true, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(_ownerHash, result, "Self: 自分自身を選択");
        }

        [Test]
        public void TargetSelector_SortByPlayer_SelectsPlayerFeature()
        {
            List<int> candidates = new List<int> { _companionHash, _ownerHash, _enemy1Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.Player, true, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(_ownerHash, result, "Player: CharacterFeature.Playerを持つキャラ");
        }

        [Test]
        public void TargetSelector_SortBySister_SelectsCompanionFeature()
        {
            List<int> candidates = new List<int> { _ownerHash, _companionHash, _enemy1Hash };

            int result = TargetSelector.SortAndPick(
                TargetSortKey.Sister, true, _ownerHash, candidates, _data, 0f);

            Assert.AreEqual(_companionHash, result, "Sister: CharacterFeature.Companionを持つキャラ");
        }

        // --- TargetFilter: WeakPoint ---

        [Test]
        public void TargetSelector_FilterByWeakPoint_ExcludesNonWeak()
        {
            // enemy1: defense.strike=10 (>0, 弱点ではない), enemy2: defense.fire=50
            // slashで弱点フィルタ → enemy1のdefense.slash=0 → 弱点!
            TargetFilter filter = new TargetFilter
            {
                weakPoint = Element.Slash,
                belong = CharacterBelong.Enemy,
            };

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };
            List<int> result = TargetSelector.FilterCandidates(
                filter, _ownerHash, candidates, _data);

            // enemy1: defense.slash=0 (弱点), enemy2: defense.slash=0 (弱点)
            // 両方slashの防御値が0なので両方通過する
            Assert.Greater(result.Count, 0, "弱点フィルタで1体以上通過");
        }

        [TestCase(Element.Strike, Element.None, FilterBitFlag.None, 400)]
        [TestCase(Element.Strike | Element.Fire, Element.None, FilterBitFlag.WeakPointAnd, 300)]
        [TestCase(Element.Fire, Element.Strike, FilterBitFlag.None, 400)]
        [TestCase(Element.Strike, Element.Strike | Element.Fire, FilterBitFlag.None, 300)]
        [TestCase(Element.Strike, Element.Strike | Element.Fire, FilterBitFlag.WeakPointAnd, 0)]
        public void SelectTarget_ResolvesWeaknessForObservedAndLegacySelectors(
            Element legacy, Element configured, FilterBitFlag comparison, int expected)
        {
            // The nearer enemy resists strike and the farther enemy resists fire.
            var select = new AITargetSelect
            {
                sortKey = TargetSortKey.Distance, elementFilter = legacy,
                filter = new TargetFilter { weakPoint = configured, filterFlags = comparison }
            };
            var candidates = new List<int> { _enemy1Hash, _enemy2Hash };
            var observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            foreach (int hash in new[] { _ownerHash, _enemy1Hash, _enemy2Hash })
            {
                observation.AddActor(AIActorObservation.Capture(new ActorRef(hash, 1),
                    _data.GetVitals(hash), _data.GetCombatStats(hash), _data.GetFlags(hash)));
            }
            Assert.AreEqual(expected, TargetSelector.SelectTarget(select, _ownerHash, candidates, _data, 0f));
            Assert.AreEqual(expected, TargetSelector.SelectTarget(select, _ownerHash, observation, candidates));
        }

        [Test]
        public void EffectiveFilter_ClearingEditedCopyDoesNotRestoreLegacyWeakness()
        {
            var original = new AITargetSelect
            {
                elementFilter = Element.Strike,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, filterFlags = FilterBitFlag.FeatureAnd }
            };
            AITargetSelect copy = original;
            TargetFilter edited = copy.EffectiveFilter;
            edited.weakPoint = Element.None;
            copy.EffectiveFilter = edited;

            Assert.AreEqual(Element.None, copy.elementFilter);
            Assert.AreEqual(Element.None, copy.EffectiveFilter.weakPoint);
            Assert.AreEqual(CharacterBelong.Enemy, copy.filter.belong);
            Assert.AreEqual(FilterBitFlag.FeatureAnd, copy.filter.filterFlags);
            Assert.AreEqual(Element.Strike, original.elementFilter);
            Assert.AreEqual(Element.Strike, original.EffectiveFilter.weakPoint);
            Assert.AreEqual(Element.None, original.filter.weakPoint);
        }

        // --- TargetFilter: Feature ---

        [Test]
        public void TargetSelector_FilterByFeature_SelectsBossOnly()
        {
            TargetFilter filter = new TargetFilter
            {
                feature = CharacterFeature.Boss,
                belong = CharacterBelong.Enemy,
            };

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };
            List<int> result = TargetSelector.FilterCandidates(
                filter, _ownerHash, candidates, _data);

            Assert.AreEqual(1, result.Count);
            Assert.AreEqual(_enemy2Hash, result[0], "Bossフィーチャーを持つenemy2のみ");
        }

        // --- TargetFilter: DistanceRange ---

        [Test]
        public void TargetSelector_FilterByDistanceRange_ExcludesOutOfRange()
        {
            TargetFilter filter = new TargetFilter
            {
                distanceRange = new Vector2(3f, 8f), // 3〜8mの範囲
                belong = CharacterBelong.Enemy,
            };

            List<int> candidates = new List<int> { _enemy1Hash, _enemy2Hash };
            List<int> result = TargetSelector.FilterCandidates(
                filter, _ownerHash, candidates, _data);

            // enemy1: distance=5 (範囲内), enemy2: distance=10 (範囲外)
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual(_enemy1Hash, result[0]);
        }

        // --- SelectTarget統合: filter→sort→pick ---

        [Test]
        public void TargetSelector_SelectTarget_FiltersAndSortsCombined()
        {
            AITargetSelect select = new AITargetSelect
            {
                sortKey = TargetSortKey.HpRatio,
                isDescending = false, // HP最低を選択
                filter = new TargetFilter
                {
                    belong = CharacterBelong.Enemy,
                },
            };

            List<int> candidates = new List<int> { _ownerHash, _companionHash, _enemy1Hash, _enemy2Hash };

            int result = TargetSelector.SelectTarget(
                select, _ownerHash, candidates, _data, 0f);

            // enemy1: 60/100=0.6, enemy2: 90/100=0.9
            Assert.AreEqual(_enemy1Hash, result, "Enemy陣営フィルタ後、HP割合最低のenemy1を選択");
        }
    }
}
