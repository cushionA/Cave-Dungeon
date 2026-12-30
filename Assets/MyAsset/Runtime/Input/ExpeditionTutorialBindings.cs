using UnityEngine.InputSystem;

namespace Game.Runtime
{
    internal static class ExpeditionTutorialBindings
    {
        private const string k_Unbound = "未割当";

        internal static string Show(PlayerInput player, string actionName)
        {
            if (player == null || player.actions == null || string.IsNullOrEmpty(actionName)) { return k_Unbound; }
            InputAction action = player.actions.FindActionMap("Player")?.FindAction(actionName);
            if (action == null) { return k_Unbound; }
            string scheme = player.currentControlScheme;
            if (string.IsNullOrEmpty(scheme)) { scheme = "Keyboard&Mouse"; }
            InputBinding group = InputBinding.MaskByGroup(scheme);

            if (action.name != "Move" || scheme != "Keyboard&Mouse") { return Read(); }

            // 移動は方向ごとに主キーと予備キーがある。主キーを外した方向だけ予備キーを表示する。
            string up = Read("up"), left = Read("left"), down = Read("down"), right = Read("right");
            return up.Length == 1 && left.Length == 1 && down.Length == 1 && right.Length == 1
                ? string.Concat(up, left, down, right) : $"{up} / {left} / {down} / {right}";

            string Read(string direction = null)
            {
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    InputBinding binding = action.bindings[i];
                    if (binding.isComposite || !group.Matches(binding) || string.IsNullOrEmpty(binding.effectivePath)
                        || (direction != null && binding.name != direction)) { continue; }
                    return binding.effectivePath switch
                    {
                        "<Pointer>/delta" or "<Mouse>/delta" => "マウス移動",
                        "<Mouse>/leftButton" => "左クリック",
                        "<Mouse>/rightButton" => "右クリック",
                        "<Mouse>/middleButton" => "中クリック",
                        "<Gamepad>/leftStick" => "左スティック",
                        "<Gamepad>/rightStick" => "右スティック",
                        _ => ExpeditionKeyBindings.DisplayBinding(action, i, InputBinding.DisplayStringOptions.DontIncludeInteractions)
                    };
                }
                return k_Unbound;
            }
        }
    }
}
