using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    /// <summary>
    /// 2Dの行動実行部品が、共有の行動実行へ攻撃を渡す経路を確かめる。
    /// 旧 AIExecutionBridgeTests のうち、2D AIの実行バックエンド撤去（#271）後も残る部分だけを移した。
    /// </summary>
    public class ActionExecutorControllerPlayTests
    {
        private readonly List<Object> _created = new List<Object>();
        private ActionExecutorController _controller;
        private int _owner;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo();
            _created.Add(info);
            GameObject actor = TestSceneHelper.CreateBaseCharacterObject(info, new Vector3(0f, 2f, 0f));
            _created.Add(actor);
            GameObject hitbox = new GameObject("Hitbox");
            hitbox.transform.SetParent(actor.transform);
            hitbox.AddComponent<DamageDealer>();
            _controller = actor.AddComponent<ActionExecutorController>();
            yield return null;
            _owner = actor.GetComponent<BaseCharacter>().ObjectHash;
        }

        private AttackInfo CreateAttack(float duration)
        {
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.durationMode = ActionDurationMode.Fixed;
            attack.duration = duration;
            _created.Add(attack);
            return attack;
        }

        [UnityTest]
        public IEnumerator ActionRuntime_DiveTargetRemoved_StillStartsLandingRecovery()
        {
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo();
            _created.Add(info);
            GameObject target = TestSceneHelper.CreateBaseCharacterObject(info, new Vector3(10f, 2f, 0f));
            _created.Add(target);
            yield return null;
            int targetHash = target.GetComponent<BaseCharacter>().ObjectHash;
            AttackInfo dive = CreateAttack(0.1f);
            dive.divingLandingRecoveryDuration = 0.3f;
            Assert.IsTrue(_controller.ExecuteAttack(dive, targetHash, 1f, ActionVariant.Diving,
                out long diveId, out long group));
            int completed = 0;
            int interrupted = 0;
            GameManager.Actions.Execution.Changed += change =>
            {
                if (change.execution.instanceId != diveId) { return; }
                if (change.kind == ActionSignalKind.Completed) { completed++; }
                if (change.kind == ActionSignalKind.Interrupted) { interrupted++; }
            };
            target.GetComponent<BaseCharacter>().OnPoolReturn();
            target.SetActive(false);

            Assert.IsTrue(GameManager.Actions.NotifyGrounded(_owner, group, out long recovery));

            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(recovery, out ActionExecution execution));
            Assert.AreEqual(AnimationPhase.Recovery, execution.phase);
            Assert.AreEqual(0, execution.targetHash);
            Assert.AreEqual(group, execution.groupId);
            Assert.IsTrue(GameManager.Actions.IsMovementBlocked(_owner));
            Assert.AreEqual(1, completed);
            Assert.AreEqual(0, interrupted);
            GameManager.Actions.Execution.Tick(0.4f);
            Assert.IsFalse(GameManager.Actions.IsGroupActive(group));
            yield break;
        }

        [UnityTest]
        public IEnumerator ActionController_CancelAfterParentCompletion_RemovesQueuedContinuation()
        {
            AttackInfo parent = CreateAttack(0.1f);
            AttackInfo child = CreateAttack(0.2f);
            parent.transitions = new[] { new ActionTransitionDefinition { trigger = ActionSignalKind.Completed, next = child } };
            _controller.SetAttackInfosForTest(new[] { parent });
            Assert.IsTrue(_controller.ExecuteAction(new ActionSlot { execType = ActionExecType.Attack }));
            GameManager.Actions.Execution.Tick(0.11f);
            _controller.CancelAction();
            GameManager.Actions.Execution.Tick(0f);
            Assert.IsFalse(GameManager.Actions.IsPrimaryExecuting(_owner));
            yield break;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) { Object.Destroy(_created[i]); }
            }
            _created.Clear();
            yield return null;
            TestSceneHelper.Cleanup();
            yield return null;
        }
    }
}
