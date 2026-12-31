using System;
using UnityEngine;

namespace Game.Core
{
    /// <summary>登録と発射で値を固定する。子弾の弾道には次の子弾設定を含めない。</summary>
    [Serializable]
    public struct ChildBulletConfig
    {
        [Tooltip("OnActivate は飛行開始時、OnHit はガードを含む直撃ごと、OnFinalHit は直撃で停止した時、OnDestroy は壁や寿命も含む消滅時。")]
        public ChildBulletTrigger trigger;
        [Tooltip("飛行開始後、OnTimer は指定秒後に1回、OnInterval は指定秒ごとに発射する（繰り返しは0.01秒以上）。")]
        [Min(0f)] public float seconds;
        public BulletProfile profile;
        [Min(1)] public int count;
        [Range(0f, 360f)] public float spreadAngle;

        public readonly bool EmitsOnContact(bool hit, bool stops) => trigger switch
        {
            ChildBulletTrigger.OnHit => hit,
            ChildBulletTrigger.OnFinalHit => hit && stops,
            ChildBulletTrigger.OnDestroy => stops,
            _ => false,
        };

        public readonly bool IsValid3D(MagicType parentType, bool groundImpact)
        {
            if (trigger == ChildBulletTrigger.None) { return true; }
            if (parentType != MagicType.Attack || groundImpact) { return false; }
            bool validTrigger = trigger switch
            {
                ChildBulletTrigger.OnTimer => float.IsFinite(seconds) && seconds > 0f,
                ChildBulletTrigger.OnInterval => float.IsFinite(seconds) && seconds >= 0.01f,
                ChildBulletTrigger.OnActivate or ChildBulletTrigger.OnHit
                    or ChildBulletTrigger.OnFinalHit or ChildBulletTrigger.OnDestroy => true,
                _ => false,
            };
            return validTrigger && count > 0 && spreadAngle >= 0f && spreadAngle <= 360f
                && profile.IsValidFlight3D() && profile.homingStrength >= 0f && profile.features == BulletFeature.None
                && !profile.spawnAtTarget && profile.appearDelay == 0f && profile.moveStartDelay == 0f;
        }
    }

    /// <summary>飛行区間の終端までに到来した発射時刻を、接触と比較できるよう順番に返す。</summary>
    public struct ChildBulletClock
    {
        private readonly double _interval;
        private double _next;
        private double _elapsed;

        public ChildBulletClock(in ChildBulletConfig config)
        {
            _elapsed = 0d;
            _next = config.trigger == ChildBulletTrigger.OnTimer || config.trigger == ChildBulletTrigger.OnInterval
                ? SimulationTime.EffectSeconds(config.seconds) : 0d;
            _interval = config.trigger == ChildBulletTrigger.OnInterval ? _next : 0d;
        }

        public void Advance(float duration, float elapsed, float lifetime)
        {
            if (_next <= 0d) { return; }
            // 親弾の float 積算で最終区間が伸縮しても、発射判定の終端は設定寿命に合わせる。
            double end = SimulationTime.EffectSeconds(lifetime);
            _elapsed = duration >= lifetime - elapsed
                ? end : Math.Min(end, _elapsed + SimulationTime.EffectSeconds(duration));
        }

        public readonly bool TryGetDue(out float remaining)
        {
            remaining = 0f;
            if (_next <= 0d || !SimulationTime.ReachedEffectTime(_elapsed, _next)) { return false; }
            remaining = (float)Math.Max(0d, _elapsed - _next);
            return true;
        }

        public void Consume() => _next = _interval > 0d ? _next + _interval : 0d;
    }
}
