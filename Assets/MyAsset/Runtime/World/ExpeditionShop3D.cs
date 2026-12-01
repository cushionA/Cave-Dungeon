using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class ExpeditionShop3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionShopCatalog3D catalog;
        [SerializeField] private ExpeditionShopPanel3D panel;

        private NpcInteraction3D _interaction;

        private void Awake() => _interaction = GetComponent<NpcInteraction3D>();

        internal bool TryOpen(CharacterActor3D player)
            => panel != null && IsAvailableTo(player, catalog) && panel.TryOpen(this, catalog, player);

        internal bool IsAvailableTo(CharacterActor3D player, ExpeditionShopCatalog3D expectedCatalog)
            => isActiveAndEnabled && catalog != null && catalog == expectedCatalog && catalog.Count > 0
                && _interaction != null && _interaction.InteractionType == InteractionType.Shop
                && _interaction.TryGetDistanceSquared(player, out _);
    }
}
