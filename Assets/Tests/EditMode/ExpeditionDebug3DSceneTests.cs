using System.Collections.Generic;
using System.Linq;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionDebug3DSceneTests
    {
        [Test]
        public void DebugScene_EditorOnlyEntry_HasDistinctDestinations()
        {
            const string path = "Assets/Scenes/ExpeditionDebug3DScene.unity";
            Assert.IsFalse(EditorBuildSettings.scenes.Any(scene => scene.enabled && scene.path == path));
            Scene preview = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                ExpeditionDebug3D debug = preview.GetRootGameObjects().Single().GetComponent<ExpeditionDebug3D>();
                Assert.IsNotNull(debug);
                HashSet<string> ids = new(ExpeditionDebug3D.Commands, System.StringComparer.OrdinalIgnoreCase);
                foreach (ExpeditionDebug3D.Station station in debug.Stations)
                {
                    Assert.IsNotEmpty(station.id);
                    Assert.IsTrue(ids.Add(station.id), station.id);
                    Assert.IsNotEmpty(station.label);
                    Assert.IsNotEmpty(station.hint);
                    Assert.IsTrue(float.IsFinite(station.feet.sqrMagnitude));
                    if (station.AreaPath != null)
                    {
                        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(station.AreaPath), station.id);
                    }
                }
                CollectionAssert.IsSubsetOf(new[] { "camp", "quest", "survey", "shop", "equipment", "tactics",
                    "ghost", "event", "loot", "vault", "squad", "drill", "reflection", "bridge", "captain",
                    "elevator", "elevator-top", "passage", "winch", "boss", "grotto" }, ids);
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
        }
    }
}
