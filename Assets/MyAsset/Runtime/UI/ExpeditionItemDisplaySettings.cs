using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    public enum ExpeditionItemDisplayMode { Details, IconAndFlavor }

    public static partial class ExpeditionItemDisplaySettings
    {
        private const string k_Preference = "CaveDungeon.Items.DisplayMode";
        [AutoStaticsCleanup]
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
    }
}
