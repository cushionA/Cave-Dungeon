using System.Collections;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ExpeditionSavePoint3D
    {
        private bool _restoringField;

        internal bool CanSaveAtCurrentPosition => TryGetFieldLocation(out _, out _, out _);

        internal bool TrySaveAtCurrentPosition()
        {
            if (!TryGetFieldLocation(out ActorRef actor, out string fieldScene, out Pose pose)) { return false; }
            return ExpeditionCheckpoint.TrySaveAtCurrentPosition(GameManager.Saves, Store, ScenePath, savePointId,
                GameManager.Data.GetResources(actor.Hash), fieldScene, pose, ExpeditionScreenshot3D.Capture(gameObject.scene));
        }

        private bool TryGetFieldLocation(out ActorRef actor, out string fieldScene, out Pose pose)
        {
            fieldScene = null;
            pose = default;
            if (!TryGetKnight(out actor) || _restoringField || GameManager.Saves?.IsApplyingLoad != false
                || gameObject.scene != SceneManager.GetActiveScene()
                || knight.Motor.HasPendingPlayerJump || knight.Motor.Ladder != null
                || ExpeditionSaveSafety3D.IsInCombat(knight)) { return false; }

            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming?.Orchestrator?.HasPendingAreaActivation == true
                || streaming?.Orchestrator?.State == StreamingState.Unloading) { return false; }
            pose = new Pose(knight.transform.position, knight.transform.rotation);
            // 騎士は常に永続シーンに属する。区画の境界では活動中のシーンと足元の床が異なる。
            if (!TryGetFloor(knight, pose, out Scene floor)
                || !LevelStreamingController.CanUseExpeditionScene(gameObject.scene, floor)) { return false; }
            fieldScene = ExpeditionSceneLoading.CanonicalPath(floor.path);
            return floor == gameObject.scene || IsFieldArea(streaming, fieldScene);
        }

        private static bool TryGetFloor(CharacterActor3D owner, Pose pose, out Scene floor)
        {
            floor = default;
            Vector3 offset = Quaternion.Inverse(owner.transform.rotation) * (owner.Motor.FeetPosition - owner.transform.position);
            Vector3 feet = pose.position + pose.rotation * offset;
            const float height = 0.3f;
            if (!owner.gameObject.scene.GetPhysicsScene().Raycast(feet + Vector3.up * height, Vector3.down,
                out RaycastHit hit, 2f * height, owner.Motor.GroundLayers, QueryTriggerInteraction.Ignore)
                || hit.collider == owner.Body || hit.normal.y < Mathf.Cos(owner.Body.slopeLimit * Mathf.Deg2Rad)) { return false; }
            floor = hit.collider.gameObject.scene;
            return true;
        }

        private bool IsFieldArea(LevelStreamingController streaming, string path) =>
            streaming != null && streaming.IsPersistentScene(gameObject.scene)
            && path != ExpeditionSceneLoading.TrainingPath && streaming.IsRegisteredStage(path);

        private LevelStreamingOrchestrator.AreaPreload BeginFieldPreload(string path)
        {
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (!IsFieldArea(streaming, path) || !streaming.CanLoadArea(path)) { return null; }
            return streaming.Orchestrator.RequestAreaPreload(path, allowNewLoad: !streaming.Orchestrator.IsLoaded(path));
        }

        private IEnumerator RestoreFieldArea(SaveManager saves, ActorRef actor, ExpeditionCheckpoint.Resources restored,
            LevelStreamingOrchestrator.AreaPreload preload)
        {
            string path = restored.FieldScene;
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (!IsFieldArea(streaming, path)) { preload?.Discard(); yield break; }
            LevelStreamingOrchestrator areas = streaming.Orchestrator;
            ulong load = saves.LoadRevision;
            ulong selection = saves.ActiveSlotRevision;
            bool Current() => GameManager.Saves == saves && saves.LoadRevision == load && saves.ActiveSlotRevision == selection
                && GameManager.LevelStreaming?.Orchestrator == areas && TryGetKnight(out ActorRef active) && active == actor;

            _restoringField = true;
            PlayerCharacterInput3D controls = knight.GetComponent<PlayerCharacterInput3D>();
            bool suspend = controls != null && controls.enabled;
            if (suspend) { controls.enabled = false; }
            try
            {
                while (Current() && areas.IsAreaLoadPending(path)) { yield return null; }
                if (!Current()) { yield break; }
                Scene area = streaming.GetLoadedAreaByPath(gameObject.scene, path);
                Physics.SyncTransforms();
                // 読み込めない区画や失われた床では、一時配置した拠点に残る。
                if (!area.isLoaded || !TryGetFloor(knight, restored.FieldPose, out Scene floor) || floor != area) { yield break; }
                PlaceKnight(knight, restored.FieldPose.position, restored.FieldPose.rotation);
                if (!areas.TryActivateLoadedArea(path))
                {
                    PlaceKnight(knight, respawnAnchor.position, respawnAnchor.rotation);
                    yield break;
                }
                preload = null;
            }
            finally
            {
                preload?.Discard();
                _restoringField = false;
                if (suspend && controls != null) { controls.enabled = true; }
            }
        }
    }
}
