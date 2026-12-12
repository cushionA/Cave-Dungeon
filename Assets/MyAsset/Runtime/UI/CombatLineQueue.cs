using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>操作を止めない台詞1つ分。</summary>
    public readonly struct CombatLine
    {
        public CombatLine(string speaker, string text, float duration, object owner = null)
        {
            Speaker = speaker ?? string.Empty;
            Text = text ?? string.Empty;
            Duration = duration;
            Owner = owner;
        }

        /// <summary>台詞を出した側。出した側の台詞だけを消すときに使う。</summary>
        public object Owner { get; }
        public string Speaker { get; }
        public string Text { get; }
        public float Duration { get; }
    }

    /// <summary>台詞の表示時間を文字数から決める設定。</summary>
    [Serializable]
    public struct CombatLineTiming
    {
        [Tooltip("文字数に関係なく足す秒数。")]
        [Min(0f)] public float baseSeconds;
        [Tooltip("1文字あたりの秒数。")]
        [Min(0f)] public float secondsPerCharacter;
        [Tooltip("最短の表示秒数。")]
        [Min(0.1f)] public float minimumSeconds;
        [Tooltip("最長の表示秒数。")]
        [Min(0.1f)] public float maximumSeconds;

        public static CombatLineTiming Default => new CombatLineTiming
        {
            baseSeconds = 1.2f,
            secondsPerCharacter = 0.08f,
            minimumSeconds = 1.5f,
            maximumSeconds = 6f,
        };

        public float DurationFor(string text)
        {
            int length = string.IsNullOrEmpty(text) ? 0 : text.Length;
            float upper = Mathf.Max(minimumSeconds, maximumSeconds);
            return Mathf.Clamp(baseSeconds + length * secondsPerCharacter, minimumSeconds, upper);
        }
    }

    /// <summary>
    /// 操作を止めない台詞を順に1つずつ出す。時間が過ぎたら次へ進む。
    /// 待ちが多すぎるときは古いものから捨て、戦闘の流れより遅れた台詞を出し続けない。
    /// </summary>
    public sealed class CombatLineQueue
    {
        public const int k_MaxPending = 8;

        private readonly Queue<CombatLine> _pending = new Queue<CombatLine>();
        private CombatLine _current;
        private float _remaining;

        public bool HasCurrent { get; private set; }
        public CombatLine Current => _current;
        public int PendingCount => _pending.Count;

        public void Enqueue(CombatLine line)
        {
            if (!HasCurrent)
            {
                Begin(line);
                return;
            }
            if (_pending.Count >= k_MaxPending) { _pending.Dequeue(); }
            _pending.Enqueue(line);
        }

        /// <summary>時間を進める。表示中の台詞が変わった（消えた・次に進んだ）ら true。</summary>
        public bool Tick(float deltaTime)
        {
            if (!HasCurrent || deltaTime <= 0f) { return false; }
            _remaining -= deltaTime;
            if (_remaining > 0f) { return false; }
            if (_pending.Count > 0) { Begin(_pending.Dequeue()); }
            else
            {
                HasCurrent = false;
                _current = default;
            }
            return true;
        }

        /// <summary>表示中と待ちの台詞をすべて消す。消すものがあれば true。</summary>
        public bool Clear()
        {
            bool hasLines = HasCurrent || _pending.Count > 0;
            _pending.Clear();
            HasCurrent = false;
            _current = default;
            _remaining = 0f;
            return hasLines;
        }

        /// <summary>owner が出した台詞だけを消し、ほかの台詞は順番を保って残す。消すものがあれば true。</summary>
        public bool Clear(object owner)
        {
            if (owner == null) { return false; }
            bool hasRemoved = false;
            int pending = _pending.Count;
            for (int i = 0; i < pending; i++)
            {
                CombatLine line = _pending.Dequeue();
                if (ReferenceEquals(line.Owner, owner)) { hasRemoved = true; }
                else { _pending.Enqueue(line); }
            }
            if (HasCurrent && ReferenceEquals(_current.Owner, owner))
            {
                hasRemoved = true;
                if (_pending.Count > 0) { Begin(_pending.Dequeue()); }
                else
                {
                    HasCurrent = false;
                    _current = default;
                    _remaining = 0f;
                }
            }
            return hasRemoved;
        }

        private void Begin(CombatLine line)
        {
            _current = line;
            _remaining = Mathf.Max(line.Duration, 0.01f);
            HasCurrent = true;
        }
    }
}
