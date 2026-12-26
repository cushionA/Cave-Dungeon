using System;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>遠征の騎士が恒久取得した能力を、スロットごとに保存する。</summary>
    internal sealed class PermanentPlayerAbilities : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        private readonly SaveManager _saves;
        private AbilityFlag _savedFlags;

        public string SaveId => "PermanentPlayerAbilities";

        // ロード候補の復元中は公開せず、スロットの確定後に更新する。
        public AbilityFlag PublishedFlags { get; private set; }

        public PermanentPlayerAbilities(SaveManager saves) => _saves = saves;

        public bool CanGrant(AbilityFlag flags) => !_saves.IsApplyingLoad
            && (_savedFlags & flags) != flags.WithoutRetiredBits();

        public bool Grant(AbilityFlag flags)
        {
            if (!CanGrant(flags)) { return false; }
            _savedFlags |= flags.WithoutRetiredBits();
            PublishedFlags = _savedFlags;
            return true;
        }

        public void PublishLoaded() => PublishedFlags = _savedFlags;

        object ISaveable.Serialize() => (uint)_savedFlags;

        void ISaveable.Deserialize(object data) => _savedFlags = ReadFlags(data);

        void ISaveableLoadPreflight.ValidateLoad(object data) => ReadFlags(data);

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _savedFlags = AbilityFlag.None;

        private static AbilityFlag ReadFlags(object data)
        {
            if (data is JValue value && value.Type == JTokenType.Integer) { data = value.Value; }
            AbilityFlag flags = data switch
            {
                uint number => (AbilityFlag)number,
                int number when number >= 0 => (AbilityFlag)number,
                long number when number >= 0 && number <= uint.MaxValue => (AbilityFlag)number,
                _ => throw new FormatException("恒久能力の記録が無効です。"),
            };
            return flags.WithoutRetiredBits();
        }
    }
}
