using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    internal static class ExpeditionPointerInput
    {
        internal static bool BlocksGameplayClick(Vector2 bottomLeftScreenPosition, VisualElement control)
        {
            if (control?.panel == null || !control.enabledInHierarchy) { return false; }
            var position = new Vector2(bottomLeftScreenPosition.x, Screen.height - bottomLeftScreenPosition.y);
            IPanel panel = control.panel;
            VisualElement picked = panel.Pick(RuntimePanelUtils.ScreenToPanel(panel, position));
            return picked == control || (picked != null && control.Contains(picked));
        }
    }
}
