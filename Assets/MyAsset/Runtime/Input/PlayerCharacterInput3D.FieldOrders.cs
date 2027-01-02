using System;
using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private const double FieldOrderHoldSeconds = 0.35;
        private const float FieldOrderStickThresholdSquared = 0.04f;

        [Header("現場指示")]
        [SerializeField] private EncounterCombat3D encounterOrders;
        [SerializeField] private ExpeditionSummonDeployment3D explorationOrders;
        [SerializeField, Min(0.1f)] private float fieldOrderAimDistance = 20f;
        [SerializeField] private LayerMask fieldOrderRayMask = Physics.DefaultRaycastLayers;

        private InputAction _fieldOrderAction;
        private ActorRef _fieldOrderIssuer;
        private ActorRef _pressedOrderTarget;
        private EncounterCombat3D _pressedEncounter;
        private ExpeditionSummonDeployment3D _pressedDeployment;
        private (SaveManager Manager, ulong Revision) _pressedOrderSave;
        private (EncounterSession3D Session, uint Version) _pressedOrderAttempt;
        private double _fieldOrderPressedAt;
        private int _fieldOrderSlot;
        private object _teamRoster;
        private object _pressedRoster;
        private int _selectedTeam = -1;
        private int _lastIndividual = -1;
        private int _draftTeam;
        private int _draftSlot;
        private bool _choosingTeam;
        private bool _teamStickReady;
        private double _teamPressedTime;

        private RaycastHit[] _fieldOrderHits = new RaycastHit[16];
#if UNITY_INCLUDE_TESTS
        private bool _fieldOrderHoldOverride;
        internal void SetFieldOrderHoldForTest(bool holding) => _fieldOrderHoldOverride = holding;
