using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Game.Core;
using Game.Runtime;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public class GameManagerIntegrationTests
    {
        private CharacterActor3D _actor;
        private CharacterInfo _info;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            TestSceneHelper.CreateGameManager();
            yield return null; // Awakeを待つ
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_actor != null) { Object.Destroy(_actor.gameObject); }
            Object.Destroy(_info);
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private int RegisterActor(int maxHp = 100)
        {
            _info = TestSceneHelper.CreateTestCharacterInfo(maxHp: maxHp);
            _actor = TestSceneHelper.CreateActor3D(_info, Vector3.zero);
            return _actor.ObjectHash;
        }

        [UnityTest]
        public IEnumerator GameManager_Awake_SingletonIsSet()
        {
            yield return null;
            Assert.IsNotNull(GameManager.Instance);
            Assert.IsNotNull(GameManager.Data);
            Assert.IsNotNull(GameManager.Events);
        }

        [UnityTest]
        public IEnumerator GameManager_RegisterCharacter_DataAccessible()
        {
            int hash = RegisterActor(maxHp: 200);
            yield return null;

            Assert.IsTrue(GameManager.Data.TryGetValue(hash, out int _));
            int currentHp = GameManager.Data.GetVitals(hash).currentHp;
            int maxHp = GameManager.Data.GetVitals(hash).maxHp;
            Assert.AreEqual(200, currentHp);
            Assert.AreEqual(200, maxHp);
        }

        [UnityTest]
        public IEnumerator GameManager_UnregisterCharacter_DataRemoved()
        {
            int hash = RegisterActor();
            yield return null;
            Assert.IsTrue(GameManager.Data.TryGetValue(hash, out _));

            GameManager.Instance.UnregisterCharacter(hash);
            yield return null;

            Assert.IsFalse(GameManager.Data.TryGetValue(hash, out int _));
        }
    }
}
