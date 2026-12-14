namespace Game.Core
{
    /// <summary>
    /// 1体の個体が知った出来事の直近の記録。戦術が参照する種類だけを残し、
    /// 最大 <see cref="k_Capacity"/> 件を古い順に持つ。満杯のときは、新しい出来事と同じ種類の最も古い記録を消す
    /// （同じ種類がなければ最も古い記録）。多段ヒットなどで、まれな出来事が押し出されないようにするため。
    /// 集計値は持たず、判定のたびに数える。
    /// セーブには含めない。
    /// </summary>
    public sealed class AIEventLog
    {
        public const int k_Capacity = 16;

        private readonly AIEvent[] _events = new AIEvent[k_Capacity];
        private readonly AIEvent[] _scratch = new AIEvent[k_Capacity];
        private int _count;

        public ActorRef Owner { get; private set; }

        /// <summary>記録する種類の集合（<see cref="AIEventKinds.InterestOf(AIEventKind)"/>）。</summary>
        public uint Interest { get; private set; }

        public int Count => _count;

        public bool IsInterestedIn(AIEventKind kind) => (Interest & AIEventKinds.InterestOf(kind)) != 0u;

        /// <summary>記録する種類を変える。対象外になった種類の記録は消す。</summary>
        public void SetInterest(uint interest)
        {
            if (interest == Interest) { return; }
            Interest = interest;
            int kept = 0;
            for (int i = 0; i < _count; i++)
            {
                if (IsInterestedIn(_events[i].kind)) { _scratch[kept++] = _events[i]; }
            }
            System.Array.Copy(_scratch, _events, kept);
            _count = kept;
        }

        /// <summary>主体が入れ替わったときやロード後に、記録を空にする。</summary>
        public void Reset(ActorRef owner)
        {
            Owner = owner;
            Clear();
        }

        public bool Record(in AIEvent recorded)
        {
            if (!Owner.IsValid || !float.IsFinite(recorded.time) || !IsInterestedIn(recorded.kind)) { return false; }
            Append(recorded);
            return true;
        }

        /// <summary><paramref name="now"/> から直近の期間に起きた、条件に一致する出来事の件数。</summary>
        public int CountMatching(in AIEventQuery query, float now)
        {
            if (query.kind == AIEventKind.None || !float.IsFinite(now)) { return 0; }
            float since = now - query.EffectiveWindowSeconds;
            bool isCategory = AIEventKinds.IsCategory(query.kind);
            int matches = 0;
            for (int i = 0; i < _count; i++)
            {
                AIEvent recorded = _events[i];
                if (recorded.time >= since && recorded.time <= now
                    && AIEventKinds.Matches(query.kind, recorded.kind)
                    && (recorded.labels & query.labels) == query.labels
                    && !(isCategory && IsOwnDefeatEcho(recorded)))
                {
                    matches++;
                }
            }
            return matches;
        }

        /// <summary>古い順に i 番目の記録。</summary>
        public AIEvent this[int index] => _events[index];

        /// <summary>
        /// 自分が倒した敵の「敵が倒れた」。同じ撃破を「敵を倒した」でも記録するため、分類で数えるときは除く。
        /// </summary>
        private bool IsOwnDefeatEcho(in AIEvent recorded) =>
            recorded.kind == AIEventKind.EnemyDown && recorded.source == Owner;

        private void Append(in AIEvent recorded)
        {
            if (_count == k_Capacity) { RemoveAt(OldestOfKindOrFirst(recorded.kind)); }
            _events[_count++] = recorded;
        }

        private int OldestOfKindOrFirst(AIEventKind kind)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_events[i].kind == kind) { return i; }
            }
            return 0;
        }

        private void RemoveAt(int index)
        {
            System.Array.Copy(_events, index + 1, _events, index, _count - index - 1);
            _count--;
        }

        private void Clear()
        {
            _count = 0;
        }
    }
}
