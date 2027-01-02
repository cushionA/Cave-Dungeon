using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>配置した物体の有効状態に、そのシーンの進行条件を反映する。</summary>
    [DefaultExecutionOrder(-90)]
    [DisallowMultipleComponent]
    public sealed partial class ExpeditionFlagState3D : MonoBehaviour
    {
        [AutoStaticsCleanup]
        private static readonly HashSet<ExpeditionFlagState3D> s_Hints = new();

        [SerializeField] private FlagConditionSet conditions;
        [SerializeField, Tooltip("任意。保存された操作条件を IsOn に反映する常時表示のモデル。")]
        private Animator signalAnimator;
        [SerializeField] private GameObject[] activeWhenMet = Array.Empty<GameObject>();
        [SerializeField] private GameObject[] activeWhenUnmet = Array.Empty<GameObject>();
        [SerializeField, Min(0f), Tooltip("周囲に操作対象がないときに案内する距離。0なら案内しない。")]
        private float hintRadius;
        [SerializeField] private string hintWhenMet;
        [SerializeField] private string hintWhenUnmet;

        private FlagManager _flags;
        private SaveManager _saves;
        private bool _refreshPending;
        private string _hint;

        private void OnEnable()
        {
            if (hintRadius > 0f && float.IsFinite(hintRadius)) { s_Hints.Add(this); }
            BindState();
        }
        private void Start() => BindState();
        private void LateUpdate() => Refresh();

        private void OnDisable()
        {
            s_Hints.Remove(this);
            _hint = null;
            if (_flags != null) { _flags.Changed -= ScheduleRefresh; }
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _flags = null;
            _saves = null;
        }

        internal static string NearbyHint(CharacterActor3D knight)
        {
            float nearest = float.PositiveInfinity;
            string hint = null;
            foreach (ExpeditionFlagState3D state in s_Hints)
            {
                if (state == null || string.IsNullOrWhiteSpace(state._hint)) { continue; }
                float distance = (state.transform.position - knight.Motor.FeetPosition).sqrMagnitude;
                if (distance >= nearest || distance > state.hintRadius * state.hintRadius
                    || !LevelStreamingController.CanUseExpeditionScene(knight.gameObject.scene, state.gameObject.scene)) { continue; }
                nearest = distance;
                hint = state._hint;
            }
            return hint;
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
            if (signalAnimator != null && signalAnimator.isActiveAndEnabled && signalAnimator.gameObject.scene == gameObject.scene)
            {
                signalAnimator.SetBool("IsOn", met);
            }
            _hint = met ? hintWhenMet : hintWhenUnmet;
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
