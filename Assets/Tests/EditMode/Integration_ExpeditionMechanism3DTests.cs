using System;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class Integration_ExpeditionMechanism3DTests
    {
        [TestCase("FallRecovery3D", "volume", "fallback")]
        [TestCase("AreaEntry3D", "volume", "direction", "targets", "onEnter")]
        [TestCase("Ladder3D", "bottom", "top", "flagId")]
        [TestCase("PressurePlate3D", "surface", "targets", "gate")]
        [TestCase("RotatingBridge3D", "pivot", "clearance", "flagId")]
        [TestCase("BreakableSurface3D", "surface", "warning", "onBroken")]
        [TestCase("Hazard3D", "floor", "volume", "interval", "targets")]
        [TestCase("WaterLevel3D", "water", "clearance", "flagId")]
        [TestCase("PushCrate3D", "speed")]
        [TestCase("PassageGate3D", "barrier", "duration", "flagId")]
        public void Mechanism_AddedToArea_ExposesPlacementSettings(string name, params string[] fields)
        {
            Type type = typeof(Lever3D).Assembly.GetType("Game.Runtime." + name);
            Assert.That(type, Is.Not.Null, name);
            GameObject area = new GameObject(name);
            area.SetActive(false);
            try
            {
                Component mechanism = area.AddComponent(type);
                using SerializedObject settings = new SerializedObject(mechanism);
                foreach (string field in fields)
                {
                    Assert.That(settings.FindProperty(field), Is.Not.Null, field);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(area); }
        }
    }
}
