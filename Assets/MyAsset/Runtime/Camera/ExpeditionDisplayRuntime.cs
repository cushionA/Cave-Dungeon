using UnityEngine;

namespace Game.Runtime
{
    public static class ExpeditionDisplayRuntime
    {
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
        private static void Initialize()
        {
            ExpeditionDeviceSettings.DisplayChanged += ApplyFrameRate;
            Application.quitting += Shutdown;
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
            QualitySettings.vSyncCount = s_OriginalVSync;
            Application.targetFrameRate = s_OriginalTarget;
            s_AppliedRate = 0;
        }

        private static void Shutdown()
        {
            ExpeditionDeviceSettings.DisplayChanged -= ApplyFrameRate;
            Application.quitting -= Shutdown;
            RestoreFrameRate();
        }
    }
}
