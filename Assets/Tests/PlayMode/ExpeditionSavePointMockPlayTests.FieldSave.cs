#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionSavePointMockPlayTests
    {
        [UnityTest]
        public IEnumerator FieldSave_KnightsAttackInFlightPreventsSavingButHealingDoesNot()
        {
            SaveDataStore store = new(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            AttackProfile3D shape = new() { shape = AttackShape3D.Projectile, projectileRadius = 0.1f };
            MagicDefinition spell = new()
            {
                magicType = MagicType.Recover, healAmount = 10,
                bulletProfile = new BulletProfile { speed = 4f, lifeTime = 2f, moveType = BulletMoveType.Straight },
            };
            AttackContext support = AttackContext.Capture(knight.Actor, default, 1f, CharacterBelong.Ally, null,
                targetRelations: AttackTargetRelation.Friendly);
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(_mock, knight.Body.bounds.center, Vector3.up,
                shape, spell, default, support, default));
            Assert.IsTrue(point.CanSaveAtCurrentPosition);

            spell.magicType = MagicType.Attack;
            AttackContext attack = AttackContext.Capture(knight.Actor, default, 1f, CharacterBelong.Ally, null,
                targetRelations: AttackTargetRelation.Hostile);
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(_mock, knight.Body.bounds.center, Vector3.up,
                shape, spell, default, attack, default));
            ulong revision = GameManager.Saves.ActiveSlotContentRevision;
            Assert.IsFalse(point.CanSaveAtCurrentPosition);
            Assert.IsFalse(point.TrySaveAtCurrentPosition());
            Assert.AreEqual(revision, GameManager.Saves.ActiveSlotContentRevision);
            GameManager.Projectiles3D.SimulationTick(3f);
            Assert.IsTrue(point.CanSaveAtCurrentPosition);
        }

        [UnityTest]
        public IEnumerator FieldSave_StartupRestoresPositionFacingAndResourcesWithoutResting()
        {
            SaveDataStore store = new(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Quaternion facing = Quaternion.Euler(0f, 67f, 0f);
            ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(-1.9f, 0.04f, -1.7f), facing);
            yield return new WaitForFixedUpdate();
            Vector3 saved = knight.transform.position;
            Assert.Greater(Vector3.Distance(saved, point.transform.Find("Resume anchor").position), 0.5f);
            Assert.IsTrue(point.GetComponent<ExpeditionFastTravelPoint3D>().TryGetVisitKey(knight, out string visit));
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 7;
            GameManager.Data.GetResources(knight.Actor.Hash).currentMp = 12f;
            GameManager.Data.GetResources(knight.Actor.Hash).currentStamina = 31.5f;
            Assert.IsTrue(point.CanSaveAtCurrentPosition);
            Assert.IsTrue(point.TrySaveAtCurrentPosition());
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(visit));
            Assert.AreEqual(7, GameManager.Data.GetResources(knight.Actor.Hash).currentHp);

            yield return UnloadMock();
            yield return LoadMock(store, activateBeforeStart: false);
            Assert.IsTrue(SceneManager.SetActiveScene(_mock));
            knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            Assert.That(Vector3.Distance(saved, knight.transform.position), Is.LessThan(0.01f));
            Assert.That(Quaternion.Angle(facing, knight.transform.rotation), Is.LessThan(0.1f));
            CharacterResources restored = GameManager.Data.GetResources(knight.Actor.Hash);
            Assert.AreEqual(7, restored.currentHp);
            Assert.AreEqual(12f, restored.currentMp);
            Assert.AreEqual(31.5f, restored.currentStamina);
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(visit));
        }

        [UnityTest]
        public IEnumerator FieldSave_RetryAndLaterAutosaveUseCampAnchor()
        {
            SaveDataStore store = new(_saveFolder);
            yield return LoadMock(store, activateBeforeStart: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExpeditionSavePoint3D point = Find<ExpeditionSavePoint3D>("[PLACEHOLDER] Expedition save point");
            Transform anchor = point.transform.Find("Resume anchor");
            int slot = GameManager.Saves.ActiveSlotIndex;
            Vector3 field = new(-1.9f, 0.04f, -1.7f);
            ExpeditionSavePoint3D.PlaceKnight(knight, field, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 7;
            Assert.IsTrue(point.TrySaveAtCurrentPosition());
            Assert.IsTrue(ExpeditionRetry.TryPrepare(store, slot, 100, path => path == k_Mock, out ExpeditionRetry retry));
            Assert.IsTrue(point.TryRestoreFromTitle(GameManager.Saves, Read(), retry));
            Assert.That(Vector3.Distance(anchor.position, knight.transform.position), Is.LessThan(0.01f));
            CharacterVitals vitals = GameManager.Data.GetVitals(knight.Actor.Hash);
            Assert.AreEqual(vitals.maxHp, vitals.currentHp);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

            ExpeditionSavePoint3D.PlaceKnight(knight, field, Quaternion.identity);
            Assert.IsTrue(point.TryRestoreFromTitle(GameManager.Saves, Read()));
            Assert.That(Vector3.Distance(anchor.position, knight.transform.position), Is.LessThan(0.01f));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

            ExpeditionSavePoint3D.PlaceKnight(knight, field, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(point.TrySaveAtCurrentPosition());
            Assert.IsTrue(point.TryAutosaveCurrentSlot(knight.Actor));
            Assert.IsTrue(point.TryRestoreFromTitle(GameManager.Saves, Read()));
            Assert.That(Vector3.Distance(anchor.position, knight.transform.position), Is.LessThan(0.01f));

            ExpeditionSlot Read() => ExpeditionLaunch.ReadSlot(store, slot, path => path == k_Mock);
        }
    }
}
#endif
