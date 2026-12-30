using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Runtime
{
    [NoAutoStaticsCleanup] // ResetSession で変更前の表示設定を復元してから初期化する。
    public static class ExpeditionDisplayRuntime
    {
        private static bool s_Initialized;
        private static int s_AppliedRate;
        private static int s_OriginalVSync;
        private static int s_OriginalTarget;

        public static bool SupportsVerticalSync => IsDesktop;
        public static bool SupportsUncappedFrameRate => IsDesktop;

        private static bool IsDesktop => Application.platform is
            RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor or
            RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor or
            RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Initialize()
        {
            if (s_Initialized) { return; }
            s_Initialized = true;
            ExpeditionDeviceSettings.DisplayChanged += ApplyFrameRate;
            Application.quitting += ResetSession;
            ApplyFrameRate();
        }

        private static void ApplyFrameRate()
        {
            int rate = ExpeditionDeviceSettings.FrameRate;
            if (rate == 0 || (rate == -2 && !SupportsVerticalSync) || (rate == -1 && !SupportsUncappedFrameRate))
            {
                RestoreFrameRate();
                return;
            }
            if (s_AppliedRate == rate) { return; }
            if (s_AppliedRate == 0)
            {
                s_OriginalVSync = QualitySettings.vSyncCount;
                s_OriginalTarget = Application.targetFrameRate;
            }
            s_AppliedRate = rate;
            QualitySettings.vSyncCount = rate == -2 ? 1 : 0;
            Application.targetFrameRate = rate == -2 ? -1 : rate;
        }

        private static void RestoreFrameRate()
        {
            if (s_AppliedRate == 0) { return; }
            // The Editor can already have restored one of these before subsystem registration.
            if (QualitySettings.vSyncCount == (s_AppliedRate == -2 ? 1 : 0))
            {
                QualitySettings.vSyncCount = s_OriginalVSync;
            }
            if (Application.targetFrameRate == (s_AppliedRate == -2 ? -1 : s_AppliedRate))
            {
                Application.targetFrameRate = s_OriginalTarget;
            }
            s_AppliedRate = 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetSession()
        {
            ExpeditionDeviceSettings.DisplayChanged -= ApplyFrameRate;
            Application.quitting -= ResetSession;
            s_Initialized = false;
            RestoreFrameRate();
        }
    }
}
