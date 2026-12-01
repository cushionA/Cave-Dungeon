using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.PlayMode
{
    public sealed class ConsumableEffectSceneRecorder : MonoBehaviour
    {
        public Scene AwakeScene { get; private set; }
        public Scene FirstEnableScene { get; private set; }
        public int EnableCount { get; private set; }

        private void Awake() => AwakeScene = gameObject.scene;

        private void OnEnable()
        {
            if (EnableCount++ == 0) { FirstEnableScene = gameObject.scene; }
        }
    }
}
