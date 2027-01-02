#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class OrdinaryEnemySpawner3DPlayTests
    {
        [UnityTest]
        public IEnumerator AreaEntry3D_ThinTrigger_DetectsTravelButNotWarpOrOverpass()
        {
            AreaEntry3D entry = CreateEntry(MechanismTargets.Knight, EntryDirection3D.FromBack);
            entry.GetComponent<BoxCollider>().size = new Vector3(2f, 2.5f, .05f);
            int count = 0;
            entry.OnEnter.AddListener(() => count++);
            MoveKnight(k_Home + Vector3.back);
            yield return new WaitForFixedUpdate();
            MoveKnight(k_Home + Vector3.forward);
            yield return new WaitForFixedUpdate();
            Assert.Zero(count, "転移で跨いだ");
            foreach (float height in new[] { 4f, 0f })
            {
                MoveKnight(k_Home + Vector3.up * height + Vector3.back * .08f);
                yield return new WaitForFixedUpdate();
                _knight.Motor.SimulateVelocityStep(Vector3.forward * (.16f / Time.fixedDeltaTime), Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                Assert.Greater(_knight.transform.position.z, k_Home.z + .025f);
                Assert.AreEqual(height > 0 ? 0 : 1, count);
                _knight.Motor.SimulateVelocityStep(Vector3.back * (.16f / Time.fixedDeltaTime), Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(height > 0 ? 0 : 1, count, "逆走");
            }
        }

        [UnityTest]
        public IEnumerator AreaEntry3D_WhenApproachingTheBridge_OnlyCrossingTheBackFaceAllowsTheArcher()
        {
            int entries = 0;
            AreaEntry3D entry = CreateEntry(MechanismTargets.Knight, EntryDirection3D.FromBack);
            entry.OnEnter.AddListener(() => entries++);
            OrdinaryEnemySpawner3D spawner = CreateSpawner(_origin, 3, entry,
                ("archer", Vector3.right, EnemyRespawnPolicy.OnRest),
                ("ordinary", Vector3.left, EnemyRespawnPolicy.OnRest));

            yield return WaitForScan();
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out _));
            Assert.IsFalse(spawner.TryGetActiveActor("archer", out _), "Started inside.");
            foreach (Vector3 approach in new[] { Vector3.left, Vector3.forward, Vector3.up * 2f })
            {
                MoveKnight(k_Home + approach * 1.6f);
                yield return new WaitForFixedUpdate();
                MoveKnight(k_Home);
                yield return WaitForScan();
                Assert.AreEqual(0, entries, approach.ToString());
                Assert.IsFalse(spawner.TryGetActiveActor("archer", out _));
            }

            MoveKnight(k_Home + Vector3.back * 1.6f);
            yield return new WaitForFixedUpdate();
            ExpeditionSavePoint3D.PlaceKnight(_knight, k_Home, Quaternion.LookRotation(Vector3.back));
            yield return WaitForScan();
            Assert.AreEqual(1, entries, "Crossing backwards still enters from the stern.");
            Assert.IsTrue(spawner.TryGetActiveActor("archer", out CharacterActor3D archer));
            ActorRef first = archer.Actor;

            MoveKnight(k_Home + Vector3.back * 1.2f);
            yield return new WaitForFixedUpdate();
            MoveKnight(k_Home + Vector3.back * 0.8f);
            yield return WaitForScan();
            Assert.AreEqual(2, entries);
            Assert.IsTrue(spawner.TryGetActiveActor("archer", out archer));
            Assert.AreEqual(first, archer.Actor);
            Assert.IsTrue(spawner.TryGetActiveActor("ordinary", out _));
            int active = 0;
            foreach (GameObject root in _origin.GetRootGameObjects())
            {
                if (root.activeInHierarchy)
                {
                    active += root.GetComponentsInChildren<CharacterActor3D>().Length;
                }
            }
            Assert.AreEqual(3, active, "Only the knight, the distance spawn and one archer.");
        }

        [UnityTest]
        public IEnumerator AreaEntry3D_WhenAReusedEnemyStartsInside_DiscardsItsPreviousGenerationAndIgnoresTheKnight()
        {
            MoveKnight(k_Home + Vector3.right * 2f);
            _prototype.transform.position = k_Home + Vector3.left * 2f;
            _prototype.gameObject.SetActive(true);
            ActorRef first = _prototype.Actor;
            int entries = 0;
            AreaEntry3D entry = CreateEntry(MechanismTargets.Enemy, EntryDirection3D.Any);
            entry.OnEnter.AddListener(() => entries++);
            yield return new WaitForFixedUpdate();
            MoveKnight(k_Home);
            _prototype.gameObject.SetActive(false);
            _prototype.transform.position = k_Home + Vector3.left * 0.8f;
            _prototype.gameObject.SetActive(true);
            Assert.AreEqual(first.Hash, _prototype.Actor.Hash);
            Assert.AreNotEqual(first.Generation, _prototype.Actor.Generation);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, entries);
            ExpeditionSavePoint3D.PlaceKnight(_prototype, k_Home + Vector3.left * 2f, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            ExpeditionSavePoint3D.PlaceKnight(_prototype, k_Home + Vector3.left * 0.8f, Quaternion.identity);
            yield return WaitForScan();
            Assert.AreEqual(1, entries);
        }

        [UnityTest]
        public IEnumerator AreaEntry3D_WhenReloadingInside_OnceIsRestoredPerSlotWithoutReplaying()
        {
            MoveKnight(k_Home + Vector3.back * 2f);
            int entries = 0;
            AreaEntry3D entry = CreateEntry(MechanismTargets.Knight, EntryDirection3D.FromBack, "stern-once");
            entry.OnEnter.AddListener(() => entries++);
            yield return new WaitForFixedUpdate();
            MoveKnight(k_Home);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, entries);
            Assert.IsTrue(_checkpoint.TrySaveCurrentSlot());
            int slot = GameManager.Saves.ActiveSlotIndex;
            int other = slot == 0 ? 1 : 0;
            GameManager.Saves.SetSlotData(other, new SaveSlotData(other));
            Assert.IsTrue(GameManager.Saves.Load(other));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, entries, "Loading inside is not an entry.");
            yield return CrossAgain();
            Assert.AreEqual(2, entries, "Another slot has its own first crossing.");
            GameManager.Saves.SetSlotData(slot, _store.ReadFromDisk(slot));
            Assert.IsTrue(GameManager.Saves.Load(slot));
            yield return new WaitForFixedUpdate();
            yield return CrossAgain();
            Assert.AreEqual(2, entries, "The saved crossing must not be replayed.");

            IEnumerator CrossAgain()
            {
                MoveKnight(k_Home + Vector3.back * 2f);
                yield return new WaitForFixedUpdate();
                MoveKnight(k_Home);
                yield return new WaitForFixedUpdate();
            }
        }

        private AreaEntry3D CreateEntry(MechanismTargets targets, EntryDirection3D direction, string flag = "")
        {
            GameObject root = NewInactiveRoot(_origin, "Bridge entry");
            root.transform.position = k_Home;
            BoxCollider volume = root.AddComponent<BoxCollider>();
            volume.center = Vector3.up * 0.75f;
            volume.size = new Vector3(2f, 2.5f, 2f);
            volume.isTrigger = true;
            AreaEntry3D entry = root.AddComponent<AreaEntry3D>();
            SerializedObject settings = new SerializedObject(entry);
            settings.FindProperty("volume").objectReferenceValue = volume;
            settings.FindProperty("targets").intValue = (int)targets;
            settings.FindProperty("direction").intValue = (int)direction;
            settings.FindProperty("once").boolValue = flag.Length != 0;
            settings.FindProperty("flagId").stringValue = flag;
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            return entry;
        }
    }
}
#endif
