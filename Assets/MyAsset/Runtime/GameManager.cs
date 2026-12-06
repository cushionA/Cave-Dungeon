using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;
using Unity.Profiling;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Runtime
{
    /// <summary>
    /// GameManagerCoreのMonoBehaviourラッパー。
    /// Singleton。static Data/Eventsでゲーム全体からアクセスする。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class GameManager : MonoBehaviour, ISimulationTickWorld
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
        private readonly List<int> _simulationHashes = new List<int>();
        private readonly List<ActorRef> _simulationActors = new List<ActorRef>();
        private readonly Dictionary<Collider, ActorRef> _characterBodyRefs3D = new();
        private readonly SimulationTickRunner _simulation = new SimulationTickRunner();
        private static readonly Func<ActorRef, CompanionMpManager> s_PeriodicDamageBarrier =
            DamageReceiver.GetPeriodicDamageBarrier3D;
        private static readonly ProfilerMarker s_ControlMarker = new ProfilerMarker("GameLoop.ApplyCharacterControl");
        [SerializeField] private StatusEffectCatalog _statusEffectCatalog;
        private StatusEffectPresentationController _statusEffectPresentation;

        /// <summary>
        /// 登録された IGameSubManager を型別にインデックスする。
        /// SubManager 追加時に GameManager の編集を不要にするための中央カタログ。
        /// Key は具象型 (例: <see cref="ProjectileManager"/>)、値は同じインスタンスを IGameSubManager として保持する。
        /// </summary>
        private readonly Dictionary<Type, IGameSubManager> _subManagers = new Dictionary<Type, IGameSubManager>();

        public static GameManager Instance { get; private set; }
        internal Scene OriginScene { get; private set; }
        public GameLoop Loop => _loop;
        public static SoACharaDataDic Data => Instance != null ? Instance._core.Data : null;
        public static GameEvents Events => Instance != null ? Instance._core.Events : null;
        public static StatusEffectSystem StatusEffects => Instance != null ? Instance._core.StatusEffects : null;
        public static EquipmentStore Equipment => Instance != null ? Instance._core.Equipment : null;
        public static ActorRegistry Actors => Instance != null ? Instance._core.Actors : null;
        /// <summary>登録済みキャラクターの空間情報の表。固定更新の最後に全行を書き直す。</summary>
        public static CharacterSpatialTable Spatial => Instance != null ? Instance._core.Spatial : null;
        internal static AIObservationContext CreateActorObservation() => Instance._core.CreateActorObservation();
        public static CharacterStatsSystem Stats => Instance != null ? Instance._core.Stats : null;
        public static GameActionRuntime Actions => Instance != null ? Instance._actions : null;
        public static ExpeditionAidUnlocks ExpeditionAid => Instance != null ? Instance._core.ExpeditionAid : null;
        public static ExpeditionPlaythrough Playthrough => Instance != null ? Instance._core.Playthrough : null;
        public static ExpeditionNextPlaythrough NextPlaythrough => Instance != null ? Instance._core.NextPlaythrough : null;
        public static CurrencyManager Currency => Instance != null ? Instance._core.Currency : null;
        public static ShopStock ShopStock => Instance != null ? Instance._core.ShopStock : null;
        public static InventoryManager Inventory => Instance != null ? Instance._core.Inventory : null;
        public static ConsumableBelt ConsumableBelt => Instance != null ? Instance._core.ConsumableBelt : null;
        public static PlayerCombatLoadoutSelection CombatLoadout => Instance != null ? Instance._core.CombatLoadout : null;
        public static WorldItemCollection WorldItems => Instance != null ? Instance._core.WorldItems : null;
        public static SaveManager Saves => Instance != null ? Instance._core.Saves : null;
        internal static ExpeditionCompanionAISettings CompanionAISettings => Instance != null ? Instance._core.CompanionAISettings : null;
        internal static LevelUpLogic PlayerLevel => Instance != null ? Instance._core.PlayerLevel : null;
        internal static FlagManager Flags => Instance != null ? Instance._core.Flags : null;
        public static StatusEffectCatalog StatusEffectCatalog => Instance != null ? Instance._statusEffectCatalog : null;

        /// <summary>
        /// ProjectileManager への薄いプロキシ。型別辞書からの解決を維持しつつ後方互換 API を提供する。
        /// </summary>
        public static ProjectileManager Projectiles => GetSubManager<ProjectileManager>();
        public static ProjectileManager3D Projectiles3D => GetSubManager<ProjectileManager3D>();

        internal UniTask PreloadCombatAssetsAsync() => _combatPrefabs3D.PreloadAsync();

        internal static GameObject ResolveCombatPrefab3D(string guid, GameObject directPrefab)
        {
            if (string.IsNullOrEmpty(guid)) { return directPrefab; }
            return Instance != null ? Instance._combatPrefabs3D.Resolve(guid, directPrefab) : null;
        }

        /// <summary>
        /// EnemySpawnerManager への薄いプロキシ。
        /// </summary>
        public static EnemySpawnerManager EnemySpawner => GetSubManager<EnemySpawnerManager>();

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
            _spatialSampler = new CharacterSpatialSampler3D(_core.Spatial, _core.Data);
            _actions = new GameActionRuntime(_core.Data, _core.Events, _core.Actions);
            _statusEffectPresentation = new StatusEffectPresentationController(_core.Data, _core.StatusEffects.Store, _statusEffectCatalog);
            _loop = new GameLoop(this, _actions, _statusEffectPresentation);
            _loop.Install();

            InitializeSubManagers();
            if (Application.isPlaying) { PreloadCombatAssetsOnStartup().Forget(); }
        }

        private async UniTask PreloadCombatAssetsOnStartup()
        {
            try { await PreloadCombatAssetsAsync(); }
            catch (OperationCanceledException) when (_combatPrefabs3D.IsDisposed) { }
            catch (Exception error) { Debug.LogWarning($"Could not preload 3D combat presentation assets: {error.Message}", this); }
        }

        /// <summary>物理観測→入力公開→共有実行/観測→全キャラ制御→物理適用を同じ固定tickで実行する。</summary>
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
            // GameLoopは全MonoBehaviourのFixedUpdate後に入る。ここで3D移動後の位置を
            // 技・飛翔体・描画に共有する。後続の移動と物理反映は旧2DのBaseCharacterが対象。
            _spatialSampler.SampleAll();
            for (int i = 0; i < _simulationActors.Count; i++)
            {
                if (TryGetSimulationCharacter(i, false, out BaseCharacter character)) { character.CaptureSimulationPhysics(); }
            }
        }

        void ISimulationTickWorld.PrepareSimulationInputs(float currentTime)
        {
            for (int i = 0; i < _simulationActors.Count; i++)
            {
                if (TryGetSimulationCharacter(i, true, out BaseCharacter character)) { character.PrepareSimulationInput(currentTime); }
            }
        }

        void ISimulationTickWorld.AdvanceSharedSimulation(float deltaTime, float currentTime)
        {
            _core.StatusEffects.Tick(deltaTime, s_PeriodicDamageBarrier);
            _core.Actions.Tick(deltaTime);
            _actions.Tick();
            ProjectileManager projectiles = Projectiles;
            if (projectiles != null) { projectiles.SimulationTick(deltaTime); }
            ProjectileManager3D projectiles3D = Projectiles3D;
            if (projectiles3D != null) { projectiles3D.SimulationTick(deltaTime); }
            for (int i = 0; i < _simulationActors.Count; i++)
            {
                ActorRef actor = _simulationActors[i];
                if (!_core.Actors.IsCurrent(actor) || !_core.Data.TryGetValue(actor.Hash, out _)) { continue; }
                switch (_core.Data.GetManaged(actor.Hash))
                {
                    case BaseCharacter character when character != null && character.gameObject.activeInHierarchy:
                        character.PrepareObservationTick(deltaTime);
                        break;
                    case CharacterActor3D spatial when spatial != null && spatial.isActiveAndEnabled:
                        CharacterFlags flags = _core.Data.GetFlags(actor.Hash);
                        if (flags.ActState != ActState.Dead && _core.Data.GetVitals(actor.Hash).currentHp > 0)
                        {
                            spatial.PrepareObservationTick(deltaTime);
                        }
                        if ((flags.Feature & CharacterFeature.Player) != 0)
                        {
                            spatial.RecoverPlayerStamina(deltaTime, _actions.IsDodging(actor.Hash));
                        }
                        break;
                }
            }
        }

        private PhysicsScene2D ActorPhysicsScene(int hash) => PhysicsSceneOf(_core.Data.GetManaged(hash));

        internal static PhysicsScene2D PhysicsSceneOf(ManagedCharacter character) =>
            character != null ? character.gameObject.scene.GetPhysicsScene2D() : Physics2D.defaultPhysicsScene;

        // 3Dの観測は各戦術が判断の直前に作る。2D向けの全体観測は撤去済み（#271）。
        void ISimulationTickWorld.CaptureSimulationObservation(long tick, float currentTime) { }

        void ISimulationTickWorld.SimulateCharacters(float deltaTime, float currentTime)
        {
            using (s_ControlMarker.Auto())
            {
                for (int i = 0; i < _simulationActors.Count; i++)
                {
                    if (TryGetSimulationCharacter(i, true, out BaseCharacter character))
                    {
                        character.SimulateCharacterTick(deltaTime, currentTime);
                    }
                }
            }
        }

        void ISimulationTickWorld.ApplySimulationPhysics()
        {
            for (int i = 0; i < _simulationActors.Count; i++)
            {
                if (TryGetSimulationCharacter(i, true, out BaseCharacter character)) { character.ApplySimulationPhysics(); }
            }
        }

        private bool TryGetSimulationCharacter(int index, bool requireEnabled, out BaseCharacter character)
        {
            character = null;
            ActorRef actor = _simulationActors[index];
            if (!_core.Actors.IsCurrent(actor) || !_core.Data.TryGetValue(actor.Hash, out _)) { return false; }
            character = _core.Data.GetManaged(actor.Hash) as BaseCharacter;
            return character != null && character.gameObject.activeInHierarchy && (!requireEnabled || character.isActiveAndEnabled);
        }

        internal static bool TryGetTargetOffset(int ownerHash, int targetHash, out Vector2 offset)
        {
            offset = default;
            SoACharaDataDic data = Data;
            if (data == null || data.Uses3DPhysics(ownerHash) || data.Uses3DPhysics(targetHash)
                || !data.TryGetValue(ownerHash, out _) || !data.TryGetValue(targetHash, out _)
                || Instance.ActorPhysicsScene(ownerHash) != Instance.ActorPhysicsScene(targetHash)) { return false; }
            offset = data.GetPlanarPosition(targetHash) - data.GetPlanarPosition(ownerHash);
            return true;
        }

        /// <summary>
        /// 子オブジェクトの IGameSubManager 実装を一括取得し、InitOrder 昇順で初期化する。
        /// Priority 設計: Streaming(100) → Enemy(200) → Projectile(300) の順。
        /// 取得したインスタンスは <see cref="_subManagers"/> に具象型をキーとして登録し、
        /// <see cref="GetSubManager{T}"/> / <see cref="Projectiles"/> / <see cref="EnemySpawner"/> /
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

        /// <summary>
        /// CharacterInfoからSoA構造体を生成してキャラクター登録する。
        /// BaseCharacter 参照を持たない呼び出し元（テスト等）向けのオーバーロード。
        /// このオーバーロードで登録したキャラは ManagedCharacter を持たないため、
        /// GetManaged(hash) が null を返す。飛翔体/ヒット判定で .Damageable が nullとなり
        /// ダメージ処理がスキップされる点に注意。ゲームコードでは必ず
        /// <see cref="RegisterCharacter(BaseCharacter, CharacterInfo)"/> を使用すること。
        /// </summary>
        [System.Obsolete("テスト専用。ゲームコードは RegisterCharacter(BaseCharacter, CharacterInfo) を使用してください。")]
        public int RegisterCharacter(int hash, CharacterInfo info)
        {
            return RegisterCharacterInternal(hash, info, null);
        }

        /// <summary>
        /// CharacterInfoからSoA構造体を生成してキャラクター登録する。
        /// </summary>
        public int RegisterCharacter(BaseCharacter chara, CharacterInfo info)
        {
            return RegisterCharacterInternal(chara.ObjectHash, info, chara);
        }

        public int RegisterCharacter(CharacterActor3D actor, CharacterInfo info)
        {
            CharacterRegistration registration = info.CreateRegistration(Physics.gravity.magnitude);
            int result = _core.RegisterCharacter(actor.ObjectHash, registration, actor,
                ownsPermanentAbilities: actor.TryGetComponent<PlayerProgression3D>(out _));
            if (TryGetRegisteredActor(actor, out ActorRef reference))
            {
                if (actor.Body != null) { _characterBodyRefs3D[actor.Body] = reference; }
                _spatialSampler.Sample(actor, reference);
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

        internal static void SamplePlanarPosition(BaseCharacter character, Vector2 position)
        {
            GameManager world = Instance;
            if (world != null && world.TryGetRegisteredActor(character, out ActorRef actor))
            {
                world._spatialSampler?.SamplePlanar(actor, position);
            }
        }

        internal static bool TryGetTargetSpatial(ActorRef actor, out ActorPose3D pose, out ActorMotion3D motion,
            out ActorBody3D body)
        {
            CharacterSpatialTable spatial = Spatial;
            SoACharaDataDic data = Data;
            if (spatial != null && spatial.TryGetSampled(actor, out pose, out motion, out body)
                && motion.IsBodyEnabled && data.TryGetValue(actor.Hash, out int index)
                && data.GetCharacterVitalsByIndex(index).currentHp > 0 && !data.GetCharacterFlagsByIndex(index).IsVanished)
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

        private int RegisterCharacterInternal(int hash, CharacterInfo info, BaseCharacter chara)
        {
            CharacterRegistration registration = info.CreateRegistration(Physics2D.gravity.magnitude);
            int result = _core.RegisterCharacter(hash, registration, chara);
            if (chara != null) { GameLoop.BindFrameOwner(chara); }
            WarnIfCapacityUsageHigh();
            return result;
        }

        public void ApplyCharacterGrowth(int hash, in CharacterGrowth growth)
        {
            _core.ApplyCharacterGrowth(hash, growth);
        }

        public void UnregisterCharacter(int hash)
        {
            if (_core != null && _core.IsInitialized)
            {
                if (_core.Actors.TryGet(hash, out ActorRef actor))
                {
                    if (_core.Data.GetManaged(hash) is CharacterActor3D body && body != null && !ReferenceEquals(body.Body, null))
                    {
                        _characterBodyRefs3D.Remove(body.Body);
                    }
                }
                _core.UnregisterCharacter(hash);
                _actions?.ReleaseDefinitions(actor);
                // 下回ったら再警告できるようフラグ復帰
                if (_capacityWarningFired && _core.Data != null
                    && (float)_core.Data.Count / k_InitialContainerCapacity < k_CapacityWarningThreshold)
                {
                    _capacityWarningFired = false;
                }
            }
        }

        /// <summary>
        /// SoA コンテナの使用率が閾値を超えていたら開発ビルドで警告を出す。
        /// 自動生成コンテナは固定容量で、超過すると InvalidOperationException を投げるため、
        /// 超過前にチューニング機会を与える目的。
        /// </summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void WarnIfCapacityUsageHigh()
        {
            if (_capacityWarningFired || _core == null || _core.Data == null)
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
                _loop?.Dispose();
                ProjectileManager3D projectiles = Projectiles3D;
                if (projectiles != null) { projectiles.ClearAll(); }
                AttackPresentation3D.ClearAll();
                _statusEffectPresentation?.Dispose();
                _actions?.Dispose();
                _core?.Dispose();
                _characterBodyRefs3D.Clear();
                _combatPrefabs3D.ReleaseAfterDestroyAsync().Forget();
                _subManagers.Clear();
                Instance = null;
            }
        }
    }
}
