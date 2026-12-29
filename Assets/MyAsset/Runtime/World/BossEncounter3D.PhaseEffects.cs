using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Game.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class BossEncounter3D
    {
        [Serializable]
        internal struct PhaseAddSpawner
        {
            [SerializeField] private string id;
            [SerializeField] private AssetReferenceGameObject prefabReference;
            [SerializeField] private Transform spawnPoint;
            [NonSerialized] private CharacterActor3D _directPrefab;

            internal string Id => id;
            internal string PrefabKey => prefabReference?.AssetGUID;
            internal Transform SpawnPoint => spawnPoint;

            internal CharacterActor3D ResolvePrefab(AddressablePreloadScope assets)
            {
                string key = PrefabKey;
                if (string.IsNullOrEmpty(key)) { return _directPrefab; }
                return assets != null && assets.TryGetAsset(key, out GameObject prefab)
                    && prefab.TryGetComponent(out CharacterActor3D actor) ? actor : null;
            }

#if UNITY_INCLUDE_TESTS
            internal PhaseAddSpawner(string id, CharacterActor3D prefab, Transform spawnPoint)
            {
                this.id = id;
                this.spawnPoint = spawnPoint;
                prefabReference = null;
                _directPrefab = prefab;
            }

            internal PhaseAddSpawner(string id, AssetReferenceGameObject prefabReference, Transform spawnPoint)
            {
                this.id = id;
                this.prefabReference = prefabReference;
                this.spawnPoint = spawnPoint;
                _directPrefab = null;
            }
#endif
        }

        private sealed class PhaseAttempt
        {
            internal readonly ActorRef Boss;
            internal readonly ActionExecutionSystem Execution;
            internal readonly EncounterCombat3D Combat;
            internal readonly List<EncounterCombatant3D> RegisteredAdds = new List<EncounterCombatant3D>();
            internal readonly HashSet<string> SelectedSpawners = new HashSet<string>(StringComparer.Ordinal);
            internal float ProtectionRemaining;
            internal int ProtectionDefinition;
            internal long ProtectionInstance;
            internal GameObject AddRoot;
            internal bool Spawning;

            internal PhaseAttempt(ActorRef boss, ActionExecutionSystem execution, EncounterCombat3D combat)
            {
                Boss = boss;
                Execution = execution;
                Combat = combat;
            }
        }

        [SerializeField] private PhaseAddSpawner[] phaseAddSpawners = Array.Empty<PhaseAddSpawner>();
        [SerializeField] private EncounterCombat3D phaseAddCombat;

        private PhaseAttempt _phaseAttempt;
        private AddressablePreloadScope _phaseAddAssets;
        private bool _phaseAddPreloadPending;
        private bool _beginAfterPhaseAddPreload;

        private void OnEnable()
        {
            // 同一シーンの番人には、騎士が入場する前から隣の坑道の射撃が届く。
            if (HasLocalArenaEntry && boss != null && boss.TryGetComponent(out DamageReceiver receiver))
            {
                receiver.ArenaEncounter = this;
            }
            PreparePhaseAddPrefabs();
        }

        private new void OnDisable()
        {
            try { base.OnDisable(); }
            finally
            {
                if (boss != null && boss.TryGetComponent(out DamageReceiver receiver) && receiver.ArenaEncounter == this)
                {
                    receiver.ArenaEncounter = null;
                }
                _beginAfterPhaseAddPreload = false;
                ReleasePhaseAddPrefabs();
            }
        }

        private void PreparePhaseAddPrefabs()
        {
            if (_phaseAddAssets != null) { return; }
            List<UniTask> loads = null;
            foreach (PhaseAddSpawner spawner in phaseAddSpawners ?? Array.Empty<PhaseAddSpawner>())
            {
                string key = spawner.PrefabKey;
                if (string.IsNullOrEmpty(key)) { continue; }
                _phaseAddAssets ??= new AddressablePreloadScope();
                loads ??= new List<UniTask>();
                loads.Add(LoadPhaseAddPrefab(_phaseAddAssets, key));
            }
            if (loads == null) { return; }
            _phaseAddPreloadPending = true;
            FinishPhaseAddPreload(_phaseAddAssets, loads).Forget();
        }

        private async UniTask LoadPhaseAddPrefab(AddressablePreloadScope assets, string key)
        {
            try { await assets.Load(key, () => Addressables.LoadAssetAsync<GameObject>(key)); }
            catch (OperationCanceledException) when (assets.IsDisposed) { }
            catch (Exception error)
            {
                if (ReferenceEquals(assets, _phaseAddAssets))
                {
                    Debug.LogWarning($"増援のPrefabを読み込めませんでした ({key}): {error.Message}", this);
                }
            }
        }

        private async UniTask FinishPhaseAddPreload(AddressablePreloadScope assets, List<UniTask> loads)
        {
            await UniTask.WhenAll(loads);
            if (!ReferenceEquals(assets, _phaseAddAssets)) { return; }
            _phaseAddPreloadPending = false;
            if (!_beginAfterPhaseAddPreload) { return; }
            _beginAfterPhaseAddPreload = false;
            TryStartEncounter();
        }

        private void ReleasePhaseAddPrefabs()
        {
            AddressablePreloadScope assets = _phaseAddAssets;
            _phaseAddAssets = null;
            _phaseAddPreloadPending = false;
            if (assets != null) { ReleasePhaseAddPrefabsAfterDestroy(assets).Forget(); }
        }

        private static async UniTask ReleasePhaseAddPrefabsAfterDestroy(AddressablePreloadScope assets)
        {
            // 遭遇終了時に予約した Destroy が反映されるまで増援の依存素材を保持する。
            await UniTask.NextFrame();
            assets.Dispose();
        }

        private bool IsCurrentPhaseAttempt(PhaseAttempt attempt) => ReferenceEquals(_phaseAttempt, attempt)
            && IsRunning && boss != null && boss.Actor == attempt.Boss && boss.IsAlive;

        private static void AdvancePhaseProtection(PhaseAttempt attempt, float deltaTime)
        {
            if (attempt.ProtectionRemaining <= 0f) { return; }
            attempt.ProtectionRemaining -= deltaTime;
            if (attempt.ProtectionRemaining <= 0f) { StopPhaseProtection(attempt); }
        }

        private void StartPhaseProtection(PhaseAttempt attempt, float duration)
        {
            if (!(duration > 0f) || !float.IsFinite(duration)) { return; }

            attempt.ProtectionRemaining = Math.Max(attempt.ProtectionRemaining, duration);
            ActionExecutionSystem execution = attempt.Execution;
            if (execution.TryGetInstance(attempt.ProtectionInstance, out _)) { return; }

            if (attempt.ProtectionDefinition == 0)
            {
                // 遭遇側の時計で終了させ、開始した固定ステップの防御も保証する。
                attempt.ProtectionDefinition = execution.RegisterDefinition(new ActionDefinitionData
                {
                    endMode = ActionEndMode.Manual,
                    effects = new[] { new ActionEffect { type = ActionEffectType.Invincible, duration = float.MaxValue } },
                });
            }

            if (!execution.TryStart(new ActionRequest
            {
                ownerHash = attempt.Boss.Hash,
                ownerRef = attempt.Boss,
                definitionId = attempt.ProtectionDefinition,
                forced = true,
            }, out long instance)) { return; }

            if (IsCurrentPhaseAttempt(attempt)) { attempt.ProtectionInstance = instance; }
            else { CancelPhaseProtection(attempt, instance); }
        }

        private static void StopPhaseProtection(PhaseAttempt attempt)
        {
            long instance = attempt.ProtectionInstance;
            attempt.ProtectionInstance = 0;
            CancelPhaseProtection(attempt, instance);
        }

        private static void CancelPhaseProtection(PhaseAttempt attempt, long instance)
        {
            if (attempt.Execution.TryGetInstance(instance, out ActionExecution action) && action.ownerRef == attempt.Boss)
            {
                attempt.Execution.Cancel(instance, force: true);
            }
        }

        private void SpawnPhaseAdds(PhaseAttempt attempt, string[] spawnerIds)
        {
            if (spawnerIds == null || spawnerIds.Length == 0) { return; }
            attempt.SelectedSpawners.Clear();
            attempt.Spawning = true;
            try
            {
                foreach (string id in spawnerIds)
                {
                    if (!IsCurrentPhaseAttempt(attempt)) { break; }
                    if (string.IsNullOrWhiteSpace(id) || !attempt.SelectedSpawners.Add(id)
                        || !TryFindPhaseAddSpawner(id, out CharacterActor3D prefab, out Transform point)) { continue; }
                    SpawnPhaseAdd(attempt, prefab, point);
                }
            }
            finally
            {
                attempt.Spawning = false;
                if (!ReferenceEquals(_phaseAttempt, attempt)) { DespawnPhaseAdds(attempt); }
            }
        }

        private bool TryFindPhaseAddSpawner(string id, out CharacterActor3D prefab, out Transform point)
        {
            prefab = null;
            point = null;
            PhaseAddSpawner selected = default;
            bool found = false;
            foreach (PhaseAddSpawner spawner in phaseAddSpawners ?? Array.Empty<PhaseAddSpawner>())
            {
                if (!string.Equals(id, spawner.Id, StringComparison.Ordinal)) { continue; }
                if (found) { return false; }
                selected = spawner;
                found = true;
            }

            prefab = selected.ResolvePrefab(_phaseAddAssets);
            point = selected.SpawnPoint;
            if (!found || prefab == null || !prefab.enabled || prefab.transform.parent != null
                || point == null || point.gameObject.scene != gameObject.scene) { return false; }
            Game.Core.CharacterInfo definition = prefab.Definition;
            if (definition == null || definition.belong != CharacterBelong.Enemy || definition.maxHp <= 0
                || (definition.feature & (CharacterFeature.Player | CharacterFeature.Companion | CharacterFeature.Summon)) != 0)
            {
                return false;
            }
            try { definition.CreateRegistration(); }
            catch (ArgumentException) { return false; }
            return true;
        }

        private void SpawnPhaseAdd(PhaseAttempt attempt, CharacterActor3D prefab, Transform point)
        {
            if (attempt.AddRoot == null)
            {
                attempt.AddRoot = new GameObject("[Boss Phase Adds]");
                if (attempt.AddRoot.scene != gameObject.scene)
                {
                    SceneManager.MoveGameObjectToScene(attempt.AddRoot, gameObject.scene);
                }
            }

            CharacterActor3D add = Instantiate(prefab, point.position, point.rotation, attempt.AddRoot.transform);
            if (!IsCurrentPhaseAttempt(attempt) || add == null) { return; }
            add.gameObject.SetActive(true);
            if (!IsCurrentPhaseAttempt(attempt) || add == null) { return; }
            if (!add.IsAlive)
            {
                add.gameObject.SetActive(false);
                Destroy(add.gameObject);
                return;
            }
            if (attempt.Combat != null && add.TryGetComponent(out EncounterCombatant3D combatant)
                && attempt.Combat.Register(combatant)) { attempt.RegisteredAdds.Add(combatant); }
        }

        private static void ReleasePhaseEffects(PhaseAttempt attempt)
        {
            try { StopPhaseProtection(attempt); }
            finally
            {
                if (attempt.ProtectionDefinition != 0) { attempt.Execution.UnregisterDefinition(attempt.ProtectionDefinition); }
                // 登録通知の中から終了しても、増援側のOnEnableが戻ってから非アクティブにする。
                if (!attempt.Spawning) { DespawnPhaseAdds(attempt); }
            }
        }

        private static void DespawnPhaseAdds(PhaseAttempt attempt)
        {
            if (attempt.Combat != null)
            {
                foreach (EncounterCombatant3D add in attempt.RegisteredAdds) { attempt.Combat.Unregister(add); }
            }
            attempt.RegisteredAdds.Clear();
            GameObject root = attempt.AddRoot;
            attempt.AddRoot = null;
            if (root != null)
            {
                root.SetActive(false);
                Destroy(root);
            }
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigurePhaseAddsForTest(PhaseAddSpawner[] spawners, EncounterCombat3D combat = null)
        {
            ReleasePhaseAddPrefabs();
            phaseAddSpawners = spawners;
            phaseAddCombat = combat;
            if (isActiveAndEnabled) { PreparePhaseAddPrefabs(); }
        }
#endif
    }
}
