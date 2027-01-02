using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>区画の利用開始とロードのたびに、保存状態から仕掛けを組み直す。</summary>
    [DefaultExecutionOrder(80)]
    public abstract class AreaMechanism3D : MonoBehaviour
    {
        private SaveManager _saves;
        private ulong _load;
        private ulong _slot;
        private string _map;

        protected string MapId => _map;
        protected bool ReadFlag(string id) => !string.IsNullOrWhiteSpace(id)
            && GameManager.Flags.GetLocalFlag(_map, id);

        protected void WriteFlag(string id, bool value)
        {
            if (!string.IsNullOrWhiteSpace(id)) { GameManager.Flags.SetLocalFlag(_map, id, value); }
        }

        protected virtual void OnEnable() => EnsureReady();
        protected virtual void OnDisable() => Disconnect();
        protected void Start() => EnsureReady();

        protected void FixedUpdate()
        {
            if (EnsureReady()) { Tick(Time.fixedDeltaTime); }
        }

        private void Disconnect()
        {
            if (_saves == null) { return; }
            _saves = null;
            Release();
        }

        protected bool EnsureReady()
        {
            if (!isActiveAndEnabled) { return false; }
            SaveManager saves = GameManager.Saves;
            if (saves == null || !LevelStreamingController.CanUseExpeditionScene(gameObject.scene, gameObject.scene))
            {
                Disconnect();
                return false;
            }
            if (saves.IsApplyingLoad) { return false; }
            if (_saves != saves || _load != saves.LoadRevision || _slot != saves.ActiveSlotRevision)
            {
                _saves = saves;
                _load = saves.LoadRevision;
                _slot = saves.ActiveSlotRevision;
                _map = LevelStreamingController.GetFlagMapId(gameObject.scene);
                Restore();
            }
            return isActiveAndEnabled && _saves == saves;
        }

        protected abstract void Restore();
        protected virtual void Tick(float deltaTime) { }
        protected virtual void Release() { }
    }
}
