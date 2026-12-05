using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>
    /// <see cref="CharacterSpatialTable"/> の唯一の書き手。3Dキャラクターの移動処理と物体から値を読み、表の行へ書く。
    /// 全行の書き直しは固定更新の最後（全キャラクターの移動の後）に1回行う。
    /// </summary>
    internal sealed class CharacterSpatialSampler3D
    {
        private readonly CharacterSpatialTable _table;
        private readonly SoACharaDataDic _data;

        public CharacterSpatialSampler3D(CharacterSpatialTable table, SoACharaDataDic data)
        {
            _table = table;
            _data = data;
        }

        /// <summary>全行を現在の値で書き直す。3D以外・参照切れのキャラクターの行は未書き込みに戻す。</summary>
        public void SampleAll()
        {
            if (_table == null || _table.IsDisposed || _data == null) { return; }

            // 回収した番号を指す古い行が残らないよう、全行を書き直す前にだけ回収する。
            _table.Scenes.ReclaimInvalidIfFull();
            _table.Surfaces.ReclaimDestroyedIfFull();
            for (int slot = 0; slot < _table.Count; slot++)
            {
                CharacterActor3D character = _data.GetManaged(_table.ActorAt(slot).Hash) as CharacterActor3D;
                if (character != null && character.Motor != null && character.Body != null)
                {
                    Write(slot, character);
                }
                else
                {
                    _table.ClearRow(slot);
                }
            }
            _table.CompleteSample();
        }

        /// <summary>登録直後など、次の全行の書き直しを待たずに1行だけ書く。</summary>
        public void Sample(CharacterActor3D character, ActorRef actor)
        {
            if (_table == null || _table.IsDisposed || character == null || character.Motor == null
                || character.Body == null || !_table.TryGetSlot(actor, out int slot))
            {
                return;
            }
            Write(slot, character);
        }

        private void Write(int slot, CharacterActor3D character)
        {
            CharacterMotor3D motor = character.Motor;
            Vector3 facing = motor.Facing;
            ActorPose3D pose = new ActorPose3D(motor.FeetPosition, Mathf.Atan2(facing.x, facing.z));

            CharacterController controller = character.Body;
            CharacterMotor3D.GroundContact ground = motor.Ground;
            ActorMotionFlags flags = ActorMotionFlags.Sampled;
            if (ground.IsGrounded) { flags |= ActorMotionFlags.Grounded; }
            if (controller.enabled) { flags |= ActorMotionFlags.BodyEnabled; }
            byte sceneSlot = _table.Scenes.GetOrAdd(character.gameObject.scene);
            ActorMotion3D motion = new ActorMotion3D(motor.Velocity, sceneSlot, flags, _table.Surfaces.GetOrAdd(ground.Surface));

            // 足元と同じく Transform から求める。Collider.bounds は物理の同期前だと瞬間移動の直前の位置を返すため使わない。
            Transform bodyTransform = controller.transform;
            Vector3 scale = bodyTransform.lossyScale;
            float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            ActorBody3D body = new ActorBody3D(bodyTransform.TransformPoint(controller.center), radius);
            _table.Write(slot, pose, motion, body);
        }
    }
}
