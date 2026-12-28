using System.Collections.Generic;
using Game.Core;
using UnityEngine.Pool;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>訓練の操作地点から指定集団戦と増援の編成画面を開く。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionReinforcementDrill3D : MonoBehaviour
    {
        [SerializeField] private EncounterSession3D encounter;
        [SerializeField] private ExpeditionSquadPanel squadPanel;
        [SerializeField] private GameObject trainingOpponent;
        [SerializeField] private string requiredSpeciesId;
        [SerializeField] private NpcInteraction3D musterPost;
        [SerializeField] private NpcInteraction3D retreatPost;
        [SerializeField] private ChallengeDefinition timeAttack;

        private bool _openedPanel;
        private Vector3 _startPosition;
        private Quaternion _startRotation;
        private CharacterActor3D _opponent;
        private DrillChallengeView _view;
        private SaveManager _saves;
        private ulong _slotRevision;
        private ulong _loadRevision;
        private bool _timing;
        private bool _withdrawing;

        internal bool IsTraining => isActiveAndEnabled && encounter != null && encounter.IsRunning;
        internal bool HasRequiredAlly => GameManager.ExpeditionAid?.IsUnlocked(requiredSpeciesId) == true;

        private bool IsCurrent => _saves != null && _saves == GameManager.Saves && !_saves.IsApplyingLoad
            && _slotRevision == _saves.ActiveSlotRevision && _loadRevision == _saves.LoadRevision
            && gameObject.scene == SceneManager.GetActiveScene();

        private void Awake()
        {
            if (musterPost != null) { musterPost.BindDrill(this, retreat: false); }
            if (retreatPost != null) { retreatPost.BindDrill(this, retreat: true); }
            if (trainingOpponent == null) { return; }
            _opponent = trainingOpponent.GetComponent<CharacterActor3D>();
            _startPosition = trainingOpponent.transform.localPosition;
            _startRotation = trainingOpponent.transform.localRotation;
        }

        private void OnEnable()
        {
            if (encounter != null) { encounter.Ended += OnEncounterEnded; }
        }

        private void OnDisable()
        {
            if (encounter != null)
            {
                encounter.Ended -= OnEncounterEnded;
                if (encounter.IsRunning) { encounter.AbortEncounter(); }
            }
            CloseDrill();
            ForgetChallenge();
        }

        private void LateUpdate()
        {
            if (_view == null) { return; }
            if (!IsCurrent || squadPanel == null)
            {
                bool abort = _timing;
                ForgetChallenge();
                if (abort && encounter != null) { encounter.AbortEncounter(); }
                return;
            }
            if (_timing && encounter != null && _opponent != null)
            {
                _view.UpdateClock(timeAttack.TimeLimit - encounter.ElapsedTime, _opponent.IsAlive);
            }
        }

        public void Open()
        {
            Scene scene = gameObject.scene;
            if (!isActiveAndEnabled || !scene.isLoaded || scene != SceneManager.GetActiveScene()
                || encounter == null || encounter.gameObject.scene != scene || !encounter.IsGroupBattle
                || squadPanel == null || squadPanel.gameObject.scene != scene
                || !squadPanel.TryGetComponent(out UIDocument document)
                || document.panelSettings == null || document.visualTreeAsset == null
                || GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad == null
                || !HasRequiredAlly) { return; }

            if (!encounter.IsRunning) { encounter.TryStartEncounter(); }
            if (!encounter.IsRunning) { return; }

            if (trainingOpponent != null) { trainingOpponent.SetActive(true); }
            if (!encounter.IsRunning) { return; }

            _openedPanel = true;
            document.enabled = true;
            squadPanel.enabled = true;
            squadPanel.gameObject.SetActive(true);
            squadPanel.Refresh();

            if (_timing || !(encounter is EncounterGoal3D) || _opponent == null || musterPost == null
                || timeAttack == null || timeAttack.ChallengeTypeValue != ChallengeType.TimeAttack
                || !(timeAttack.TimeLimit > 0f) || string.IsNullOrWhiteSpace(timeAttack.ChallengeId)
                || document.rootVisualElement?.Q<Button>("drill-time-attack") == null) { return; }

            CharacterActor3D player = encounter.ActiveKnight;
            if (player == null || !musterPost.CanInteract(player.Actor.Hash)) { return; }
            ForgetChallenge();
            _saves = GameManager.Saves;
            _slotRevision = _saves.ActiveSlotRevision;
            _loadRevision = _saves.LoadRevision;
            GameManager.Challenges.UnlockChallenge(timeAttack.ChallengeId);
            player.TryGetComponent(out PlayerCharacterInput3D input);
            _view = new DrillChallengeView(document.rootVisualElement, this, input);
            _view.ShowSelection(timeAttack, GameManager.Leaderboard.GetBestRecord(timeAttack.ChallengeId));
        }

        internal void StartTimeAttack()
        {
            if (_timing || !IsCurrent || !_openedPanel || squadPanel == null || !squadPanel.isActiveAndEnabled
                || !(encounter is EncounterGoal3D goal) || _opponent == null || timeAttack == null
                || !HasRequiredAlly
                || !GameManager.Challenges.IsUnlocked(timeAttack.ChallengeId)) { return; }

            CharacterActor3D player = encounter.ActiveKnight;
            if (player == null || musterPost == null || !musterPost.CanInteract(player.Actor.Hash))
            {
                _view.RequireStartPoint();
                return;
            }

            if (HasPriorAttack(player))
            {
                _view.RequireAttackEnd();
                return;
            }

            // 通常訓練の残りHPや増援を引き継いで開始位置・撃破タイムを短縮できないようにする。
            encounter.AbortEncounter();
            if (!IsCurrent || _opponent == null || !isActiveAndEnabled) { return; }
            trainingOpponent.transform.SetLocalPositionAndRotation(_startPosition, _startRotation);
            trainingOpponent.SetActive(true);
            if (!goal.TryStartTimeAttack(player, _opponent, timeAttack))
            {
                trainingOpponent.SetActive(false);
                return;
            }
            _timing = true;
            _view.ShowClock();
            _view.UpdateClock(timeAttack.TimeLimit, true);
        }

        private bool HasPriorAttack(CharacterActor3D player)
        {
            if (player.TryGetComponent(out PlayerCharacterInput3D input) && input.HasQueuedAttack) { return true; }
            if (GameManager.Projectiles3D != null && GameManager.Projectiles3D.HasPendingImpactOnRespawn(_opponent))
            {
                return true;
            }

            // 仲間の攻撃も撃破条件を満たす。入力済みの攻撃を消さず、通常訓練側で最後まで解決する。
            SoACharaDataDic data = GameManager.Data;
            CharacterBelong side = data.GetFlags(player.Actor.Hash).Belong;
            using (ListPool<int>.Get(out List<int> hashes))
            {
                data.GetAllHashes(hashes);
                foreach (int hash in hashes)
                {
                    if (data.GetManaged(hash) is not CharacterActor3D actor
                        || !LevelStreamingController.CanUseExpeditionScene(actor.gameObject.scene, gameObject.scene)
                        || (actor != player && AttackTargetRules.GetRelation(side, data.GetFlags(hash).Belong, false)
                            != AttackTargetRelation.Friendly)) { continue; }
                    if (GameManager.Actions.Execution.HasPendingAttack(actor.Actor)) { return true; }
                }
            }
            return false;
        }

        public void Withdraw()
        {
            if (!isActiveAndEnabled || encounter == null) { return; }
            _withdrawing = true;
            try { encounter.AbortEncounter(); }
            finally { _withdrawing = false; }
        }

        private void OnEncounterEnded(ChallengeState state)
        {
            bool record = _timing && IsCurrent;
            _timing = false;
            CloseDrill();
            if (!record || !IsCurrent) { return; }

            ChallengeResult result = encounter.Result;
            LeaderboardManager leaderboard = GameManager.Leaderboard;
            result.isNewRecord = leaderboard.UpdateRecord(result);
            string outcome = state == ChallengeState.Completed ? "突破成功"
                : _withdrawing ? "退出" : result.clearTime >= timeAttack.TimeLimit ? "時間切れ" : "挑戦失敗";
            _view.ShowResult(result, leaderboard.GetBestRecord(result.challengeId), outcome);
        }

        private void ForgetChallenge()
        {
            _timing = false;
            _view?.Dispose();
            _view = null;
            _saves = null;
        }

        private void CloseDrill()
        {
            _view?.Hide();
            if (trainingOpponent != null) { trainingOpponent.SetActive(false); }
            if (_openedPanel && squadPanel != null) { squadPanel.Close(); }
            _openedPanel = false;
        }
    }
}
