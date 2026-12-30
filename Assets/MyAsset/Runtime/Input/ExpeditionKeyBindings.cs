using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using RebindingOperation = UnityEngine.InputSystem.InputActionRebindingExtensions.RebindingOperation;

namespace Game.Runtime
{
    public sealed partial class ExpeditionKeyBindings : IDisposable
    {
        internal const string k_Preference = "Expedition.PlayerBindings.v1";
        private const string k_CorruptPreference = k_Preference + ".corrupt";
        private const string k_KeyboardGroup = "Keyboard&Mouse";
        private const string k_GamepadGroup = "Gamepad";
        private const string k_Canceled = "入力の変更を取り消しました。";

        [NoAutoStaticsCleanup]
        private static readonly HashSet<string> MouseButtons = new(StringComparer.OrdinalIgnoreCase)
        {
            nameof(Mouse.leftButton), nameof(Mouse.rightButton), nameof(Mouse.middleButton), nameof(Mouse.forwardButton), nameof(Mouse.backButton)
        };

        public readonly struct Binding
        {
            public Guid Id { get; }
            public string Label { get; }
            public string Description { get; }
            public string DisplayName { get; }

            internal Binding(InputAction action, int index, (string label, string description) text)
            {
                Id = action.bindings[index].id;
                Label = text.label;
                Description = text.description;
                DisplayName = DisplayBinding(action, index);
            }
        }

        [Serializable]
        private sealed class Settings
        {
            public bool runUpControls;
            public List<Entry> bindings;
        }

        [Serializable]
        private struct Entry
        {
            public string id;
            public string path;
            public string action;
            public string group;
            public string originalPath;
            public string part;

            public int Resolve(InputActionMap map, out InputAction target)
            {
                if (Guid.TryParse(id, out Guid guid))
                {
                    int exact = map.FindBinding(new InputBinding { id = guid }, out target);
                    if (exact >= 0) { return exact; }
                }
                target = string.IsNullOrEmpty(action) ? null : map.FindAction(action);
                if (target == null || string.IsNullOrEmpty(originalPath) || (group != k_GamepadGroup && group != k_KeyboardGroup)) { return -1; }
                int match = -1;
                for (int i = 0; i < target.bindings.Count; i++)
                {
                    InputBinding binding = target.bindings[i];
                    if (!InGroup(binding, group == k_GamepadGroup) || !SamePath(binding.path, originalPath)
                        || !SamePath(binding.isPartOfComposite ? binding.name : "", part ?? "")) { continue; }
                    if (match >= 0) { return -1; }
                    match = i;
                }
                return match;
            }
        }

        // PlayerInput may be disabled during a reset. Keep its original override without retaining the asset.
        // 同じ入力アセットを再利用するときに前回の上書きを元に戻すため、弱い参照で保持する。
        [NoAutoStaticsCleanup]
        private static readonly ConditionalWeakTable<InputActionAsset, Dictionary<Guid, (string previous, string applied)>> Owned = new();
        [AutoStaticsCleanup]
        private static readonly HashSet<string> ReportedWarnings = new();

        private readonly InputActionAsset _asset;
        private readonly InputActionMap _map;
        private RebindingOperation _operation;
        private Action<string> _finished;
        private InputControl _captured;
        public bool IsListening => _operation != null;

        public ExpeditionKeyBindings(InputActionAsset actions)
        {
            _asset = actions;
            _map = actions != null ? actions.FindActionMap("Player") : null;
            ApplySaved(actions);
        }

        public IReadOnlyList<Binding> GetBindings(bool gamepad)
        {
            var result = new List<Binding>();
            if (_map == null) { return result; }
            foreach (InputAction action in _map.actions)
            {
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    InputBinding binding = action.bindings[i];
                    if (!InGroup(binding, gamepad)) { continue; }
                    var text = Describe(action, binding, gamepad);
                    if (text.label != null) { result.Add(new Binding(action, i, text)); }
                }
            }
            return result;
        }

