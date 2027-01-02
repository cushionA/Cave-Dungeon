using System;
using System.Collections.Generic;
using System.Text;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private CompanionController3D _sister;
        private CompanionAISettingsController _tacticsEditor;
        private readonly List<ExpeditionShop3D> _shops = new();
        private readonly Button[] _topics = new Button[4];
        private int _statusIndex;
        private VisualElement _statusText;
        private ScrollView _statusScroll;
        private bool _returnToStatus;
        private Button _editStatus;
        private float _refreshAt;
        private (int level, int shards, int hp, int stamina, int mp, int reserve, int exp, int cost, int knightMp, bool isAway) _partyState;
        private (int mode, bool missing, bool isAway, bool canPray) _tacticState;
        private (int cooldown, int mp, bool casting, bool isAway, bool inRange, int step) _cooperationState;
        private (bool missing, bool canPray) _magicState;

        private CompanionMpManager SisterMp => _sister != null && _sister.isActiveAndEnabled
            && _sister.Caster.IsValid && _sister.Knight == _knight ? _sister.Mp : null;

        private void BindStatus()
        {
            _statusScroll = _overlay.Q<ScrollView>("status-scroll");
            _statusText = _overlay.Q("status-text");
            VisualElement list = _overlay.Q("status-topics");
            Add(0, "party", "二人の能力");
            Add(1, "tactics", "戦術");
            Add(2, "cooperation", "連携");
            Add(3, "magic", "魔法・解放");
            _editStatus = NewButton("status-edit", "", EditStatus);
            list.Add(_editStatus);

            void Add(int index, string id, string name)
            {
                _topics[index] = NewButton("status-topic-" + id, name, () =>
                {
                    _statusIndex = index;
                    RenderStatus();
                    _statusScroll.scrollOffset = Vector2.zero;
                });
                list.Add(_topics[index]);
            }
        }

        private void ClearStatus()
        {
            _statusText = null;
            _statusScroll = null;
            _editStatus = null;
            Array.Clear(_topics, 0, _topics.Length);
        }

        private void EditStatus()
        {
            if (!CanEdit() || _page != PreparationPage.Status) { return; }
            if (_statusIndex == 1)
            {
                if (_tacticsEditor == null || SisterMp == null || _tacticsEditor.isActiveAndEnabled) { return; }
                _tacticsEditor.OpenFor(_sister);
                if (!_tacticsEditor.isActiveAndEnabled) { _sounds.Reject(); return; }
                _inTactics = true;
                MenuView.style.display = DisplayStyle.None;
                return;
            }
            _section = _statusIndex == 2 ? Section.Cooperation : Section.Growth;
            ShowPage(PreparationPage.Loadout);
            _returnToStatus = true;
            Focus(_tabs[(int)_section]);
        }

        private void BackToStatus()
        {
            ShowPage(PreparationPage.Status);
            Focus(_editStatus.enabledInHierarchy ? _editStatus : _topics[_statusIndex]);
        }

        private void RefreshStatus()
        {
            if (Time.unscaledTime < _refreshAt) { return; }
            _refreshAt = Time.unscaledTime + 0.25f;
            SisterProgression blessing = GameManager.SisterProgression;
            CompanionMpManager mp = SisterMp;
            bool isAway = mp?.IsVanished ?? true;
            bool canPray = blessing?.CanPray ?? false;
            switch (_statusIndex)
            {
                case 0:
                    CharacterResources stats = GameManager.Data.GetResources(_owner.Hash);
                    ExpeditionSquadManager manager = GameManager.GetSubManager<ExpeditionSquadManager>();
                    (int, int, int, int, int, int, int, int, int, bool) party = (blessing?.Level ?? 0, blessing?.ShardCount ?? 0, stats.currentHp,
                        Mathf.CeilToInt(stats.currentStamina), Mathf.CeilToInt(mp?.CurrentMp ?? -1),
                        Mathf.CeilToInt(mp?.ReserveMp ?? -1), _progression == null ? -1 : _progression.CurrentExp,
                        manager != null ? manager.Squad?.ConfirmedCost ?? 0 : 0, Mathf.CeilToInt(stats.currentMp), isAway);
                    if (_partyState == party) { return; }
                    _partyState = party;
                    break;
                case 1:
                    (int, bool, bool, bool) tactics = (mp == null ? -1 : _sister.ActiveModeIndex, mp == null, isAway, canPray);
                    if (_tacticState == tactics) { return; }
                    _tacticState = tactics;
                    break;
                case 2:
                    (int, int, bool, bool, bool, int) cooperation = (mp == null ? 0 : Mathf.CeilToInt(_sister.CooperationCooldownRemaining),
                        Mathf.FloorToInt(mp?.CurrentMp ?? -1), mp != null && _sister.IsCooperating, isAway,
                        !isAway && _sister.InCooperationRange, isAway ? 0 : _sister.NextCooperationStep);
                    if (_cooperationState == cooperation) { return; }
                    _cooperationState = cooperation;
                    break;
                default:
                    if (_magicState == (mp == null, canPray)) { return; }
                    _magicState = (mp == null, canPray);
                    break;
            }
            RenderStatus();
        }

        private void RenderStatus()
        {
            _statusText.Clear();
            for (int i = 0; i < _topics.Length; i++) { MarkSelected(_topics[i], i == _statusIndex); }
            _editStatus.style.display = _statusIndex == 3 ? DisplayStyle.None : DisplayStyle.Flex;
            _editStatus.text = _statusIndex switch { 1 => "戦術を設定", 2 => "連携を設定", _ => "能力を振り分ける" };
            CompanionMpManager mp = SisterMp;
            _editStatus.SetEnabled(_statusIndex switch
            {
                1 => mp != null && !mp.IsVanished && _tacticsEditor != null,
                2 => IsSectionAvailable(Section.Cooperation),
                _ => _progression != null && _progression.isActiveAndEnabled
            });
            _statusText.EnableInClassList("status-pair", _statusIndex == 0);
            switch (_statusIndex)
            {
                case 0: ShowParty(mp); break;
                case 1: ShowTactics(mp); break;
                case 2: ShowCooperation(mp); break;
                case 3: ShowMagic(mp); break;
            }
        }

        private void Note(string id, string text, bool isHeading = false)
        {
            Label line = new Label(text) { name = id, pickingMode = PickingMode.Ignore };
            if (_statusIndex == 3 || _statusIndex == 1)
            {
                line.focusable = true;
                line.tabIndex = 0;
                line.RegisterCallback<FocusEvent>(_ => _statusScroll.ScrollTo(line));
            }
            if (isHeading) { line.AddToClassList("prep-heading"); }
            _statusText.Add(line);
        }

        private void ShowParty(CompanionMpManager mp)
        {
            CharacterResources current = GameManager.Data.GetResources(_owner.Hash);
            CharacterVitalLimits limits = GameManager.Data.GetVitalLimits(_owner.Hash);
            StringBuilder knight = new("骸骨騎士\n");
            if (_progression != null && _progression.isActiveAndEnabled)
            {
                knight.Append($"Lv. {_progression.Level}　経験値 {_progression.CurrentExp}");
                if (_progression.ExpForNextLevel > 0) { knight.Append($" / {_progression.ExpForNextLevel}"); }
                knight.AppendLine($"\n振り分け残り　{_progression.AvailablePoints} pt");
            }
            knight.AppendLine($"\nHP　{current.currentHp} / {limits.maxHp}　　MP　{Mathf.CeilToInt(current.currentMp)} / {limits.maxMp}");
            knight.AppendLine($"スタミナ　{Mathf.CeilToInt(current.currentStamina)} / {limits.maxStamina:0.##}\n");
            StatModifier attributes = GameManager.Data.GetAttributes(_owner.Hash);
            for (int i = 0; i < s_Attributes.Length; i++)
            {
                (StatType stat, string title) = s_Attributes[i];
                knight.Append($"{title}　{AttributeValue(attributes, stat)}" + (i % 2 == 1 ? "\n" : "　　　"));
            }
            knight.AppendLine($"\n右手　{WeaponName(loadout.CurrentWeaponId)}");
            knight.AppendLine($"盾　　{loadout.FindShield(loadout.CurrentShieldId)?.DisplayName ?? "なし"}");
            knight.Append($"コア　{loadout.FindCore(loadout.CurrentCoreId)?.DisplayName ?? "なし"}");
            Note("status-knight", knight.ToString());

            SisterProgression b = GameManager.SisterProgression;
            if (b == null) { Note("status-sister", "シスター　加護の記録なし"); return; }
            StringBuilder sister = new($"シスター　　加護 Lv. {b.Level}\n");
            if (mp == null) { sister.AppendLine("同行していません"); }
            else
            {
                if (mp.IsVanished) { sister.AppendLine("一時離脱中"); }
                sister.AppendLine($"現在MP　{Mathf.CeilToInt(mp.CurrentMp)} / {mp.MaxMp:0}");
                sister.AppendLine($"予備MP　{Mathf.CeilToInt(mp.ReserveMp)} / {mp.MaxReserveMp}");
            }
            sister.AppendLine($"\n攻撃魔法　×{b.MagicMultiplier:0.0}　　受け値　{b.GuardStrength * 100:0}%");
            ExpeditionSquadManager manager = GameManager.GetSubManager<ExpeditionSquadManager>();
            ExpeditionSquad squad = manager != null ? manager.Squad : null;
            if (squad != null) { sister.AppendLine($"召喚コスト　編成 {squad.ConfirmedCost} / 上限 {squad.MaxCost}"); }
            sister.AppendLine(b.CanPray ? "祈る　使用可" : $"祈る　加護 Lv. {SisterProgressionTable.k_PrayerLevel} で解放");
            int next = b.PendingLevel;
            sister.AppendLine($"\n{ExpeditionItemDisplay.k_BlessingShardName}　{ExpeditionItemDisplay.ShardProgress(b)}");
            if (next > b.Level)
            {
                sister.AppendLine($"祭壇で確定可能　Lv. {next}");
                sister.AppendLine($"MP上限 ＋{SisterProgressionTable.MaxMpBonus(next)-b.MaxMpBonus}　予備 ＋{SisterProgressionTable.ReserveMpBonus(next)-b.ReserveMpBonus}");
                sister.AppendLine($"魔法 ×{SisterProgressionTable.MagicMultiplier(next):0.0}　受け値 {SisterProgressionTable.GuardStrength(next)*100:0}%");
                if (squad != null) { sister.Append($"召喚上限 {squad.CostAtLevel(next)}"); }
            }
            Note("status-sister", sister.ToString());
        }
    }
}
