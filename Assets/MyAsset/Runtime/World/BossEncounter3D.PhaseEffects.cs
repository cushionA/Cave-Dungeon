using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class BossEncounter3D
    {
        [Serializable]
        internal struct PhaseAddSpawner
        {
            [SerializeField] private string id;
            [SerializeField] private CharacterActor3D prefab;
            [SerializeField] private Transform spawnPoint;

            internal string Id => id;
            internal CharacterActor3D Prefab => prefab;
            internal Transform SpawnPoint => spawnPoint;

            internal PhaseAddSpawner(string id, CharacterActor3D prefab, Transform spawnPoint)
            {
                this.id = id;
                this.prefab = prefab;
                this.spawnPoint = spawnPoint;
            }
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
                        || !TryFindPhaseAddSpawner(id, out PhaseAddSpawner spawner)) { continue; }
                    SpawnPhaseAdd(attempt, spawner);
                }
            }
            finally
            {
                attempt.Spawning = false;
                if (!ReferenceEquals(_phaseAttempt, attempt)) { DespawnPhaseAdds(attempt); }
            }
        }

        private bool TryFindPhaseAddSpawner(string id, out PhaseAddSpawner selected)
        {
            selected = default;
            bool found = false;
            foreach (PhaseAddSpawner spawner in phaseAddSpawners ?? Array.Empty<PhaseAddSpawner>())
            {
                if (!string.Equals(id, spawner.Id, StringComparison.Ordinal)) { continue; }
                if (found) { return false; }
                selected = spawner;
                found = true;
            }

            CharacterActor3D prefab = selected.Prefab;
            Transform point = selected.SpawnPoint;
            if (!found || prefab == null || !prefab.enabled || prefab.transform.parent != null
                || point == null || point.gameObject.scene != gameObject.scene) { return false; }
            Game.Core.CharacterInfo definition = prefab.Definition;
            if (definition == null || definition.belong != CharacterBelong.Enemy || definition.maxHp <= 0
                || (definition.feature & (CharacterFeature.Player | CharacterFeature.Companion | CharacterFeature.Summon)) != 0)
            {
                return false;
            }
            try { definition.CreateRegistration(Physics.gravity.magnitude); }
            catch (ArgumentException) { return false; }
            return true;
        }

        private void SpawnPhaseAdd(PhaseAttempt attempt, PhaseAddSpawner spawner)
        {
            if (attempt.AddRoot == null)
            {
                attempt.AddRoot = new GameObject("[Boss Phase Adds]");
                if (attempt.AddRoot.scene != gameObject.scene)
                {
                    SceneManager.MoveGameObjectToScene(attempt.AddRoot, gameObject.scene);
                }
            }

            Transform point = spawner.SpawnPoint;
            CharacterActor3D add = Instantiate(spawner.Prefab, point.position, point.rotation, attempt.AddRoot.transform);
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
            phaseAddSpawners = spawners;
            phaseAddCombat = combat;
        }
#endif
    }
}
