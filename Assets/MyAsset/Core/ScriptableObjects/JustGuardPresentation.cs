using System;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace Game.Core
{
    [Serializable]
    public struct JustGuardPresentation
    {
        public AudioClip sound;
        [Tooltip("combat-presentation ラベル付きのプレハブ。")]
        public AssetReferenceGameObject effectPrefabReference;

        public readonly AttackPresentationCue Resolve(in JustGuardPresentation fallback)
        {
            string guid = effectPrefabReference?.AssetGUID;
            return new AttackPresentationCue(null, sound != null ? sound : fallback.sound,
                string.IsNullOrEmpty(guid) ? fallback.effectPrefabReference?.AssetGUID : guid);
        }
    }
}
