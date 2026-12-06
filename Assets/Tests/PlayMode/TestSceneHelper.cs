using UnityEngine;
using Game.Core;
using Game.Runtime;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    /// <summary>
    /// PlayModeテスト用のシーン構築ヘルパー。
    /// </summary>
    public static class TestSceneHelper
    {
#if UNITY_EDITOR
        public static AsyncOperation LoadEditorScene(string path) =>
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path,
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Additive));

        public static void UseEditorStreamingScenes(LevelStreamingController streaming, params string[] scenePaths)
        {
            streaming.SetEditorTestSceneLoader(LoadEditorScene, scenePaths);
        }
#endif

        /// <summary>
        /// テスト用GameManagerを生成する。
        /// </summary>
        public static GameObject CreateGameManager()
        {
            // 既存のGameManagerがあれば破棄
            if (GameManager.Instance != null)
            {
                Object.Destroy(GameManager.Instance.gameObject);
            }

            GameObject go = new GameObject("TestGameManager");
            go.AddComponent<GameManager>();
            return go;
        }

        /// <summary>
        /// テスト用CharacterInfoを生成する。
        /// </summary>
        public static CharacterInfo CreateTestCharacterInfo(
            CharacterBelong belong = CharacterBelong.Ally,
            CharacterFeature feature = CharacterFeature.Player,
            int maxHp = 100,
            float moveSpeed = 6f,
            float jumpHeight = 3.5f)
        {
            CharacterInfo info = ScriptableObject.CreateInstance<CharacterInfo>();
            info.belong = belong;
            info.feature = feature;
            info.maxHp = maxHp;
            info.maxMp = 50;
            info.maxStamina = 100f;
            info.staminaRecoveryRate = 20f;
            info.staminaRecoveryDelay = 0.5f;
            info.moveSpeed = moveSpeed;
            info.dashSpeed = 12f;
            info.jumpHeight = jumpHeight;
            info.walkSpeed = 3f;
            info.baseAttack = new ElementalStatus { slash = 10 };
            info.baseDefense = new ElementalStatus { slash = 5 };
            info.initialActState = ActState.Neutral;
            return info;
        }

        public static CharacterActor3D CreateActor3D(CharacterInfo info, Vector3 position)
        {
            GameObject actorObject = new GameObject("TestCharacter");
            actorObject.SetActive(false);
            actorObject.transform.position = position;
            actorObject.AddComponent<DamageReceiver>();
            CharacterActor3D actor = actorObject.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            actorObject.SetActive(true);
            return actor;
        }

        /// <summary>
        /// テスト後のクリーンアップ。
        /// </summary>
        public static void Cleanup()
        {
            if (GameManager.Instance != null)
            {
                Object.Destroy(GameManager.Instance.gameObject);
            }
        }
    }
}
