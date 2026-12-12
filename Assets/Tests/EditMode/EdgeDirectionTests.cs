using Game.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class EdgeDirectionTests
    {
        private static readonly Vector2 s_Screen = new Vector2(1000f, 600f);
        private const float k_Margin = 50f;

        [Test]
        public void EdgeDirection_WhenTargetIsOnScreen_DoesNotPlaceArrow()
        {
            Assert.IsFalse(EdgeDirection.TryPlace(new Vector2(500f, 300f), false, s_Screen, k_Margin, out _, out _));
        }

        [Test]
        public void EdgeDirection_WhenTargetIsFarRight_PlacesArrowOnRightEdgePointingRight()
        {
            Assert.IsTrue(EdgeDirection.TryPlace(new Vector2(3000f, 300f), false, s_Screen, k_Margin, out Vector2 edge, out float angle));
            Assert.AreEqual(s_Screen.x - k_Margin, edge.x, 0.01f);
            Assert.AreEqual(300f, edge.y, 0.01f);
            Assert.AreEqual(0f, angle, 0.01f);
        }

        [Test]
        public void EdgeDirection_WhenTargetIsBehindCamera_FlipsDirectionAndStaysInsideMargins()
        {
            // カメラの後ろの点は投影が反転するので、画面上で右上に見えても左下を示す。
            Assert.IsTrue(EdgeDirection.TryPlace(new Vector2(700f, 400f), true, s_Screen, k_Margin, out Vector2 edge, out float angle));
            Assert.Less(edge.x, s_Screen.x * 0.5f);
            Assert.Less(edge.y, s_Screen.y * 0.5f);
            Assert.That(edge.x, Is.GreaterThanOrEqualTo(k_Margin - 0.01f));
            Assert.That(edge.y, Is.GreaterThanOrEqualTo(k_Margin - 0.01f));
            Assert.That(angle, Is.LessThan(-90f));
        }

        [Test]
        public void EdgeDirection_WhenTargetIsDirectlyBehindCenter_PointsDown()
        {
            Assert.IsTrue(EdgeDirection.TryPlace(new Vector2(500f, 300f), true, s_Screen, k_Margin, out Vector2 edge, out float angle));
            Assert.AreEqual(k_Margin, edge.y, 0.01f);
            Assert.AreEqual(-90f, angle, 0.01f);
        }
    }
}
