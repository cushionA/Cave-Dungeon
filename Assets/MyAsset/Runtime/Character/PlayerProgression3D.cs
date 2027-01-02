using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>遠征の経験値と能力配分を、現在の騎士へ反映する。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class PlayerProgression3D : MonoBehaviour
    {
        private const string k_ExplorationFlagPrefix = "expedition.experience.discovery.";

        [SerializeField] private CharacterActor3D companion;
        [SerializeField] private ExpeditionSummonDeployment3D summonDeployment;

        private readonly List<ExpeditionSummonDeployment3D.DeployedSummon> _summons = new();
        private CharacterActor3D _actor;
        private GameManager _world;
        private GameEvents _events;
        private SaveManager _saves;
        private LevelUpLogic _level;
        private IDisposable _registration;
        private ActorRef _registered;

        public int Level => _level?.Level ?? 1;
        public int CurrentExp => _level?.CurrentExp ?? 0;
        public int ExpForNextLevel => _level != null ? _level.GetExpForNextLevel() : 100;
        public int AvailablePoints => _level?.AvailablePoints ?? 0;
        public StatModifier AllocatedStats => _level?.AllocatedStats ?? default;

        private void Awake() => _actor = GetComponent<CharacterActor3D>();
        private void OnEnable() => Connect();
        private void Start() => Connect();

        private void Connect()
        {
            if (_saves != null || GameManager.Instance == null) { return; }
            _world = GameManager.Instance;
            _events = GameManager.Events;
            _saves = GameManager.Saves;
            _level = GameManager.PlayerLevel;
            _registration = _events.OnCharacterRegistered.Subscribe(OnCharacterRegistered);
            _saves.Loaded += OnSaveLoaded;
            BindOwner();
        }

        private void OnDisable()
        {
            _registration?.Dispose();
            _events?.UnbindProgression(_registered);
            if (_saves != null) { _saves.Loaded -= OnSaveLoaded; }
            _registration = null;
            _registered = default;
            _world = null;
            _events = null;
            _saves = null;
            _level = null;
        }

        public bool CanAllocatePoint(StatType stat) => TryReadAvailablePlayer(out _)
            && _level.CanAllocatePoint(stat, _actor.Definition.statCaps);

        public bool TryAllocatePoint(StatType stat)
        {
            if (!TryReadAvailablePlayer(out _) || !_level.AllocatePoint(stat, _actor.Definition.statCaps)) { return false; }
            ApplyGrowth();
            return true;
        }

        /// <summary>作者が指定した発見の経験値を、同じ保存状態で一度だけ受け取る。</summary>
        public bool TryAwardExploration(string rewardId, int experience)
        {
            if (experience <= 0 || string.IsNullOrWhiteSpace(rewardId)
                || !TryReadAvailablePlayer(out ActorRef player)) { return false; }
            FlagManager flags = GameManager.Flags;
            string key = k_ExplorationFlagPrefix + rewardId.Trim();
            return flags.TryClaimGlobalFlag(key, () => Award(player, experience)?.Invoke());
        }

        private bool TryReadPlayer(out ActorRef player)
        {
            player = default;
            if (_world == null || _world != GameManager.Instance || _actor == null || _level == null) { return false; }
            player = _actor.Actor;
            return player.IsValid && player == _registered && player == _events.ProgressionOwner
                && (GameManager.Data.GetFlags(player.Hash).Feature & CharacterFeature.Player) != 0;
        }

        private bool TryReadAvailablePlayer(out ActorRef player) => TryReadPlayer(out player) && !_saves.IsApplyingLoad && _actor.IsAlive
            && !GameManager.Data.GetFlags(player.Hash).IsVanished;

        private void OnCharacterRegistered(int hash)
        {
            if (hash == _actor.ObjectHash) { BindOwner(); }
        }

        private void BindOwner()
        {
            ActorRef owner = _actor.Actor;
            if (!owner.IsValid || (GameManager.Data.GetFlags(owner.Hash).Feature & CharacterFeature.Player) == 0) { return; }
            _registered = owner;
            _events.BindProgression(owner, OnDeathResolved);
        }

        private void OnSaveLoaded(int _) => ApplyGrowth();

        private void ApplyGrowth()
        {
            if (TryReadPlayer(out ActorRef player)) { _world.ApplyCharacterGrowth(player.Hash, _level.Growth); }
        }

        private Action OnDeathResolved(ActorDeathEvent death)
        {
            if (!TryReadPlayer(out ActorRef player)
                || !GameManager.Actors.IsCurrent(death.Dead)) { return null; }

            SoACharaDataDic data = GameManager.Data;
            CharacterFlags dead = data.GetFlags(death.Dead.Hash);
            if (dead.ActState != ActState.Dead || (dead.OriginalBelong & CharacterBelong.Enemy) == 0
                || data.GetResources(death.Dead.Hash).currentHp > 0
                || data.GetManaged(death.Dead.Hash) is not CharacterActor3D defeated || defeated == null
                || defeated.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()
                || !defeated.TryGetComponent(out DefeatExperience3D reward)
                || !reward.TryClaim(death.Dead, out int experience)) { return null; }

            // 部外者の撃破・復元中の撃破も結果を確定し、別の攻撃者による再通知を防ぐ。
            if (_saves.IsApplyingLoad || !GameManager.Actors.IsCurrent(death.Killer)) { return null; }
            bool partyKill = death.ProjectilePartyOwner is ActorRef recipient
                ? recipient == player : IsPartyKiller(death.Killer, player);
            if (!partyKill) { return null; }
            CharacterBelong killerBelong = data.GetFlags(death.Killer.Hash).OriginalBelong;
            if ((killerBelong & CharacterBelong.Ally) == 0 || !AttackTargetRules.CanAffect(death.Killer, killerBelong,
                death.Dead, dead.OriginalBelong, AttackTargetRelation.Hostile)) { return null; }

            if (reward.StrongEnemyPlacement != null && (dead.Feature & CharacterFeature.Boss) == 0)
            {
                _world.CollectBlessingShard(reward.StrongEnemyPlacement, defeated.Motor.FeetPosition);
            }
            CurrencyManager currency = GameManager.Currency;
            int previousBalance = currency.Balance;
            currency.Add(reward.RollCurrency());
            int earnedCurrency = currency.Balance - previousBalance;
            reward.SpawnItemDrops();
            return Award(player, experience, earnedCurrency, currency.Balance);
        }

        // 弾ごとに射手と受領する騎士の世代を記録し、着弾時の生存者一覧からは選び直さない。
        internal readonly struct ProjectileCredit
        {
            private readonly SaveManager _saves;
            private readonly ProjectileReward _reward;
            private readonly ActorRef _partySource;

            internal ProjectileCredit(ActorRef source)
            {
                _saves = GameManager.Saves;
                ActorRef player = GameManager.Events.ProgressionOwner;
                _reward = new ProjectileReward(_saves, player);
                _partySource = default;
                if (!source.IsValid || !player.IsValid || _saves.IsApplyingLoad
                    || (GameManager.Data.GetFlags(source.Hash).OriginalBelong & CharacterBelong.Ally) == 0
                    || GameManager.Data.GetManaged(player.Hash) is not CharacterActor3D knight || knight == null
                    || !knight.TryGetComponent(out PlayerProgression3D progression)
                    || !progression.TryReadPlayer(out ActorRef current) || current != player) { return; }
                if (progression.IsPartyKiller(source, player)) { _partySource = source; }
            }

            private bool IsCurrent => _saves == GameManager.Saves && _reward.IsCurrent(_saves)
                && GameManager.Events.ProgressionOwner == _reward.Owner;

            // 待機終了と反射で帰属を取り直すときも、旧スロットの弾を新しい進行に移さない。
            internal ProjectileCredit TransferTo(ActorRef source) => IsCurrent ? new ProjectileCredit(source) : default;

            internal ProjectileReward ForSource(ActorRef source) =>
                _partySource.IsValid && _partySource == source && IsCurrent ? _reward : default;
        }

        private bool IsPartyKiller(ActorRef killer, ActorRef player)
        {
            if (killer == player || (companion != null && companion.Actor == killer)) { return true; }
            if (summonDeployment == null) { return false; }
            summonDeployment.CopyActiveSummons(_summons);
            foreach (ExpeditionSummonDeployment3D.DeployedSummon summon in _summons)
            {
                if (summon.Actor == killer) { return true; }
            }
            return false;
        }

        // 能力と残高は被弾通知前に確定する。表示用の通知だけを死亡通知の後に渡す。
        private Action Award(ActorRef player, int experience, int earnedCurrency = 0, int total = 0)
        {
            if (_level.Level >= _level.MaxLevel) { experience = 0; }
            if (experience <= 0 && earnedCurrency <= 0) { return null; }
            SaveManager saves = _saves;
            ulong revision = saves.LoadRevision;
            ulong selection = saves.ActiveSlotRevision;
            int gained = experience > 0 ? _level.AddExp(experience) : 0;
            int newLevel = _level.Level;
            if (gained > 0) { ApplyGrowth(); }

            bool IsCurrent() => saves == _saves && saves.LoadRevision == revision && saves.ActiveSlotRevision == selection
                && TryReadPlayer(out ActorRef current) && current == player;
            return () =>
            {
                if (experience > 0 && IsCurrent()) { _events.FireExpGained(player.Hash, experience); }
                if (gained > 0 && IsCurrent()) { _events.FireLevelUp(player.Hash, newLevel); }
                if (earnedCurrency > 0 && IsCurrent()) { _events.FireCurrencyChanged(earnedCurrency, total); }
            };
        }
    }
}
