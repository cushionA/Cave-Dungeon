using System;
using Game.Core;
using R3;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>指定した騎士自身が作者の配置した3D目標に到達すると、遭遇を完了する。</summary>
    public sealed class EncounterGoal3D : EncounterSession3D
    {
        [SerializeField] private BoxCollider goal;
        [SerializeField] private CharacterActor3D requiredOpponent;
        [SerializeField] private Collider retreatGround;
        [SerializeField] private Transform formationRoot;
        private (Transform member, Vector3 position, Quaternion rotation)[] _formation;
        private CharacterActor3D _trialOpponent;
        private ActorRef _trialActor;
        private IDisposable _damage;

        internal bool TryStartTimeAttack(CharacterActor3D player, CharacterActor3D opponent, ChallengeDefinition definition)
        {
            if (IsRunning || opponent == null || !opponent.IsAlive || opponent.gameObject.scene != gameObject.scene
                || definition == null || definition.ChallengeTypeValue != ChallengeType.TimeAttack
                || !(definition.TimeLimit > 0f)) { return false; }

            _trialOpponent = opponent;
            _trialActor = opponent.Actor;
            if (TryStartEncounter(player, definition)) { return IsRunning; }
            _trialOpponent = null;
            _trialActor = default;
            return false;
        }

        protected override void OnEncounterStarted()
        {
            if (!_trialActor.IsValid) { return; }
            ActorRef player = Knight.Actor;
            _damage = GameManager.Events.OnDamageDealt.Subscribe(hit =>
            {
                // 隣の遭遇や、同じハッシュで再登録された別個体のダメージは採点しない。
                DamageResult result = hit.result;
                if ((result.attackerRef == player && result.defenderRef == _trialActor)
                    || (result.defenderRef == player && result.attackerRef == _trialActor))
                {
                    RecordDamage(result, hit.attackerHash, hit.defenderHash);
                }
            });
        }

        protected override void OnEncounterEnded(ChallengeState state)
        {
            _damage?.Dispose();
            _damage = null;
            _trialOpponent = null;
            _trialActor = default;
        }

        private void Awake()
        {
            if (formationRoot == null) { return; }
            _formation = new (Transform, Vector3, Quaternion)[formationRoot.childCount];
            for (int i = 0; i < _formation.Length; i++)
            {
                Transform member = formationRoot.GetChild(i);
                _formation[i] = (member, member.localPosition, member.localRotation);
            }
        }

        protected override void OnEncounterTick(float deltaTime)
        {
            if (retreatGround == null || Knight.Motor.Ground.Surface != retreatGround) { return; }
            WithdrawToStart();
        }

        internal override void WithdrawToStart()
        {
            base.WithdrawToStart();
            if (formationRoot == null) { return; }
            // 騎士・シスター・召喚中の工兵は編成外に置き、戦場の固定兵だけを登録し直す。
            formationRoot.gameObject.SetActive(false);
            foreach (var (member, position, rotation) in _formation)
            {
                member.SetLocalPositionAndRotation(position, rotation);
            }
            formationRoot.gameObject.SetActive(true);
        }

        protected override bool IsObjectiveAvailable => goal != null && goal.enabled && goal.isTrigger
            && goal.gameObject.activeInHierarchy && goal.gameObject.scene == gameObject.scene
            && (!_trialActor.IsValid || (_trialOpponent != null && _trialOpponent.Actor == _trialActor));
        protected override bool CompletesAutomatically => true;

        protected override bool HasMetCompletionCondition()
        {
            if (requiredOpponent != null && (!requiredOpponent.Actor.IsValid || requiredOpponent.IsAlive)) { return false; }
            if (_trialActor.IsValid && _trialOpponent.IsAlive) { return false; }
            Transform frame = goal.transform;
            CharacterController body = Knight.Body;
            Transform pose = body.transform;
            // 判定対象が決まっているので、別のColliderの有無や物理空間の検索更新に依存せず直接照合する。
            return Physics.ComputePenetration(goal, frame.position, frame.rotation,
                body, pose.position, pose.rotation, out _, out _);
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(CharacterActor3D player, ChallengeDefinition definition, BoxCollider objective,
            EncounterTraits encounterTraits = EncounterTraits.None)
        {
            goal = objective;
            base.ConfigureForTest(player, definition, encounterTraits);
        }
#endif
    }
}
