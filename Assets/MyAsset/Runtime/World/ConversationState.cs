using Unity.Scripting.LifecycleManagement;

namespace Game.Runtime
{
    /// <summary>
    /// プレイヤーが会話中かどうか。会話中も時間は止めないため、メニューは timeScale ではなくこれで判定する。
    /// 会話の開始と終了は Dialogue System との連携（DialogueSystemBridge）が通知する。
    /// </summary>
    public static partial class ConversationState
    {
        [AutoStaticsCleanup]
        public static bool IsActive { get; private set; }

        public static void Begin() => IsActive = true;

        public static void End() => IsActive = false;
    }
}
