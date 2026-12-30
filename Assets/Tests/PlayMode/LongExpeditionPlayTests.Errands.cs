#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator Errand_IslandDelivery_SavesAndGrantsDraughtsOnce()
            => CompleteErrand(29, 31, 32, 4103, false);

        [UnityTest]
        public IEnumerator Errand_HighlandPickupBeforeRequest_AllowsReturnAndGrantsFlasksOnce()
            => CompleteErrand(61, 62, 64, 4102, true);

        private IEnumerator CompleteErrand(int start, int pickup, int end, int item, bool pickupFirst)
        {
            string id = $"long-expedition.{start}.errand";
            NpcInteraction3D Find(int index, string name) =>
                All<NpcInteraction3D>(SceneManager.GetSceneByPath(Reach(index))).Single(npc => npc.name == name);
            bool Use(NpcInteraction3D target)
            {
                Vector3 point = target.transform.position;
                PlaceAt(point.z - .75f, point.x);
                return target.TryInteract(_knight);
            }

            yield return LoadReach(end);
            Assert.IsFalse(Use(Find(end, "Errand report")));
            Assert.IsFalse(Find(end, "Errand reward").gameObject.activeInHierarchy);
            PlaceAt(-12f);
            yield return LoadReach(pickupFirst ? pickup : start);
            yield return UnloadReach(end);
            if (!pickupFirst)
            {
                Assert.IsTrue(Use(Find(start, "Errand request")));
                Assert.IsTrue(GameManager.Flags.GetGlobalFlag(id + ".accepted"));
                PlaceAt(-12f);
                yield return LoadReach(pickup);
            }
            Assert.IsTrue(Use(Find(pickup, "Errand parcel")));
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(id + ".found"));
            yield return null;
            Assert.IsFalse(Use(Find(pickup, "Errand parcel")));
            PlaceAt(-12f);
            yield return LoadReach(end);
            Assert.IsTrue(Use(Find(end, "Errand report")));
            yield return null;
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(id + ".delivered"));
            int before = GameManager.Inventory.GetCount(item, ItemCategory.Consumable);
            Assert.IsTrue(Use(Find(end, "Errand reward")));
            Assert.AreEqual(before + 2, GameManager.Inventory.GetCount(item, ItemCategory.Consumable));
            PlaceAt(-12f);
            yield return LoadReach(end + 1);
            yield return ArrivalSave.WaitForPendingSave();
            Assert.IsTrue(ReadArrivalFlags().GetGlobalFlag(id + ".delivered"));
            yield return UnloadReach(end);
            yield return LoadReach(end);
            Assert.IsFalse(Use(Find(end, "Errand report")));
            Assert.IsFalse(Use(Find(end, "Errand reward")));
            Assert.AreEqual(before + 2, GameManager.Inventory.GetCount(item, ItemCategory.Consumable));
        }
    }
}
#endif
