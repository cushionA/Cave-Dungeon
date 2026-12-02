using System;
using UnityEngine;

namespace Game.Runtime
{
    public enum ExpeditionItemDisplayMode { Details, IconAndFlavor }

    public static class ExpeditionItemDisplaySettings
    {
        private const string k_Preference = "CaveDungeon.Items.DisplayMode";
        public static event Action<ExpeditionItemDisplayMode> Changed;

        public static ExpeditionItemDisplayMode Mode
        {
            get => PlayerPrefs.GetInt(k_Preference) == (int)ExpeditionItemDisplayMode.IconAndFlavor
                ? ExpeditionItemDisplayMode.IconAndFlavor : ExpeditionItemDisplayMode.Details;
            set
            {
                if (value != ExpeditionItemDisplayMode.Details && value != ExpeditionItemDisplayMode.IconAndFlavor)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }
                if (value == Mode) { return; }
                PlayerPrefs.SetInt(k_Preference, (int)value);
                PlayerPrefs.Save();
                Changed?.Invoke(value);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearSubscribers() => Changed = null;
    }
}
