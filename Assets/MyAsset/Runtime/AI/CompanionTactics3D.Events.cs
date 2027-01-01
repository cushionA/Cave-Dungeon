// シスターが知った出来事（被弾・撃破・状態異常など）を記録し、戦術の「イベント」条件に渡す partial（#331）。
using System;
using Game.Core;
using R3;
using UnityEngine;

namespace Game.Runtime
{
    internal sealed partial class CompanionTactics3D
    {
        private readonly AIEventLog _eventLog = new AIEventLog();
        private ulong _eventLogLoadRevision;
        private IDisposable _statusApplied;

        /// <summary>出来事の記録を読む側から見た、陣営・最大HP・知覚。</summary>
        internal readonly struct EventSubjects : IAIEventSubjects
        {
            private readonly CompanionTactics3D _tactics;

            public EventSubjects(CompanionTactics3D tactics) => _tactics = tactics;

            public ActorRef ProtectedPlayer => _tactics != null && _tactics._knight != null ? _tactics._knight.Actor : default;

            public bool TryGetBelong(ActorRef actor, out CharacterBelong belong)
            {
                belong = default;
                SoACharaDataDic data = GameManager.Data;
                if (GameManager.Actors?.IsCurrent(actor) != true || data == null || !data.TryGetValue(actor.Hash, out int index)) { return false; }
                belong = data.GetCharacterFlagsByIndex(index).Belong;
                return true;
            }

            public bool TryGetMaxHp(ActorRef actor, out int maxHp)
            {
                maxHp = 0;
                SoACharaDataDic data = GameManager.Data;
                if (GameManager.Actors?.IsCurrent(actor) != true || data == null || !data.TryGetValue(actor.Hash, out int index)) { return false; }
                maxHp = data.GetCharacterVitalLimitsByIndex(index).maxHp;
                return true;
            }

            public bool Perceives(ActorRef subject) => _tactics != null && _tactics.PerceivesEvent(subject);
        }

        private void InitializeEvents()
        {
            _eventLog.Reset(_ownerRef);
            _eventLogLoadRevision = _saves.LoadRevision;
            _events.OnDamageDealtEvent += RecordHitEvent;
            _events.OnCharacterDeathResolvedEvent += RecordDeathEvent;
            _statusApplied = _events.OnStatusEffectApplied.Subscribe(RecordStatusEvent);
        }

        private void DisposeEvents()
        {
            _events.OnDamageDealtEvent -= RecordHitEvent;
            _events.OnCharacterDeathResolvedEvent -= RecordDeathEvent;
            _statusApplied?.Dispose();
            _statusApplied = null;
        }

        /// <summary>戦術が参照する出来事の種類だけを記録する。</summary>
        private void SetEventInterest(in CompanionAIConfig config) =>
            _eventLog.SetInterest(AIEventKinds.InterestOf(config.modes, config.modeTransitionRules));

        /// <summary>観測の時刻で数えられるよう、記録を判断前の観測に渡す。ロード前の出来事は引き継がない。</summary>
        private void PublishEventLog()
        {
            if (!CanRecordEvents()) { return; }
            _observation.SetEventLog(_eventLog);
        }

        private bool CanRecordEvents()
        {
            if (_saves.IsApplyingLoad) { return false; }
            if (_eventLogLoadRevision != _saves.LoadRevision)
            {
                _eventLog.Reset(_ownerRef);
                _eventLogLoadRevision = _saves.LoadRevision;
            }
            return _eventLog.Interest != 0u;
        }

        private void RecordHitEvent(DamageResult hit, int _, int __)
        {
            if (!CanRecordEvents()) { return; }
            EventSubjects subjects = new EventSubjects(this);
            AIEventProjection.ProjectHit(_eventLog, hit, Time.fixedTime, ref subjects);
        }

        private void RecordDeathEvent(ActorDeathEvent death)
        {
            if (!CanRecordEvents()) { return; }
            EventSubjects subjects = new EventSubjects(this);
            AIEventProjection.ProjectDeath(_eventLog, death.Dead, death.Killer, Time.fixedTime, ref subjects);
        }

        private void RecordStatusEvent((int targetHash, StatusEffectId effectId) applied)
        {
            ActorRegistry actors = GameManager.Actors;
            if (!CanRecordEvents() || actors == null || !actors.TryGet(applied.targetHash, out ActorRef target)) { return; }
            EventSubjects subjects = new EventSubjects(this);
            AIEventProjection.ProjectStatus(_eventLog, target, Time.fixedTime, ref subjects);
        }

        /// <summary>
        /// 出来事の当事者に気づけるか。視野の内側で射線が通るか、聴覚距離の内側にいれば気づく
        /// （戦闘の出来事は音を立てるので、聴覚は向きと遮蔽物を見ない）。
        /// </summary>
        private bool PerceivesEvent(ActorRef subject)
        {
            if (CheckCandidateSight(subject)) { return true; }
            PerceptionProfile perception = PerceptionOf(_owner);
            CharacterSpatialTable spatial = GameManager.Spatial;
            return spatial != null
                && spatial.TryGetSampled(_ownerRef, out _, out ActorMotion3D ownerMotion, out ActorBody3D ownerBody)
                && GameManager.TryGetTargetSpatial(subject, out _, out ActorMotion3D motion, out ActorBody3D body)
                && ownerMotion.sceneSlot == motion.sceneSlot
                && PerceptionLogic.CanHear(perception, body.center - ownerBody.center, targetIsNoisy: true);
        }

#if UNITY_INCLUDE_TESTS
        internal AIEventLog EventLog => _eventLog;
#endif
    }
}
