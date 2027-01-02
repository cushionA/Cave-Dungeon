#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator BreakableSurface3D_NonConvexMesh_IsNotQueriedByBlasts()
        {
            GameObject mesh = GameObject.CreatePrimitive(PrimitiveType.Plane);
            SceneManager.MoveGameObjectToScene(mesh, _room);
            MeshCollider collider = mesh.GetComponent<MeshCollider>();
            Assert.IsFalse(collider.convex);
            BreakableSurface3D wall = MakeBreakable(collider, blast: true);
            yield return null;
            BreakableSurface3D.ApplyBlast(_room, mesh.transform.position, 4f);
            AssertSurface(wall, collider, broken: false);
        }

        [UnityTest]
        public IEnumerator BreakableSurface3D_WhenLeavingDuringTheWarning_OnlyThoseWhoStayFallToTheLowerDeck()
        {
            BoxCollider lower = CreateAttackFloor("Hold", 0f);
            BoxCollider plank = CreateSurface("Cracked deck", new Vector3(0f, 3.75f, 0f), new Vector3(4f, .5f, 5f));
            BoxCollider safe = CreateSurface("Landing", new Vector3(4f, 3.75f, 0f), plank.size);
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(1f, 4.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(-1f, 4.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = CreateActor(_room, "Enemy", new Vector3(0f, 4.1f, 1.4f));
            yield return null;
            Settle(knight, sister, enemy);
            Assert.AreSame(plank, knight.Motor.Ground.Surface);
            Assert.AreSame(plank, sister.Motor.Ground.Surface);
            Assert.AreSame(plank, enemy.Motor.Ground.Surface);

            BreakableSurface3D deck = MakeBreakable(plank, step: true);
            int collapses = 0;
            deck.OnBroken.AddListener(() => collapses++);
            yield return new WaitForFixedUpdate();
            AssertSurface(deck, plank, broken: false, warning: true);
            knight.GetComponent<CharacterController>().Move(Vector3.right * 3f);
            Settle(knight);
            Assert.AreSame(safe, knight.Motor.Ground.Surface);
            for (int i = 0; i < 7; i++)
            {
                yield return new WaitForFixedUpdate();
                AssertSurface(deck, plank, broken: false, warning: true);
            }
            for (int i = 0; i < 4; i++) { yield return new WaitForFixedUpdate(); }
            AssertSurface(deck, plank, broken: true);
            Assert.AreEqual(1, collapses);

            Settle(knight, sister, enemy);
            Settle(knight, sister, enemy);
            Assert.AreSame(safe, knight.Motor.Ground.Surface);
            Assert.AreSame(lower, sister.Motor.Ground.Surface);
            Assert.AreSame(lower, enemy.Motor.Ground.Surface);
            knight.GetComponent<CharacterController>().Move(Vector3.left * 3f);
            Settle(knight);
            Settle(knight);
            Assert.AreSame(lower, knight.Motor.Ground.Surface, "The missing plank cannot be used again.");
            AssertHealthy(knight, sister, enemy);

            Vector3 center = plank.transform.position;
            Vector3 size = plank.size;
            Object.Destroy(plank.gameObject);
            yield return null;
            plank = CreateSurface("Reloaded deck", center, size);
            deck = MakeBreakable(plank, step: true);
            yield return new WaitForFixedUpdate();
            AssertSurface(deck, plank, broken: false);
        }

        [UnityTest]
        public IEnumerator BreakableSurface3D_WhenMeleeOpensAPassage_LoadRestoresCollisionWithoutReplayingRewards()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.up * .1f,
                CharacterBelong.Ally, CharacterFeature.Player);
            BoxCollider wall = CreateSurface("Cracked partition", new Vector3(0f, 1f, 1.5f), new Vector3(3f, 2f, .2f));
            BreakableSurface3D partition = MakeBreakable(wall, attack: true, flag: "partition");
            int rewards = 0;
            partition.OnBroken.AddListener(() => rewards++);
            yield return null;
            SynchronizeWorld(_room);
            CharacterController body = knight.GetComponent<CharacterController>();
            body.Move(Vector3.forward * 2f);
            Assert.Less(knight.transform.position.z, 1.5f);
            ExpeditionSavePoint3D.PlaceKnight(knight, Vector3.up * .1f, Quaternion.identity);
            SynchronizeWorld(_room);
            AttackInfo melee = CreateAttack(AttackShape3D.Melee);
            Assert.AreEqual(0, melee.attack3D.targetLayers.value & LayerMask.GetMask("Ground"));
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, melee, out _));
            Step(.1f);
            AssertSurface(partition, wall, broken: false);
            Step(.15f);
            AssertSurface(partition, wall, broken: true);
            Assert.AreEqual(1, rewards);
            Step(.45f);

            CharacterActor3D defender = CreateActor(_room, "Behind wall", new Vector3(0f, .1f, 2.4f));
            SynchronizeWorld(_room);
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, melee, out long attack));
            Step(.25f);
            AssertSingleHit(knight, defender, attack);
            Step(.45f);
            defender.gameObject.SetActive(false);
            body.Move(Vector3.forward * 2f);
            Assert.Greater(knight.transform.position.z, 1.5f);
            ExpeditionSavePoint3D.PlaceKnight(knight, Vector3.up * .1f, Quaternion.identity);

            string path = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore store = new SaveDataStore(path);
                store.WriteToDisk(GameManager.Saves.Save(0));
                GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
                Assert.IsTrue(GameManager.Saves.Load(1));
                yield return new WaitForFixedUpdate();
                AssertSurface(partition, wall, broken: false);
                GameManager.Saves.SetSlotData(0, store.ReadFromDisk(0));
                Assert.IsTrue(GameManager.Saves.Load(0));
                yield return new WaitForFixedUpdate();
                AssertSurface(partition, wall, broken: true);
                Assert.AreEqual(1, rewards);
            }
            finally
            {
                if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
            }
        }

        [UnityTest]
        public IEnumerator BreakableSurface3D_WhenLinkedBlastsOverlap_OnlyTheEligibleWallBreaksOnce()
        {
            CharacterActor3D knight = CreateActor(_room, "Knight", Vector3.up * .1f,
                CharacterBelong.Ally, CharacterFeature.Player);
            BoxCollider wall = CreateSurface("Blast wall", new Vector3(0f, 1f, 2.8f), Vector3.one * .4f);
            BoxCollider other = CreateSurface("Sword only", new Vector3(-1.4f, 1f, 1.8f), Vector3.one * .4f);
            BoxCollider upper = CreateSurface("Upper deck", new Vector3(0f, 5f, 1.8f), Vector3.one * .4f);
            BreakableSurface3D blastWall = MakeBreakable(wall, blast: true);
            BreakableSurface3D swordWall = MakeBreakable(other, attack: true);
            BreakableSurface3D upstairs = MakeBreakable(upper, blast: true);
            int rewards = 0;
            blastWall.OnBroken.AddListener(() => rewards++);
            AttackInfo melee = CreateAttack(AttackShape3D.Melee);
            melee.attack3D.targetLayers |= LayerMask.GetMask("Default", "Ground");
            yield return null;
            SynchronizeWorld(_room);
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, melee, out _));
            Step(.25f);
            AssertSurface(blastWall, wall, broken: false);
            Assert.AreEqual(0, rewards);
            Step(.45f);

            ExplosiveProp3D first = CreateExplosiveProp(new Vector3(0f, 1f, 1.8f), out _);
            ExplosiveProp3D second = CreateExplosiveProp(new Vector3(1.2f, 1f, 1.8f), out _);
            SetLinks(first, second);
            SetLinks(second, first);
            SynchronizeWorld(_room);
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, melee, out _));
            Step(.25f);
            Assert.IsTrue(first.HasDetonated && second.HasDetonated);
            AssertSurface(blastWall, wall, broken: true);
            AssertSurface(swordWall, other, broken: false);
            AssertSurface(upstairs, upper, broken: false);
            Assert.AreEqual(1, rewards);
        }

        private static BreakableSurface3D MakeBreakable(Collider surface, bool step = false,
            bool attack = false, bool blast = false, string flag = "")
        {
            GameObject root = surface.gameObject;
            root.SetActive(false);
            BreakableSurface3D result = root.AddComponent<BreakableSurface3D>();
            SerializedObject settings = new SerializedObject(result);
            settings.FindProperty("surface").objectReferenceValue = surface;
            foreach (string field in new[] { "intact", "broken", "warning" })
            {
                GameObject view = new GameObject(field);
                view.transform.SetParent(root.transform, false);
                settings.FindProperty(field).objectReferenceValue = view;
            }
            settings.FindProperty("collapseOnStep").boolValue = step;
            settings.FindProperty("allowAttack").boolValue = attack;
            settings.FindProperty("allowBlast").boolValue = blast;
            settings.FindProperty("delay").floatValue = step ? 10f * Time.fixedDeltaTime : 0f;
            settings.FindProperty("flagId").stringValue = flag;
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            return result;
        }

        private static void AssertSurface(BreakableSurface3D surface, Collider collider, bool broken, bool warning = false)
        {
            Assert.AreEqual(broken, surface.IsBroken, surface.name);
            Assert.AreEqual(!broken, collider.enabled);
            Assert.AreEqual(!broken, surface.transform.Find("intact").gameObject.activeInHierarchy);
            Assert.AreEqual(broken, surface.transform.Find("broken").gameObject.activeInHierarchy);
            Assert.AreEqual(warning, surface.transform.Find("warning").gameObject.activeInHierarchy);
        }
    }
}
#endif
