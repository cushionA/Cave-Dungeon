using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// 所持品のお気に入りの印。カテゴリとIDの組で持ち、スロットごとに保存する。
    /// お気に入りの品は所持品の一覧で先頭に並び、店では売れない。
    /// </summary>
    public sealed class InventoryFavorites : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        private readonly HashSet<(ItemCategory category, int id)> _favorites = new();

        public string SaveId => "InventoryFavorites";

        public int Count => _favorites.Count;

        public bool IsFavorite(ItemCategory category, int itemId) => _favorites.Contains((category, itemId));

        public void SetFavorite(ItemCategory category, int itemId, bool isFavorite)
        {
            if (itemId < 0 || !Enum.IsDefined(typeof(ItemCategory), category)) { return; }
            if (isFavorite) { _favorites.Add((category, itemId)); }
            else { _favorites.Remove((category, itemId)); }
        }

        object ISaveable.Serialize()
        {
            List<string> keys = new List<string>(_favorites.Count);
            foreach ((ItemCategory category, int id) in _favorites) { keys.Add(KeyOf(category, id)); }
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);

        void ISaveable.Deserialize(object data)
        {
            List<(ItemCategory category, int id)> favorites = Read(data);
            _favorites.Clear();
            foreach ((ItemCategory category, int id) favorite in favorites) { _favorites.Add(favorite); }
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _favorites.Clear();

        private static string KeyOf(ItemCategory category, int id)
            => ((int)category).ToString(CultureInfo.InvariantCulture) + ":" + id.ToString(CultureInfo.InvariantCulture);

        private static List<(ItemCategory category, int id)> Read(object data)
        {
            IEnumerable<string> keys = data switch
            {
                List<string> saved => saved,
                JArray array => ReadStrings(array),
                _ => throw new ArgumentException("お気に入りの保存形式が不正です。", nameof(data)),
            };
            List<(ItemCategory category, int id)> result = new List<(ItemCategory category, int id)>();
            foreach (string key in keys) { result.Add(Parse(key)); }
            return result;
        }

        private static IEnumerable<string> ReadStrings(JArray array)
        {
            foreach (JToken token in array)
            {
                if (token.Type != JTokenType.String) { throw new ArgumentException("お気に入りに不正な項目があります。"); }
                yield return (string)token;
            }
        }

        private static (ItemCategory category, int id) Parse(string key)
        {
            int separator = key?.IndexOf(':') ?? -1;
            if (separator <= 0
                || !int.TryParse(key.Substring(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int category)
                || category > byte.MaxValue
                || !int.TryParse(key.Substring(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                || !Enum.IsDefined(typeof(ItemCategory), (ItemCategory)category))
            {
                throw new ArgumentException("お気に入りに不正な項目があります。");
            }
            return ((ItemCategory)category, id);
        }
    }
}