#endif

        internal int SelectedTeam
        {
            get
            {
                SyncTeamRoster();
                return _choosingTeam ? _draftTeam : _selectedTeam;
            }
        }

        private void SyncTeamRoster()
        {
            object roster = explorationOrders != null ? explorationOrders.TeamRoster : null;
            if (ReferenceEquals(_teamRoster, roster)) { return; }
            _teamRoster = roster;
            _choosingTeam = false;
            _lastIndividual = _selectedTeam = NextTeam(-1, 1);
        }

        private int NextTeam(int current, int direction)
        {
            int mask = explorationOrders != null ? explorationOrders.TeamMask : 0;
            // -1 は全隊。欠番を飛ばし、全滅した隊から別の隊への自動転送はしない。
            do
            {
                current += direction;
                if (current >= ExpeditionSquad.k_TeamCount) { current = -1; }
                if (current < -1) { current = ExpeditionSquad.k_TeamCount - 1; }
            }
            while (current >= 0 && ((mask & (1 << current)) == 0 || !explorationOrders.HasLivingTeam(current)));
            return current;
        }

        private bool CanChooseTeam(double time) => _fieldOrderIssuer.IsValid && explorationOrders != null
            && ReferenceEquals(_pressedRoster, explorationOrders.TeamRoster) && explorationOrders.TeamMask != 0
            && (time - _teamPressedTime >= FieldOrderHoldSeconds || IsHoldingFieldOrder);

        private void ChooseOrder(int vertical, int horizontal)
        {
            _choosingTeam = true;
            if (vertical != 0) { _draftTeam = NextTeam(_draftTeam, vertical); }
            const int count = PlayerCombatLoadoutSelection.k_FieldOrderSlotCount;
            _draftSlot = (_draftSlot + horizontal + count) % count;
        }

        private bool ReadTeamStick(InputAction.CallbackContext context)
        {
            if (context.control.device is not Gamepad || !_fieldOrderIssuer.IsValid) { return false; }
            Vector2 stick = context.ReadValue<Vector2>();
            if (stick.sqrMagnitude <= StickRearmThresholdSquared) { _teamStickReady = true; }
            if (!CanChooseTeam(context.time)) { return false; }
            if (!_teamStickReady || Mathf.Max(Mathf.Abs(stick.x), Mathf.Abs(stick.y)) < .6f) { return true; }
            _teamStickReady = false;
            if (Mathf.Abs(stick.y) >= Mathf.Abs(stick.x)) { ChooseOrder(stick.y > 0f ? -1 : 1, 0); }
            else { ChooseOrder(0, stick.x > 0f ? 1 : -1); }
            return true;
        }

        private bool ReadTeamArrows(InputAction.CallbackContext context)
        {
            if (context.control.device is not Keyboard keys || !CanChooseTeam(context.time)) { return false; }
            InputControl key = context.control;
            if (key != keys.upArrowKey && key != keys.downArrowKey && key != keys.leftArrowKey && key != keys.rightArrowKey)
            {
                return false;
            }
            if (key is UnityEngine.InputSystem.Controls.KeyControl arrow && arrow.isPressed)
            {
                ChooseOrder(key == keys.downArrowKey ? 1 : key == keys.upArrowKey ? -1 : 0,
                    key == keys.rightArrowKey ? 1 : key == keys.leftArrowKey ? -1 : 0);
            }
            return true;
        }

        private int DisplayOrderSlot => _choosingTeam ? _draftSlot : _fieldOrderSlot;

        internal BroadcastAction ActiveFieldOrder => GameManager.CombatLoadout is PlayerCombatLoadoutSelection loadout
            ? loadout.GetFieldOrder(DisplayOrderSlot) : PlayerCombatLoadoutSelection.GetDefaultFieldOrder(DisplayOrderSlot);

        internal bool IsHoldingFieldOrder
        {
            get
            {
#if UNITY_INCLUDE_TESTS
                if (_fieldOrderHoldOverride) { return true; }
#endif
                return _fieldOrderIssuer.IsValid && Time.unscaledTimeAsDouble - _fieldOrderPressedAt >= FieldOrderHoldSeconds;
            }
        }

        private void BindFieldOrder(InputAction action)
        {
            if (_fieldOrderAction != null)
            {
                _fieldOrderAction.started -= BeginFieldOrder;
                _fieldOrderAction.performed -= ReleaseFieldOrder;
                _fieldOrderAction.canceled -= CancelFieldOrder;
            }
            _fieldOrderAction = action;
            if (_fieldOrderAction != null)
            {
                _fieldOrderAction.started += BeginFieldOrder;
                _fieldOrderAction.performed += ReleaseFieldOrder;
                _fieldOrderAction.canceled += CancelFieldOrder;
            }
        }

        private void BeginFieldOrder(InputAction.CallbackContext context)
        {
            CancelFieldOrderPress();
            SaveManager saves = GameManager.Saves;
            if (saves == null || saves.IsApplyingLoad) { return; }
            if (!TryGetFieldOrderReceivers(out _pressedEncounter, out _pressedDeployment) && !TryGetCooperationRequester(out _)) { return; }
            SyncTeamRoster();
            _teamPressedTime = context.time;
            _pressedRoster = _teamRoster;
            _draftSlot = _fieldOrderSlot;
            _draftTeam = _selectedTeam;
            _teamStickReady = _look == null || _look.ReadValue<Vector2>().sqrMagnitude <= StickRearmThresholdSquared;
            _fieldOrderIssuer = _actor.Actor;
            _pressedOrderTarget = CameraLockTarget;
            _fieldOrderPressedAt = Time.unscaledTimeAsDouble;
            _pressedOrderSave = (saves, saves.LoadRevision);
            EncounterSession3D session = _pressedEncounter != null ? _pressedEncounter.OrderSession : null;
            _pressedOrderAttempt = (session, session != null ? session.AttemptVersion : 0);
        }

        private void CancelFieldOrder(InputAction.CallbackContext context) => CancelFieldOrderPress();

        private void CancelFieldOrderPress()
        {
            _choosingTeam = false;
            _pressedRoster = null;
            _pressedOrderSave = default;
            _pressedOrderAttempt = default;
            _fieldOrderIssuer = default;
            _pressedOrderTarget = default;
            _fieldOrderPressedAt = 0.0;
            _pressedEncounter = null;
            _pressedDeployment = null;
        }

        private bool TryGetFieldOrderReceivers(out EncounterCombat3D battle, out ExpeditionSummonDeployment3D deployment)
        {
            battle = null;
            deployment = null;
            if (_fieldOrderAction == null || !_fieldOrderAction.enabled || _playerInput.currentActionMap != _gameplayMap
                || _actor == null || !_actor.isActiveAndEnabled || !_actor.IsAlive) { return false; }

            battle = FindOrderEncounter();
            if (battle == null && explorationOrders != null && explorationOrders.CanReceiveExplorationOrders(_actor))
            {
                deployment = explorationOrders;
            }
            return battle != null || deployment != null;
        }

        // 操作と HUD が同じ宛先を見る。隣接区画の読込順には依存させない。
        internal EncounterCombat3D FindOrderEncounter()
        {
            if (_actor == null || !_actor.IsAlive) { return null; }
            EncounterCombat3D streamed = EncounterCombat3D.FindStreamedOrderReceiver(_actor);
            if (streamed != null) { return streamed; }
            if (encounterOrders != null && encounterOrders.CanReceivePlayerOrders(_actor)) { return encounterOrders; }
            return explorationOrders != null ? explorationOrders.FindOrderEncounter(_actor) : null;
        }

        // The shipped FieldOrder action performs on release and cancels if its map is disabled mid-press.
        private void ReleaseFieldOrder(InputAction.CallbackContext context)
        {
            ActorRef issuer = _fieldOrderIssuer;
            ActorRef locked = _pressedOrderTarget;
            EncounterCombat3D pressedEncounter = _pressedEncounter;
            ExpeditionSummonDeployment3D pressedDeployment = _pressedDeployment;
            var save = _pressedOrderSave;
            var attempt = _pressedOrderAttempt;
            bool navigating = _choosingTeam;
            object roster = _pressedRoster;
            CancelFieldOrderPress();
            if (!issuer.IsValid || save.Manager == null || !ReferenceEquals(save.Manager, GameManager.Saves)
                || save.Manager.IsApplyingLoad || save.Manager.LoadRevision != save.Revision || _actor == null || _actor.Actor != issuer) { return; }
            SyncTeamRoster();
            if (!ReferenceEquals(roster, _teamRoster)) { return; }
            if (!navigating && context.duration >= FieldOrderHoldSeconds && companion != null && TryGetCooperationRequester(out _))
            {
                Vector2 stick = _move?.ReadValue<Vector2>() ?? default;
                if (stick.sqrMagnitude >= .25f)
                {
                    int direction = Mathf.Abs(stick.y) >= Mathf.Abs(stick.x)
                        ? (stick.y > 0f ? 0 : 2) : (stick.x > 0f ? 1 : 3);
                    companion.TryActivateTacticShortcut(_actor, direction);
                    return;
                }
            }
            if (!TryGetFieldOrderReceivers(out EncounterCombat3D battle, out ExpeditionSummonDeployment3D deployment)
                || _actor.Actor != issuer || !ReferenceEquals(battle, pressedEncounter)
                || !ReferenceEquals(deployment, pressedDeployment)
                || !ReferenceEquals(battle != null ? battle.OrderSession : null, attempt.Session)
                || (attempt.Session != null && attempt.Session.AttemptVersion != attempt.Version)) { return; }

            if (navigating)
            {
                _fieldOrderSlot = _draftSlot;
                _selectedTeam = _draftTeam;
                if (_selectedTeam >= 0) { _lastIndividual = _selectedTeam; }
                return;
            }
            if (context.duration >= FieldOrderHoldSeconds)
            {
                _fieldOrderSlot = (_fieldOrderSlot + 1) % PlayerCombatLoadoutSelection.k_FieldOrderSlotCount;
                return;
            }

            if (_selectedTeam >= 0 && !explorationOrders.HasLivingTeam(_selectedTeam)) { return; }
            BroadcastAction action = ActiveFieldOrder;
            ActorRef target = default;
            Vector3? position = null;
            Collider surface = null;
            if (FieldOrderCatalog.RequiresTarget(action) && locked.IsValid)
            {
                // ロックの失効や遮蔽を、照準先の別の敵への号令に読み替えない。
                if (!IsVisibleCameraTarget(locked, fieldOrderAimDistance)) { return; }
                target = locked;
            }
            else if (FieldOrderCatalog.RequiresTarget(action) || FieldOrderCatalog.RequiresPosition(action))
            {
                if (!TryAimFieldOrder(context.control?.device, out RaycastHit hit)) { return; }
                bool isCharacter = GameManager.TryGetCharacterCollider(hit.collider, out ActorRef hitActor);
                if (FieldOrderCatalog.RequiresTarget(action))
                {
                    if (!hitActor.IsValid || GameManager.Data.GetResources(hitActor.Hash).currentHp <= 0) { return; }
                    target = hitActor;
                }
                else
                {
                    if (isCharacter || hit.normal.y < 0.5f) { return; }
                    position = hit.point;
                    surface = hit.collider;
                }
            }
            bool issued = battle != null
                ? battle.TryIssue(_actor, action, target, position, surface, _selectedTeam)
                : deployment.TryIssueExplorationOrder(_actor, action, target, position, surface, fieldOrderAimDistance, _selectedTeam);
            if (issued && _selectedTeam < 0) { _selectedTeam = _lastIndividual; }
        }

        private bool TryAimFieldOrder(InputDevice device, out RaycastHit closest)
        {
            closest = default;
            Camera camera = GameplayCamera;
            if (camera == null || !TryGetFieldOrderAim(camera, device, out Ray ray)) { return false; }

            // The ray starts at the camera. Check the resulting surface against the knight's own order range.
            PhysicsScene world = _actor.gameObject.scene.GetPhysicsScene();
            Vector3 issuerCenter = _actor.Body.bounds.center;
            float rayDistance = fieldOrderAimDistance + Vector3.Distance(ray.origin, issuerCenter);
            int count;
            while (true)
            {
                count = world.Raycast(ray.origin, ray.direction, _fieldOrderHits, rayDistance,
                    fieldOrderRayMask, QueryTriggerInteraction.Ignore);
                if (count < _fieldOrderHits.Length) { break; }
                Array.Resize(ref _fieldOrderHits, _fieldOrderHits.Length * 2);
            }
            float closestDistance = float.PositiveInfinity;
            ActorRef issuer = _actor.Actor;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _fieldOrderHits[i];
                if (hit.distance >= closestDistance || (GameManager.TryGetCharacterCollider(hit.collider, out ActorRef actor)
                    && actor == issuer)) { continue; }
                closest = hit;
                closestDistance = hit.distance;
            }
            return closest.collider != null && (closest.point - issuerCenter).sqrMagnitude <= fieldOrderAimDistance * fieldOrderAimDistance;
        }

        private bool TryGetFieldOrderAim(Camera camera, InputDevice device, out Ray ray)
        {
            ray = default;
            if (device is Gamepad gamepad)
            {
                Vector2 stick = _look != null && _look.activeControl?.device == gamepad
                    ? _look.ReadValue<Vector2>() : Vector2.zero;
                if (stick.sqrMagnitude < FieldOrderStickThresholdSquared) { return false; }
                ray = camera.ViewportPointToRay(Vector2.one * 0.5f + stick * 0.5f);
                return true;
            }

            foreach (InputDevice paired in _playerInput.devices)
            {
                if (paired is not Pointer pointer) { continue; }
                Vector2 screen = pointer.position.ReadValue();
                if (!camera.pixelRect.Contains(screen)) { return false; }
                ray = camera.ScreenPointToRay(screen);
                return true;
            }
            return false;
        }
    }
}
