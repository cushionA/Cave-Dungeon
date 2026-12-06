using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>
    /// <see cref="CharacterSpatialTable"/> の唯一の書き手。3Dキャラクターの移動処理と物体から値を読み、表の行へ書く。
    /// 全行の書き直しは固定更新で3Dの移動が済んだ後に1回行う。
    /// </summary>
    internal sealed class CharacterSpatialSampler3D
    {
        private readonly CharacterSpatialTable _table;
        private readonly SoACharaDataDic _data;
        private bool _warnedAboutCapacity;

        public CharacterSpatialSampler3D(CharacterSpatialTable table, SoACharaDataDic data)
        {
            _table = table;
            _data = data;
        }

        /// <summary>3Dの行を現在の値で書き直す。旧2Dの行は位置公開で同期する。</summary>
        public void SampleAll()
        {
            if (_table == null || _table.IsDisposed || _data == null) { return; }

            // 各行が新しい番号を使えるよう、古い番号を持つ行も含めて書き直す前に回収する。
            _table.Scenes.ReclaimInvalidIfNeeded(_table.Count);
            _table.Surfaces.ReclaimDestroyedIfNeeded(_table.Count);
            bool capacityExceeded = false;
            for (int slot = 0; slot < _table.Count; slot++)
            {
                ManagedCharacter managed = _data.GetManaged(_table.ActorAt(slot).Hash);
                if (managed is CharacterActor3D character && character.Motor != null && character.Body != null)
                {
                    capacityExceeded |= Write(slot, character);
                }
                else if (managed is not BaseCharacter)
                {
                    _table.ClearRow(slot);
                }
            }
            _table.CompleteSample();
            if (capacityExceeded && !_warnedAboutCapacity)
            {
                Debug.LogWarning("空間表の番号が不足し、一部のシーンまたは支持床を記録できませんでした。");
            }
            _warnedAboutCapacity = capacityExceeded;
        }

        /// <summary>登録直後など、次の全行の書き直しを待たずに1行だけ書く。</summary>
        /// <returns>シーンや支持床に割り当てる番号が足りなければ真。</returns>
        public bool Sample(CharacterActor3D character, ActorRef actor)
        {
            if (_table == null || _table.IsDisposed || character == null || character.Motor == null
                || character.Body == null || !_table.TryGetSlot(actor, out int slot))
            {
                return false;
            }
            return Write(slot, character);
        }

        // 旧2DのXYを共有の平面座標（XZ）に載せる。3Dの胴や物理空間を持たない行。
        public void SamplePlanar(ActorRef actor, Vector2 position)
        {
            if (!_table.TryGetSlot(actor, out int slot)) { return; }
            ActorPose3D pose = new ActorPose3D(new Vector3(position.x, 0f, position.y), 0f);
            ActorMotion3D motion = new ActorMotion3D(default, 0, ActorMotionFlags.Sampled, 0);
            _table.Write(slot, pose, motion, default);
        }

        private bool Write(int slot, CharacterActor3D character)
        {
            CharacterMotor3D motor = character.Motor;
            Vector3 facing = motor.Facing;
            ActorPose3D pose = new ActorPose3D(motor.FeetPosition, Mathf.Atan2(facing.x, facing.z));

            CharacterController controller = character.Body;
            CharacterMotor3D.GroundContact ground = motor.Ground;
            bool grounded = ground.IsGrounded;
            ActorMotionFlags flags = ActorMotionFlags.Sampled;
            if (grounded) { flags |= ActorMotionFlags.Grounded; }
            if (controller.enabled) { flags |= ActorMotionFlags.BodyEnabled; }
            GameObject actorObject = character.gameObject;
            Scene scene = actorObject.scene;
            byte sceneSlot = _table.Scenes.GetOrAdd(scene);
            ushort groundSurfaceId = _table.Surfaces.GetOrAdd(ground.Surface);
            ActorMotion3D motion = new ActorMotion3D(motor.Velocity, sceneSlot, flags, groundSurfaceId, actorObject.layer);

            // 足元と同じく Transform から求める。Collider.bounds は物理の同期前だと瞬間移動の直前の位置を返すため使わない。
            Transform bodyTransform = controller.transform;
            Vector3 scale = bodyTransform.lossyScale;
            float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            ActorBody3D body = new ActorBody3D(bodyTransform.TransformPoint(controller.center), radius);
            _table.Write(slot, pose, motion, body);
            return (sceneSlot == 0 && !_table.Scenes.HasCapacityFor(1) && scene.IsValid() && scene.GetPhysicsScene().IsValid())
                || (grounded && groundSurfaceId == 0 && !_table.Surfaces.HasCapacityFor(1));
        }
    }
}
