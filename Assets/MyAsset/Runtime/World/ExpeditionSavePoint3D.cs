using System.Collections;
using Game.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>騎士が操作した地点で遠征を保存し、起動時にその地点から再開する。</summary>
    [DefaultExecutionOrder(-40)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed partial class ExpeditionSavePoint3D : MonoBehaviour
    {
        [SerializeField] private string savePointId;
        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private Transform respawnAnchor;
        [SerializeField] private string saveFolder = "ExpeditionMock3D";
        [SerializeField] private bool restoreOnStart;
        [SerializeField] private UnityEvent onSaved = new UnityEvent();
        [SerializeField] private UnityEvent onSaveFailed = new UnityEvent();

        private NpcInteraction3D _interaction;
        private SaveDataStore _store;
        private SaveManager _startupSaves;
        private int _startupSlot;
        private ulong _startupSelection;
        private int _startupCycle;

        public UnityEvent Saved => onSaved;
        public UnityEvent SaveFailed => onSaveFailed;
        internal string SavePointId => savePointId;

        internal SaveDataStore Store => _store ??= new SaveDataStore(string.IsNullOrWhiteSpace(saveFolder)
            ? Application.persistentDataPath : System.IO.Path.Combine(Application.persistentDataPath, saveFolder));

        private void Awake() => _interaction = GetComponent<NpcInteraction3D>();

        private void Start()
        {
            SaveManager saves = GameManager.Saves;
            if (!restoreOnStart || saves == null || saves.LastLoadedSlot != null || saves.HasSaveData(saves.ActiveSlotIndex)) { return; }
            _startupSaves = saves;
            _startupSlot = saves.ActiveSlotIndex;
            _startupSelection = saves.ActiveSlotRevision;
            _startupCycle = GameManager.Playthrough.CycleNumber;
            if (gameObject.scene == SceneManager.GetActiveScene()) { RestoreAtStartup(); }
            else
            {
                ExpeditionCheckpoint.ProtectUnrestoredSlot(saves, Store, _startupSlot);
                SceneManager.activeSceneChanged += RestoreOnActivation;
            }
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= RestoreOnActivation;
            _startupSaves = null;
        }

        private void RestoreOnActivation(Scene _, Scene current)
        {
            if (current != gameObject.scene) { return; }
            SceneManager.activeSceneChanged -= RestoreOnActivation;
            RestoreAtStartup();
        }

        private bool IsStartupCurrent() => _startupSaves != null && _startupSaves == GameManager.Saves
            && _startupSaves.ActiveSlotRevision == _startupSelection && _startupSaves.LastLoadedSlot == null
            && !_startupSaves.HasSaveData(_startupSaves.ActiveSlotIndex) && GameManager.Playthrough.CycleNumber == _startupCycle;

        private void RestoreAtStartup()
        {
            // 有効化待ちの間に本体が作られた場合も、復元の可否にかかわらず元の枠を守る。
            bool hasFiles = _startupSaves == GameManager.Saves
                && ExpeditionCheckpoint.ProtectUnrestoredSlot(_startupSaves, Store, _startupSlot);
            if (IsStartupCurrent())
            {
                if (TryGetKnight(out _)) { TryRestoreCurrentSlot(); }
                else if (hasFiles)
                {
                    StartCoroutine(RestoreWhenKnightReady());
                    return;
                }
            }
            _startupSaves = null;
        }

        private IEnumerator RestoreWhenKnightReady()
        {
            do
            {
                yield return null;
                if (!IsStartupCurrent() || gameObject.scene != SceneManager.GetActiveScene())
                {
                    _startupSaves = null;
                    yield break;
                }
            } while (!TryGetKnight(out _));

            _startupSaves = null;
            TryRestoreCurrentSlot();
        }

        internal void UseSaveStore(SaveDataStore store) => _store = store;
        internal void SetStoreForTest(SaveDataStore store) => UseSaveStore(store);

        public void SaveCurrentSlot()
        {
            if (!TrySaveCurrentSlot()) { onSaveFailed.Invoke(); return; }
            onSaved.Invoke();
            if (TryGetComponent(out ExpeditionFastTravelPoint3D point)) { point.TryOpen(knight); }
        }

        public bool TrySaveCurrentSlot()
        {
            if (_restoringField || !TryGetKnight(out ActorRef actor) || !_interaction.TryGetDistanceSquared(knight, out _)
                || ExpeditionSaveSafety3D.IsInCombat(knight, allowPractice: true)) { return false; }
            SaveManager saves = GameManager.Saves;
            FlagManager flags = GameManager.Flags;
            string visitKey = null;
            if (flags != null && TryGetComponent(out ExpeditionFastTravelPoint3D point)) { point.TryGetVisitKey(knight, out visitKey); }
            CharacterResources current = GameManager.Data.GetResources(actor.Hash);
            CharacterVitalLimits limits = GameManager.Data.GetVitalLimits(actor.Hash);
            if (!ExpeditionCheckpoint.TrySaveCurrentSlot(saves, Store, ScenePath, savePointId, current, limits,
                out ExpeditionCheckpoint.Resources recovered, flags, visitKey,
                ExpeditionScreenshot3D.Capture(gameObject.scene))) { return false; }

            if (ReferenceEquals(GameManager.Saves, saves))
            {
                if (visitKey != null && ReferenceEquals(GameManager.Flags, flags)) { flags.SetGlobalFlag(visitKey, true); }
                if (knight != null && knight.Actor == actor && knight.IsAlive)
                {
                    SoACharaDataDic data = GameManager.Data;
                    recovered.ApplyRecovery(ref data.GetResources(actor.Hash), data.GetVitalLimits(actor.Hash));
                    GameManager.Events?.FireSavePointUsed(savePointId);
                }
            }
            return true;
        }

        internal bool TryAutosaveCurrentSlot(ActorRef expectedActor)
        {
            if (!TryGetKnight(out ActorRef actor) || actor != expectedActor) { return false; }
            return ExpeditionCheckpoint.TryAutosaveCurrentSlot(GameManager.Saves, Store,
                ScenePath, savePointId, GameManager.Data.GetResources(actor.Hash), ExpeditionScreenshot3D.Capture(gameObject.scene));
        }

        internal ExpeditionCheckpoint.PendingWrite BeginAutosave(ActorRef expectedActor,
            ExpeditionCheckpoint.AutosaveTicket ticket, System.Func<bool> canCommit, ExpeditionEntryTiming.Trace timing = null, bool capturePreview = true,
            ExpeditionCheckpoint.PendingWrite predecessor = null)
        {
            if (!TryGetKnight(out ActorRef actor) || actor != expectedActor) { return null; }
            CharacterResources current = GameManager.Data.GetResources(actor.Hash);
            return ticket.BeginWithPreview(ScenePath, savePointId, current, canCommit,
                capturePreview ? ExpeditionScreenshot3D.CaptureForAutosave(gameObject.scene, timing) : null, predecessor);
        }

        public bool TryRestoreCurrentSlot()
        {
            SaveManager saves = GameManager.Saves;
            if (saves == null || saves.LastLoadedSlot != null || saves.HasSaveData(saves.ActiveSlotIndex)
                || gameObject.scene != SceneManager.GetActiveScene()) { return false; }
            return RestoreKnight(saves, null, null);
        }

        internal bool TryRestoreFromTitle(SaveManager saves, ExpeditionSlot launch, ExpeditionRetry retry = null)
            => RestoreKnight(saves, launch, retry);

        private bool RestoreKnight(SaveManager saves, ExpeditionSlot? launch, ExpeditionRetry retry)
        {
            if (!TryGetKnight(out ActorRef actor)) { return false; }

            CharacterActor3D owner = knight;
            Vector3 position = respawnAnchor.position;
            Quaternion rotation = respawnAnchor.rotation;
            Scene previousScene = owner.gameObject.scene;
            CharacterMotor3D previousMotor = owner.Motor;
            CharacterController previousBody = owner.Body;
            owner.transform.GetPositionAndRotation(out Vector3 previousPosition, out Quaternion previousRotation);
            CharacterResources previousResources = GameManager.Data.GetResources(actor.Hash);
            bool placed = false;
            LevelStreamingOrchestrator.AreaPreload preload = null;
            bool Place(ExpeditionCheckpoint.Resources resources)
            {
                if (!ReferenceEquals(GameManager.Saves, saves) || knight != owner
                    || !TryGetKnight(out ActorRef resumed) || resumed != actor) { return false; }
                placed = true;
                Pose spawn = new(position, rotation);
                if (resources.FieldScene != null)
                {
                    if (resources.FieldScene == ScenePath)
                    {
                        Physics.SyncTransforms();
                        if (TryGetFloor(owner, resources.FieldPose, out Scene floor) && floor == previousScene)
                        {
                            spawn = resources.FieldPose;
                        }
                    }
                    else
                    {
                        // 復元中に予約する。区画到着のオートセーブで読み込んだばかりの枠を上書きしない。
                        preload = BeginFieldPreload(resources.FieldScene);
                    }
                }
                PlaceKnight(owner, spawn.position, spawn.rotation);
                SoACharaDataDic data = GameManager.Data;
                resources.Restore(ref data.GetResources(actor.Hash), data.GetVitalLimits(actor.Hash));
                return true;
            }

            string scenePath = ScenePath;
            ExpeditionCheckpoint.Resources restored;
            bool loaded;
            if (retry != null)
            {
                loaded = retry.TryRestoreCheckpoint(saves, scenePath, savePointId, out restored, Place);
                if (!loaded && placed && ReferenceEquals(GameManager.Saves, saves) && knight == owner && owner != null
                    && owner.Actor == actor && GameManager.Actors.IsCurrent(actor) && owner.gameObject.scene == previousScene
                    && owner.Motor == previousMotor && previousMotor != null && previousMotor.isActiveAndEnabled
                    && owner.Body == previousBody && previousBody != null && previousBody.enabled)
                {
                    PlaceKnight(owner, previousPosition, previousRotation);
                    GameManager.Data.GetResources(actor.Hash) = previousResources;
                }
            }
            else if (launch.HasValue)
            {
                loaded = ExpeditionLaunch.TryRestoreCheckpoint(saves, launch.Value, scenePath, savePointId, out restored, Place);
            }
            else { loaded = ExpeditionCheckpoint.TryRestoreCurrentSlot(saves, Store, scenePath, savePointId, out restored, Place); }
            if (loaded && TryResolveRestoredKnight(saves, owner, actor, out ActorRef current))
            {
                SoACharaDataDic data = GameManager.Data;
                ref CharacterResources resources = ref data.GetResources(current.Hash);
                CharacterVitalLimits limits = data.GetVitalLimits(current.Hash);
                restored.Restore(ref resources, limits);
                if (retry != null) { resources.currentHp = limits.maxHp; }
                if (restored.FieldScene != null && restored.FieldScene != scenePath)
                {
                    StartCoroutine(RestoreFieldArea(saves, current, restored, preload));
                }
            }
            else { preload?.Discard(); }
            return loaded;
        }

        private bool TryResolveRestoredKnight(SaveManager saves, CharacterActor3D owner, ActorRef original,
            out ActorRef current)
        {
            current = default;
            if (!ReferenceEquals(GameManager.Saves, saves) || knight != owner || !TryGetKnight(out current)) { return false; }
            bool hasProgression = owner.TryGetComponent(out PlayerProgression3D progression) && progression.isActiveAndEnabled;
            if (hasProgression && GameManager.Events.ProgressionOwner != current) { return false; }
            if (current == original) { return true; }

            // 成長は再登録時に反映済み。通知途中で再接続した装備は今回の Loaded を受け取れない。
            int slot = saves.ActiveSlotIndex;
            ulong revision = saves.LoadRevision;
            if (owner.TryGetComponent(out PlayerCombatLoadout3D loadout) && loadout.isActiveAndEnabled
                && !loadout.SynchronizeForRestore(current)) { return false; }
            // 装備の通知先でも再登録・ロードが起こり得る。参照を取り直す前に保存量を転記しない。
            return ReferenceEquals(GameManager.Saves, saves) && saves.ActiveSlotIndex == slot && saves.LoadRevision == revision
                && knight == owner && TryGetKnight(out ActorRef verified) && verified == current
                && (!hasProgression || GameManager.Events.ProgressionOwner == current);
        }

        internal bool TryGetKnight(out ActorRef actor)
        {
            actor = default;
            if (!isActiveAndEnabled || _interaction == null || _interaction.InteractionType != InteractionType.SavePoint
                || knight == null || !knight.isActiveAndEnabled || !knight.IsAlive || knight.gameObject.scene != gameObject.scene
                || knight.Motor == null || !knight.Motor.isActiveAndEnabled || knight.Body == null || !knight.Body.enabled
                || respawnAnchor == null || respawnAnchor.gameObject.scene != gameObject.scene)
            {
                return false;
            }
            Vector3 position = respawnAnchor.position;
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) { return false; }

            actor = knight.Actor;
            return (GameManager.Data.GetFlags(actor.Hash).Feature & CharacterFeature.Player) != 0;
        }

        private string ScenePath => ExpeditionSceneLoading.CanonicalPath(gameObject.scene.path);

        internal bool IsCurrentDefeatedKnight(ActorRef actor) => actor.IsValid && knight != null && knight.Actor == actor
            && !knight.IsAlive && GameManager.Data.GetFlags(actor.Hash).ActState == ActState.Dead
            && (GameManager.Data.GetFlags(actor.Hash).Feature & CharacterFeature.Player) != 0;

        internal static void PlaceKnight(CharacterActor3D knight, Vector3 position, Quaternion rotation)
        {
            CharacterMotor3D motor = knight.Motor;
            CharacterController body = knight.Body;
            motor.enabled = false;
            body.enabled = false;
            try { knight.transform.SetPositionAndRotation(position, rotation); }
            finally
            {
                body.enabled = true;
                motor.enabled = true;
            }
            // ロード直後の移動を、次の固定tickを待たずに物理と空間表へ反映する。
            Physics.SyncTransforms();
            GameManager.SampleCharacterSpatial(knight);
        }
    }
}
