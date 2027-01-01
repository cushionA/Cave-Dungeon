using Game.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class ScreenDirectionTests
    {
        [TestCase(0f, 0f, true)]
        [TestCase(30f, 40f, true)]
        [TestCase(-50f, 0f, true)]
        [TestCase(0f, -50.1f, false)]
        [TestCase(36f, 36f, false)]
        public void AimRing_UsesPixelRadiusIncludingItsBoundary(float x, float y, bool expected)
        {
            Vector2 center = new(640, 360);
            bool inside = PlayerCharacterInput3D.InCaptureRing(center + new Vector2(x, y), center, 50f, out float squared);
            Assert.AreEqual(expected, inside);
            Assert.AreEqual(x * x + y * y, squared, .01f);
        }

        [TestCase(35f)]
        [TestCase(0f)]
        [TestCase(-25f)]
        public void Throw3D_FreeThrowUsesPitchAndCharacterHeading(float pitch)
        {
            Vector3 v = ProjectileManager3D.ThrowVelocity(Vector3.one, Vector3.right, pitch, 10, null);
            Assert.AreEqual(10f, v.magnitude, .001f);
            Assert.AreEqual(pitch, Mathf.Asin(v.normalized.y) * Mathf.Rad2Deg, .001f);
            Assert.AreEqual(0f, v.z);
            Assert.Greater(v.x, 0f);
        }
    }
}
