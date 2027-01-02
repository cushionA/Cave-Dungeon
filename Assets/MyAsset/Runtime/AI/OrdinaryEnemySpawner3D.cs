using System;
using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public enum EnemyRespawnPolicy : byte
    {
        OnRest,
        Never,
    }

    /// <summary>区画に配置した通常敵の出現地点を管理する。</summary>
    [DisallowMultipleComponent]
    public sealed class OrdinaryEnemySpawner3D : MonoBehaviour
    {
        [Serializable]
        private sealed class SpawnPointData
        {
            [SerializeField, Tooltip("区画内で一意の固定ID。再出現しない敵を保存した後は変更しない。")]
            internal string id;
            [SerializeField] internal Transform pose;
            [SerializeField] internal CharacterActor3D prefab;
            [SerializeField, Tooltip("同じ区画の進入判定。未指定なら距離だけで出現を許可する。")]
            internal AreaEntry3D entry;
            [SerializeField, Min(0.1f)] internal float activateRange = 16f;
            [SerializeField] internal EnemyRespawnPolicy respawn;
            [SerializeField, Tooltip("強敵としてシスターの加護に数える。区画と配置IDごとに初回撃破だけが対象。")]
            internal bool isStrongEnemy;
            [NonSerialized] internal string defeatFlag;
            [NonSerialized] internal PooledEnemy active;
            [NonSerialized] internal ActorRef actor;
        }

        private sealed class PooledEnemy
        {
            internal readonly CharacterActor3D Actor;
            internal readonly ProximityAttack3D Attack;

            internal PooledEnemy(CharacterActor3D actor)
            {
                Actor = actor;
                Attack = actor.GetComponent<ProximityAttack3D>();
            }
        }

        internal sealed class WorldState : IDisposable
        {
            private readonly SaveManager _saves;
            private readonly IDisposable _restSubscription;
            private readonly HashSet<(string map, string point)> _defeatedUntilRest = new();
            private readonly Dictionary<Scene, OrdinaryEnemySpawner3D> _sceneOwners = new();
            private ulong _loadRevision;
            private ulong _slotRevision;

            internal ulong SaveScopeRevision { get; private set; }
            internal ulong RestRevision { get; private set; }

            internal WorldState(SaveManager saves, GameEvents events)
            {
                _saves = saves;
                _restSubscription = events.OnSavePointUsed.Subscribe(_ =>
                {
                    _defeatedUntilRest.Clear();
                    RestRevision++;
                });
            }

            internal void SyncSaveScope()
            {
                if (_loadRevision == _saves.LoadRevision && _slotRevision == _saves.ActiveSlotRevision) { return; }
                _loadRevision = _saves.LoadRevision;
                _slotRevision = _saves.ActiveSlotRevision;
                _defeatedUntilRest.Clear();
                SaveScopeRevision++;
            }

            internal bool IsDefeated(string map, string point) => _defeatedUntilRest.Contains((map, point));
            internal void RecordDefeat(string map, string point) => _defeatedUntilRest.Add((map, point));

            internal bool TryClaim(Scene scene, OrdinaryEnemySpawner3D owner) => _sceneOwners.TryAdd(scene, owner);

            internal void Release(Scene scene, OrdinaryEnemySpawner3D owner)
            {
                if (_sceneOwners.TryGetValue(scene, out OrdinaryEnemySpawner3D current) && current == owner)
                {
                    _sceneOwners.Remove(scene);
                }
            }

            public void Dispose()
            {
                _restSubscription.Dispose();
                _defeatedUntilRest.Clear();
                _sceneOwners.Clear();
            }
        }

        [SerializeField] private SpawnPointData[] spawnPoints = Array.Empty<SpawnPointData>();
        [SerializeField, Min(1)] private int maxAlive = 8;
        [SerializeField, Min(0.02f)] private float scanInterval = 0.2f;
        [SerializeField, Min(1f)] private float despawnMultiplier = 1.5f;
        [SerializeField, Tooltip("永続シーンで騎士を明示する場合のみ設定する。加算区画では自動で探す。")]
        private CharacterActor3D knight;

        private readonly List<SpawnPointData> _points = new();
        private readonly Dictionary<ActorRef, SpawnPointData> _active = new();
        private readonly Dictionary<CharacterActor3D, Stack<PooledEnemy>> _pools = new();
        private GameManager _world;
        private GameEvents _events;
        private WorldState _state;
        private CharacterActor3D _observedKnight;
        private Transform _poolRoot;
        private Scene _scene;
        private string _map;
        private double _nextScanAt;
        private ulong _saveScopeRevision;
        private ulong _restRevision;

        private void Awake()
        {
            _scene = gameObject.scene;
            _map = LevelStreamingController.GetFlagMapId(_scene);
            if (string.IsNullOrWhiteSpace(_map))
            {
                Debug.LogWarning($"[{nameof(OrdinaryEnemySpawner3D)}] 区画IDがないため出現地点を登録できません。", this);
                return;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SpawnPointData point in spawnPoints ?? Array.Empty<SpawnPointData>())
            {
                if (point == null || string.IsNullOrWhiteSpace(point.id) || point.pose == null
                    || point.pose.gameObject.scene != _scene || !CanClone(point.prefab) || !point.prefab.enabled
                    || (point.entry != null && point.entry.gameObject.scene != _scene)
                    || point.prefab.Definition == null || point.prefab.Definition.belong != CharacterBelong.Enemy
                    || point.respawn is not (EnemyRespawnPolicy.OnRest or EnemyRespawnPolicy.Never)
                    || !float.IsFinite(point.activateRange * point.activateRange) || point.activateRange <= 0f
                    || !ids.Add(point.id))
                {
                    Debug.LogWarning($"[{nameof(OrdinaryEnemySpawner3D)}] 無効か重複した出現地点 '{point?.id}'。", this);
                    continue;
                }
                if (point.respawn == EnemyRespawnPolicy.Never) { point.defeatFlag = DefeatFlagId(point.id); }
                _points.Add(point);
            }
        }

        private void OnEnable() => _nextScanAt = 0d;
        private void OnDisable() => Unbind();

        private void Update()
        {
            double now = Time.timeAsDouble;
            if (now < _nextScanAt || _points.Count == 0) { return; }
            _nextScanAt = now + (float.IsFinite(scanInterval) ? Mathf.Max(0.02f, scanInterval) : 0.2f);
            GameManager world = GameManager.Instance;
            if (!ReferenceEquals(_world, world) && !Bind(world)) { return; }
            if (world == null || GameManager.Saves.IsApplyingLoad) { return; }

            SynchronizeDefeatHistory();
            if (!isActiveAndEnabled) { return; }
            CharacterActor3D player = FindKnight(world);
            if (player == null)
            {
                foreach (SpawnPointData point in _points) { Return(point); }
                return;
            }

            Vector3 position = player.transform.position;
            float multiplier = float.IsFinite(despawnMultiplier) ? Mathf.Max(1f, despawnMultiplier) : 1.5f;
            foreach (SpawnPointData point in _points)
            {
                if (point.active == null) { continue; }
                CharacterActor3D enemy = point.active.Actor;
                float leaveRange = point.activateRange * multiplier;
                if (enemy == null || enemy.Actor != point.actor || !enemy.IsAlive || IsDefeated(point)
                    || point.pose == null || (position - point.pose.position).sqrMagnitude > leaveRange * leaveRange)
                {
                    Return(point);
                }
            }

            foreach (SpawnPointData point in _points)
            {
                if (!isActiveAndEnabled || _world != world || _active.Count >= maxAlive
                    || GameManager.Data.Count >= GameManager.Data.MaxCapacity) { break; }
                if (point.active == null && point.pose != null && !IsDefeated(point)
                    && (point.entry == null || point.entry.HasEntered)
                    && (position - point.pose.position).sqrMagnitude <= point.activateRange * point.activateRange)
                {
                    Spawn(point, player);
                }
            }
        }

        private bool Bind(GameManager world)
        {
            Unbind();
            if (world == null || world.OrdinaryEnemySpawns == null) { return false; }
            WorldState state = world.OrdinaryEnemySpawns;
            if (!state.TryClaim(_scene, this))
            {
                Debug.LogWarning($"[{nameof(OrdinaryEnemySpawner3D)}] 同じ区画に複数の出現管理があります。", this);
                enabled = false;
                return false;
            }
            _world = world;
            _state = state;
            state.SyncSaveScope();
            _saveScopeRevision = state.SaveScopeRevision;
            _restRevision = state.RestRevision;
            _events = GameManager.Events;
            _events.OnCharacterDeathResolvedEvent += OnDeath;
            return true;
        }

        private void Unbind()
        {
            if (_events != null) { _events.OnCharacterDeathResolvedEvent -= OnDeath; }
            _events = null;
            _state?.Release(_scene, this);
            _state = null;
            _world = null;
            _observedKnight = null;
            foreach (SpawnPointData point in _points) { Return(point); }
            if (_poolRoot != null) { Destroy(_poolRoot.gameObject); }
            _poolRoot = null;
            _pools.Clear();
        }

        private void SynchronizeDefeatHistory()
        {
            _state.SyncSaveScope();
            ulong saveScope = _state.SaveScopeRevision;
            ulong rest = _state.RestRevision;
            bool loaded = _saveScopeRevision != saveScope;
            bool rested = _restRevision != rest;
            if (!loaded && !rested) { return; }
            foreach (SpawnPointData point in _points)
            {
                if (loaded || point.respawn == EnemyRespawnPolicy.OnRest) { Return(point); }
            }
            _saveScopeRevision = saveScope;
            _restRevision = rest;
        }

        private CharacterActor3D FindKnight(GameManager world)
        {
            if (IsKnightInExpedition(_observedKnight, world)) { return _observedKnight; }
            CharacterActor3D player = knight != null ? knight : GameManager.LevelStreaming?.FindPersistentKnight(_scene);
            _observedKnight = IsKnightInExpedition(player, world) ? player : null;
            return _observedKnight;
        }

        private bool IsKnightInExpedition(CharacterActor3D player, GameManager world)
            => player != null && player.isActiveAndEnabled && player.IsAlive && player.gameObject.scene == world.OriginScene
                && (GameManager.Data.GetFlags(player.Actor.Hash).Feature & CharacterFeature.Player) != 0
                && LevelStreamingController.CanUseExpeditionScene(world.OriginScene, _scene);

        private bool IsDefeated(SpawnPointData point)
            => point.respawn == EnemyRespawnPolicy.Never
                ? GameManager.Flags.GetLocalFlag(_map, point.defeatFlag)
                : _state.IsDefeated(_map, point.id);

        private void OnDeath(ActorDeathEvent death)
        {
            if (_state == null || _world != GameManager.Instance || GameManager.Saves.IsApplyingLoad
                || !_active.TryGetValue(death.Dead, out SpawnPointData point)) { return; }
            CharacterActor3D enemy = point.active.Actor;
            ActorRef current = enemy != null ? enemy.Actor : default;
            if (current.IsValid && current != death.Dead) { return; }
            _state.SyncSaveScope();
            if (_saveScopeRevision != _state.SaveScopeRevision) { return; }
            // 撃破通知を受けた他の処理が現在世代を読めるよう、登録解除は次の走査に任せる。
            if (point.respawn == EnemyRespawnPolicy.Never)
            {
                GameManager.Flags.SetLocalFlag(_map, point.defeatFlag, true);
            }
            else if (_restRevision == _state.RestRevision) { _state.RecordDefeat(_map, point.id); }
        }

        internal static string DefeatFlagId(string pointId) => "expedition.enemy.defeated." + pointId;

        private static bool CanClone(CharacterActor3D prefab) => prefab != null
            && (!prefab.gameObject.scene.IsValid() || !prefab.gameObject.activeInHierarchy);

        private void Spawn(SpawnPointData point, CharacterActor3D player)
        {
            if (!CanClone(point.prefab)) { return; }
            PooledEnemy enemy = Rent(point.prefab);
            CharacterActor3D actor = enemy.Actor;
            actor.transform.SetParent(transform, true);
            actor.transform.SetPositionAndRotation(point.pose.position, point.pose.rotation);
            if (enemy.Attack != null) { enemy.Attack.BindOrdinaryEnemyTarget(player); }
            actor.gameObject.SetActive(true);
            if (!isActiveAndEnabled || _state == null || actor == null || !actor.Actor.IsValid)
            {
                if (actor != null) { Destroy(actor.gameObject); }
                return;
            }
            if (actor.TryGetComponent(out DefeatExperience3D reward))
            {
                // プールを別配置で再使用した時は前の配置の指定を引き継がない。
                reward.StrongEnemyPlacement = point.isStrongEnemy ? $"enemy/{_map}/{point.id}" : null;
            }
            point.active = enemy;
            point.actor = actor.Actor;
            _active.Add(point.actor, point);
        }

        private PooledEnemy Rent(CharacterActor3D prefab)
        {
            if (_pools.TryGetValue(prefab, out Stack<PooledEnemy> pool))
            {
                while (pool.TryPop(out PooledEnemy enemy))
                {
                    if (enemy.Actor != null) { return enemy; }
                }
            }
            if (_poolRoot == null)
            {
                GameObject storage = new GameObject("Ordinary enemy pool");
                storage.SetActive(false);
                _poolRoot = storage.transform;
                _poolRoot.SetParent(transform, false);
            }
            CharacterActor3D actor = Instantiate(prefab, _poolRoot, true);
            actor.gameObject.SetActive(false);
            return new PooledEnemy(actor);
        }

        private void Return(SpawnPointData point)
        {
            PooledEnemy enemy = point.active;
            if (enemy == null) { return; }
            _active.Remove(point.actor);
            point.active = null;
            point.actor = default;
            if (enemy.Actor == null) { return; }
            enemy.Actor.gameObject.SetActive(false);
            if (enemy.Actor == null) { return; }
            if (_state == null || _poolRoot == null || point.prefab == null)
            {
                Destroy(enemy.Actor.gameObject);
                return;
            }
            enemy.Actor.transform.SetParent(_poolRoot, true);
            if (!_pools.TryGetValue(point.prefab, out Stack<PooledEnemy> pool))
            {
                pool = new Stack<PooledEnemy>();
                _pools.Add(point.prefab, pool);
            }
            pool.Push(enemy);
        }

#if UNITY_INCLUDE_TESTS
        internal bool TryGetActiveActor(string id, out CharacterActor3D actor)
        {
            foreach (SpawnPointData point in _points)
            {
                if (point.id == id && point.active is PooledEnemy enemy && enemy.Actor != null)
                {
                    actor = enemy.Actor;
                    return true;
                }
            }
            actor = null;
            return false;
        }
#endif
    }
}
