using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class Integration_Elevator3DTests
    {
        [Test]
        public void Elevator_DebugStops_ReachReusableCallsAndOnlyRideLeverTravels()
        {
            Scene scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/ExpeditionDebug3DScene.unity");
            try
            {
                ExpeditionDebug3D debug = scene.GetRootGameObjects().Single().GetComponent<ExpeditionDebug3D>();
                using SerializedObject entry = new(debug);
                Vector3 origin = entry.FindProperty("elevatorPosition").vector3Value;
                Elevator3D lift = (Elevator3D)entry.FindProperty("elevatorPrefab").objectReferenceValue;
                using SerializedObject settings = new(lift);
                Lever3D lower = GetCall(settings, "startStop");
                Lever3D upper = GetCall(settings, "endStop");
                Lever3D ride = (Lever3D)settings.FindProperty("ride").objectReferenceValue;

                BoxCollider deck = lift.Platform;
                Assert.IsFalse(deck.isTrigger);
                Assert.That(deck.center.y + deck.size.y * .5f, Is.EqualTo(0f).Within(.001f));
                Assert.AreEqual(lower.transform.position.y, deck.transform.position.y);
                Assert.Greater(upper.transform.position.y, lower.transform.position.y);
                Assert.IsFalse(lower.transform.IsChildOf(deck.transform));
                Assert.IsFalse(upper.transform.IsChildOf(deck.transform));
                Assert.IsTrue(ride.transform.IsChildOf(deck.transform));

                CheckControl(lower, debug.Stations.Single(point => point.id == "elevator").feet - origin);
                CheckControl(upper, debug.Stations.Single(point => point.id == "elevator-top").feet - origin);
                CheckControl(ride, deck.transform.position);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void Elevator_Route_HasFixedStopsAndAnArrivalLinkToTheHiddenCar()
        {
            GameObject route = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/MyAsset/Data/PLACEHOLDER_Elevator3D.prefab");
            Elevator3D[] lifts = route.GetComponentsInChildren<Elevator3D>(true);
            Assert.AreEqual(3, lifts.Length);
            foreach (Elevator3D lift in lifts)
            {
                using SerializedObject settings = new(lift);
                ElevatorStop3D start = (ElevatorStop3D)settings.FindProperty("startStop").objectReferenceValue;
                ElevatorStop3D end = (ElevatorStop3D)settings.FindProperty("endStop").objectReferenceValue;
                Assert.AreEqual(start.transform.position, lift.Platform.transform.position);
                Assert.AreNotEqual(start.transform.position, end.transform.position);
                Assert.IsFalse(start.transform.IsChildOf(lift.Platform.transform));
                Assert.IsFalse(end.transform.IsChildOf(lift.Platform.transform));
                Assert.Greater(settings.FindProperty("speed").floatValue, 0f);
            }
            ElevatorStop3D linked = route.GetComponentsInChildren<ElevatorStop3D>(true)
                .Single(stop => stop.OnArrival.GetPersistentEventCount() > 0);
            int move = Enumerable.Range(0, linked.OnArrival.GetPersistentEventCount())
                .Single(index => linked.OnArrival.GetPersistentMethodName(index) == nameof(Elevator3D.MoveToEnd));
            Elevator3D next = (Elevator3D)linked.OnArrival.GetPersistentTarget(move);
            Assert.AreNotSame(linked.GetComponentInParent<Elevator3D>(), next);
            CollectionAssert.Contains(lifts, next);
        }

        private static Lever3D GetCall(SerializedObject settings, string stop)
        {
            using SerializedObject marker = new(settings.FindProperty(stop).objectReferenceValue);
            return (Lever3D)marker.FindProperty("call").objectReferenceValue;
        }

        private static void CheckControl(Lever3D lever, Vector3 feet)
        {
            NpcInteraction3D interaction = lever.GetComponent<NpcInteraction3D>();
            Assert.AreEqual(InteractionType.Switch, interaction.InteractionType);
            using SerializedObject target = new(interaction);
            float radius = target.FindProperty("interactionRadius").floatValue;
            Assert.LessOrEqual((lever.transform.position - feet).sqrMagnitude, radius * radius, lever.name);
            using SerializedObject settings = new(lever);
            Assert.IsFalse(settings.FindProperty("singleUse").boolValue, lever.name);
        }
    }
}
