using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 通貨の獲得・消費・残高管理を担当。
    /// デスペナルティ（残高の20%ロスト）にも対応。
    /// </summary>
    public class CurrencyManager : ISaveableWithMissingEntry, ISaveableWithLoadRollback
    {
        private const int k_DeathPenaltyDivisor = 5;
        public const float k_DeathPenaltyRate = 1f / k_DeathPenaltyDivisor;
        internal const string k_SaveId = "CurrencyManager";

        private sealed class Account
        {
            public int Balance;
            public int RetryBalance;
            public SaveDataStore.CheckpointSource Source;
            public readonly List<Checkpoint> Pending = new();
        }

        // 同じ時点の所持品と通貨を確定する。ワーカーには残高の整数だけを渡す。
        internal sealed class Checkpoint : IDisposable
        {
            private Account _account;
            internal int Balance;
            internal bool Pending => _account != null;
            internal bool Committed { get; private set; }
            internal SaveDataStore.CheckpointSource Source { get; private set; }

            internal void Bind(CurrencyManager currency)
            {
                _account = currency._account;
                Source = _account.Source;
                Balance = _account.Balance;
                _account.Pending.Add(this);
            }

            internal void Commit(SaveDataStore.CheckpointSource source)
            {
                if (_account == null) { return; }
                _account.RetryBalance = Balance;
                _account.Source = Source = source;
                Committed = true;
                Dispose();
            }

            public void Dispose()
            {
                _account?.Pending.Remove(this);
                _account = null;
            }
        }

        /// <summary>敗北後に保存が確定しても、該当する保存候補の敗北時点の金額だけを使う。</summary>
        public readonly struct DefeatBalance
        {
            private readonly int _balance;
            private readonly SaveDataStore.CheckpointSource _source;
            private readonly (Checkpoint Candidate, int Balance)[] _pending;

            internal DefeatBalance(int balance, SaveDataStore.CheckpointSource source, List<Checkpoint> pending)
            {
                _balance = balance;
                _source = source;
                _pending = new (Checkpoint, int)[pending.Count];
                for (int i = 0; i < pending.Count; i++) { _pending[i] = (pending[i], pending[i].Balance); }
            }

            public bool TryResolve(out int balance) => TryResolve(out balance, out _);

            internal bool TryResolve(out int balance, out SaveDataStore.CheckpointSource source)
            {
                balance = _balance;
                source = _source;
                if (_pending == null) { return false; }
                foreach ((Checkpoint candidate, int frozen) in _pending)
                {
                    if (candidate.Pending) { return false; }
                    if (candidate.Committed)
                    {
                        balance = frozen;
                        source = candidate.Source;
                    }
                }
                return true;
            }
        }

        private readonly int _initialBalance;
        private Account _account;

        /// <summary>現在の残高。</summary>
        public int Balance => _account.Balance;
        internal int RetryBalance => _account.RetryBalance;
        public DefeatBalance CaptureDefeatBalance() => new DefeatBalance(RetryBalance, _account.Source, _account.Pending);
        internal void SetLoadedSource(SaveDataStore.CheckpointSource source) => _account.Source = source;

        public CurrencyManager(int initialBalance = 0)
        {
            _initialBalance = Math.Max(0, initialBalance);
            DeserializeBalance(_initialBalance);
        }

        /// <summary>通貨を追加。amount が 0 以下なら無視。int.MaxValue で飽和する。</summary>
        public void Add(int amount)
        {
            if (amount <= 0) { return; }
            _account.Balance = Adjust(Balance, amount);
            ApplyNonTrade(amount);
        }

        /// <summary>通貨を消費。残高不足なら false を返し消費しない。</summary>
        public bool TrySpend(int amount)
        {
            if (!TryDebit(amount)) { return false; }
            ApplyNonTrade(-amount);
            return true;
        }

        internal bool TrySpendInShop(int amount) => TryDebit(amount);

        internal void AddFromShop(int amount)
        {
            if (amount > 0) { _account.Balance = Adjust(Balance, amount); }
        }

        private bool TryDebit(int amount)
        {
            if (amount <= 0 || Balance < amount) { return false; }
            _account.Balance -= amount;
            return true;
        }

        // 飽和や、売却益なしでは成立しない支出を扱うため、取引純額を後で引く代わりに逐次反映する。
        private void ApplyNonTrade(int delta)
        {
            _account.RetryBalance = Adjust(RetryBalance, delta);
            foreach (Checkpoint candidate in _account.Pending) { candidate.Balance = Adjust(candidate.Balance, delta); }
        }

        private static int Adjust(int balance, int delta)
        {
            long next = (long)balance + delta;
            return next < 0 ? balance : (int)Math.Min(int.MaxValue, next);
        }

        /// <summary>デスペナルティ。残高の20%を失う（切り捨て）。失った額を返す。</summary>
        public int ApplyDeathPenalty()
        {
            int lost = CalculateDeathPenalty(Balance);
            TrySpend(lost);
            return lost;
        }

        internal static int CalculateDeathPenalty(int balance) => balance / k_DeathPenaltyDivisor;

        /// <summary>永続化用: 残高をシリアライズ。</summary>
        public int SerializeBalance()
        {
            return Balance;
        }

        /// <summary>永続化用: 残高をデシリアライズ。負数は0にクランプ。</summary>
        public void DeserializeBalance(int balance)
        {
            int initial = Math.Max(0, balance);
            _account = new Account { Balance = initial, RetryBalance = initial };
        }

        // ===== ISaveable =====

        public string SaveId => k_SaveId;

        object ISaveable.Serialize()
        {
            return SerializeBalance();
        }

        void ISaveable.Deserialize(object data)
        {
            int balance = Convert.ToInt32(data);
            DeserializeBalance(balance);
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => DeserializeBalance(_initialBalance);

        object ISaveableWithLoadRollback.CaptureLoadRollback() => _account;
        void ISaveableWithLoadRollback.RestoreLoadRollback(object original) => _account = (Account)original;
    }
}
