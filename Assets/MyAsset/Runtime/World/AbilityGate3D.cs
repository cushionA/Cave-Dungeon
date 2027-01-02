using System;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>同じ3D物理シーンにいる騎士の現在の能力で、通路の遮蔽を切り替える。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class AbilityGate3D : MonoBehaviour
    {
        [SerializeField, Tooltip("通行条件を判定する騎士。")]
        private CharacterActor3D knight;
        [SerializeField, Tooltip("閉じている間だけ通路を塞ぐ、このシーンの非Trigger BoxCollider。")]
        private BoxCollider closedCollider;
        [SerializeField, Tooltip("通行に必要な単一の移動能力。")]
        private AbilityFlag requiredAbility;

        private GateDefinition _definition;

        private void OnEnable()
        {
            _definition = new GateDefinition
            {
                gateType = GateType.Ability,
                requiredAbility = Enum.IsDefined(typeof(AbilityFlag), requiredAbility) ? requiredAbility : AbilityFlag.None,
            };
            RefreshPassage();
        }

        private void FixedUpdate() => RefreshPassage();

        private void OnDisable()
        {
            if (HasBarrier() && (!closedCollider.gameObject.activeInHierarchy || !KnightOverlapsBarrier()))
            {
                closedCollider.enabled = true;
            }
        }

        private bool HasBarrier() => closedCollider != null && !closedCollider.isTrigger
            && closedCollider.gameObject.scene == gameObject.scene;

        private void RefreshPassage()
        {
            if (!HasBarrier()) { return; }

            bool blocked = !CanPass();
            if (blocked && !closedCollider.enabled && KnightOverlapsBarrier()) { return; }
            if (closedCollider.enabled != blocked) { closedCollider.enabled = blocked; }
        }

        private bool KnightOverlapsBarrier()
        {
            CharacterController body = knight != null ? knight.Body : null;
            if (body == null || !body.enabled || !body.gameObject.activeInHierarchy
                || body.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene())
            {
                return false;
            }

            return Overlaps(closedCollider, body);
        }

        internal static bool Overlaps(BoxCollider closedCollider, CharacterController body)
        {
            // 開いた箱の bounds は空になるので、作者が配置した箱をワールド寸法のローカル軸で扱う。
            Transform frame = closedCollider.transform;
            Quaternion toBox = Quaternion.Inverse(frame.rotation);
            Vector3 scale = frame.lossyScale;
            Vector3 halfSize = Vector3.Scale(closedCollider.size * 0.5f,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            Bounds capsule = body.bounds;
            float radius = Mathf.Max(capsule.extents.x, capsule.extents.z);
            Vector3 center = toBox * (capsule.center - frame.TransformPoint(closedCollider.center));
            // 騎士の直立カプセルの中心線を箱の軸へ写す。
            Vector3 halfAxis = toBox * (Vector3.up * Mathf.Max(0f, capsule.extents.y - radius));
            return CapsuleTouchesBox(center, halfAxis, radius, halfSize);
        }

        private static bool CapsuleTouchesBox(Vector3 center, Vector3 halfAxis, float radius, Vector3 halfSize)
        {
            // 中心線の区間に沿った箱までの距離二乗は凸。導関数の符号で最短点を絞る。
            float lower = -1f;
            float upper = 1f;
            for (int i = 0; i < 12; i++)
            {
                float middle = (lower + upper) * 0.5f;
                Vector3 offset = OutsideBox(center + halfAxis * middle, halfSize);
                if (offset.sqrMagnitude <= radius * radius) { return true; }
                float slope = Vector3.Dot(offset, halfAxis);
                if (slope == 0f) { return false; }
                if (slope > 0f) { upper = middle; }
                else { lower = middle; }
            }

            // 最短点の残りの区間ぶんを余裕として扱い、境界の丸めで閉じないようにする。
            float margin = halfAxis.magnitude * (upper - lower) * 0.5f;
            Vector3 nearest = OutsideBox(center + halfAxis * ((lower + upper) * 0.5f), halfSize);
            return nearest.sqrMagnitude <= (radius + margin) * (radius + margin);
        }

        private static Vector3 OutsideBox(Vector3 point, Vector3 halfSize) => new Vector3(
            point.x - Mathf.Clamp(point.x, -halfSize.x, halfSize.x),
            point.y - Mathf.Clamp(point.y, -halfSize.y, halfSize.y),
            point.z - Mathf.Clamp(point.z, -halfSize.z, halfSize.z));

        private bool CanPass()
        {
            GameManager world = GameManager.Instance;
            if (_definition.requiredAbility == AbilityFlag.None || world == null
                || knight == null || !knight.isActiveAndEnabled
                || knight.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()
                || !world.TryGetRegisteredActor(knight, out ActorRef actor))
            {
                return false;
            }

            SoACharaDataDic data = GameManager.Data;
            CharacterFlags flags = data.GetFlags(actor.Hash);
            return (flags.Feature & CharacterFeature.Player) != 0 && !flags.IsVanished && flags.ActState != ActState.Dead
                && data.GetResources(actor.Hash).currentHp > 0
                && GateConditionChecker.Evaluate(_definition, flags, null, null);
        }
    }
}
