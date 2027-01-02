using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// GameManagerのコアロジック。MonoBehaviour非依存でテスト可能。
    /// SoACharaDataDic保持、GameEventsハブ、サブマネージャー管理。
    /// </summary>
    public class GameManagerCore : IDisposable
    {
        private SoACharaDataDic _data;
        private readonly ActorRegistry _actors = new ActorRegistry();
        private readonly AIActorObservationTable _actorObservations = new AIActorObservationTable();
        private GameEvents _events;
        private StatusEffectSystem _statusEffects;
        private EquipmentStore _equipment;
        private ActionExecutionSystem _actions;
        private CharacterSpatialTable _spatial;
        private List<IGameSubManager> _subManagers;
        private bool _initialized;
        private bool _disposed;

        public SoACharaDataDic Data => _data;
        public ActorRegistry Actors => _actors;
        public GameEvents Events => _events;
        public StatusEffectSystem StatusEffects => _statusEffects;
        public EquipmentStore Equipment => _equipment;
        public CharacterStatsSystem Stats => _equipment?.Stats;
        public ActionExecutionSystem Actions => _actions;
        /// <summary>登録済みキャラクターの空間情報（位置・向き・速度・接地面・胴の中心）の表。</summary>
        public CharacterSpatialTable Spatial => _spatial;
        public FlagManager Flags { get; }
        public ExpeditionAidUnlocks ExpeditionAid { get; }
        public ChallengeManager Challenges { get; } = new ChallengeManager();
        public LeaderboardManager Leaderboard { get; } = new LeaderboardManager();
        public ExpeditionPlaythrough Playthrough { get; }
        /// <summary>スロットに保存する累計プレイ時間。</summary>
        public ExpeditionPlayTime PlayTime { get; }
        public ExpeditionNextPlaythrough NextPlaythrough { get; }
        public CurrencyManager Currency { get; }
        public ShopStock ShopStock { get; }
        /// <summary>売った品の買い戻し。セーブには含めない。</summary>
        public ShopBuyback ShopBuyback { get; }
        public InventoryManager Inventory { get; }
        public ExpeditionStorage Storage { get; }
        public InventoryFavorites InventoryFavorites { get; }
        public MapPins MapPins { get; }
        public ConsumableBelt ConsumableBelt { get; }
        public LevelUpLogic PlayerLevel { get; }
        public PlayerCombatLoadoutSelection CombatLoadout { get; }
        public ExpeditionCompanionAISettings CompanionAISettings { get; }
        public ExpeditionCompanionReserve CompanionReserve { get; } = new();
        public SisterProgression SisterProgression { get; } = new();
        public WorldItemCollection WorldItems { get; }
        public SaveManager Saves { get; }
        private readonly PermanentPlayerAbilities _permanentAbilities;
        public bool IsInitialized => _initialized;

        /// <summary>同じワールドの個体データを共有する観測者ごとのコンテキストを作る。</summary>
        public AIObservationContext CreateActorObservation() => new AIObservationContext(_actorObservations);

        public GameManagerCore()
        {
            _subManagers = new List<IGameSubManager>();
            _events = new GameEvents(_actors, ActivateProgression);
            Flags = new FlagManager();
            ExpeditionAid = new ExpeditionAidUnlocks(Flags);
            Playthrough = new ExpeditionPlaythrough();
            PlayTime = new ExpeditionPlayTime();
            Currency = new CurrencyManager();
            ShopStock = new ShopStock();
            ShopBuyback = new ShopBuyback();
            Inventory = new InventoryManager();
            Storage = new ExpeditionStorage(Inventory);
            InventoryFavorites = new InventoryFavorites();
            MapPins = new MapPins();
            ConsumableBelt = new ConsumableBelt(Inventory);
            PlayerLevel = new LevelUpLogic();
            CombatLoadout = new PlayerCombatLoadoutSelection(Inventory);
            CompanionAISettings = new ExpeditionCompanionAISettings();
            WorldItems = new WorldItemCollection(Inventory);
            Saves = new SaveManager();
            NextPlaythrough = new ExpeditionNextPlaythrough(Saves, Flags, Playthrough);
            Saves.RegisterDetached(Flags);
            Saves.RegisterDetached(Challenges);
            Saves.RegisterDetached(Leaderboard);
            Saves.RegisterDetached(Playthrough);
            Saves.RegisterDetached(PlayTime);
            Saves.RegisterDetached(NextPlaythrough);
            Saves.RegisterDetached(Currency);
            Saves.RegisterDetached(ShopStock);
            Saves.RegisterDetached(Inventory);
            Saves.RegisterDetached(Storage.SaveData);
            Saves.RegisterDetached(InventoryFavorites);
            Saves.RegisterDetached(MapPins);
            Saves.RegisterDetached(ConsumableBelt);
            Saves.RegisterDetached(PlayerLevel);
            Saves.RegisterDetached(CombatLoadout);
            Saves.RegisterDetached(CompanionAISettings);
            Saves.RegisterDetached(CompanionReserve);
            Saves.RegisterDetached(SisterProgression);
            Saves.RegisterDetached(WorldItems);
            _permanentAbilities = new PermanentPlayerAbilities(Saves);
            Saves.RegisterDetached(_permanentAbilities);
            Saves.Loaded += OnSlotLoaded;
            RegisterSubManager(Saves);
        }

        /// <summary>
        /// 初期化。SoAコンテナを生成し、登録済みサブマネージャーをInitOrder順に初期化する。
        /// </summary>
        public void Initialize(int containerCapacity = 64)
        {
            if (_initialized)
            {
                return;
            }

            _data = new SoACharaDataDic(containerCapacity);
            _equipment = new EquipmentStore(_events, new SoAEquipmentWorld(_data));
            _actions = new ActionExecutionSystem(new SoAExecutionWorld(_data), _actors);
            _statusEffects = new StatusEffectSystem(_data, _events, _actors, _actions, Saves);
            _spatial = new CharacterSpatialTable(containerCapacity);
            _data.Spatial = _spatial;

            // InitOrder昇順でソートして初期化
            _subManagers.Sort((a, b) => a.InitOrder.CompareTo(b.InitOrder));
            foreach (IGameSubManager mgr in _subManagers)
            {
                mgr.Initialize(_data, _events);
            }

            _initialized = true;
        }

        /// <summary>サブマネージャーを登録する（Initialize前に呼ぶ）</summary>
        public void RegisterSubManager(IGameSubManager manager)
        {
            _subManagers.Add(manager);
        }

        /// <summary>キャラクター登録</summary>
        public int RegisterCharacter(int hash, CharacterVitals vitals, CombatStats combat,
            CharacterFlags flags, MoveParams move, ManagedCharacter managed = null,
            CharacterDefenseState defenseState = default)
        {
            CharacterBaseStats basis = CharacterBaseStats.FromValues(vitals, combat, flags, move);
            CharacterGrowth growth = new CharacterGrowth { level = Math.Max(1, vitals.level) };
            vitals.level = growth.level;
            return RegisterCharacterData(hash, basis, growth, vitals, flags, managed, defenseState);
        }

        public int RegisterCharacter(int hash, in CharacterRegistration registration, ManagedCharacter managed = null,
            bool ownsPermanentAbilities = false)
        {
            CharacterVitals vitals = CharacterStatCalculator.CreateVitals(registration.baseStats, registration.growth);
            CharacterFlags flags = registration.flags;
            flags.AbilityFlags = registration.baseStats.abilityFlags;
            return RegisterCharacterData(hash, registration.baseStats, registration.growth,
                vitals, flags, managed, registration.defenseState, ownsPermanentAbilities);
        }

        private int RegisterCharacterData(int hash, in CharacterBaseStats basis, in CharacterGrowth growth,
            CharacterVitals vitals, CharacterFlags flags, ManagedCharacter managed, CharacterDefenseState defenseState,
            bool ownsPermanentAbilities = false)
        {
            if (hash == 0) { throw new ArgumentOutOfRangeException(nameof(hash)); }
            if (_actors.TryGet(hash, out _) || _data.TryGetValue(hash, out _))
            {
                throw new ArgumentException("Character is already registered.", nameof(hash));
            }
            basis.combat.statusDefense.Validate();
            _actors.EnsureGenerationAvailable();
            int index = _data.Add(hash, vitals, basis.combat, flags, basis.movement,
                default, default, default, managed);
            ActorRef registered = _actors.Register(hash);
            _spatial.Add(registered);
            _data.SetBaseStats(hash, basis);
            _data.GetGrowth(hash) = growth;
            defenseState.previousActState = flags.ActState;
            defenseState.continuousJustGuardUntil = -1f;
            _data.GetDefenseState(hash) = defenseState;
            _statusEffects.Register(hash);
            _equipment.Register(hash);
            _actions.RegisterActor(hash);
            if (ownsPermanentAbilities && !_events.ProgressionOwner.IsValid && (flags.Feature & CharacterFeature.Player) != 0)
            {
                Stats.SetPermanentAbilityOwner(hash, _permanentAbilities);
            }
            if (_actors.IsCurrent(registered)) { _events.FireCharacterRegistered(hash); }
            return index;
        }

        private void ActivateProgression(ActorRef owner) =>
            Stats.SetPermanentAbilityOwner(owner.Hash, _permanentAbilities, PlayerLevel.Growth);

        private void OnSlotLoaded(int _)
        {
            _statusEffects?.ClearConfusionOnLoad();
            _permanentAbilities.PublishLoaded();
            Stats?.RefreshPermanentAbilityOwner();
        }

        public void ApplyCharacterGrowth(int hash, in CharacterGrowth growth)
        {
            if (!Stats.ApplyGrowth(hash, growth))
            {
                throw new KeyNotFoundException($"Character {hash} is not registered.");
            }
        }

        /// <summary>世代・身体・SoAのいずれも変更していない時点で解除可否を判定する。</summary>
        public ActorRef EnsureCanUnregisterCharacter(int hash)
        {
            _data.EnsureCanChangeStructure();
            _equipment.EnsureCanUnregister(hash);
            if (!_actors.TryGet(hash, out ActorRef actor))
            {
                throw new KeyNotFoundException($"Character {hash} is not registered.");
            }
            return actor;
        }

        public void UnregisterCharacter(int hash) => UnregisterCharacter(hash, null);

        /// <summary>世代を失効させた後は、通知の例外でも削除を完了してから呼び出し元へ伝える。</summary>
        public void UnregisterCharacter(int hash, Action<ActorRef> releaseRuntime)
        {
            ActorRef removed = EnsureCanUnregisterCharacter(hash);
            _actors.Unregister(hash);
            _spatial.Remove(hash);
            Exception failure = null;
            try { _actions.RemoveActor(hash); }
            catch (Exception exception) { failure = exception; }
            try { _statusEffects.Unregister(hash); }
            catch (Exception exception) { failure ??= exception; }
            try { _equipment.Unregister(hash); }
            catch (Exception exception) { failure ??= exception; }
            _data.Remove(hash);
            if (releaseRuntime != null)
            {
                try { releaseRuntime(removed); }
                catch (Exception exception) { failure ??= exception; }
            }
            try { _events.UnbindProgression(removed); }
            catch (Exception exception) { failure ??= exception; }
            try { _events.FireCharacterRemoved(hash); }
            catch (Exception exception) { failure ??= exception; }
            if (failure != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw(); }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            NextPlaythrough.Dispose();
            CompanionAISettings.Dispose();
            foreach (IGameSubManager mgr in _subManagers)
            {
                mgr.Dispose();
            }

            _spatial?.Dispose();
            _actorObservations.Dispose();
            _actions?.Dispose();
            _equipment?.Dispose();
            _statusEffects?.Dispose();
            _data?.Dispose();
            _events?.Dispose();
            _actors.Clear();
            _subManagers.Clear();
            _initialized = false;
            _disposed = true;
        }
    }
}
