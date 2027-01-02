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
    public sealed class Integration_LongExpeditionMechanismsTests
    {
        [TestCase(1, typeof(WaterLevel3D))]
        [TestCase(1, typeof(FallRecovery3D))]
        [TestCase(2, typeof(RotatingBridge3D))]
        [TestCase(3, typeof(Ladder3D))]
        [TestCase(3, typeof(BreakableSurface3D))]
        [TestCase(4, typeof(RotatingBridge3D))]
        [TestCase(5, typeof(Hazard3D))]
        [TestCase(6, typeof(PressurePlate3D))]
        [TestCase(6, typeof(PushCrate3D))]
        [TestCase(7, typeof(AreaEntry3D))]
        [TestCase(9, typeof(BreakableSurface3D))]
        [TestCase(16, typeof(PassageGate3D))]
        public void ReachMechanisms_AuthoredInPlayableScene(int index, System.Type mechanism)
        {
            Scene scene = EditorSceneManager.OpenPreviewScene($"Assets/Scenes/LongExpedition/Reach{index:00}.unity");
            try
            {
                Assert.IsTrue(scene.GetRootGameObjects().Any(root => root.GetComponentInChildren(mechanism, true) != null),
                    $"Reach{index:00} / {mechanism.Name}");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void ReachMechanisms_CrossingsAreOnRoadsClearOfPatrolSpawns()
        {
            int placed = 0, openings = 0, watches = 0;
            for (int index = 1; index <= LongExpeditionRoute.Count; ++index)
            {
                Scene scene = EditorSceneManager.OpenPreviewScene($"Assets/Scenes/LongExpedition/Reach{index:00}.unity");
                try
                {
                    GameObject[] roots = scene.GetRootGameObjects();
                    GameObject site = roots.SingleOrDefault(root => root.GetComponent<AreaMechanism3D>() != null);
                    if (site == null) { continue; }
                    placed++;
                    Vector3 at = site.transform.position;
                    AreaEntry3D watch = site.GetComponent<AreaEntry3D>();
                    if (watch != null) { watches++; }
                    LongExpeditionRoute route = LongExpeditionRoute.Get(index);
                    float z = at.z - (index - 1) * LongExpeditionRoute.Length;
                    if (watch == null)
                    {
                        Assert.IsTrue(z == 110 && at.x == route.First * LongExpeditionRoute.Step
                            || z == 290 && at.x == route.Second * LongExpeditionRoute.Step, scene.name);
                    }
                    else { Assert.AreEqual((0f, 89f), (at.x, z), scene.name); }

                    foreach (Lever3D lever in site.GetComponentsInChildren<Lever3D>(true))
                    {
                        Assert.AreEqual(1, lever.OnPulled.GetPersistentEventCount(), scene.name);
                        Assert.IsNotNull(lever.OnPulled.GetPersistentTarget(0), scene.name);
                    }
                    bool opening = site.GetComponent<TwoStopMechanism3D>() || site.GetComponentInChildren<Ladder3D>(true);
                    if (opening) { openings++; }
                    var spawner = roots.SelectMany(r => r.GetComponentsInChildren<OrdinaryEnemySpawner3D>(true)).Single();
                    using SerializedObject data = new(spawner);
                    SerializedProperty points = data.FindProperty("spawnPoints");
                    int sentries = 0;
                    for (int i = 0; i < points.arraySize; i++)
                    {
                        SerializedProperty point = points.GetArrayElementAtIndex(i);
                        string id = point.FindPropertyRelative("id").stringValue;
                        bool guarded = watch != null && id.StartsWith("patrol-03", System.StringComparison.Ordinal);
                        Assert.AreEqual(guarded ? watch : null, point.FindPropertyRelative("entry").objectReferenceValue, id);
                        if (guarded) { sentries++; }
                        if (!opening) { continue; }
                        Vector3 offset = ((Transform)point.FindPropertyRelative("pose").objectReferenceValue).position - at;
                        Assert.IsTrue(Mathf.Abs(offset.x) > 10.5f || Mathf.Abs(offset.z) > 5.5f, $"{scene.name} / {id}");
                    }
                    if (watch != null) { Assert.Greater(sentries, 0, scene.name); }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            Assert.AreEqual((44, 18, 4), (placed, openings, watches));
        }
    }
}