        public bool BeginRebind(Guid id, Action<string> finished, Func<bool> pointerOverCancel = null)
        {
            if (_map == null || IsListening) { return false; }
            int index = _map.FindBinding(new InputBinding { id = id }, out InputAction action);
            if (index < 0) { return false; }
            InputBinding binding = action.bindings[index];
            bool gamepad = InGroup(binding, true);
            if ((!gamepad && !InGroup(binding, false)) || Describe(action, binding, gamepad).label == null) { return false; }

            string message = k_Canceled;
            _finished = finished;
            _operation = new RebindingOperation()
                .WithExpectedControlType(IsVector(action, binding) ? "Vector2" : "Button")
                .WithControlsHavingToMatchPath(gamepad ? "<Gamepad>" : "<Keyboard>")
                .WithControlsExcluding("<Keyboard>/anyKey")
                .WithCancelingThrough("*/{Cancel}")
                .WithMatchingEventsBeingSuppressed()
                .WithActionEventNotificationsBeingSuppressed()
                .OnPotentialMatch(op =>
                {
                    if (_captured != null) { return; }
                    if (op.selectedControl == Mouse.current?.leftButton && pointerOverCancel?.Invoke() == true)
                    {
                        op.Cancel();
                        return;
                    }
                    _captured = op.selectedControl;
                    op.AddCandidate(_captured, float.MaxValue);
                    InputSystem.onDeviceChange += OnCapturedDeviceChange;
                    InputSystem.onAfterUpdate += CompleteAfterRelease;
                })
                .OnApplyBinding((_, path) => message = ChangeBinding(action, index, gamepad, path))
                .OnComplete(_ => Finish(message))
                .OnCancel(_ => Finish(k_Canceled));
            if (!gamepad)
            {
                foreach (string button in MouseButtons) { _operation.WithControlsHavingToMatchPath("<Mouse>/" + button); }
            }
            _operation.Start();
            return true;
        }

