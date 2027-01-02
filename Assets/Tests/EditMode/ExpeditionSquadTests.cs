using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using Newtonsoft.Json.Linq;

namespace Game.Tests.EditMode
{
    public class ExpeditionSquadTests
    {
        private static readonly ExpeditionAidUnlocks.Completion[] s_Completions =
        {
            new ExpeditionAidUnlocks.Completion("scout.helped", "scout"),
            new ExpeditionAidUnlocks.Completion("guard.helped", "guard"),
            new ExpeditionAidUnlocks.Completion("mage.helped", "mage"),
            new ExpeditionAidUnlocks.Completion("other.helped", "absent-from-catalog")
        };

        [Test]
        public void DawnBudget_OnlyAltarChangesCapacityAndLoadRestoresBlessingBeforeRoster()
        {
            using GameManagerCore core = new();
            ExpeditionSquadRules rules = UnityEditor.AssetDatabase.LoadAssetAtPath<ExpeditionSquadRules>(
                "Assets/MyAsset/Data/LongExpedition/DawnSquadRules.asset");
            ExpeditionSquad squad = rules.CreateSquad(core.ExpeditionAid, core.SisterProgression);
            core.Saves.Register(squad);
            const string engineer = "goblin-engineer";
            core.ExpeditionAid.TryComplete("mine", new[] { new ExpeditionAidUnlocks.Completion("mine", engineer) });
            Assert.AreEqual(16, squad.MaxCost);
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(engineer, 16) }));
            core.Saves.Save(0);
            int[] milestones = { 1, 5, 12, 20 };
            int[] budgets = { 16, 20, 24, 32, 40 };
            for (int i = 0; i < milestones.Length; i++)
            {
                while (core.SisterProgression.DefeatCount < milestones[i])
                {
                    Assert.IsTrue(core.SisterProgression.RecordDefeat($"enemy/{core.SisterProgression.DefeatCount}"));
                }
                Assert.AreEqual(budgets[i], squad.MaxCost, "撃破だけでは拡張しない");
                core.SisterProgression.AdvanceAtAltar();
                core.SisterProgression.AdvanceAtAltar();
                Assert.AreEqual(budgets[i + 1], squad.MaxCost);
            }
            Assert.IsTrue(squad.TryConfirm(new[]
            {
                new ExpeditionSquad.Selection(engineer, 24), new ExpeditionSquad.Selection(engineer, 16, 2),
            }));
            const string sentinel = "cave-sentinel";
            core.ExpeditionAid.TryComplete("boss", new[] { new ExpeditionAidUnlocks.Completion("boss", sentinel) });
            Assert.IsFalse(squad.TryConfirm(new[]
            {
                new ExpeditionSquad.Selection(engineer, 39), new ExpeditionSquad.Selection(sentinel, 1, 1),
            }));
            core.Saves.Save(1);
            Assert.IsTrue(core.Saves.Load(0));
            Assert.AreEqual(16, squad.MaxCost);
            Assert.AreEqual(16, squad.ConfirmedCount);
            Assert.IsTrue(core.Saves.Load(1));
            Assert.AreEqual(40, squad.MaxCost);
            Assert.AreEqual(40, squad.ConfirmedCount);
            Assert.AreEqual(2, squad.Confirmed[1].Team);
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(sentinel, 20) }));
            Assert.AreEqual(40, squad.ConfirmedCost);
            Assert.IsFalse(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(sentinel, 21) }));
        }

        [Test]
        public void DawnBudget_SameSpeciesAcrossTeamsUsesOnlySharedCost()
        {
            ExpeditionSquadRules asset = UnityEditor.AssetDatabase.LoadAssetAtPath<ExpeditionSquadRules>(
                "Assets/MyAsset/Data/LongExpedition/DawnSquadRules.asset");
            ExpeditionSquadRules rules = UnityEngine.Object.Instantiate(asset);
            try
            {
                // 独立した人数制限が混入しても、暁鐘ではコストだけで判定する。
                using UnityEditor.SerializedObject settings = new(rules);
                settings.FindProperty("maxCount").intValue = 1;
                settings.ApplyModifiedPropertiesWithoutUndo();
                FlagManager flags = new();
                ExpeditionAidUnlocks unlocks = new(flags);
                const string engineer = "goblin-engineer";
                const string sentinel = "cave-sentinel";
                unlocks.TryComplete("mine", new[] { new ExpeditionAidUnlocks.Completion("mine", engineer) });
                unlocks.TryComplete("boss", new[] { new ExpeditionAidUnlocks.Completion("boss", sentinel) });
                ExpeditionSquad squad = rules.CreateSquad(unlocks);
                int budget = squad.MaxCost;
                Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(engineer, budget) }));
                Assert.IsTrue(squad.TryConfirm(new[]
                {
                    new ExpeditionSquad.Selection(engineer, 1, 0),
                    new ExpeditionSquad.Selection(engineer, budget - 3, 3),
                    new ExpeditionSquad.Selection(sentinel, 1, 0),
                }));
                Assert.IsFalse(squad.TryConfirm(new[]
                {
                    new ExpeditionSquad.Selection(engineer, budget - 1, 2),
                    new ExpeditionSquad.Selection(sentinel, 1, 3),
                }));
                Assert.AreEqual(budget, squad.ConfirmedCost);
                Assert.AreEqual(budget - 1, squad.ConfirmedCount);
            }
            finally { UnityEngine.Object.DestroyImmediate(rules); }
        }

        [Test]
        public void ExpeditionSquad_TeamsShareLimitsAndSurviveSave()
        {
            ExpeditionSquad squad = CreateSquad(8, 8, out _);
            ISaveable slot = squad;
            slot.Deserialize(JArray.Parse(@"[{'speciesId':'scout','count':2},{'speciesId':'scout','count':3,'team':2},
                {'speciesId':'guard','count':1,'team':2}]"));
            Assert.AreEqual(6, squad.ConfirmedCount);
            Assert.AreEqual(8, squad.ConfirmedCost);
            JArray saved = JArray.FromObject(slot.Serialize());
            Assert.AreEqual(0, (int)saved[0]["team"]);
            Assert.AreEqual(2, (int)saved[1]["team"]);
            slot.Deserialize(saved);
            Assert.AreEqual(6, squad.ConfirmedCount);
            Assert.AreEqual(2, (int)JArray.FromObject(slot.Serialize())[2]["team"]);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(4)]
        public void ExpeditionSquad_RejectsDuplicateOrInvalidTeam(int team)
        {
            ExpeditionSquad squad = CreateSquad(8, 8, out _);
            ISaveable slot = squad;
            slot.Deserialize(JArray.Parse("[{'speciesId':'scout','count':1},{'speciesId':'scout','count':2,'team':" + team + "}]"));
            Assert.IsEmpty(squad.Confirmed);
        }

        [Test]
        public void ExpeditionSquad_AtBothLimits_ConfirmsMultipleOfOneSpecies()
        {
            ExpeditionSquad squad = CreateSquad(3, 5, out _);
            ExpeditionSquad.Selection[] selection =
            {
                new ExpeditionSquad.Selection("scout", 2),
                new ExpeditionSquad.Selection("guard", 1)
            };

            Assert.That(squad.TryMeasure(selection, out int count, out int cost), Is.True);
            Assert.That(count, Is.EqualTo(3));
            Assert.That(cost, Is.EqualTo(5));
            Assert.That(squad.Confirmed, Is.Empty);
            Assert.That(squad.TryConfirm(selection), Is.True);

            selection[0] = new ExpeditionSquad.Selection("scout", 1);
            Assert.That(squad.Confirmed[0].Count, Is.EqualTo(2));
            Assert.That(squad.Confirmed[1].SpeciesId, Is.EqualTo("guard"));
            Assert.That(squad.ConfirmedCount, Is.EqualTo(3));
            Assert.That(squad.ConfirmedCost, Is.EqualTo(5));
        }

        [Test]
        public void ExpeditionSquad_OverCostLimit_RetainsLastConfirmedSelection()
        {
            ExpeditionSquad squad = CreateSquad(5, 5, out _);
            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("guard", 1) }), Is.True);

            ExpeditionSquad.Selection[] overBudget = { new ExpeditionSquad.Selection("guard", 2) };
            Assert.That(squad.TryMeasure(overBudget, out int count, out int cost), Is.True);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(cost, Is.EqualTo(6));
            Assert.That(squad.TryConfirm(overBudget), Is.False);
            Assert.That(squad.ConfirmedCount, Is.EqualTo(1));
            Assert.That(squad.ConfirmedCost, Is.EqualTo(3));
        }

        [Test]
        public void ExpeditionSquad_OverHeadcountLimit_RetainsLastConfirmedSelection()
        {
            ExpeditionSquad squad = CreateSquad(2, 10, out _);
            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 2) }), Is.True);

            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 3) }), Is.False);
            Assert.That(squad.ConfirmedCount, Is.EqualTo(2));
            Assert.That(squad.ConfirmedCost, Is.EqualTo(2));
        }

        [Test]
        public void ExpeditionSquad_UnlockChanges_CatalogAndConfirmationSeeNewSpecies()
        {
            ExpeditionSquad squad = CreateSquad(5, 10, out ExpeditionAidUnlocks unlocks);
            CollectionAssert.AreEqual(new[] { "scout", "guard" }, squad.GetUnlockedSpecies().Select(species => species.SpeciesId));
            ExpeditionSquad.Selection[] selection = { new ExpeditionSquad.Selection("mage", 1) };

            Assert.That(squad.TryConfirm(selection), Is.False);
            Assert.That(unlocks.TryComplete("mage.helped", s_Completions), Is.True);
            Assert.That(unlocks.TryComplete("other.helped", s_Completions), Is.True);
            CollectionAssert.AreEqual(new[] { "scout", "guard", "mage" }, squad.GetUnlockedSpecies().Select(species => species.SpeciesId));
            Assert.That(squad.TryConfirm(selection), Is.True);
            Assert.That(squad.ConfirmedCost, Is.EqualTo(4));
            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("absent-from-catalog", 1) }), Is.False);
        }

        [Test]
        public void ExpeditionSquad_InvalidOrOverflowingCounts_CannotReplaceConfirmedSelection()
        {
            ExpeditionSquad squad = CreateSquad(int.MaxValue, int.MaxValue, out _);
            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);

            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 0) }), Is.False);
            Assert.That(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("guard", int.MaxValue) }), Is.False);
            Assert.That(squad.TryConfirm(new[]
            {
                new ExpeditionSquad.Selection("scout", 1),
                new ExpeditionSquad.Selection("scout", 1)
            }), Is.False);
            Assert.That(squad.ConfirmedCount, Is.EqualTo(1));

            Assert.That(squad.TryConfirm(Array.Empty<ExpeditionSquad.Selection>()), Is.True);
            Assert.That(squad.Confirmed, Is.Empty);
            Assert.That(squad.ConfirmedCost, Is.Zero);
        }

        [Test]
        public void ExpeditionSquad_SpeciesRoleDefaults_StayBackwardCompatible()
        {
            ExpeditionSquad.Species species = new ExpeditionSquad.Species("scout", 1);
            ExpeditionSquad.Species empty = default(ExpeditionSquad.Species);

            Assert.That(species.DisplayName, Is.EqualTo("scout"));
            Assert.That(species.Role, Is.EqualTo(SummonRole.Unspecified));
            Assert.That(species.RoleLabel, Is.Empty);
            Assert.That(species.RoleSummary, Is.Empty);
            Assert.That(empty.Role, Is.EqualTo(SummonRole.Unspecified));
            Assert.That(empty.RoleLabel, Is.Empty);
            Assert.That(empty.RoleSummary, Is.Empty);
            Assert.That(ExpeditionSquad.FormatRole((SummonRole)99), Is.Empty);
        }

        [Test]
        public void ExpeditionSquad_SpeciesRoleMetadata_FormatsAllRolesAndTrimsSummary()
        {
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Vanguard), Is.EqualTo("盾・足止め"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Marksman), Is.EqualTo("遠距離・対高台"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Disruptor), Is.EqualTo("崩し・状態異常"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Exploration), Is.EqualTo("探索・ギミック"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Apex), Is.EqualTo("切り札"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Trickster), Is.EqualTo("撹乱・陽動"));
            Assert.That(ExpeditionSquad.FormatRole(SummonRole.Support), Is.EqualTo("支援・補助"));

            ExpeditionAidUnlocks unlocks = new ExpeditionAidUnlocks(new FlagManager());
            unlocks.TryComplete("scout.helped", s_Completions);
            unlocks.TryComplete("guard.helped", s_Completions);
            ExpeditionSquad.Species deserialized = UnityEngine.JsonUtility.FromJson<ExpeditionSquad.Species>(
                "{\"speciesId\":\"scout\",\"costPerUnit\":1,\"displayName\":\"ゴブリン工兵\",\"role\":4,\"roleSummary\":\"  巻き上げ機で脇道を開く  \"}");
            ExpeditionSquad.Species[] catalog =
            {
                deserialized,
                new ExpeditionSquad.Species("guard", 2, "坑道の番人", SummonRole.Apex, "   ")
            };
            ExpeditionSquad squad = new ExpeditionSquad(unlocks, catalog, 2, 2);

            ExpeditionSquad.Species[] unlocked = squad.GetUnlockedSpecies().ToArray();
            Assert.That(unlocked.Length, Is.EqualTo(2));
            Assert.That(unlocked[0].Role, Is.EqualTo(SummonRole.Exploration));
            Assert.That(unlocked[0].RoleLabel, Is.EqualTo("探索・ギミック"));
            Assert.That(unlocked[0].RoleSummary, Is.EqualTo("巻き上げ機で脇道を開く"));
            Assert.That(unlocked[1].Role, Is.EqualTo(SummonRole.Apex));
            Assert.That(unlocked[1].RoleLabel, Is.EqualTo("切り札"));
            Assert.That(unlocked[1].RoleSummary, Is.Empty);
        }

        private static ExpeditionSquad CreateSquad(int maxCount, int maxCost, out ExpeditionAidUnlocks unlocks)
        {
            unlocks = new ExpeditionAidUnlocks(new FlagManager());
            unlocks.TryComplete("scout.helped", s_Completions);
            unlocks.TryComplete("guard.helped", s_Completions);
            ExpeditionSquad.Species[] species =
            {
                new ExpeditionSquad.Species("scout", 1),
                new ExpeditionSquad.Species("guard", 3),
                new ExpeditionSquad.Species("mage", 4)
            };
            return new ExpeditionSquad(unlocks, species, maxCount, maxCost);
        }
    }
}
