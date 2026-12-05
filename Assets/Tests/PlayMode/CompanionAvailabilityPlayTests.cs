using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    /// <summary>
    /// 2Dの仲間の消滅・復帰で、物理と表示が元に戻ることを確かめる。
    /// 旧 AIObservationFlowTests から、2D AI撤去（#271）後も残る部分だけを移した。
    /// </summary>
    public class CompanionAvailabilityPlayTests
    {
        private readonly List<Object> _created = new List<Object>();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
        }

        [UnityTest]
        public IEnumerator CompanionAvailability_RestoresPriorPhysicsAndPresentationAcrossDisableReturnAndPool()
        {
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, CharacterFeature.Companion);
            _created.Add(info);
            GameObject actor = new GameObject("AvailabilityCompanion");
            _created.Add(actor);
            actor.AddComponent<Rigidbody2D>();
            BoxCollider2D collider = actor.AddComponent<BoxCollider2D>();
            SpriteRenderer sprite = actor.AddComponent<SpriteRenderer>();
            CompanionCharacter companion = actor.AddComponent<CompanionCharacter>();
            companion.SetCharacterInfoForTest(info);
            companion.SetMpSettings(new CompanionMpSettings
            {
                baseRecoveryRate = 5f, vanishRecoveryMultiplier = 1.3f,
                returnThresholdRatio = 0.5f, maxReserveMp = 100,
            });
            yield return null;
            collider.enabled = true;
            companion.Rigidbody.simulated = true;
            companion.Rigidbody.constraints = RigidbodyConstraints2D.FreezeRotation;
            companion.Rigidbody.gravityScale = 2.5f;
            GameObject child = new GameObject("AcceptedAttackTrigger");
            child.transform.SetParent(actor.transform);
            BoxCollider2D attackTrigger = child.AddComponent<BoxCollider2D>();
            attackTrigger.isTrigger = true;
            HitBox hitBox = child.AddComponent<HitBox>();
            actor.AddComponent<ActionExecutorController>();
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { activeMotionDuration = 2f };
            _created.Add(motion);
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.motion = motion;
            attack.mpCost = info.maxMp;
            _created.Add(attack);
            Assert.IsTrue(GameManager.Actions.Execute(companion.ObjectHash, attack, 0, Vector2.right,
                1f, ActionVariant.Default, out _, out long acceptedGroup));
            GameManager.Actions.Execution.Tick(0.01f);
            Assert.IsTrue(hitBox.IsActive);
            Color color = sprite.color;
            color.a = 0.6f;
            sprite.color = color;
            CompanionMpManager mp = companion.MpManager;
            mp.ApplyBarrierDamage(mp.CurrentMp);
            Assert.IsTrue(GameManager.Actions.IsGroupActive(acceptedGroup));
            Assert.IsTrue(hitBox.IsActive);
            Assert.IsTrue(GameManager.Data.GetFlags(companion.ObjectHash).IsVanished);
            Assert.IsFalse(collider.enabled);
            Assert.IsTrue(companion.Rigidbody.simulated);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeAll, companion.Rigidbody.constraints);
            Assert.IsTrue(attackTrigger.enabled);
            Assert.AreEqual(0.18f, sprite.color.a, 0.001f);

            companion.enabled = false;
            Assert.IsFalse(collider.enabled);
            Assert.IsTrue(companion.Rigidbody.simulated);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeAll, companion.Rigidbody.constraints);
            Assert.AreEqual(0f, companion.Rigidbody.gravityScale);
            Assert.AreEqual(0.18f, sprite.color.a, 0.001f);
            companion.enabled = true;
            Assert.IsTrue(companion.Rigidbody.simulated);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeAll, companion.Rigidbody.constraints);
            Assert.IsTrue(attackTrigger.enabled);
            mp.Tick(8f);
            Assert.IsFalse(GameManager.Data.GetFlags(companion.ObjectHash).IsVanished);
            Assert.IsTrue(companion.Rigidbody.simulated);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeRotation, companion.Rigidbody.constraints);
            Assert.AreEqual(2.5f, companion.Rigidbody.gravityScale);
            Assert.IsTrue(collider.enabled);
            Assert.AreEqual(0.6f, sprite.color.a, 0.001f);

            collider.enabled = false;
            mp.ApplyBarrierDamage(mp.CurrentMp);
            companion.OnPoolReturn();
            Assert.IsTrue(companion.Rigidbody.simulated);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeRotation, companion.Rigidbody.constraints);
            Assert.AreEqual(2.5f, companion.Rigidbody.gravityScale);
            Assert.IsFalse(collider.enabled);
            Assert.AreEqual(0.6f, sprite.color.a, 0.001f);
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
