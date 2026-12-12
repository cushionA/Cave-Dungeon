using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>遭遇の途中で演出を出すきっかけ。</summary>
    public enum EncounterCueTrigger : byte
    {
        /// <summary>遭遇の開始からの経過秒数が seconds 以上。</summary>
        Elapsed,
        /// <summary>actors のうち生きている数が count 以下。</summary>
        RemainingActors,
        /// <summary>actors の先頭のキャラの体力の割合が ratio 以下（倒れたら 0）。</summary>
        ActorHealthRatio,
        /// <summary>ボス戦の段階が phase 以上（0 始まり）。</summary>
        BossPhase,
        /// <summary>フラグ flag が立っている。遭遇の開始前に立っていたときは、開始直後に出る。</summary>
        Flag,
    }

    /// <summary>きっかけで出す演出の種類。</summary>
    public enum EncounterCueActionType : byte
    {
        /// <summary>会話データベースの台詞を、操作を止めずに出す。</summary>
        Line,
        /// <summary>キャラのモーション一覧の名前でモーションを再生する。</summary>
        Motion,
        /// <summary>救援の登場: 置いた演出用オブジェクトを有効にし、画面外なら方向を画面端に示す。</summary>
        Arrival,
        /// <summary>効果音を鳴らす。</summary>
        Sound,
    }

    /// <summary>
    /// 遭遇（集団戦・ボス戦）の途中のきっかけに、操作を止めない台詞・モーション・救援の登場・効果音を結び付ける。
    /// 同じきっかけは1回の挑戦で一度だけ出し、やり直すと最初から出す。遭遇が終われば出している途中の演出を止める。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EncounterSession3D))]
    public sealed class EncounterCues3D : MonoBehaviour
    {
        [Serializable]
        public struct CueAction
        {
            public EncounterCueActionType type;
            [Tooltip("Line: 会話データベースの会話タイトル。")]
            public string conversation;
            [Tooltip("Line: 会話のエントリ ID。")]
            public int entryId;
            [Tooltip("Motion: 動かすキャラ。")]
            public CharacterActor3D actor;
            [Tooltip("Motion: キャラのモーション一覧の名前（例: bow）。")]
            public string motionName;
            [Tooltip("Arrival: 有効にする演出用オブジェクト。シスターの召喚の登場演出と同じ Prefab を使う。")]
            public GameObject arrival;
            [Tooltip("Arrival: 画面外のとき、方向を画面端に示す秒数。0 なら示さない。")]
            [Min(0f)] public float markerSeconds;
            [Tooltip("Sound: 鳴らす効果音。")]
            public AudioClip sound;
        }

        [Serializable]
        public sealed class Cue
        {
            [Tooltip("作者向けの名前。")]
            public string label;
            public EncounterCueTrigger trigger;
            [Min(0f)] public float seconds;
            public CharacterActor3D[] actors = Array.Empty<CharacterActor3D>();
            [Min(0)] public int count;
            [Range(0f, 1f)] public float ratio = 0.5f;
            [Min(0)] public int phase;
            public string flag;
            public CueAction[] actions = Array.Empty<CueAction>();
        }

        [SerializeField] private Cue[] cues = Array.Empty<Cue>();
        [Tooltip("Sound の演出を鳴らす、この遭遇専用の AudioSource（効果音チャンネル）。遭遇が終わると止めるので、ほかと共有しない。空なら鳴らさない。")]
        [SerializeField] private AudioSource soundSource;

        private readonly ScriptedMotionTracker _motions = new ScriptedMotionTracker();
        private EncounterSession3D _encounter;
        private BossEncounter3D _boss;
        private bool[] _fired = Array.Empty<bool>();
        private GameObject[] _shownArrivals = Array.Empty<GameObject>();
        private int _shownArrivalCount;
        private bool _hasPlayedSound;
        private float _elapsed;
        private bool _running;
        private uint _attempt;
        private Transform _pointedTarget;

        public float Elapsed => _elapsed;
        /// <summary>今回の挑戦で出したきっかけの数。</summary>
        public int FiredCount
        {
            get
            {
                int fired = 0;
                for (int i = 0; i < _fired.Length; i++) { if (_fired[i]) { fired++; } }
                return fired;
            }
        }
        public int ActiveMotionCount => _motions.ActiveCount;

        private void Awake()
        {
            _encounter = GetComponent<EncounterSession3D>();
            _boss = _encounter as BossEncounter3D;
        }

        private void OnEnable()
        {
            _encounter.Started += OnEncounterStarted;
            _encounter.Ended += OnEncounterEnded;
            if (!_encounter.IsRunning) { return; }
            // 同じ挑戦の途中で再び有効になったときは、出し済みのきっかけを繰り返さない。
            if (_encounter.AttemptVersion == _attempt && _fired.Length == cues.Length) { _running = true; }
            else { OnEncounterStarted(); }
        }

        private void OnDisable()
        {
            _encounter.Started -= OnEncounterStarted;
            _encounter.Ended -= OnEncounterEnded;
            // 無効にしたら出していた演出も消す。同じ挑戦の途中で戻しても、消した演出は出し直さない。
            StopPresentation();
        }

        private void Update()
        {
            if (!_running) { return; }
            if (_fired.Length != cues.Length) { Array.Resize(ref _fired, cues.Length); }
            if (!_encounter.IsRunning)
            {
                StopPresentation();
                return;
            }
            _elapsed += Time.deltaTime;
            for (int i = 0; i < cues.Length; i++)
            {
                if (_fired[i] || cues[i] == null || !IsMet(cues[i])) { continue; }
                _fired[i] = true;
                Fire(cues[i]);
            }
        }

        private void OnEncounterStarted()
        {
            // やり直しのたびに最初から出す。前の挑戦で残った演出は止める。
            StopPresentation();
            if (_fired.Length != cues.Length) { _fired = new bool[cues.Length]; }
            else { Array.Clear(_fired, 0, _fired.Length); }
            _elapsed = 0f;
            _attempt = _encounter.AttemptVersion;
            _running = true;
        }

        private void OnEncounterEnded(ChallengeState _) => StopPresentation();

        private bool IsMet(Cue cue)
        {
            switch (cue.trigger)
            {
                case EncounterCueTrigger.Elapsed:
                    return _elapsed >= cue.seconds;
                case EncounterCueTrigger.RemainingActors:
                    return cue.actors.Length > 0 && CountAlive(cue.actors) <= cue.count;
                case EncounterCueTrigger.ActorHealthRatio:
                    return cue.actors.Length > 0 && HealthRatio(cue.actors[0]) <= cue.ratio;
                case EncounterCueTrigger.BossPhase:
                    return _boss != null && _boss.CurrentPhase >= cue.phase;
                case EncounterCueTrigger.Flag:
                    FlagManager flags = GameManager.Flags;
                    return !string.IsNullOrEmpty(cue.flag) && flags != null && flags.GetGlobalFlag(cue.flag);
                default:
                    return false;
            }
        }

        private static int CountAlive(CharacterActor3D[] actors)
        {
            int alive = 0;
            for (int i = 0; i < actors.Length; i++)
            {
                if (actors[i] != null && actors[i].IsAlive) { alive++; }
            }
            return alive;
        }

        private static float HealthRatio(CharacterActor3D actor)
        {
            if (actor == null || !actor.IsAlive) { return 0f; }
            SoACharaDataDic data = GameManager.Data;
            if (data == null || !data.TryGetValue(actor.Actor.Hash, out int index)) { return 0f; }
            int maxHp = data.GetCharacterVitalLimitsByIndex(index).maxHp;
            return maxHp > 0 ? (float)data.GetCharacterResourcesByIndex(index).currentHp / maxHp : 0f;
        }

        private void Fire(Cue cue)
        {
            for (int i = 0; i < cue.actions.Length; i++)
            {
                CueAction action = cue.actions[i];
                switch (action.type)
                {
                    case EncounterCueActionType.Line:
                        CombatLineDisplay3D display = CombatLineDisplay3D.Active;
                        if (display != null) { display.TryShow(action.conversation, action.entryId, this); }
                        else { Debug.LogWarning($"[EncounterCue] 台詞の表示がシーンにありません（{cue.label}）。", this); }
                        break;
                    case EncounterCueActionType.Motion:
                        ScriptedMotionTracker.PlayResult result = _motions.Play(action.actor, action.motionName, out _, out _);
                        if (result != ScriptedMotionTracker.PlayResult.Started)
                        {
                            Debug.LogWarning($"[EncounterCue] Motion({action.motionName}) を再生できません（{cue.label}）: {result}", this);
                        }
                        break;
                    case EncounterCueActionType.Arrival:
                        ShowArrival(action);
                        break;
                    case EncounterCueActionType.Sound:
                        if (soundSource != null && action.sound != null)
                        {
                            soundSource.PlayOneShot(action.sound);
                            _hasPlayedSound = true;
                        }
                        break;
                }
            }
        }

        private void ShowArrival(CueAction action)
        {
            if (action.arrival == null) { return; }
            // 最初から有効だったものは作者の配置なので、終了時に無効にしない。
            if (!action.arrival.activeSelf && Array.IndexOf(_shownArrivals, action.arrival, 0, _shownArrivalCount) < 0)
            {
                RememberArrival(action.arrival);
            }
            action.arrival.SetActive(true);
            EdgeDirectionMarker3D marker = EdgeDirectionMarker3D.Active;
            if (marker != null && action.markerSeconds > 0f)
            {
                _pointedTarget = action.arrival.transform;
                marker.Point(_pointedTarget, action.markerSeconds);
            }
        }

        private void RememberArrival(GameObject arrival)
        {
            if (_shownArrivalCount == _shownArrivals.Length)
            {
                Array.Resize(ref _shownArrivals, Mathf.Max(4, _shownArrivals.Length * 2));
            }
            _shownArrivals[_shownArrivalCount++] = arrival;
        }

        private void StopPresentation()
        {
            if (!_running && _shownArrivalCount == 0 && _motions.ActiveCount == 0 && !_hasPlayedSound && _pointedTarget == null) { return; }
            _running = false;
            _motions.StopAll();
            // ほかの機能が出した台詞は残し、この遭遇が出した台詞だけを消す。
            CombatLineDisplay3D display = CombatLineDisplay3D.Active;
            if (display != null) { display.Clear(this); }
            EdgeDirectionMarker3D marker = EdgeDirectionMarker3D.Active;
            // 矢印はシーンで共有なので、この遭遇が指したものを指しているときだけ消す。
            if (marker != null && _pointedTarget != null) { marker.Hide(_pointedTarget); }
            _pointedTarget = null;
            for (int i = 0; i < _shownArrivalCount; i++)
            {
                if (_shownArrivals[i] != null) { _shownArrivals[i].SetActive(false); }
                _shownArrivals[i] = null;
            }
            _shownArrivalCount = 0;
            if (_hasPlayedSound && soundSource != null) { soundSource.Stop(); }
            _hasPlayedSound = false;
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(Cue[] testCues, AudioSource testSoundSource = null)
        {
            cues = testCues;
            soundSource = testSoundSource;
            _fired = new bool[cues.Length];
        }
#endif
    }
}
