using System;
using UnityEngine.InputSystem;

namespace Game.Tests.PlayMode
{
    // InputTestFixture は開始時に共有アクションの登録を外し、終了時に戻さない。シーンの PlayerInput は同じ資産を
    // 直接持つため、テスト中に模擬デバイスへ結び付いた解決結果が残り、後のテストで消えたデバイスを読んで例外になる。
    // 最初に取れた資産を保持し、終了ごとに実デバイスで解決し直させる。資産の devices は状態参照が食い違って効かないため、マップごとに指示する。
    public sealed class ProjectWideInputTestFixture : InputTestFixture
    {
        private static InputActionAsset s_Shared;

        public override void Setup()
        {
            if (s_Shared == null) { s_Shared = InputSystem.actions; }
            base.Setup();
        }

        public override void TearDown()
        {
            base.TearDown();
            if (s_Shared == null) { return; }
            foreach (InputActionMap map in s_Shared.actionMaps)
            {
                map.devices = Array.Empty<InputDevice>();
                map.devices = null;
            }
        }
    }
}
