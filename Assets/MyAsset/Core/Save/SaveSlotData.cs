using System;
using System.Collections;
using System.Collections.Generic;

namespace Game.Core
{
    [Serializable]
    public class SaveSlotData
    {
        public readonly int slotIndex;
        private string _timestamp;
        [NonSerialized] internal SaveDataStore.CheckpointSource source;
        [NonSerialized] internal Dictionary<string, object> deferredJson;
        [NonSerialized] internal byte[] pendingScreenshot;
        [field: NonSerialized] internal event Action<int> Changed;

        public string timestamp
        {
            get => _timestamp;
            set
            {
                if (_timestamp == value) { return; }
                _timestamp = value;
                OnChanged();
            }
        }

        // 保存項目は値単位で置き換える。公開後も同じスロットへの書き込みを世代に反映する。
        public IDictionary<string, object> entries { get; }

        public SaveSlotData(int slotIndex) : this(slotIndex, null) { }

        internal SaveSlotData(int slotIndex, IDictionary<string, object> source)
        {
            this.slotIndex = slotIndex;
            _timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            entries = new Entries(this, source);
        }

        private void OnChanged()
        {
            source = null;
            Changed?.Invoke(slotIndex);
        }

        [Serializable]
        private sealed class Entries : IDictionary<string, object>
        {
            private readonly SaveSlotData _owner;
            private readonly Dictionary<string, object> _items;
            private ICollection<KeyValuePair<string, object>> Pairs => _items;

            public Entries(SaveSlotData owner, IDictionary<string, object> source)
            {
                _owner = owner;
                _items = source == null ? new Dictionary<string, object>() : new Dictionary<string, object>(source);
            }

            public object this[string key]
            {
                get => _items[key];
                set { _items[key] = value; _owner.OnChanged(); }
            }
            public void Add(string key, object value) { _items.Add(key, value); _owner.OnChanged(); }
            public void Add(KeyValuePair<string, object> pair) => Add(pair.Key, pair.Value);
            public bool Remove(string key)
            {
                if (!_items.Remove(key)) { return false; }
                _owner.OnChanged();
                return true;
            }
            public bool Remove(KeyValuePair<string, object> pair) => Pairs.Contains(pair) && Remove(pair.Key);
            public void Clear()
            {
                if (_items.Count == 0) { return; }
                _items.Clear();
                _owner.OnChanged();
            }

            public int Count => _items.Count;
            public bool IsReadOnly => false;
            public ICollection<string> Keys => _items.Keys;
            public ICollection<object> Values => _items.Values;
            public bool ContainsKey(string key) => _items.ContainsKey(key);
            public bool TryGetValue(string key, out object value) => _items.TryGetValue(key, out value);
            public bool Contains(KeyValuePair<string, object> pair) => Pairs.Contains(pair);
            public void CopyTo(KeyValuePair<string, object>[] array, int index) => Pairs.CopyTo(array, index);
            public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _items.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
