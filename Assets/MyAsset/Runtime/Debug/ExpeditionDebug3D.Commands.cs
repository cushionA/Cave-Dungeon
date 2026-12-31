#if UNITY_EDITOR
using System;
using Game.Core;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ExpeditionDebug3D
    {
        private const int k_Funds = 500;
        private const int k_Refill = 10;
        private enum Command
        {
            Recover, Weaken, Poison, Sustain, Normal, Funds, Level, Gear, Items, Allies,
            Army, Phase, Finish, Save, Load, Cycle, Restart
        }

        private bool _refill;
        public static string[] Commands => Enum.GetNames(typeof(Command));

        public object Inspect()
        {
            var areas = GameManager.LevelStreaming?.Orchestrator;
            return new
            {
                ready = IsReady, moving = IsMoving, lastLanding = LastLanding, status = Status, area = areas?.ActiveScene,
                encounter = _boss != null && _boss.IsRunning ? "boss" : _bridge != null && _bridge.IsRunning ? "bridge"
                    : _drill != null && _drill.IsTraining ? "drill" : null,
                knight = Describe(_knight), sister = Describe(_sister), boss = Describe(_boss != null ? _boss.ActiveBoss : null),
                phase = _boss != null ? _boss.CurrentPhase : -1, summons = _deployment != null ? _deployment.ActiveCount : 0,
                elevators = Array.ConvertAll(_elevators, DescribeElevator),
                sustain = _refill, level = GameManager.PlayerLevel?.Level, funds = GameManager.Currency?.Balance,
                stations = Array.ConvertAll(stations, station => new { station.id, station.label, station.hint }),
                commands = Commands
            };
        }

        private static object DescribeElevator(Elevator3D lift)
        {
            if (lift == null || lift.Platform == null) { return null; }
            Vector3 position = lift.Platform.transform.position;
            return new { lift.name, active = lift.isActiveAndEnabled, state = lift.State.ToString(), position.x, position.y, position.z };
        }

        private static object Describe(CharacterActor3D actor)
        {
            if (actor == null || !actor.Actor.IsValid) { return null; }
            Vector3 feet = actor.Motor.FeetPosition;
            CharacterResources resources = GameManager.Data.GetResources(actor.Actor.Hash);
            return new
            {
                feet.x, feet.y, feet.z, grounded = actor.Motor.IsGrounded, hp = resources.currentHp,
                mp = resources.currentMp, stamina = resources.currentStamina, armor = resources.currentArmor
            };
        }

        public bool TryRun(string id)
        {
            if (!IsReady || string.IsNullOrWhiteSpace(id)) { return false; }
            if (!Enum.TryParse(id, true, out Command command))
            {
                return TryJump(id);
            }

            if (!command.ToString().Equals(id, StringComparison.OrdinalIgnoreCase)) { return false; }
            switch (command)
            {
                case Command.Recover:
                    GameManager.StatusEffects.ClearAll(_knight.Actor.Hash);
                    RefillParty();
                    break;
                case Command.Weaken:
                    _refill = false;
                    int hash = _knight.Actor.Hash;
                    GameManager.Data.GetResources(hash).currentHp = Mathf.Max(1, GameManager.Data.GetVitalLimits(hash).maxHp / 4);
                    break;
                case Command.Poison:
                    if (!Poison()) { return false; }
                    break;
                case Command.Sustain:
                case Command.Normal:
                    _refill = command == Command.Sustain;
                    break;
                case Command.Funds:
                    int before = GameManager.Currency.Balance;
                    GameManager.Currency.Add(k_Funds);
                    int total = GameManager.Currency.Balance;
                    GameManager.Events.FireCurrencyChanged(total - before, total);
                    break;
                case Command.Level:
                    if (!_growth.TryAwardExploration("debug-level-" + _growth.Level, _growth.ExpForNextLevel - _growth.CurrentExp))
                    {
                        return false;
                    }
                    break;
                case Command.Gear: GrantGear(); break;
                case Command.Items: GrantItems(); break;
                case Command.Allies: UnlockAllies(); break;
                case Command.Army:
                    if (!DeployGarrison()) { return false; }
                    break;
                case Command.Phase:
                case Command.Finish:
                    CharacterActor3D boss = _boss.ActiveBoss;
                    if (boss == null) { return false; }
                    int target = boss.Actor.Hash;
                    int hp = command == Command.Finish ? 1 : Mathf.Max(1, GameManager.Data.GetVitalLimits(target).maxHp / 4);
                    ref CharacterResources resources = ref GameManager.Data.GetResources(target);
                    resources.currentHp = Mathf.Min(hp, resources.currentHp);
                    break;
                case Command.Save:
                    if (!_camp.TrySaveCurrentSlot()) { return false; }
                    break;
                case Command.Load:
                    LevelStreamingOrchestrator areas = GameManager.LevelStreaming.Orchestrator;
                    if (areas.ActiveScene != areas.PersistentScene || EncounterSession3D.IsRunningIn(_world)) { return false; }
                    ExpeditionSlot slot = ExpeditionLaunch.ReadSlot(Store, GameManager.Saves.ActiveSlotIndex, path => path == k_World);
                    if (!_camp.TryRestoreFromTitle(GameManager.Saves, slot)) { return false; }
                    break;
                case Command.Cycle: _cycle.MarkCampaignCleared(); break;
                case Command.Restart:
                    _returning = true;
                    _refill = false;
                    EditorSceneManager.LoadSceneAsyncInPlayMode(ExpeditionSceneLoading.TitlePath,
                        new LoadSceneParameters(LoadSceneMode.Additive));
                    break;
                default: return false;
            }
            Status = command.ToString();
            return true;
        }

        private void FixedUpdate()
        {
            if (_refill && InField) { RefillParty(); }
        }

        private void RefillParty()
        {
            Refill(_knight);
            Refill(_sister);
            _deployment.CopyActiveSummons(_summons);
            foreach (ExpeditionSummonDeployment3D.DeployedSummon summon in _summons)
            {
                if (MultiLockTargeting3D.TryGetActor(summon.Actor, out CharacterActor3D unit)) { Refill(unit); }
            }
        }

        private static void Refill(CharacterActor3D actor)
        {
            if (actor == null || !actor.IsAlive) { return; }
            int hash = actor.Actor.Hash;
            if (GameManager.Data.GetFlags(hash).IsVanished) { return; }
            CharacterVitalLimits limits = GameManager.Data.GetVitalLimits(hash);
            ref CharacterResources resources = ref GameManager.Data.GetResources(hash);
            resources.currentHp = limits.maxHp;
            resources.currentMp = limits.maxMp;
            resources.currentStamina = limits.maxStamina;
            resources.currentArmor = limits.maxArmor;
        }

        private bool Poison()
        {
            int hash = _knight.Actor.Hash;
            return GameManager.StatusEffects.Apply(hash, new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = 8f, tickInterval = 1f, tickDamage = 3f
            }, hash);
        }

        private void GrantGear()
        {
            PlayerCombatLoadout3D loadout = _knight.CombatLoadout;
            InventoryManager bag = GameManager.Inventory;
            foreach (PlayerCombatLoadout3D.WeaponOption item in loadout.Weapons) { bag.Add(item.ItemId, ItemCategory.Weapon, 1, 1); }
            foreach (PlayerCombatLoadout3D.ShieldOption item in loadout.Shields) { bag.Add(item.ItemId, ItemCategory.Shield, 1, 1); }
            foreach (PlayerCombatLoadout3D.CoreOption item in loadout.Cores) { bag.Add(item.ItemId, ItemCategory.Core, 1, 1); }
            foreach (PlayerCombatLoadout3D.SpellOption item in loadout.Spells) { bag.Add(item.ItemId, ItemCategory.PlayerMagic, 1, 1); }
            foreach (PlayerCombatLoadout3D.CooperationOption item in loadout.CooperationOptions) { bag.Add(item.ItemId, ItemCategory.CompanionMagic, 1, 1); }
        }

        private void GrantItems()
        {
            foreach (ConsumableDefinition item in _items.Items)
            {
                GameManager.Inventory.Add(item.ItemId, ItemCategory.Consumable, k_Refill, item.MaxStack);
            }
        }

        private void UnlockAllies()
        {
            foreach (string species in new[] { "goblin-engineer", "cave-sentinel" })
            {
                GameManager.ExpeditionAid.TryComplete(species, new[] { new ExpeditionAidUnlocks.Completion(species, species) });
            }
        }

        private bool DeployGarrison()
        {
            if (_troops == null || !_troops.gameObject.activeInHierarchy || _bridge.IsRunning)
            {
                return false;
            }
            foreach (Transform unit in _troops) { unit.gameObject.SetActive(true); }
            return true;
        }
    }
}
#endif