        // 状態の初期化で押下が消えても、利用者がボタンを離したことにはならない。
        private void OnCapturedDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device != _captured?.device) { return; }
            if (change is InputDeviceChange.SoftReset or InputDeviceChange.HardReset
                or InputDeviceChange.Disabled or InputDeviceChange.Disconnected or InputDeviceChange.Removed)
            {
                Cancel();
            }
        }

        // Applying a held control to a Value action can replay it when PlayerInput re-enables the map.
        private void CompleteAfterRelease()
        {
            if (!_captured.device.added) { Cancel(); }
            else if (!(_captured is ButtonControl button ? button.isPressed : _captured.IsActuated())) { _operation.Complete(); }
        }

        public void Cancel() => _operation?.Cancel();

        public void Dispose()
        {
            _finished = null;
            Cancel();
        }

        private void Finish(string message)
        {
            InputSystem.onDeviceChange -= OnCapturedDeviceChange;
            InputSystem.onAfterUpdate -= CompleteAfterRelease;
            _captured = null;
            Action<string> finished = _finished;
            _finished = null;
            _operation.Dispose();
            _operation = null;
            finished?.Invoke(message);
        }

        private string ChangeBinding(InputAction action, int index, bool gamepad, string path)
        {
            InputBinding target = action.bindings[index];
            if (!SupportsPath(action, target, gamepad, path)) { return "その入力はこの操作に割り当てられません。"; }
            if (SamePath(target.effectivePath, path)) { return "現在の割当と同じです。"; }
            // 短押し・長押しは同じボタンの組として移す。片方だけを移すと通常操作と同時に発火する。
            List<InputBinding> moving = new() { target };
            List<InputBinding> swap = new();
            foreach (InputAction other in _map.actions)
            {
                foreach (InputBinding binding in other.bindings)
                {
                    if (binding.id == target.id || !InGroup(binding, gamepad)) { continue; }
                    string used = binding.effectivePath;
                    if (string.IsNullOrEmpty(used)) { continue; }
                    // A stick and its individual directions cannot be owned by different actions.
                    if (path.StartsWith(used + "/", StringComparison.OrdinalIgnoreCase)
                        || used.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        return "その入力は別の操作で使用中です。";
                    }
                    if (gamepad && SamePath(used, target.effectivePath) && Paired(target, binding))
                    {
                        moving.Add(binding);
                        continue;
                    }
                    if (!SamePath(used, path)) { continue; }
                    if ((swap.Count > 0 && (!gamepad || !Paired(swap[0], binding))) || Describe(other, binding, gamepad).label == null
                        || IsVector(other, binding) != IsVector(action, target)
                        || !SupportsPath(other, binding, gamepad, target.effectivePath))
                    {
                        return "その入力は別の操作で使用中です。";
                    }
                    swap.Add(binding);
                }
            }

            Settings settings = ReadSettings(_map, out string corrupt);
            foreach (InputBinding binding in moving) { ApplyToCurrentAssets(Set(settings, binding, gamepad, path)); }
            foreach (InputBinding binding in swap) { ApplyToCurrentAssets(Set(settings, binding, gamepad, target.effectivePath)); }
            WriteSettings(settings, corrupt);
            return swap.Count > 0 ? "二つのボタンの割当を入れ替えました。" : "入力の割当を変更しました。";
        }

        internal static string DisplayBinding(InputAction action, int index, InputBinding.DisplayStringOptions options = default)
        {
            // 描画デバイスのない Linux ではネイティブのキーボード名照会が X11 を参照できない。
            if (Application.isBatchMode && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                return InputControlPath.ToHumanReadableString(action.bindings[index].effectivePath,
                    InputControlPath.HumanReadableStringOptions.OmitDevice);
            }
            return action.GetBindingDisplayString(index, options);
        }

        private static bool Paired(InputBinding first, InputBinding other) =>
            SamePath(first.path, other.path) && (first.action, other.action) is
                ("Map", "WeaponSwitch") or ("WeaponSwitch", "Map");

        public void ResetToDefaults()
        {
            Cancel();
            PlayerPrefs.DeleteKey(k_Preference);
            PlayerPrefs.Save();
            ApplyToCurrentAssets(null);
        }

        private Entry Set(Settings settings, InputBinding binding, bool gamepad, string path)
        {
            Guid id = binding.id;
            settings.bindings.RemoveAll(entry =>
            {
                int index = entry.Resolve(_map, out InputAction action);
                return index >= 0 && action.bindings[index].id == id;
            });
            string previous = binding.overridePath;
            if (Owned.TryGetValue(_asset, out var owned) && owned.TryGetValue(id, out var saved) && SamePath(previous, saved.applied))
            {
                previous = saved.previous;
            }
            bool useDefault = SamePath(path, binding.path) && (previous == null || SamePath(previous, path));
            var replacement = new Entry
            {
                id = id.ToString(), action = _map.FindAction(binding.action).name, group = gamepad ? k_GamepadGroup : k_KeyboardGroup,
                originalPath = binding.path, part = binding.isPartOfComposite ? binding.name : "", path = useDefault ? null : path
            };
            if (!useDefault) { settings.bindings.Add(replacement); }
            return replacement;
        }

        private static Settings ReadSettings(InputActionMap map, out string corrupt)
        {
            corrupt = null;
            if (PlayerPrefs.HasKey(k_Preference))
            {
                string json = PlayerPrefs.GetString(k_Preference);
                try
                {
                    var settings = JsonUtility.FromJson<Settings>(json);
                    if (settings?.bindings != null)
                    {
                        if (!settings.runUpControls) { MigrateCombatBindings(map, settings); }
                        return settings;
                    }
                }
                catch (ArgumentException) { }
                corrupt = json;
                WarnOnce("保存済みのキー設定を読み取れませんでした。");
            }
            return new Settings { bindings = new List<Entry>() };
        }

        // 以前に入れ替えた操作を優先し、新しい既定キーが使用済みなら交換元の空いたキーに回す。
        // 読み込みだけでは設定を書き換えない。
        private static void MigrateCombatBindings(InputActionMap map, Settings settings)
        {
            if (map.FindAction("WeaponSkill") == null) { return; }
            // 旧版ではロックと持ち方を一組で保存していた。分離後に同じボタンで両方が発動しないようにする。
            string lockPath = null;
            foreach (Entry entry in settings.bindings)
            {
                int index = entry.Resolve(map, out InputAction action);
                if (index >= 0 && action.name == "LockOn" && InGroup(action.bindings[index], true)
                    && SupportsPath(action, action.bindings[index], true, entry.path))
                {
                    lockPath = entry.path;
                    break;
                }
            }
            if (lockPath != null)
            {
                settings.bindings.RemoveAll(entry => SamePath(entry.path, lockPath)
                    && entry.Resolve(map, out InputAction action) >= 0 && action.name == "GripSwitch");
            }

            Dictionary<string, string> swaps = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> displaced = new(StringComparer.OrdinalIgnoreCase);
            foreach (Entry saved in settings.bindings)
            {
                int index = saved.Resolve(map, out InputAction action);
                if (index < 0) { continue; }
                InputBinding binding = action.bindings[index];
                bool pad = InGroup(binding, true);
                if (Describe(action, binding, pad).label == null || !SupportsPath(action, binding, pad, saved.path)) { continue; }
                swaps[binding.path] = saved.path;
                displaced[saved.path] = binding.path;
            }
            if (swaps.Count == 0) { return; }

            foreach (InputBinding binding in map.bindings)
            {
                bool pad = InGroup(binding, true);
                if (!pad && !InGroup(binding, false)) { continue; }
                string path = binding.path;
                if (pad && binding.action is "Map" or "WeaponSwitch" && swaps.ContainsKey(path))
                {
                    path = swaps[binding.path];
                }
                else if (map.FindAction(binding.action) is InputAction action && Describe(action, binding, pad).label != null)
                {
                    if (swaps.ContainsKey(path)) { continue; }
                    for (int i = 0; i < swaps.Count && displaced.TryGetValue(path, out string vacant); i++)
                    {
                        path = vacant;
                    }
                }
                if (SamePath(binding.path, path) || settings.bindings.Exists(e => e.id == binding.id.ToString())) { continue; }
                settings.bindings.Add(new Entry
                {
                    id = binding.id.ToString(), action = binding.action, path = path, originalPath = binding.path,
                    group = pad ? k_GamepadGroup : k_KeyboardGroup, part = ""
                });
            }
        }

        private static void WriteSettings(Settings settings, string corrupt)
        {
            settings.runUpControls = true;
            if (corrupt != null) { PlayerPrefs.SetString(k_CorruptPreference, corrupt); }
            if (settings.bindings.Count == 0) { PlayerPrefs.DeleteKey(k_Preference); }
            else { PlayerPrefs.SetString(k_Preference, JsonUtility.ToJson(settings)); }
            PlayerPrefs.Save();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyAtStartup() => ApplySaved(InputSystem.actions);

        internal static void ApplySaved(InputActionAsset asset)
        {
            InputActionMap map = asset != null ? asset.FindActionMap("Player") : null;
            if (map == null) { return; }
            bool hasPreferences = PlayerPrefs.HasKey(k_Preference);
            if (!Owned.TryGetValue(asset, out var owned) && !hasPreferences) { return; }
            var removed = owned != null ? new HashSet<Guid>(owned.Keys) : null;
            if (hasPreferences)
            {
                Settings settings = ReadSettings(map, out string corrupt);
                if (corrupt != null) { return; }
                foreach (Entry entry in settings.bindings)
                {
                    if (entry.action == "Skill" && map.FindAction("Skill") == null) { continue; }
                    int index = entry.Resolve(map, out InputAction action);
                    if (index < 0)
                    {
                        WarnOnce($"キー設定の割当先を一意に特定できませんでした（{entry.action} {entry.id}）。");
                        continue;
                    }
                    if (Apply(asset, action, index, entry.path, explicitChange: false)) { removed?.Remove(action.bindings[index].id); }
                    else { WarnOnce($"キー設定の入力がこの操作に対応していません（{entry.action} {entry.id}）。"); }
                }
            }
            if (removed == null) { return; }
            foreach (Guid id in removed)
            {
                int index = map.FindBinding(new InputBinding { id = id }, out InputAction action);
                if (index >= 0) { Restore(asset, action, index); }
                else { owned.Remove(id); }
            }
        }

        private static void WarnOnce(string message)
        {
            if (ReportedWarnings.Add(message)) { Debug.LogWarning(message); }
        }

        private void ApplyToCurrentAssets(Entry? change)
        {
            Update(_asset);
            InputActionAsset shared = InputSystem.actions;
            if (shared != _asset) { Update(shared); }
            foreach (PlayerInput player in PlayerInput.all)
            {
                if (player.actions != _asset && player.actions != shared) { Update(player.actions); }
            }

            void Update(InputActionAsset asset)
            {
                if (!change.HasValue) { ApplySaved(asset); return; }
                InputActionMap map = asset != null ? asset.FindActionMap("Player") : null;
                if (map == null) { return; }
                Entry entry = change.Value;
                int index = entry.Resolve(map, out InputAction action);
                if (index < 0) { return; }
                if (entry.path == null) { Restore(asset, action, index); }
                else { Apply(asset, action, index, entry.path, explicitChange: true); }
            }
        }

        private static void Restore(InputActionAsset asset, InputAction action, int index)
        {
            InputBinding binding = action.bindings[index];
            if (!Owned.TryGetValue(asset, out var owned) || !owned.TryGetValue(binding.id, out var saved)) { return; }
            owned.Remove(binding.id);
            if (!SamePath(binding.overridePath, saved.applied)) { return; }
            binding.overridePath = saved.previous;
            action.ApplyBindingOverride(index, binding);
        }

        private static bool Apply(InputActionAsset asset, InputAction action, int index, string path, bool explicitChange)
        {
            InputBinding binding = action.bindings[index];
            bool gamepad = InGroup(binding, true);
            if ((!gamepad && !InGroup(binding, false)) || Describe(action, binding, gamepad).label == null
                || !SupportsPath(action, binding, gamepad, path)) { return false; }
            if (SamePath(binding.overridePath, path)) { return true; }
            var owned = Owned.GetValue(asset, _ => new Dictionary<Guid, (string previous, string applied)>());
            string previous = binding.overridePath;
            if (owned.TryGetValue(binding.id, out var saved))
            {
                if (SamePath(previous, saved.applied)) { previous = saved.previous; }
                else if (!explicitChange) { return true; }
            }
            owned[binding.id] = (previous, path);
            binding.overridePath = path;
            action.ApplyBindingOverride(index, binding);
            return true;
        }

        private static bool SupportsPath(InputAction action, InputBinding binding, bool gamepad, string path)
        {
            if (string.IsNullOrEmpty(path)) { return false; }
            string device = InputControlPath.TryGetDeviceLayout(path);
            if (string.IsNullOrEmpty(device) || !(gamepad ? InputSystem.IsFirstLayoutBasedOnSecond(device, "Gamepad")
                : InputSystem.IsFirstLayoutBasedOnSecond(device, "Keyboard") || InputSystem.IsFirstLayoutBasedOnSecond(device, "Mouse")))
            {
                return false;
            }
            if (!gamepad && InputSystem.IsFirstLayoutBasedOnSecond(device, "Mouse")
                && !MouseButtons.Contains(path.Substring(path.IndexOf('/') + 1))) { return false; }
            string control = InputControlPath.TryGetControlLayout(path);
            return !string.IsNullOrEmpty(control) && InputSystem.IsFirstLayoutBasedOnSecond(control, IsVector(action, binding) ? "Vector2" : "Button");
        }

        private static bool SamePath(string left, string right) =>
            string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        private static bool InGroup(InputBinding binding, bool gamepad) =>
            !binding.isComposite && InputBinding.MaskByGroup(gamepad ? k_GamepadGroup : k_KeyboardGroup).Matches(binding);

        private static bool IsVector(InputAction action, InputBinding binding) =>
            !binding.isPartOfComposite && action.expectedControlType == "Vector2";

        private static (string label, string description) Describe(InputAction action, InputBinding binding, bool gamepad)
        {
            switch (action.name)
            {
                case "Move":
                    if (!binding.isPartOfComposite) { return ("移動", "スティックを倒した方向に騎士が移動します。"); }
                    string direction = binding.name switch { "up" => "上", "down" => "下", "left" => "左", "right" => "右", _ => binding.name };
                    return ("移動 " + direction + (binding.path.EndsWith("Arrow", StringComparison.OrdinalIgnoreCase) ? "（予備）" : ""),
                        $"押している間、画面の{direction}方向に騎士が移動します。");
                case "Look": return gamepad ? ("照準", "号令の対象や地点を狙います。マルチロック技の保持中は、スティックを倒して次の敵を選べます。") : default;
                case "Attack": return (!gamepad && binding.path.StartsWith("<Keyboard>") ? "通常攻撃（予備）" : "通常攻撃",
                    "疾走中は走りながら攻撃します。剣は追加入力で三段までつながります。盾を構えたまま剣で攻撃するとガード攻撃になります。弩は矢を放ちます。");
                case "Jump": return ("ジャンプ", "地上で疾走して助走をつけたときだけ、小さな溝を跳び越えます。");
                case "Guard": return ("ガード", "押し続けて身を守ります。両手持ちや盾なしでもガードできます。");
                case "HeavyAttack": return ("強攻撃・魔法", "近接の強攻撃は二段まで。各段とも長押しで溜め、離すか最大まで溜めると攻撃します。空中では落下攻撃。触媒の魔法は武器ごとに決まります。");
                case "CombatModifier": return ("攻撃の修飾キー", "押しながら通常攻撃で強攻撃、ガードで武器スキルを使います。");
                case "CooperationNext": return ("連携切替", "所持している次の連携技を選びます。");
                case "WeaponSkill": return ("武器スキル", "ガードせずに装備の固有技を使えます。試作盾を片手に持つと盾打撃、両手持ちや鉄盾では武器の技です。構え対応武器は短押しで固有技、押しながら弱・強で派生、長押し後に離すと解除します。");
                case "LockOn": return ("ロックオン", gamepad ? "短押しで画面内の敵に視点と体を向けます。照準スティックを左右に倒して対象変更、もう一度短押しで解除。" : "画面内の敵に視点と体を向けます。ホイールで対象変更、もう一度押すと解除します。");
                case "Sprint": return ("回避・疾走", "短押しで移動方向へ回避します。静止中は後ろにステップします。溜めや詠唱も回避で中断できます。地上で移動しながら長押しすると、スタミナを使って疾走します。");
                case "Interact": return ("調べる・会話", "近くの人物に話しかけたり、セーブ地点や転移地点などを調べたり、レバーを引いたりします。");
                case "GripSwitch": return ("持ち方・武器の切替", "短押しで片手持ちと両手持ちを切り替え、長押しして離すともう一方の武器枠に持ち替えます。");
                case "Cooperation": return ("連携", "装備中の連携を発動します。ワープは設定した行き先へ移動します。移動中も発動できます。");
                case "FieldOrder": return ("指揮", "短押しで号令、長押しで次の号令を選択。長押しを移動方向と一緒に離すとシスターの戦術を切り替えます。");
                case "Map" when gamepad: return ("地図", "短押しで地図を開きます。同じボタンの長押しで戦闘準備を開きます。");
                case "WeaponSwitch": return ("戦闘準備", (gamepad ? "長押しで" : "") + "戦闘準備を開き、武器・盾・連携などを選びます。");
                case "Menu": return ("メニュー", "ポーズ画面を開きます。");
                case "ItemUse": return ("アイテム使用", "ベルトで選択中の消耗品を使用します。");
                case "Previous": return ("前のアイテム", "消耗品ベルトの前の枠を選びます。ガードを押しながらなら、シスターの戦術プリセットを前に切り替えます。");
                case "Next": return ("次のアイテム", "消耗品ベルトの次の枠を選びます。ガードを押しながらなら、シスターの戦術プリセットを次に切り替えます。");
                default: return default;
            }
        }
    }
}
