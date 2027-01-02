using System;
using System.Text;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ExpeditionLoadoutPanel3D
    {
        private void ShowTactics(CompanionMpManager mp)
        {
            if (mp == null || mp.IsVanished) { Note("status-tactics", "シスター不在　戦術は実行されません"); return; }
            CompanionAIConfig config = _sister.GetAIConfig();
            int active = _sister.ActiveModeIndex;
            if (config.modes == null || (uint)active >= config.modes.Length)
            {
                Note("status-tactics", "シスター　戦術未設定");
                return;
            }
            AIMode mode = config.modes[active];
            Note("status-tactics", $"シスター　適用中の戦術　{(string.IsNullOrWhiteSpace(config.configName) ? "無名" : config.configName)}", true);
            Note("status-mode", $"現在のモード　{active + 1}　{mode.modeName}　　 上から順に判定");
            Rules(mode.targetRules, true);
            Rules(mode.actionRules, false);
            Note("status-default", "一致しない時　→　" + ActionName(mode.EffectiveDefaultActionIndex));

            string ActionName(int index) => mode.actions == null || (uint)index >= mode.actions.Length ? "何もしない"
                : CompanionAISettingsController.ActionLabel(mode.actions[index], _sister.AvailableAttacks, true);

            void Rules(AIRule[] rules, bool target)
            {
                string kind = target ? "対象" : "行動";
                for (int i = 0; rules != null && i < rules.Length; i++)
                {
                    AIRule rule = rules[i];
                    string when = rule.conditions is { Length: > 0 }
                        ? string.Join(" かつ ", Array.ConvertAll(rule.conditions, CompanionAISettingsController.FormatConditionSummary)) : "常時";
                    int index = rule.actionIndex;
                    string what = !target ? ActionName(index)
                        : mode.targetSelects != null && (uint)index < mode.targetSelects.Length
                            ? CompanionAISettingsController.FormatTargetSelectSummary(mode.targetSelects[index]) : "未設定";
                    Note($"status-rule-{kind}-{i}", $"{kind} {i+1}　 {when}　→　{what}" + (rule.probability == 100 ? "" : $"　{rule.probability}%"));
                }
            }
        }

        private string CooperationSummary(CompanionMpManager mp)
        {
            if (mp == null || mp.IsVanished) { return "シスター不在のため使用不可"; }
            if (_sister.IsCooperating) { return "連携を発動中"; }
            if (!_sister.InCooperationRange) { return "使用不可　シスターの視界と範囲内に入ってください"; }
            int step = _sister.NextCooperationStep;
            if (step > 0) { return $"次は {step + 1} 段目　消費MP 0"; }
            int cost = _sister.CooperationMpCost;
            float remaining = _sister.CooperationCooldownRemaining;
            if (remaining <= 0) { return $"連携入力で発動　消費MP 0　再使用待ち中は MP {cost}"; }
            return $"無料まで {Mathf.CeilToInt(remaining)} 秒　消費MP {cost}" + (mp.CurrentMp < cost ? "　MP不足" : "");
        }

        private void ShowCooperation(CompanionMpManager mp)
        {
            int id = loadout.CurrentCooperationId;
            if (!loadout.OwnsCooperation(id)) { Note("status-cooperation", "騎士とシスター　連携未設定", true); }
            else
            {
                PlayerCombatLoadout3D.CooperationOption option = loadout.FindCooperation(id);
                Note("status-cooperation", "選択中　" + option.DisplayName, true);
                Note("status-effect", ExpeditionEquipmentDescription.Describe(option));
                Note("status-cost", CooperationSummary(mp));
                PlayerCombatLoadoutSelection settings = GameManager.CombatLoadout;
                if (settings != null && option.Kind != PlayerCombatLoadout3D.CooperationEffectKind.Fireball)
                {
                    if (settings.CooperationStepCount == 0)
                    {
                        Note("status-target", !loadout.IsWarpCooperationEquipped ? "対象　騎士" :
                            loadout.CurrentWarpDestination == CooperationWarpDestination.BesideSister ? "移動先　シスターのそば" : "移動先　ロック中の敵の背後");
                    }
                    for (int i = 0; i < settings.CooperationStepCount; i++)
                    {
                        CooperationTargetStep step = settings.GetCooperationStep(i);
                        Note($"status-step-{i}", $"{i + 1} 段目　{TargetName(step.primary)}　／　不在時　{TargetName(step.backup)}");
                    }
                }
            }
            StringBuilder other = new();
            foreach (PlayerCombatLoadout3D.CooperationOption option in loadout.CooperationOptions)
            {
                if (option != null && option.ItemId != id && loadout.OwnsCooperation(option.ItemId))
                {
                    other.AppendLine(option.DisplayName);
                }
            }
            Note("status-learned", "習得済み・未選択　\n" + (other.Length == 0 ? "なし" : other.ToString()));
        }

        private string Source(ItemCategory category, int id, bool starter)
        {
            bool isSold = _shops.Exists(shop => shop != null && shop.Offers(category, id));
            if (starter) { return isSold ? "初期所持・商人" : "初期所持"; }
            return isSold ? "商人" : "入手済み・経路記録なし";
        }

        private void ShowMagic(CompanionMpManager mp)
        {
            Note("status-magic", "騎士　現在のコアで使える魔法・MP技", true);
            EquipmentDefinition core = loadout.FindCore(loadout.CurrentCoreId)?.Equipment;
            foreach (PlayerCombatLoadout3D.WeaponOption weapon in loadout.Weapons)
            {
                if (weapon == null || !loadout.OwnsWeapon(weapon.ItemId) || weapon.Equipment == null) { continue; }
                WeaponActions moves = weapon.Equipment.ResolveWeaponActions(core, weapon.ItemId == loadout.CurrentWeaponId ? loadout.CurrentGrip : GripMode.OneHanded);
                string origin = $"{weapon.DisplayName}（{Source(ItemCategory.Weapon, weapon.ItemId, weapon.StartingOwned)}）";
                AddSpell("構え＋弱", moves.stanceLight);
                AddSpell("構え＋強", moves.stanceHeavy);
                AddSpell("固有技", moves.technique);
                if (moves.heavy != null && moves.heavy.companionProjectile != null)
                {
                    Note($"status-charge-{weapon.ItemId}", $"{origin}　強溜め　{moves.heavy.companionProjectile.attackName}　追加 MP {moves.heavy.projectileExtraMp}");
                }
                void AddSpell(string input, AttackInfo spell)
                {
                    if (spell == null || (spell.mpCost <= 0 && spell.category != AttackCategory.Magic)) { return; }
                    Spell($"{origin}　{input}", spell);
                }
            }
            foreach (PlayerCombatLoadout3D.SpellOption spell in loadout.Spells)
            {
                if (spell != null && loadout.OwnsSpell(spell.ItemId)) { Spell("旧記録・魔法枠は使用不可", spell.Attack); }
            }
            Note("status-actions", "シスター　戦術で使う行動", true);
            if (mp == null) { Note("status-absent", "同行していません"); }
            else
            {
                Note("status-pray", CompanionTactics3D.CanPray ? $"祈る　加護 Lv. {SisterProgressionTable.k_PrayerLevel} で解放　予備MPからの回復を加速" : $"祈る　加護 Lv. {SisterProgressionTable.k_PrayerLevel} で解放予定");
                foreach (AttackInfo attack in _sister.AvailableAttacks ?? Array.Empty<AttackInfo>())
                {
                    if (attack != null && attack.category == AttackCategory.Magic) { Spell("戦術の行動候補", attack); }
                }
            }
            Note("status-links", "二人の連携　装備で選択", true);
            foreach (PlayerCombatLoadout3D.CooperationOption option in loadout.CooperationOptions)
            {
                if (option == null || !loadout.OwnsCooperation(option.ItemId)) { continue; }
                Note($"status-link-{option.ItemId}", $"{option.DisplayName}（{Source(ItemCategory.CompanionMagic, option.ItemId, option.StartingOwned)}）　"
                    + ExpeditionEquipmentDescription.Describe(option));
            }

            void Spell(string origin, AttackInfo attack)
            {
                if (attack == null) { return; }
                Note("status-spell", $"{origin}　{attack.attackName}　" + ExpeditionEquipmentDescription.DescribeSpell(attack)
                    + (attack.damageMultiplier > 0 ? $"　威力 ×{attack.damageMultiplier:0.##}" : ""));
            }
        }
    }
}
