using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 会話やイベントで名前から引くモーションの一覧。キャラの一覧になければ共有の一覧をたどる。
    /// 同じ骨格のキャラは同じ一覧アセットを参照し、モーションの追加はアセットの登録だけで済ませる。
    /// </summary>
    [CreateAssetMenu(fileName = "MotionCatalog", menuName = "Game/Motion Catalog")]
    public sealed class MotionCatalog : ScriptableObject
    {
        // 共有の一覧の参照が循環していても探索を打ち切る深さ。
        private const int k_MaxSharedDepth = 8;

        [Serializable]
        public struct Entry
        {
            [Tooltip("会話やイベントから参照する名前（例: bow）。")]
            public string name;
            public MotionDefinition motion;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        [SerializeField, Tooltip("この一覧に名前がないときに探す共有の一覧。")]
        private MotionCatalog shared;

        public MotionCatalog Shared => shared;

        /// <summary>この一覧と共有の一覧から、名前に対応するモーションを探す。</summary>
        public bool TryResolve(string motionName, out MotionDefinition motion)
        {
            motion = null;
            if (string.IsNullOrEmpty(motionName)) { return false; }
            MotionCatalog catalog = this;
            for (int depth = 0; catalog != null && depth < k_MaxSharedDepth; depth++)
            {
                if (catalog.TryFindOwn(motionName, out motion)) { return true; }
                catalog = catalog.shared;
            }
            return false;
        }

        /// <summary>名前の重複・空の名前・未設定のモーション・共有の循環を problems に追加する。</summary>
        public void CollectProblems(List<string> problems)
        {
            if (problems == null) { throw new ArgumentNullException(nameof(problems)); }
            Entry[] own = entries ?? Array.Empty<Entry>();
            for (int i = 0; i < own.Length; i++)
            {
                string entryName = own[i].name;
                if (string.IsNullOrWhiteSpace(entryName))
                {
                    problems.Add($"{name}: {i} 番目の名前が空です。");
                    continue;
                }
                if (own[i].motion == null) { problems.Add($"{name}: '{entryName}' のモーションが未設定です。"); }
                if (IndexOf(own, entryName) < i) { problems.Add($"{name}: '{entryName}' が重複しています。"); }
            }

            HashSet<MotionCatalog> visited = new HashSet<MotionCatalog> { this };
            for (MotionCatalog next = shared; next != null; next = next.shared)
            {
                if (!visited.Add(next))
                {
                    problems.Add($"{name}: 共有の一覧の参照が循環しています（{next.name}）。");
                    break;
                }
            }
        }

        /// <summary>エディタの生成処理とテストから、一覧の内容を差し替える。</summary>
        public void Configure(Entry[] newEntries, MotionCatalog newShared)
        {
            entries = newEntries ?? Array.Empty<Entry>();
            shared = newShared;
        }

        private bool TryFindOwn(string motionName, out MotionDefinition motion)
        {
            int index = IndexOf(entries, motionName);
            motion = index >= 0 ? entries[index].motion : null;
            return motion != null;
        }

        private static int IndexOf(Entry[] source, string motionName)
        {
            if (source == null) { return -1; }
            for (int i = 0; i < source.Length; i++)
            {
                if (string.Equals(source[i].name, motionName, StringComparison.Ordinal)) { return i; }
            }
            return -1;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            List<string> problems = new List<string>();
            CollectProblems(problems);
            for (int i = 0; i < problems.Count; i++)
            {
                Debug.LogWarning(problems[i], this);
            }
        }
#endif
    }
}
