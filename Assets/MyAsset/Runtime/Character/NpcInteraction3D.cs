using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>近くにいる騎士からの操作を、NPCに設定した会話や取引へ渡す。</summary>
    [DisallowMultipleComponent]
    public sealed partial class NpcInteraction3D : MonoBehaviour, IInteractable
    {
        [AutoStaticsCleanup]
        private static readonly HashSet<NpcInteraction3D> s_active = new HashSet<NpcInteraction3D>();

        [SerializeField] private InteractionType interactionType = InteractionType.NpcDialog;
        [SerializeField] private string interactionPrompt = "話す";
        [SerializeField, Min(0.1f)] private float interactionRadius = 2f;
        [SerializeField, Min(0)] private int requiredKeyId;
        [SerializeField, Tooltip("床置きと宝箱は全量を受け取った時点で通知します。")]
        private UnityEvent onInteracted = new UnityEvent();
        private WorldItemPickup3D _pickup;
        private ExpeditionReinforcementDrill3D _drill;
        private bool _isRetreatPost;

        internal void BindDrill(ExpeditionReinforcementDrill3D drill, bool retreat)
        {
            _drill = drill;
            _isRetreatPost = retreat;
        }

        internal string LockedHint
        {
            get
            {
                if (_drill != null && !_isRetreatPost && !_drill.HasRequiredAlly)
                {
                    return "増援訓練　工兵長の依頼を終えて工兵を仲間にしよう";
                }
                return NeedsKey ? "鍵が必要です" : null;
            }
        }

        private bool NeedsKey => interactionType == InteractionType.Door && requiredKeyId > 0
            && GameManager.Inventory.GetCount(requiredKeyId, ItemCategory.KeyItem) == 0;

        internal Ladder3D Ladder { get; set; }
        internal CharacterActor3D InteractingPlayer { get; private set; }
        public InteractionType InteractionType => interactionType;
        public string InteractionPrompt => Ladder != null ? Ladder.Prompt(this) : interactionType == InteractionType.Switch
            && (string.IsNullOrWhiteSpace(interactionPrompt) || interactionPrompt == "話す") ? "調べる" : interactionPrompt;

        internal void BindPickup(WorldItemPickup3D pickup, bool chest)
        {
            _pickup = pickup;
            interactionType = chest ? InteractionType.Chest : InteractionType.ItemPickup;
            if (string.IsNullOrWhiteSpace(interactionPrompt) || interactionPrompt == "話す")
            {
                interactionPrompt = chest ? "開ける" : "拾う";
            }
        }

        private void OnEnable() => s_active.Add(this);
        private void OnDisable() => s_active.Remove(this);

        internal static bool TryFindStreamedNpc(CharacterActor3D player, ref float maxDistance, out NpcInteraction3D nearest)
        {
            nearest = null;
            foreach (NpcInteraction3D candidate in s_active)
            {
                if (candidate == null || (candidate.Ladder == null && (candidate.gameObject.scene == player.gameObject.scene
                    || (candidate.interactionType != InteractionType.NpcDialog && candidate.interactionType != InteractionType.Shop)))
                    || !candidate.TryGetDistanceSquared(player, out float distance) || distance >= maxDistance) { continue; }
                nearest = candidate;
                maxDistance = distance;
            }
            return nearest != null;
        }

        public bool CanInteract(int playerHash)
        {
            if (interactionType == InteractionType.Switch && TryGetComponent(out Lever3D lever) && !lever.IsReady) { return false; }
            return TryGetDistanceSquared(GameManager.Data?.GetManaged(playerHash) as CharacterActor3D, out _);
        }

        public void Interact(int playerHash)
        {
            TryInteract(GameManager.Data?.GetManaged(playerHash) as CharacterActor3D);
        }

        internal bool TryGetDistanceSquared(CharacterActor3D player, out float distanceSquared)
        {
            distanceSquared = 0f;
            if (!isActiveAndEnabled || player == null || !player.isActiveAndEnabled || !player.IsAlive
                || (_isRetreatPost && (_drill == null || !_drill.IsTraining))
                || (_pickup != null && !_pickup.HasItems)
                || (interactionType == InteractionType.SavePoint && EncounterSession3D.IsInTimeAttack(player))
                || !(interactionRadius > 0f)
                || !float.IsFinite(interactionRadius)
                || (GameManager.Data.GetFlags(player.Actor.Hash).Feature & CharacterFeature.Player) == 0
                // 会話中も時間は止まらないため、同じ部屋で戦闘が進行中は会話を始めない。
                || (Ladder != null && !Ladder.CanUse(this, player))
                || (Ladder == null && interactionType == InteractionType.NpcDialog && EncounterSession3D.IsRunningIn(gameObject.scene)))
            {
                return false;
            }
            if (_pickup != null && player.gameObject.scene != gameObject.scene)
            {
                LevelStreamingController streaming = GameManager.LevelStreaming;
                if (streaming == null || !streaming.IsLoadedAreaOf(player.gameObject.scene, gameObject.scene, requireActive: true))
                {
                    return false;
                }
            }
            else if (interactionType == InteractionType.SavePoint && player.gameObject.scene != gameObject.scene)
            {
                if (!TryGetComponent(out ExpeditionFastTravelPoint3D point) || !point.IsAvailableTo(player)) { return false; }
            }
            else if (!LevelStreamingController.CanUseExpeditionScene(player.gameObject.scene, gameObject.scene)) { return false; }

            distanceSquared = (player.Motor.FeetPosition - transform.position).sqrMagnitude;
            return distanceSquared <= interactionRadius * interactionRadius
                && (interactionType != InteractionType.AbilityReward
                    || (TryGetComponent(out PermanentAbilityReward3D reward) && reward.CanClaim(player)));
        }

        internal bool TryInteract(CharacterActor3D player)
        {
            if (!TryGetDistanceSquared(player, out _)) { return false; }
            if (Ladder != null) { return Ladder.TryUse(this, player); }
            if (NeedsKey) { return false; }
            if (interactionType == InteractionType.Shop && TryGetComponent(out ExpeditionShop3D shop))
            {
                return shop.TryOpen(player);
            }
            if (interactionType == InteractionType.AbilityReward)
            {
                return TryGetComponent(out PermanentAbilityReward3D reward) && reward.TryClaim(player);
            }
            if (interactionType == InteractionType.Switch && TryGetComponent(out Lever3D lever))
            {
                // レバーの通知は引いた主体によらず onPulled にまとめる。
                return lever.TryPull(player, requireOperationPoint: false);
            }
            if (interactionType == InteractionType.SavePoint && TryGetComponent(out ExpeditionFastTravelPoint3D point)
                && !TryGetComponent(out ExpeditionSavePoint3D _))
            {
                return point.TryOpen(player);
            }
            if (_pickup != null)
            {
                bool progressed = _pickup.TryCollect(out bool depleted, out bool capacityBlocked, out bool alreadyOwned);
                if (capacityBlocked) { player.ReportInventoryPickupFull(); }
                else if (alreadyOwned) { player.ReportInventoryPickupAlreadyOwned(); }
                if (!progressed || !depleted) { return progressed; }
            }
            CharacterActor3D previous = InteractingPlayer;
            InteractingPlayer = player;
            try { onInteracted.Invoke(); }
            finally { InteractingPlayer = previous; }
            return true;
        }
    }
}
