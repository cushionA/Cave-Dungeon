using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Runtime
{
    /// <summary>
    /// GameManagerCoreのMonoBehaviourラッパー。
    /// Singleton。static Data/Eventsでゲーム全体からアクセスする。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public partial class GameManager : MonoBehaviour, ISimulationTickWorld
    {
        /// <summary>
        /// SoAコンテナ初期容量。同時登録キャラクター数（プレイヤー+仲間+敵+召喚+混乱+その他）を包含する。
        /// 自動生成コンテナは固定容量で超過時に InvalidOperationException を投げるため、
        /// ボス戦 + 弾幕 + 召喚獣の最大同時存在数を考慮して余裕を持たせる。
        /// </summary>
        private const int k_InitialContainerCapacity = 256;

        /// <summary>SoA 容量使用率警告閾値（開発ビルドのみ）。</summary>
        private const float k_CapacityWarningThreshold = 0.8f;

        /// <summary>警告発報済みフラグ（同一閾値で連続ログを出さない）。</summary>
        private bool _capacityWarningFired;

        private GameManagerCore _core;
        private CharacterSpatialSampler3D _spatialSampler;
        private GameLoop _loop;
        private GameActionRuntime _actions;
        private AddressableCombatPrefabs3D _combatPrefabs3D;
        private readonly HashSet<Scene> _pendingProjectileWarmup = new();
        private readonly List<int> _simulationHashes = new List<int>();
        private readonly List<ActorRef> _simulationActors = new List<ActorRef>();
        private readonly Dictionary<Collider, ActorRef> _characterBodyRefs3D = new();
        private readonly SimulationTickRunner _simulation = new SimulationTickRunner();
        [NoAutoStaticsCleanup]
        private static readonly Func<ActorRef, CompanionMpManager> s_PeriodicDamageBarrier =
            DamageReceiver.GetPeriodicDamageBarrier3D;
        [SerializeField] private StatusEffectCatalog _statusEffectCatalog;
        private StatusEffectPresentationController _statusEffectPresentation;

        /// <summary>
        /// 登録された IGameSubManager を型別にインデックスする。
        /// SubManager 追加時に GameManager の編集を不要にするための中央カタログ。
        /// Key は具象型 (例: <see cref="ProjectileManager3D"/>)、値は同じインスタンスを IGameSubManager として保持する。
        /// </summary>
        private readonly Dictionary<Type, IGameSubManager> _subManagers = new Dictionary<Type, IGameSubManager>();

        [AutoStaticsCleanup]
        public static GameManager Instance { get; private set; }
        internal Scene OriginScene { get; private set; }
        internal OrdinaryEnemySpawner3D.WorldState OrdinaryEnemySpawns { get; private set; }
        public GameLoop Loop => _loop;
        public static SoACharaDataDic Data => Instance != null ? Instance._core.Data : null;
        private AIManager3D _ai;
        internal static AIManager3D AI => Instance != null ? Instance._ai : null;
        public static GameEvents Events => Instance != null ? Instance._core.Events : null;
        public static StatusEffectSystem StatusEffects => Instance != null ? Instance._core.StatusEffects : null;
        public static EquipmentStore Equipment => Instance != null ? Instance._core.Equipment : null;
        public static ActorRegistry Actors => Instance != null ? Instance._core.Actors : null;
        /// <summary>登録済みキャラクターの空間情報の表。固定更新で3D移動後の空間情報を記録する。</summary>
        public static CharacterSpatialTable Spatial => Instance != null ? Instance._core.Spatial : null;
        internal static AIObservationContext CreateActorObservation() => Instance._core.CreateActorObservation();
        public static CharacterStatsSystem Stats => Instance != null ? Instance._core.Stats : null;
        public static GameActionRuntime Actions => Instance != null ? Instance._actions : null;
        public static ExpeditionAidUnlocks ExpeditionAid => Instance != null ? Instance._core.ExpeditionAid : null;
        public static ChallengeManager Challenges => Instance != null ? Instance._core.Challenges : null;
        public static LeaderboardManager Leaderboard => Instance != null ? Instance._core.Leaderboard : null;
        public static ExpeditionPlaythrough Playthrough => Instance != null ? Instance._core.Playthrough : null;
        public static ExpeditionNextPlaythrough NextPlaythrough => Instance != null ? Instance._core.NextPlaythrough : null;
        public static CurrencyManager Currency => Instance != null ? Instance._core.Currency : null;
        public static ShopStock ShopStock => Instance != null ? Instance._core.ShopStock : null;
        public static ShopBuyback ShopBuyback => Instance != null ? Instance._core.ShopBuyback : null;
        public static InventoryManager Inventory => Instance != null ? Instance._core.Inventory : null;
        internal static ExpeditionStorage Storage => Instance != null ? Instance._core.Storage : null;
        public static InventoryFavorites InventoryFavorites => Instance != null ? Instance._core.InventoryFavorites : null;
        public static MapPins MapPins => Instance != null ? Instance._core.MapPins : null;
        public static ConsumableBelt ConsumableBelt => Instance != null ? Instance._core.ConsumableBelt : null;
        public static PlayerCombatLoadoutSelection CombatLoadout => Instance != null ? Instance._core.CombatLoadout : null;
        public static WorldItemCollection WorldItems => Instance != null ? Instance._core.WorldItems : null;
        public static SaveManager Saves => Instance != null ? Instance._core.Saves : null;
        internal static ExpeditionCompanionReserve CompanionReserve => Instance != null ? Instance._core.CompanionReserve : null;
        internal static SisterProgression SisterProgression => Instance != null ? Instance._core.SisterProgression : null;
        internal static ExpeditionCompanionAISettings CompanionAISettings => Instance != null ? Instance._core.CompanionAISettings : null;
        internal static LevelUpLogic PlayerLevel => Instance != null ? Instance._core.PlayerLevel : null;
        internal static FlagManager Flags => Instance != null ? Instance._core.Flags : null;
        public static StatusEffectCatalog StatusEffectCatalog => Instance != null ? Instance._statusEffectCatalog : null;

        public static ProjectileManager3D Projectiles3D => GetSubManager<ProjectileManager3D>();

        // 同時撃破でも各地点で演出するため、最後の回収から3秒間だけ位置を保持する。
        // 所持数は常に SisterProgression の配置 ID から読み、通知自体は保存しない。
        private readonly List<(double time, Vector3 feet)> _shardDrops = new();
        private ulong _shardLoad;
        private ulong _shardSlot;

        internal IReadOnlyList<(double time, Vector3 feet)> RecentShardDrops
        {
            get
            {
                if (_shardDrops.Count > 0 && (_shardLoad != _core.Saves.LoadRevision
                    || _shardSlot != _core.Saves.ActiveSlotRevision || Time.timeAsDouble - _shardDrops[^1].time >= 3d))
                {
                    _shardDrops.Clear();
                }
                return _shardDrops;
            }
        }

        internal void CollectBlessingShard(string placement, Vector3 feet)
        {
            if (_core.Saves.IsApplyingLoad || !_core.SisterProgression.RecordDefeat(placement)) { return; }
            if (RecentShardDrops.Count == 0)
            {
                _shardLoad = _core.Saves.LoadRevision;
                _shardSlot = _core.Saves.ActiveSlotRevision;
            }
            _shardDrops.Add((Time.timeAsDouble, feet));
        }

        internal async UniTask PreloadCombatAssetsAsync()
        {
            await _combatPrefabs3D.PreloadAsync();
            if (this == null || !_combatPrefabs3D.IsReady) { return; }
            PrewarmProjectileVisuals(OriginScene);
            foreach (Scene scene in _pendingProjectileWarmup) { PrewarmProjectileVisuals(scene); }
            _pendingProjectileWarmup.Clear();
        }

        internal void PrewarmProjectileVisuals(Scene scene)
        {
            if (!scene.isLoaded) { return; }
            if (!_combatPrefabs3D.IsReady)
            {
                _pendingProjectileWarmup.Add(scene);
                return;
            }
            Projectiles3D?.PrewarmVisuals(scene, _combatPrefabs3D.ProjectileVisuals);
        }

        private void OnCombatSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene == OriginScene) { PrewarmProjectileVisuals(scene); }
        }

        private void OnCombatSceneUnloaded(Scene scene) => _pendingProjectileWarmup.Remove(scene);

        internal static GameObject ResolveCombatPrefab3D(string guid, GameObject directPrefab)
        {
            if (string.IsNullOrEmpty(guid)) { return directPrefab; }
            return Instance != null ? Instance._combatPrefabs3D.Resolve(guid, directPrefab) : null;
        }

        /// <summary>
        /// LevelStreamingController への薄いプロキシ。
        /// </summary>
        public static LevelStreamingController LevelStreaming => GetSubManager<LevelStreamingController>();

        /// <summary>
        /// 登録済み IGameSubManager を型指定で取得する汎用アクセサ。
        /// Instance 未初期化時、または該当型が未登録の場合は null を返す。
        /// </summary>
        /// <typeparam name="T">取得したい IGameSubManager 実装型 (MonoBehaviour 継承想定)</typeparam>
        /// <returns>登録済みインスタンス、未登録なら null</returns>
        public static T GetSubManager<T>() where T : class, IGameSubManager
        {
            if (Instance == null)
            {
                return null;
            }

            if (Instance._subManagers.TryGetValue(typeof(T), out IGameSubManager mgr))
            {
                return mgr as T;
            }

            return null;
        }

        /// <summary>
        /// SoAコンテナにキャラクターが存在するか検証する共通ヘルパー。
        /// "Data == null || !Data.TryGetValue" パターンの一元化。
        /// </summary>
        public static bool IsCharacterValid(int hash)
        {
            return Data != null && Data.TryGetValue(hash, out int _);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                // Single ロードで前の遠征が終了した後は、同じ管理者が次周の開始シーンを担当する。
                if (!Instance.OriginScene.isLoaded
                    && NextPlaythrough?.StartScenePath == ExpeditionSceneLoading.CanonicalPath(gameObject.scene.path))
                {
                    Instance.OriginScene = gameObject.scene;
                }
                Destroy(gameObject);
                return;
            }

            OriginScene = gameObject.scene;
            _combatPrefabs3D = AddressableCombatPrefabs3D.ClaimForWorld(OriginScene) ?? new AddressableCombatPrefabs3D();
            Instance = this;
            DontDestroyOnLoad(gameObject);

            _core = new GameManagerCore();
            _core.Initialize(k_InitialContainerCapacity);
            _core.PlayerLevel.SetStatCapsResolver(() =>
            {
                ActorRef owner = _core.Events.ProgressionOwner;
                return _core.Actors.IsCurrent(owner) && _core.Data.GetManaged(owner.Hash) is CharacterActor3D knight
                    && knight != null && knight.Definition != null ? knight.Definition.statCaps : null;
            });
            _ai = new AIManager3D(_core.Events, _core.Saves);
            OrdinaryEnemySpawns = new OrdinaryEnemySpawner3D.WorldState(_core.Saves, _core.Events);
            _spatialSampler = new CharacterSpatialSampler3D(_core.Spatial, _core.Data);
            _actions = new GameActionRuntime(_core.Data, _core.Events, _core.Actions);
            _statusEffectPresentation = new StatusEffectPresentationController(_core.Data, _core.StatusEffects.Store, _statusEffectCatalog);
            _loop = new GameLoop(this, _actions, _statusEffectPresentation);
            _loop.Install();

            InitializeSubManagers();
            SceneManager.sceneLoaded += OnCombatSceneLoaded;
            SceneManager.sceneUnloaded += OnCombatSceneUnloaded;
            if (Application.isPlaying) { PreloadCombatAssetsOnStartup().Forget(); }
        }

        private async UniTask PreloadCombatAssetsOnStartup()
        {
            try { await PreloadCombatAssetsAsync(); }
            catch (OperationCanceledException) when (_combatPrefabs3D.IsDisposed) { }
            catch (Exception error) { Debug.LogWarning($"Could not preload 3D combat presentation assets: {error.Message}", this); }
        }

        internal float CombatTime => _simulation.CurrentTime ?? Time.time;

        /// <summary>固定更新の移動後に空間情報を採取し、共通の行動と飛翔体を進める。</summary>
        public void SimulationTick(float deltaTime, float currentTime)
        {
            if (_core == null || _core.Data == null) { return; }
            _simulation.Run(this, deltaTime, currentTime);
        }

        void ISimulationTickWorld.CaptureSimulationActors()
        {
            _simulationHashes.Clear();
            _core.Data.GetAllHashes(_simulationHashes);
            _simulationActors.Clear();
            for (int i = 0; i < _simulationHashes.Count; i++)
            {
                if (_core.Actors.TryGet(_simulationHashes[i], out ActorRef actor))
                {
                    _simulationActors.Add(actor);
                }
            }
        }

        void ISimulationTickWorld.CaptureSimulationPhysics()
        {
            // MonoBehaviourのFixedUpdateで移動した結果を技、飛翔体、HUDで共有する。
            _spatialSampler.SampleAll();
        }

        private readonly List<long> _finishingShots = new();
        private Predicate<long> _deferForProjectile;

        private bool DeferForProjectile(long id)
        {
            if (Projectiles3D?.HasShotForAction(id) != true) { return false; }
            if (!_finishingShots.Contains(id)) { _finishingShots.Add(id); }
            return true;
        }

        private void CompleteFinishingShots()
        {
            // 中断・死亡で既に終了した ID に Complete は作用しない。次の更新に受付を持ち越さない。
            try
            {
                for (int i = 0; i < _finishingShots.Count; ++i) { _core.Actions.Complete(_finishingShots[i]); }
            }
            finally { _finishingShots.Clear(); }
        }

        bool ISimulationTickWorld.AdvanceSimulationActions(float deltaTime, float currentTime)
        {
            _core.StatusEffects.Tick(deltaTime, s_PeriodicDamageBarrier);
            try
            {
                _core.Actions.Tick(deltaTime, _deferForProjectile ??= DeferForProjectile);
                return _actions.TickSimulationActions();
            }
            catch
            {
                CompleteFinishingShots();
                throw;
            }
        }

        void ISimulationTickWorld.AdvanceSimulationProjectiles(float deltaTime, bool transformsCurrent)
        {
            try { Projectiles3D?.SimulationTick(deltaTime, transformsCurrent); }
            finally { CompleteFinishingShots(); }
        }

        private int _playTimeHolds;

        // 戦闘準備中も世界は更新する。計測の停止は開いた時のワールドにだけ適用する。
        internal IDisposable SuspendPlayTime()
        {
            _playTimeHolds++;
            return R3.Disposable.Create(() => _playTimeHolds--);
        }

        void ISimulationTickWorld.CompleteSimulationTick(float deltaTime)
        {
            // 一時停止中（Time.timeScale = 0）は固定更新が走らないため、プレイ時間に数えない。
            if (_playTimeHolds == 0) { _core.PlayTime.Add(deltaTime); }
            for (int i = 0; i < _simulationActors.Count; i++)
            {
                ActorRef actor = _simulationActors[i];
                if (!_core.Actors.IsCurrent(actor) || _core.Data.GetManaged(actor.Hash) is not CharacterActor3D character
                    || character == null || !character.isActiveAndEnabled) { continue; }

                CharacterFlags flags = _core.Data.GetFlags(actor.Hash);
                bool isDead = flags.ActState == ActState.Dead || _core.Data.GetResources(actor.Hash).currentHp <= 0;
                character.SyncDeathCollision(isDead);
                if (!isDead)
                {
                    character.PrepareObservationTick(deltaTime);
                }
                if (!flags.IsVanished && (flags.Feature & (CharacterFeature.Player | CharacterFeature.Companion)) != 0)
                {
                    character.RecoverStamina(deltaTime, _actions.IsDodging(actor.Hash));
                }
            }
        }

        /// <summary>
        /// 子オブジェクトの IGameSubManager 実装を一括取得し、InitOrder 昇順で初期化する。
        /// Streaming(100) を ProjectileManager3D(310) より先に初期化する。
        /// 取得したインスタンスは <see cref="_subManagers"/> に具象型をキーとして登録し、
        /// <see cref="GetSubManager{T}"/> / <see cref="Projectiles3D"/> /
        /// <see cref="LevelStreaming"/> からアクセスできる。SubManager 追加時は IGameSubManager を実装するだけでよい。
        /// </summary>
        private void InitializeSubManagers()
        {
            // 1回の走査で全 IGameSubManager を取得
            IGameSubManager[] subManagers = GetComponentsInChildren<IGameSubManager>(true);

            // InitOrder 昇順ソート
            Array.Sort(subManagers, (a, b) => a.InitOrder.CompareTo(b.InitOrder));

            _subManagers.Clear();

            for (int i = 0; i < subManagers.Length; i++)
            {
                IGameSubManager mgr = subManagers[i];

                // 具象型をキーとして登録。同一型で複数登録された場合は最初のインスタンスを優先
                // (GetComponentsInChildren の走査順に依存) し、警告を出す。
                Type concreteType = mgr.GetType();
                if (_subManagers.ContainsKey(concreteType))
                {
                    Debug.LogWarning(
                        $"[GameManager] IGameSubManager of type {concreteType.Name} already registered. Ignoring duplicate on {((MonoBehaviour)mgr).gameObject.name}.");
                }
                else
                {
                    _subManagers.Add(concreteType, mgr);
                }

                mgr.Initialize(_core.Data, _core.Events);
            }
        }

        /// <summary>シーン上の身体を持たないテスト用アクターを登録する。</summary>
        [Obsolete("テスト専用。ゲームコードでは CharacterActor3D を登録してください。")]
        public int RegisterCharacter(int hash, CharacterInfo info)
        {
            int result = _core.RegisterCharacter(hash, info.CreateRegistration());
            WarnIfCapacityUsageHigh();
            return result;
        }

        public int RegisterCharacter(CharacterActor3D actor, CharacterInfo info)
        {
            CharacterRegistration registration = info.CreateRegistration();
            if (actor.TryGetComponent(out CompanionController3D sister) && sister.IsExpeditionSister)
            {
                registration.growth.isSister = true;
                registration.growth.level = _core.SisterProgression.Level;
            }
            int result = _core.RegisterCharacter(actor.ObjectHash, registration, actor,
                ownsPermanentAbilities: actor.TryGetComponent<PlayerProgression3D>(out _));
            if (TryGetRegisteredActor(actor, out ActorRef reference))
            {
                if (actor.Body != null) { _characterBodyRefs3D[actor.Body] = reference; }
                _spatialSampler.Sample(actor, reference);
                if (actor.TryGetComponent(out EncounterCombatant3D fighter)) { _ai.Register(reference, fighter.CustomTactics); }
                else if (actor.TryGetComponent(out ProximityAttack3D sentry)) { _ai.Register(reference, sentry.CustomTactics); }
            }
            WarnIfCapacityUsageHigh();
            return result;
        }

        /// <summary>
        /// 空間表の全行を同期する。空き番号が不足する場合も、番号の回収と全行同期をまとめて行う。
        /// </summary>
        internal static void SampleCharacterSpatial()
        {
            if (Instance != null) { Instance._spatialSampler?.SampleAll(); }
        }

        /// <summary>観測の参加者やワープ直後のキャラクター1体の空間情報を同期する。</summary>
        /// <returns>シーンや支持床に割り当てる番号が足りなければ真。</returns>
        internal static bool SampleCharacterSpatial(CharacterActor3D character)
        {
            if (Instance != null && character != null && Instance.TryGetRegisteredActor(character, out ActorRef actor))
            {
                return Instance._spatialSampler.Sample(character, actor);
            }
            return false;
        }

        internal static bool TryGetTargetSpatial(ActorRef actor, out ActorPose3D pose, out ActorMotion3D motion,
            out ActorBody3D body)
        {
            CharacterSpatialTable spatial = Spatial;
            SoACharaDataDic data = Data;
            if (spatial != null && spatial.TryGetSampled(actor, out pose, out motion, out body)
                && motion.IsBodyEnabled && data.TryGetValue(actor.Hash, out int index)
                && data.GetCharacterResourcesByIndex(index).currentHp > 0 && !data.GetCharacterFlagsByIndex(index).IsVanished)
            {
                return true;
            }
            pose = default;
            motion = default;
            body = default;
            return false;
        }

        internal static bool TryGetCharacterBody(Collider collider, out ActorRef actor)
        {
            actor = default;
            GameManager world = Instance;
            return collider != null && world != null && world._characterBodyRefs3D.TryGetValue(collider, out actor);
        }

        // コンポーネントだけを無効化した身体は命中対象から外すが、地形にはしない。
        internal static bool TryGetCharacterCollider(Collider collider, out ActorRef actor)
        {
            actor = default;
            if (collider == null) { return false; }
            GameManager world = Instance;
            if (TryGetCharacterBody(collider, out actor)) { return true; }

            // 装備などの子は実行中に増減・移動する。現在の親から所有者を引く。
            if (!CharacterActor3D.TryGetColliderOwner(collider.transform, out CharacterActor3D owner)
                || !collider.gameObject.activeInHierarchy) { return false; }
            if (world != null) { world.TryGetRegisteredActor(owner, out actor); }
            return true;
        }

        internal bool TryGetRegisteredActor(ManagedCharacter character, out ActorRef actor)
        {
            actor = default;
            return _core != null && _core.IsInitialized
                && ReferenceEquals(_core.Data.GetManaged(character.ObjectHash), character)
                && _core.Actors.TryGet(character.ObjectHash, out actor);
        }

        internal void UnregisterCharacter(ManagedCharacter character, ActorRef expected)
        {
            if (TryGetRegisteredActor(character, out ActorRef actor) && actor == expected)
            {
                UnregisterCharacter(actor.Hash);
            }
        }

        public void ApplyCharacterGrowth(int hash, in CharacterGrowth growth)
        {
            _core.ApplyCharacterGrowth(hash, growth);
        }

        internal void EnsureCanUnregisterCharacter(int hash) => _core.EnsureCanUnregisterCharacter(hash);

        public void UnregisterCharacter(int hash)
        {
            if (_core != null && _core.IsInitialized)
            {
                EnsureCanUnregisterCharacter(hash);
                if (_core.Data.GetManaged(hash) is CharacterActor3D body && body != null && !ReferenceEquals(body.Body, null))
                {
                    _characterBodyRefs3D.Remove(body.Body);
                }
                _core.UnregisterCharacter(hash, ReleaseCharacterRuntime);
            }
        }

        private void ReleaseCharacterRuntime(ActorRef actor)
        {
            _actions?.ReleaseDefinitions(actor);
            if (_capacityWarningFired && _core.Data != null
                && (float)_core.Data.Count / k_InitialContainerCapacity < k_CapacityWarningThreshold)
            {
                _capacityWarningFired = false;
            }
        }

        /// <summary>
        /// SoA コンテナの使用率が閾値を超えていたら開発ビルドで警告を出す。
        /// 自動生成コンテナは固定容量で、超過すると InvalidOperationException を投げるため、
        /// 超過前にチューニング機会を与える目的。
        /// </summary>
        private void WarnIfCapacityUsageHigh()
        {
            if (!Debug.isDebugBuild || _capacityWarningFired || _core == null || _core.Data == null)
            {
                return;
            }

            int count = _core.Data.Count;
            float ratio = (float)count / k_InitialContainerCapacity;
            if (ratio >= k_CapacityWarningThreshold)
            {
                _capacityWarningFired = true;
                Debug.LogWarning(
                    $"[SoACharaDataDic] 容量逼迫: {count}/{k_InitialContainerCapacity} ({ratio * 100f:F0}%). 超過すると InvalidOperationException が発生します。k_InitialContainerCapacity の引き上げを検討してください。");
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= OnCombatSceneLoaded;
                SceneManager.sceneUnloaded -= OnCombatSceneUnloaded;
                _pendingProjectileWarmup.Clear();
                _loop?.Dispose();
                ProjectileManager3D projectiles = Projectiles3D;
                if (projectiles != null) { projectiles.ClearAll(); }
                AttackPresentation3D.ClearAll();
                _statusEffectPresentation?.Dispose();
                _actions?.Dispose();
                _ai?.Dispose();
                OrdinaryEnemySpawns?.Dispose();
                _core?.Dispose();
                _characterBodyRefs3D.Clear();
                _combatPrefabs3D.ReleaseAfterDestroyAsync().Forget();
                _subManagers.Clear();
                Instance = null;
            }
        }
    }
}
