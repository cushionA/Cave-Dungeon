using System;
using UnityEngine;

namespace Game.Core
{
    public enum FlagConditionScope { Global, MapLocal }
    public enum FlagConditionMode { All, Any }

    [Serializable]
    public struct FlagCondition
    {
        [SerializeField] private FlagConditionScope scope;
        [SerializeField] private string flagId;
        [SerializeField] private bool expectsFalse;

        public FlagCondition(FlagConditionScope scope, string flagId, bool expectedValue = true)
        {
            this.scope = scope;
            this.flagId = flagId;
            expectsFalse = !expectedValue;
        }

        internal readonly bool IsMet(FlagManager flags, string mapId)
        {
            if (flags == null || string.IsNullOrWhiteSpace(flagId)) { return false; }
            return scope switch
            {
                FlagConditionScope.Global => flags.GetGlobalFlag(flagId) != expectsFalse,
                FlagConditionScope.MapLocal when !string.IsNullOrWhiteSpace(mapId)
                    => flags.GetLocalFlag(mapId, flagId) != expectsFalse,
                _ => false,
            };
        }
    }

    [Serializable]
    public struct FlagConditionSet
    {
        [SerializeField] private FlagConditionMode mode;
        [SerializeField] private FlagCondition[] requirements;

        public FlagConditionSet(FlagConditionMode mode, params FlagCondition[] requirements)
        {
            this.mode = mode;
            this.requirements = requirements;
        }

        public readonly bool IsMet(FlagManager flags, string mapId)
        {
            if (mode != FlagConditionMode.All && mode != FlagConditionMode.Any) { return false; }
            bool requireAll = mode == FlagConditionMode.All;
            foreach (FlagCondition requirement in requirements ?? Array.Empty<FlagCondition>())
            {
                if (requirement.IsMet(flags, mapId) != requireAll) { return !requireAll; }
            }
            return requireAll;
        }
    }
}
