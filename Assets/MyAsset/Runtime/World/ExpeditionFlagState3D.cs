using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>配置した物体の有効状態に、そのシーンの進行条件を反映する。</summary>
    [DefaultExecutionOrder(-90)]
    [DisallowMultipleComponent]
    public sealed class ExpeditionFlagState3D : MonoBehaviour
    {
        [SerializeField] private FlagConditionSet conditions;
        [SerializeField] private GameObject[] activeWhenMet = Array.Empty<GameObject>();
        [SerializeField] private GameObject[] activeWhenUnmet = Array.Empty<GameObject>();

        private FlagManager _flags;
        private SaveManager _saves;
        private bool _refreshPending;

        private void OnEnable() => BindState();
        private void Start() => BindState();
        private void LateUpdate() => Refresh();

        private void OnDisable()
        {
            if (_flags != null) { _flags.Changed -= ScheduleRefresh; }
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _flags = null;
            _saves = null;
        }

        /// <summary>依頼・遭遇・報酬の確定後などに、全体フラグを立てる。</summary>
        public void MarkGlobalFlag(string flagId)
        {
            if (CanMark(flagId)) { _flags.SetGlobalFlag(flagId, true); }
        }

        /// <summary>この物体が属するマップにだけフラグを立てる。</summary>
        public void MarkLocalFlag(string flagId)
        {
            string mapId = LevelStreamingController.GetFlagMapId(gameObject.scene);
            if (CanMark(flagId) && mapId != null) { _flags.SetLocalFlag(mapId, flagId, true); }
        }

        private bool CanMark(string flagId) => _flags != null && _saves?.IsApplyingLoad == false
            && !string.IsNullOrWhiteSpace(flagId);

        private void BindState()
        {
            if (_flags == null)
            {
                _flags = GameManager.Flags;
                if (_flags != null) { _flags.Changed += ScheduleRefresh; }
            }
            if (_saves == null)
            {
                _saves = GameManager.Saves;
                if (_saves != null) { _saves.Loaded += OnSaveLoaded; }
            }
            ScheduleRefresh();
            Refresh();
        }

        private void ScheduleRefresh() => _refreshPending = true;
        private void OnSaveLoaded(int _) => ScheduleRefresh();

        private void Refresh()
        {
            if (!_refreshPending || _flags == null || _saves?.IsApplyingLoad == true) { return; }
            _refreshPending = false;
            bool met = conditions.IsMet(_flags, LevelStreamingController.GetFlagMapId(gameObject.scene));
            SetActive(activeWhenMet, met);
            SetActive(activeWhenUnmet, !met);
        }

        private void SetActive(GameObject[] targets, bool active)
        {
            foreach (GameObject target in targets ?? Array.Empty<GameObject>())
            {
                if (target != null && target.activeSelf != active && target.scene == gameObject.scene
                    && !transform.IsChildOf(target.transform))
                {
                    target.SetActive(active);
                }
            }
        }
    }
}
