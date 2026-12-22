using System;
using Game.Core;
using Game.Editor;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode
{
    public sealed class DecisionAuthoringTests
    {
        private AttackInfo _slash;
        private AttackInfo _bolt;

        [SetUp]
        public void CreateAttacks()
        {
            _slash = ScriptableObject.CreateInstance<AttackInfo>();
            _slash.SetPersistentIdForTest("slash");
            _bolt = ScriptableObject.CreateInstance<AttackInfo>();
            _bolt.SetPersistentIdForTest("bolt");
        }

        [TearDown]
        public void CleanUp()
        {
            Object.DestroyImmediate(_slash);
            Object.DestroyImmediate(_bolt);
        }

        [Test]
        public void AttackSelection_ReorderedDefinitions_ResolvesPersistentIdAndUpdatesBothFields()
        {
            ActionSlot action = new ActionSlot { execType = ActionExecType.Cast, paramId = 0, actionDefinitionId = "bolt" };
            DecisionAuthoring options = new DecisionAuthoring(new[] { _slash, _bolt });
            Assert.That(options.ResolveAttack(action), Is.EqualTo(1));
            Assert.IsTrue(options.TrySelectAttack(ref action, 0));
            Assert.That(action.actionDefinitionId, Is.EqualTo("slash"));
            Assert.That(new DecisionAuthoring(new[] { _bolt, _slash }).ResolveAttack(action), Is.EqualTo(1));
            Assert.IsTrue(options.TrySelectAttack(ref action, 1));
            Assert.That(action.paramId, Is.EqualTo(1));
            Assert.That(action.actionDefinitionId, Is.EqualTo("bolt"));
        }

        [Test]
        public void AttackSelection_AmbiguousOrMissingDefinition_PreservesOriginal()
        {
            ActionSlot action = new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = "missing" };
            DecisionAuthoring options = new DecisionAuthoring(new[] { _slash, null, _slash });
            Assert.That(options.ResolveAttack(action), Is.EqualTo(-1));
            Assert.IsFalse(options.TrySelectAttack(ref action, 2));
            Assert.IsFalse(options.TrySelectAttack(ref action, 1));
            Assert.That(action.paramId, Is.Zero);
            Assert.That(action.actionDefinitionId, Is.EqualTo("missing"));
        }

        [Test]
        public void Validation_UnconditionalTransitionAndUnsupportedAction_ExplainsLostChoicesWithoutEditing()
        {
            CompanionAIConfig config = new CompanionAIConfig
            {
                modes = new[] { Mode("近接"), Mode("援護") },
                modeTransitionRules = new[]
                {
                    new ModeTransitionRule { sourceModeIndex = -1, targetModeIndex = 2 },
                    new ModeTransitionRule { sourceModeIndex = 1, targetModeIndex = 0 }
                },
                shortcutModeBindings = new[] { -1, 3 }
            };
            config.modes[0].actions[0] = new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.InteractObject };
            config.modes[1].actions[0] = new ActionSlot { execType = ActionExecType.Cast, actionDefinitionId = "no-such-spell" };
            string issues = string.Join("\n", new DecisionAuthoring(new[] { _bolt }).Validate(config));
            Assert.That(issues, Does.Contain("遷移 1").And.Contain("遷移先"));
            Assert.That(issues, Does.Contain("遷移 2").And.Contain("評価されません"));
            Assert.That(issues, Does.Contain("近接").And.Contain("未対応"));
            Assert.That(issues, Does.Contain("援護").And.Contain("技"));
            Assert.That(issues, Does.Contain("ショートカット 2"));
            Assert.That(config.modeTransitionRules[0].targetModeIndex, Is.EqualTo(2));
        }

        [Test]
        public void Validation_SpecificSourceAndLegacyAttackIndex_RespectsActiveMode()
        {
            CompanionAIConfig config = new CompanionAIConfig
            {
                modes = new[] { Mode("近接"), Mode("援護") },
                modeTransitionRules = new[]
                {
                    new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1 },
                    new ModeTransitionRule { sourceModeIndex = 1, targetModeIndex = 0 }
                },
                shortcutModeBindings = new[] { 1, -1 }
            };
            Assert.That(new DecisionAuthoring(new[] { _slash }).Validate(config), Is.Empty);
        }

        [Test]
        public void OpeningRally_DisabledOrMissingCommander_DistinguishesTheRuntimeRequirements()
        {
            GameObject owner = new GameObject("DecisionAuthoring");
            try
            {
                using SerializedObject encounter = new SerializedObject(owner.AddComponent<EncounterCombat3D>());
                Assert.That(DecisionAuthoring.ValidateRally(encounter), Is.Empty);
                encounter.FindProperty("enemyRallyOnStart").boolValue = true;
                string warnings = string.Join("\n", DecisionAuthoring.ValidateRally(encounter));
                Assert.That(warnings, Does.Contain("集団戦").And.Contain("指揮官"));
            }
            finally { Object.DestroyImmediate(owner); }
        }

        private static AIMode Mode(string name) => new AIMode
        {
            modeName = name,
            actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 0 } },
            actionRules = Array.Empty<AIRule>()
        };
    }
}
