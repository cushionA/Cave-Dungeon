using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>
    /// 専用シーンのカメラとタイムラインを再生し、終了通知を探索側に返す。
    /// 配役した騎士・シスター・イベントシーンのキャラを立ち位置へ移し、終了時にモーションを終えて戻す。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionEventPlayback3D : MonoBehaviour
    {
        public const string k_KnightRole = "knight";
        public const string k_SisterRole = "sister";

        [Serializable]
        private struct RoleStage
        {
            [Tooltip("Timeline のモーショントラックで指定する役名。")]
            public string role;
            [Tooltip("イベントシーンに置いたキャラ。騎士とシスターは空のままにし、入場側が探索中の本人を割り当てる。")]
            public CharacterActor3D sceneActor;
            [Tooltip("イベントの間に立たせる位置と向き。空なら動かさない。")]
            public Transform standPoint;
            [Tooltip("終了・スキップ後に移す位置。空ならイベント開始前の位置に戻す。")]
            public Transform endPoint;
            [Tooltip("オンなら、この役が不在のときイベントを始めない。オフなら、その役のトラックは何もしないまま続ける。")]
            public bool cancelWhenAbsent;
        }

        private struct Placement
        {
            public CharacterActor3D actor;
            public ActorRef owner;
            public Vector3 position;
            public Quaternion rotation;
            public Transform endPoint;
        }

        [SerializeField] private PlayableDirector director;
        [SerializeField] private Camera eventCamera;
        [SerializeField] private RoleStage[] roles = Array.Empty<RoleStage>();

        private readonly Dictionary<string, CharacterActor3D> _cast = new Dictionary<string, CharacterActor3D>();
        private readonly List<Placement> _placements = new List<Placement>();
        private readonly ScriptedMotionTracker _motions = new ScriptedMotionTracker();

        private VisualElement _backdrop;
        private Button _skip;
        private bool _playing;
        private bool _finishing;
        private int _conversationHolds;
        private bool _pausedForConversation;

        public PlayableDirector Director => director;
        public Camera EventCamera => eventCamera;
        /// <summary>このイベントで始め、まだ実行中のモーションの数。</summary>
        public int ActiveMotionCount => _motions.ActiveCount;
        internal event Action Finished;
        /// <summary>再生中のイベントが終わった（最後まで再生・スキップ・中断）ときに通知する。進行中の会話を終える側が購読する。</summary>
        public event Action PresentationEnded;
        /// <summary>イベントの会話のために Timeline を止めている数。</summary>
        public int ConversationHoldCount => _conversationHolds;
        public bool IsPlaying => _playing;

        internal bool TryBegin()
        {
            if (_playing) { return false; }
            if (!isActiveAndEnabled || director == null || !director.isActiveAndEnabled
                || director.playableAsset == null || eventCamera == null || !eventCamera.gameObject.activeInHierarchy)
            {
                _cast.Clear();
                return false;
            }
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i].cancelWhenAbsent && !TryGetCast(roles[i].role, out _))
                {
                    _cast.Clear();
                    return false;
                }
            }

            _playing = true;
            PlaceCast();
            eventCamera.enabled = true;
            if (TryGetComponent(out UIDocument document))
            {
                VisualElement root = document.rootVisualElement;
                if (root != null)
                {
                    _backdrop = new VisualElement { name = "expedition-event-backdrop", pickingMode = PickingMode.Position };
                    _backdrop.style.position = Position.Absolute;
                    _backdrop.style.left = 0f;
                    _backdrop.style.right = 0f;
                    _backdrop.style.top = 0f;
                    _backdrop.style.bottom = 0f;
                    _skip = new Button(Finish) { name = "expedition-event-skip", text = "スキップ" };
                    _skip.style.position = Position.Absolute;
                    _skip.style.right = 16f;
                    _skip.style.bottom = 16f;
                    _skip.style.minWidth = 104f;
                    _skip.style.minHeight = 36f;
                    _backdrop.Add(_skip);
                    root.Add(_backdrop);
                    _skip.Focus();
                }
            }
            director.stopped += OnDirectorStopped;
            director.time = 0d;
            director.Play();
            return true;
        }

        /// <summary>探索側のキャラを役に割り当てる。不在なら null を渡し、その役のトラックは何もしない。</summary>
        internal void AssignCast(string role, CharacterActor3D actor)
        {
            if (string.IsNullOrEmpty(role) || _playing) { return; }
            if (actor == null) { _cast.Remove(role); }
            else { _cast[role] = actor; }
        }

        /// <summary>役のキャラにモーション一覧の名前でモーションを再生させる。見つからなければ記録だけ残す。</summary>
        internal bool TryPlayRoleMotion(string role, string motionName, out long instanceId, out bool isLoop)
        {
            instanceId = 0;
            isLoop = false;
            // 入場側が始める前（Play On Awake など）のトラックではキャラを動かさない。
            if (!_playing) { return false; }
            if (!TryGetCast(role, out CharacterActor3D actor))
            {
                // 宣言済みの役の不在（消滅中のシスターなど）は、トラックを何もしないまま続ける。
                if (!IsDeclaredRole(role)) { Debug.LogWarning($"[Event] 役 '{role}' が配役されていません。", this); }
                return false;
            }
            ScriptedMotionTracker.PlayResult result = _motions.Play(actor, motionName, out instanceId, out isLoop);
            if (result == ScriptedMotionTracker.PlayResult.Started) { return true; }
            Debug.LogWarning($"[Event] Motion({motionName}) を役 '{role}'（{actor.name}）で再生できません: {result}", this);
            return false;
        }

        /// <summary>役のキャラの Transform を返す。会話の話し手・聞き手に使う。</summary>
        public bool TryGetCastTransform(string role, out Transform cast)
        {
            cast = null;
            if (!_playing || !TryGetCast(role, out CharacterActor3D actor)) { return false; }
            cast = actor.transform;
            return true;
        }

        /// <summary>
        /// 会話の間、Timeline を止める。最初の保持で再生中なら一時停止し、最後の解放で再開する。
        /// イベントの再生中でなければ false を返す。
        /// </summary>
        public bool TryHoldForConversation()
        {
            if (!_playing || director == null) { return false; }
            if (_conversationHolds++ == 0 && director.state == PlayState.Playing)
            {
                director.Pause();
                _pausedForConversation = true;
            }
            return true;
        }

        /// <summary>会話の保持を外す。最後の保持なら、会話のために止めた Timeline を続きから再開する。</summary>
        public void ReleaseConversationHold()
        {
            if (_conversationHolds == 0) { return; }
            if (--_conversationHolds != 0) { return; }
            bool resume = _pausedForConversation;
            _pausedForConversation = false;
            if (resume && _playing && director != null) { director.Resume(); }
        }

        /// <summary>このイベントで始めたモーションを、ループなら終える。</summary>
        internal bool StopRoleMotion(long instanceId) => _motions.StopInstance(instanceId);

        public void Finish()
        {
            if (_playing) { _finishing = true; }
        }

        private void OnDirectorStopped(PlayableDirector _) => Finish();

        private void LateUpdate()
        {
            // Timeline 通知の評価中は Director を停止せず、フレーム内の評価完了を待つ。
            if (!_finishing) { return; }
            _finishing = false;
            Finished?.Invoke();
        }

        private void OnDisable() => EndPresentation();

        internal void EndPresentation()
        {
            if (!_playing) { return; }
            _playing = false;
            _finishing = false;
            _conversationHolds = 0;
            _pausedForConversation = false;
            _motions.StopAll();
            RestoreCast();
            if (_skip != null)
            {
                _skip.clicked -= Finish;
                _skip = null;
            }
            _backdrop?.RemoveFromHierarchy();
            _backdrop = null;
            if (director != null)
            {
                director.stopped -= OnDirectorStopped;
                director.Stop();
            }
            if (eventCamera != null) { eventCamera.enabled = false; }
            PresentationEnded?.Invoke();
        }

        private bool TryGetCast(string role, out CharacterActor3D actor)
        {
            actor = null;
            if (string.IsNullOrEmpty(role)) { return false; }
            if (_cast.TryGetValue(role, out actor) && actor != null && actor.IsAlive) { return true; }
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i].role == role && roles[i].sceneActor != null && roles[i].sceneActor.IsAlive)
                {
                    actor = roles[i].sceneActor;
                    return true;
                }
            }
            actor = null;
            return false;
        }

        private bool IsDeclaredRole(string role)
        {
            if (role == k_KnightRole || role == k_SisterRole) { return true; }
            for (int i = 0; i < roles.Length; i++)
            {
                if (roles[i].role == role) { return true; }
            }
            return false;
        }

        private void PlaceCast()
        {
            _placements.Clear();
            for (int i = 0; i < roles.Length; i++)
            {
                RoleStage stage = roles[i];
                if (stage.standPoint == null || !TryGetCast(stage.role, out CharacterActor3D actor)) { continue; }
                // 両方とも RequireComponent で付くが、Awake 前で参照がないキャラは動かさずに続ける。
                if (actor.Motor == null || actor.Body == null) { continue; }
                actor.transform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
                _placements.Add(new Placement
                {
                    actor = actor, owner = actor.Actor, position = position, rotation = rotation, endPoint = stage.endPoint,
                });
                stage.standPoint.GetPositionAndRotation(out Vector3 standPosition, out Quaternion standRotation);
                ExpeditionSavePoint3D.PlaceKnight(actor, standPosition, standRotation);
            }
        }

        private void RestoreCast()
        {
            for (int i = 0; i < _placements.Count; i++)
            {
                Placement placement = _placements[i];
                // 破棄・再登録されたキャラは動かさない。
                if (placement.actor == null || placement.actor.Actor != placement.owner) { continue; }
                if (placement.endPoint != null)
                {
                    placement.endPoint.GetPositionAndRotation(out Vector3 endPosition, out Quaternion endRotation);
                    ExpeditionSavePoint3D.PlaceKnight(placement.actor, endPosition, endRotation);
                }
                else { ExpeditionSavePoint3D.PlaceKnight(placement.actor, placement.position, placement.rotation); }
            }
            _placements.Clear();
            _cast.Clear();
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(PlayableDirector testDirector, Camera testCamera)
        {
            director = testDirector;
            eventCamera = testCamera;
        }

        internal void AddRoleForTest(string role, CharacterActor3D sceneActor, Transform standPoint, Transform endPoint,
            bool cancelWhenAbsent = false)
        {
            RoleStage[] next = new RoleStage[roles.Length + 1];
            Array.Copy(roles, next, roles.Length);
            next[roles.Length] = new RoleStage
            {
                role = role, sceneActor = sceneActor, standPoint = standPoint, endPoint = endPoint, cancelWhenAbsent = cancelWhenAbsent,
            };
            roles = next;
        }
#endif
    }
}
