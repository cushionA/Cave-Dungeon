using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class PhysicsProjectSettingsTests
    {
        [Test]
        public void PhysicsSettings_WhenRoutesSyncExplicitly_AutomaticTransformSyncIsDisabled()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset");
            Assert.That(assets, Has.Length.GreaterThan(0), "The 3D physics settings asset must be available.");

            using SerializedObject settings = new SerializedObject(assets[0]);
            using SerializedProperty autoSync = settings.FindProperty("m_AutoSyncTransforms");
            Assert.That(autoSync, Is.Not.Null, "The 3D physics settings must expose Auto Sync Transforms.");
            Assert.That(autoSync.boolValue, Is.False, "Expedition routes sync transforms explicitly before their first physics query.");
        }
    }
}
