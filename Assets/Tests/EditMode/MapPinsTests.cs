using System;
using Game.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class MapPinsTests
    {
        [Test]
        public void MapPins_KeepsTenInPlacementOrderAndReusesRemovedSpace()
        {
            MapPins pins = new MapPins();
            for (int i = 0; i < MapPins.k_Capacity; i++) { Assert.IsTrue(pins.TryAdd(new Vector2(i * 4f, 0f))); }

            Assert.AreEqual(10, pins.Count);
            Assert.IsFalse(pins.TryAdd(new Vector2(100f, 0f)), "上限を超えて置けない");
            Assert.IsFalse(new MapPins().TryAdd(new Vector2(float.NaN, 0f)));
            Assert.AreEqual(MapPins.k_Capacity, pins.Count);
            Assert.AreEqual(new Vector2(8f, 0f), pins.Get(2));

            pins.RemoveAt(2);
            Assert.AreEqual(MapPins.k_Capacity - 1, pins.Count);
            Assert.AreEqual(new Vector2(12f, 0f), pins.Get(2), "後ろのピンが詰まる");
            Assert.IsTrue(pins.TryAdd(new Vector2(100f, 0f)));
            Assert.AreEqual(new Vector2(100f, 0f), pins.Get(9));
            Assert.IsFalse(pins.TryAdd(Vector2.zero));
        }

        [Test]
        public void MapPins_RoundTripThroughTheSaveAndDiskForm()
        {
            MapPins pins = new MapPins();
            pins.TryAdd(new Vector2(-2.25f, 13.125f));
            pins.TryAdd(new Vector2(0.1f, -7f));
            object saved = ((ISaveable)pins).Serialize();

            MapPins restored = new MapPins();
            ((ISaveableLoadPreflight)restored).ValidateLoad(JArray.FromObject(saved));
            ((ISaveable)restored).Deserialize(JArray.FromObject(saved));

            Assert.AreEqual(2, restored.Count);
            Assert.AreEqual(new Vector2(-2.25f, 13.125f), restored.Get(0));
            Assert.AreEqual(0.1f, restored.Get(1).x);
            ((ISaveableWithMissingEntry)restored).RestoreMissingEntry();
            Assert.AreEqual(0, restored.Count, "ピンを持たない旧セーブでは空にする");
        }

        [TestCase("[\"1\"]")]
        [TestCase("[\"a,1\"]")]
        [TestCase("[\"NaN,1\"]")]
        [TestCase("[\"1,Infinity\"]")]
        [TestCase("[1]")]
        [TestCase("{}")]
        [TestCase("[\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\",\"0,0\"]")]
        public void MapPins_InvalidEntry_IsRejectedBeforeAnythingChanges(string json)
        {
            MapPins pins = new MapPins();
            pins.TryAdd(new Vector2(3f, 4f));

            Assert.Throws<ArgumentException>(() => ((ISaveableLoadPreflight)pins).ValidateLoad(JToken.Parse(json)));
            Assert.AreEqual(1, pins.Count);
            Assert.AreEqual(new Vector2(3f, 4f), pins.Get(0));
        }

        [Test]
        public void MapProjection_PutsNorthWestAtTheTopLeftAndCentersTheWindow()
        {
            Rect world = Rect.MinMaxRect(-10f, -20f, 10f, 20f);

            Assert.AreEqual(Vector2.zero, MapProjection.ToFraction(world, new Vector2(-10f, 20f)));
            Assert.AreEqual(Vector2.one, MapProjection.ToFraction(world, new Vector2(10f, -20f)));
            Vector2 point = new Vector2(5f, -4f);
            Vector2 back = MapProjection.FromFraction(world, MapProjection.ToFraction(world, point));
            Assert.AreEqual(point.x, back.x, 1e-5f);
            Assert.AreEqual(point.y, back.y, 1e-5f);
            Assert.AreEqual(new Vector2(10f, 20f), MapProjection.Clamp(world, new Vector2(40f, 90f)));

            Vector2 center = new Vector2(3f, 7f);
            Assert.AreEqual(new Vector2(80f, 80f), MapProjection.ToWindow(center, 30f, 160f, center));
            Vector2 northEast = MapProjection.ToWindow(center, 30f, 160f, center + new Vector2(15f, 15f));
            Assert.AreEqual(160f, northEast.x, 1e-4f, "東の端は右端");
            Assert.AreEqual(0f, northEast.y, 1e-4f, "北の端は上端");
        }
    }
}
