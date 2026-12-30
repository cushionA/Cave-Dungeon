using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    internal static partial class ActorObjectKeys
    {
        [AutoStaticsCleanup]
        private static readonly Dictionary<EntityId, (int Key, int Owners)> s_Keys = new();
        [AutoStaticsCleanup]
        private static int s_LastKey;

        internal static int Acquire(EntityId objectId)
        {
            if (s_Keys.TryGetValue(objectId, out (int Key, int Owners) entry))
            {
                s_Keys[objectId] = (entry.Key, entry.Owners + 1);
                return entry.Key;
            }

            // 正の固定キーを使う、身体を持たないテスト用の登録と区別する。
            int key = checked(--s_LastKey);
            s_Keys.Add(objectId, (key, 1));
            return key;
        }

        internal static void Release(EntityId objectId)
        {
            if (!s_Keys.TryGetValue(objectId, out (int Key, int Owners) entry)) { return; }
            if (entry.Owners == 1)
            {
                s_Keys.Remove(objectId);
                return;
            }
            s_Keys[objectId] = (entry.Key, entry.Owners - 1);
        }

        internal static bool TryGetKey(EntityId objectId, out int key)
        {
            bool found = s_Keys.TryGetValue(objectId, out (int Key, int Owners) entry);
            key = entry.Key;
            return found;
        }
    }
}
