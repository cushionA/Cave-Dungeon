using Game.Core;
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
            && goal.gameObject.activeInHierarchy && goal.gameObject.scene == gameObject.scene;
        protected override bool CompletesAutomatically => true;

        protected override bool HasMetCompletionCondition()
        {
            if (requiredOpponent != null && (!requiredOpponent.Actor.IsValid || requiredOpponent.IsAlive)) { return false; }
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
