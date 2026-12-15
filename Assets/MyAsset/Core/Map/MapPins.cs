using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 全体マップに置くピン。地図上の位置（ワールドの X と Z）を最大 <see cref="k_Capacity"/> 個まで、
    /// 置いた順に持ち、スロットごとに保存する。
    /// </summary>
    public sealed class MapPins : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        public const int k_Capacity = 10;

        private readonly List<Vector2> _pins = new List<Vector2>(k_Capacity);

        public string SaveId => "MapPins";

        public int Count => _pins.Count;

        /// <summary>置いた順に <paramref name="index"/> 番目のピンの位置（x = ワールドの X、y = ワールドの Z）。</summary>
        public Vector2 Get(int index) => _pins[index];

        /// <summary>ピンを置く。上限に達しているか位置が有限でなければ置かない。</summary>
        public bool TryAdd(Vector2 position)
        {
            if (_pins.Count >= k_Capacity || !IsFinite(position)) { return false; }
            _pins.Add(position);
            return true;
        }

        public void RemoveAt(int index) => _pins.RemoveAt(index);

        /// <summary><paramref name="radius"/> 以内で最も近いピンの番号。なければ -1。</summary>
        public int FindNearest(Vector2 position, float radius)
        {
            int found = -1;
            float best = radius * radius;
            for (int i = 0; i < _pins.Count; i++)
            {
                float distance = (_pins[i] - position).sqrMagnitude;
                if (distance > best) { continue; }
                best = distance;
                found = i;
            }
            return found;
        }

        object ISaveable.Serialize()
        {
            List<string> saved = new List<string>(_pins.Count);
            foreach (Vector2 pin in _pins) { saved.Add(KeyOf(pin)); }
            return saved;
        }

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);

        void ISaveable.Deserialize(object data)
        {
            List<Vector2> pins = Read(data);
            _pins.Clear();
            _pins.AddRange(pins);
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _pins.Clear();

        private static bool IsFinite(Vector2 position) => float.IsFinite(position.x) && float.IsFinite(position.y);

        private static string KeyOf(Vector2 pin)
            => pin.x.ToString("R", CultureInfo.InvariantCulture) + "," + pin.y.ToString("R", CultureInfo.InvariantCulture);

        private static List<Vector2> Read(object data)
        {
            IEnumerable<string> keys = data switch
            {
                List<string> saved => saved,
                JArray array => ReadStrings(array),
                _ => throw new ArgumentException("マップピンの保存形式が不正です。", nameof(data)),
            };
            List<Vector2> result = new List<Vector2>(k_Capacity);
            foreach (string key in keys)
            {
                if (result.Count == k_Capacity) { throw new ArgumentException("マップピンが上限を超えています。"); }
                result.Add(Parse(key));
            }
            return result;
        }

        private static IEnumerable<string> ReadStrings(JArray array)
        {
            foreach (JToken token in array)
            {
                if (token.Type != JTokenType.String) { throw new ArgumentException("マップピンに不正な項目があります。"); }
                yield return (string)token;
            }
        }

        private static Vector2 Parse(string key)
        {
            const NumberStyles k_Number = NumberStyles.Float;
            int separator = key?.IndexOf(',') ?? -1;
            if (separator <= 0
                || !float.TryParse(key.Substring(0, separator), k_Number, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(key.Substring(separator + 1), k_Number, CultureInfo.InvariantCulture, out float z)
                || !IsFinite(new Vector2(x, z)))
            {
                throw new ArgumentException("マップピンに不正な項目があります。");
            }
            return new Vector2(x, z);
        }
    }
}
