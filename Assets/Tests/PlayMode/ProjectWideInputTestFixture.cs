using System;
using Unity.Scripting.LifecycleManagement;
using UnityEngine.InputSystem;

namespace Game.Tests.PlayMode
{
    // InputTestFixture は開始時に共有アクションの登録を外し、終了時に戻さない。シーンの PlayerInput は同じ資産を
    // 直接持つため、テスト中に模擬デバイスへ結び付いた解決結果が残り、後のテストで消えたデバイスを読んで例外になる。
    // 開始時は模擬環境、終了時は元の環境で共有アクションを解決し直す。資産の devices は状態参照が食い違って効かないため、マップごとに指示する。
    public sealed partial class ProjectWideInputTestFixture : InputTestFixture
    {
        [AutoStaticsCleanup]
        private static InputActionAsset s_Shared;

        public override void Setup()
        {
            if (s_Shared == null) { s_Shared = InputSystem.actions; }
            base.Setup();
            RefreshSharedDevices();
        }

        public override void TearDown()
        {
            base.TearDown();
            RefreshSharedDevices();
        }

        private static void RefreshSharedDevices()
        {
            if (s_Shared == null) { return; }
            foreach (InputActionMap map in s_Shared.actionMaps)
            {
                map.devices = Array.Empty<InputDevice>();
                map.devices = null;
            }
        }
    }
}
