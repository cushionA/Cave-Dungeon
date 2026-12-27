using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Game.Runtime
{
    [RequireComponent(typeof(Animator))]
    public class CharacterAnimationController : MonoBehaviour
    {
        private sealed class MotionLayer
        {
            public long instanceId;
            public int inputIndex = -1;
            public int animatorLayer;
            public int priority;
            public float blendStartElapsed;
            public float blendDuration;
            public float weight;
            public AvatarMask mask;
            public AnimationClip clip;
            public AnimationClipPlayable playable;
        }

        private readonly Dictionary<long, MotionLayer> _layers = new Dictionary<long, MotionLayer>();
        private readonly List<MotionLayer> _orderedLayers = new List<MotionLayer>();
        private Animator _animator;
        private EquipmentStanceOverrides _stance;
        private AnimationBridge _bridge;
        private int _ownerHash;
        private ActorRef _spatialActor;
        private CharacterActor3D _spatialOwner;
        private bool _isInitialized;
        private bool _started;
        private bool _rebindOnEnable;
        private PlayableGraph _graph;
        private AnimationPlayableOutput _output;
        private AnimationClipPlayable _deathPose;
        private AnimationLayerMixerPlayable _mixer;
        private AnimatorControllerPlayable _baseController;

        public AnimationBridge Bridge => _bridge;
        public int ActiveMotionCount => _layers.Count;
        public bool HasActiveGraph => _graph.IsValid();
#if UNITY_EDITOR
        internal int MixerCreationCount { get; private set; }
#endif

        private void Awake()
        {
            _animator = GetComponent<Animator>();
            _bridge = new AnimationBridge();
        }

        private void Start()
        {
            _started = true;
            GameLoop.RegisterFrame(this);
        }

        private void OnEnable()
        {
            if (_rebindOnEnable)
            {
                _rebindOnEnable = false;
                if (_animator.isActiveAndEnabled && _animator.runtimeAnimatorController != null) { _animator.Rebind(); }
            }
            if (_started) { GameLoop.RegisterFrame(this); }
        }

        private void OnDisable()
        {
            GameLoop.UnregisterFrame(this);
            ReleaseGraph();
            ClearStance();
        }

        private void OnDestroy()
        {
            GameLoop.UnregisterFrame(this);
            ReleaseGraph();
        }

        public void Initialize(int ownerHash)
        {
            _ownerHash = ownerHash;
            _isInitialized = true;
        }

        internal void Initialize3D(CharacterActor3D owner, ActorRef actor)
        {
            if (_spatialActor.IsValid && (_spatialOwner != owner || _spatialActor != actor))
            {
                Release3D(_spatialOwner, _spatialActor);
            }
            _spatialOwner = owner;
            _spatialActor = actor;
            Initialize(actor.Hash);
        }

        internal void Release3D(CharacterActor3D owner, ActorRef actor)
        {
            if (_spatialOwner != owner || _spatialActor != actor) { return; }
            ReleaseGraph();
            ClearStance();
            _bridge?.ApplyExecutionState(default);
            _spatialOwner = null;
            _spatialActor = default;
            _isInitialized = false;
            _ownerHash = 0;
        }

        internal void ResetForReuse()
        {
            // パラメータ、未消費トリガー、購読者は前の個体だけに属する。
            _bridge = new AnimationBridge();
            _rebindOnEnable = true;
        }

        internal void ApplyStance(in EquipmentStance3D slots, in EquipmentStance3D desired)
        {
            // 攻撃などの再生中はグラフを保ち、終了後の装備同期で最新の構えを使う。
            if (!isActiveAndEnabled || _animator == null || _graph.IsValid()) { return; }
            if (_stance != null && _animator.runtimeAnimatorController != _stance.Controller) { ClearStance(); }
            if (_stance == null)
            {
                if (desired.IsEmpty || _animator.runtimeAnimatorController == null) { return; }
                _stance = new EquipmentStanceOverrides(_animator.runtimeAnimatorController);
                _stance.Apply(slots, desired);
                _animator.runtimeAnimatorController = _stance.Controller;
                ApplyStoredParameters();
                // 攻撃用グラフの終了と初回の切替が同じフレームでも、前の武器の姿勢を残さない。
                if (_animator.isActiveAndEnabled) { _animator.Update(0f); }
                return;
            }
            _stance.Apply(slots, desired);
        }

        internal void ClearStance()
        {
            if (_stance == null) { return; }
            _stance.Release(_animator);
            _stance = null;
        }

        public void SetExecutionState(AnimationStateData state)
        {
            if (_bridge == null) { return; }
            _bridge.ApplyExecutionState(state);
            SyncToSoA();
        }

        public bool HasMotion(long instanceId) => _layers.ContainsKey(instanceId);

        /// <summary>旧呼出向けの変換入口。共有実行器は登録済みの表示snapshotを渡す。</summary>
        public void Present(in ActionExecution execution, MotionDefinition asset, in MotionInfo snapshot)
        {
            Present(execution, MotionPresentationData.Capture(asset, snapshot));
        }

        public void Present(in ActionExecution execution, in MotionPresentationData presentation)
            => Present(execution, presentation, retimeToPhase: false);

        internal void Present3D(in ActionExecution execution, in MotionPresentationData presentation)
            => Present(execution, presentation, retimeToPhase: true);

        internal void PresentBodyClip(in ActionExecution execution, AnimationClip clip)
        {
            float duration = execution.definition.durationMode == ActionDurationMode.Fixed && execution.definition.duration > 0f
                ? execution.definition.duration : clip.length;
            ActionExecution sample = execution;
            sample.phase = AnimationPhase.Active;
            sample.normalizedTime = duration > 0f ? Mathf.Clamp01(execution.elapsed / duration) : 1f;
            Present3D(sample, MotionPresentationData.Capture(null, new MotionInfo { activeClip = clip }));
        }

        internal void HoldDeathPose(ActorRef owner, AnimationClip clip)
        {
            if (_spatialActor != owner || !isActiveAndEnabled || _animator == null || !_animator.isActiveAndEnabled
                || _deathPose.IsValid()) { return; }
            ReleaseGraph();
            EnsureGraph();
            _deathPose = AnimationClipPlayable.Create(_graph, clip);
            _deathPose.SetTime(clip.length);
            _deathPose.SetSpeed(0d);
            _output.SetSourcePlayable(_deathPose);
            _graph.Evaluate(0f);
        }

        internal void ReleaseDeathPose()
        {
            if (_deathPose.IsValid()) { ReleaseGraph(); }
        }

        private void Present(in ActionExecution execution, in MotionPresentationData presentation, bool retimeToPhase)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }
            AnimationClip clip = SelectClip(execution, presentation.Motion);
            bool holdAnticipation = retimeToPhase && execution.phase == AnimationPhase.Charging && clip == null;
            if (holdAnticipation) { clip = presentation.Motion.preMotionClip; }
            if (clip == null || (retimeToPhase && !_animator.isActiveAndEnabled))
            {
                EndExecution(execution.instanceId);
                return;
            }

            EnsureGraph();
            bool rebuild = false;
            if (!_layers.TryGetValue(execution.instanceId, out MotionLayer layer))
            {
                layer = new MotionLayer
                {
                    instanceId = execution.instanceId,
                    blendStartElapsed = execution.elapsed - execution.phaseElapsed,
                };
                _layers.Add(execution.instanceId, layer);
                rebuild = true;
            }

            int animatorLayer = presentation.AnimatorLayer;
            AvatarMask mask = presentation.Mask;
            if (layer.animatorLayer != animatorLayer || layer.priority != execution.definition.priority || layer.mask != mask)
            {
                layer.animatorLayer = animatorLayer;
                layer.priority = execution.definition.priority;
                layer.mask = mask;
                rebuild = true;
            }
            if (layer.clip != clip)
            {
                DestroyClip(layer);
                layer.clip = clip;
                layer.playable = AnimationClipPlayable.Create(_graph, clip);
                layer.playable.SetSpeed(0d);
                layer.playable.SetDuration(double.MaxValue);
                if (!retimeToPhase) { layer.blendStartElapsed = execution.elapsed - execution.phaseElapsed; }
                layer.blendDuration = presentation.BlendDuration;
                rebuild = true;
            }

            bool loop = execution.phase == AnimationPhase.Charging || (execution.phase == AnimationPhase.Active
                && (presentation.Loop || execution.definition.endMode == ActionEndMode.Held));
            double phaseTime = System.Math.Max(0d, execution.phaseElapsed);
            double clipTime = holdAnticipation ? clip.length
                : loop && clip.length > 0f ? phaseTime % clip.length
                : retimeToPhase ? execution.normalizedTime * clip.length
                : System.Math.Min(phaseTime, clip.length);
            layer.playable.SetTime(clipTime);
            // 3Dでは命中・発射・消費のポーズが始まる有効区間から、復帰までウェイトを保つ。
            bool blendIn = layer.blendDuration > 0f && (!retimeToPhase || execution.phase == AnimationPhase.Anticipation);
            layer.weight = blendIn
                ? Mathf.Clamp01((execution.elapsed - layer.blendStartElapsed) / layer.blendDuration) : 1f;

            if (rebuild)
            {
                RebuildMixer();
            }
            _mixer.SetInputWeight(layer.inputIndex, layer.weight);
        }

        public void EndExecution(long instanceId)
        {
            if (!_layers.TryGetValue(instanceId, out MotionLayer layer))
            {
                return;
            }
            DestroyClip(layer);
            _layers.Remove(instanceId);
            if (_layers.Count == 0)
            {
                ReleaseGraph();
            }
            else
            {
                RebuildMixer();
            }
        }

        public void TickFrame()
        {
            if (_spatialOwner != null && _spatialOwner.Actor == _spatialActor)
            {
                _spatialOwner.UpdateMotionParameters(this, _animator);
            }
            if (_bridge.IsDirty)
            {
                ApplyParameters();
                _bridge.ClearDirty();
            }
            SyncToSoA();
        }

        private void EnsureGraph()
        {
            if (_graph.IsValid())
            {
                return;
            }
            _graph = PlayableGraph.Create("CharacterMotions");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _output = AnimationPlayableOutput.Create(_graph, "CharacterMotions", _animator);
            if (_animator.runtimeAnimatorController != null)
            {
                _baseController = AnimatorControllerPlayable.Create(_graph, _animator.runtimeAnimatorController);
                ApplyStoredParameters();
            }
            _graph.Play();
        }

        private void RebuildMixer()
        {
            AnimationLayerMixerPlayable previous = _mixer;
            if (previous.IsValid())
            {
                for (int i = 0; i < previous.GetInputCount(); i++)
                {
                    _graph.Disconnect(previous, i);
                }
            }

            _orderedLayers.Clear();
            foreach (MotionLayer layer in _layers.Values)
            {
                _orderedLayers.Add(layer);
            }
            _orderedLayers.Sort(CompareLayers);

            _mixer = AnimationLayerMixerPlayable.Create(_graph, _orderedLayers.Count + 1);
#if UNITY_EDITOR
            MixerCreationCount++;
#endif
            if (_baseController.IsValid())
            {
                _graph.Connect(_baseController, 0, _mixer, 0);
                _mixer.SetInputWeight(0, 1f);
            }
            for (int i = 0; i < _orderedLayers.Count; i++)
            {
                MotionLayer layer = _orderedLayers[i];
                layer.inputIndex = i + 1;
                _graph.Connect(layer.playable, 0, _mixer, layer.inputIndex);
                _mixer.SetInputWeight(layer.inputIndex, layer.weight);
                if (layer.mask != null)
                {
                    _mixer.SetLayerMaskFromAvatarMask((uint)layer.inputIndex, layer.mask);
                }
            }
            _output.SetSourcePlayable(_mixer);
            if (previous.IsValid())
            {
                _graph.DestroyPlayable(previous);
            }
        }

        private static int CompareLayers(MotionLayer first, MotionLayer second)
        {
            int order = first.animatorLayer.CompareTo(second.animatorLayer);
            if (order != 0) { return order; }
            order = first.priority.CompareTo(second.priority);
            return order != 0 ? order : first.instanceId.CompareTo(second.instanceId);
        }

        private void DestroyClip(MotionLayer layer)
        {
            if (layer.inputIndex >= 0 && _mixer.IsValid() && layer.inputIndex < _mixer.GetInputCount())
            {
                _graph.Disconnect(_mixer, layer.inputIndex);
            }
            if (layer.playable.IsValid())
            {
                _graph.DestroyPlayable(layer.playable);
            }
            layer.playable = default;
            layer.inputIndex = -1;
        }

        private void ReleaseGraph()
        {
            if (_graph.IsValid())
            {
                _graph.Destroy();
                if (_spatialActor.IsValid && _animator != null && _animator.isActiveAndEnabled)
                {
                    _animator.Rebind();
                }
            }
            _layers.Clear();
            _orderedLayers.Clear();
            _graph = default;
            _mixer = default;
            _baseController = default;
            _output = default;
            _deathPose = default;
            ApplyStoredParameters();
        }

        private void ApplyStoredParameters()
        {
            bool hasController = _baseController.IsValid();
            if (!hasController && (_animator == null || _animator.runtimeAnimatorController == null))
            {
                return;
            }
            foreach (KeyValuePair<int, float> pair in _bridge.Floats)
            {
                if (hasController) { _baseController.SetFloat(pair.Key, pair.Value); }
                else { _animator.SetFloat(pair.Key, pair.Value); }
            }
            foreach (KeyValuePair<int, bool> pair in _bridge.Bools)
            {
                if (hasController) { _baseController.SetBool(pair.Key, pair.Value); }
                else { _animator.SetBool(pair.Key, pair.Value); }
            }
            foreach (KeyValuePair<int, int> pair in _bridge.Ints)
            {
                if (hasController) { _baseController.SetInteger(pair.Key, pair.Value); }
                else { _animator.SetInteger(pair.Key, pair.Value); }
            }
        }

        private void ApplyParameters()
        {
            bool hasController = _baseController.IsValid();
            bool hasAnimatorController = _animator.runtimeAnimatorController != null;
            foreach (int hash in _bridge.DirtyFloats)
            {
                if (hasController) { _baseController.SetFloat(hash, _bridge.GetFloat(hash)); }
                else if (hasAnimatorController) { _animator.SetFloat(hash, _bridge.GetFloat(hash)); }
            }
            foreach (int hash in _bridge.DirtyBools)
            {
                if (hasController) { _baseController.SetBool(hash, _bridge.GetBool(hash)); }
                else if (hasAnimatorController) { _animator.SetBool(hash, _bridge.GetBool(hash)); }
            }
            foreach (int hash in _bridge.DirtyInts)
            {
                if (hasController) { _baseController.SetInteger(hash, _bridge.GetInt(hash)); }
                else if (hasAnimatorController) { _animator.SetInteger(hash, _bridge.GetInt(hash)); }
            }
            foreach (int trigger in _bridge.PendingTriggers)
            {
                if (hasController) { _baseController.SetTrigger(trigger); }
                else if (hasAnimatorController) { _animator.SetTrigger(trigger); }
            }
            _bridge.ConsumeAllTriggers();
        }

        private static AnimationClip SelectClip(in ActionExecution execution, in MotionInfo motion)
        {
            switch (execution.phase)
            {
                case AnimationPhase.Anticipation: return motion.preMotionClip;
                case AnimationPhase.Charging: return motion.chargeLoopClip;
                case AnimationPhase.Active:
                    return execution.fullyCharged && motion.chargedActiveClip != null
                        ? motion.chargedActiveClip : motion.activeClip;
                case AnimationPhase.Recovery: return motion.recoveryClip;
                default: return null;
            }
        }

        private void SyncToSoA()
        {
            if (_isInitialized && GameManager.IsCharacterValid(_ownerHash)
                && (!_spatialActor.IsValid || (_spatialOwner != null && _spatialOwner.Actor == _spatialActor)))
            {
                GameManager.Data.GetAnimationState(_ownerHash) = _bridge.CurrentState;
            }
        }
    }
}
