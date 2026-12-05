using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>遠征の常駐HUDと、初回操作で開く画面のテンプレートを先に取得する。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionDocumentTemplates3D : MonoBehaviour
    {
        internal const string HudAddress = "ui/hud/expedition";
        internal const string CompanionSettingsAddress = "ui/companion/ai-settings";
        internal const string SquadAddress = "ui/squad/expedition";

        [SerializeField] private UIDocument hud;
        [SerializeField] private UIDocument companionSettings;
        [SerializeField] private UIDocument squad;

        private void Start()
        {
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || !streaming.TryGetComponent(out AddressableInitializer owner)) { return; }
            LoadDocumentAsync(owner, hud, HudAddress).Forget();
            LoadDocumentAsync(owner, companionSettings, CompanionSettingsAddress).Forget();
            LoadDocumentAsync(owner, squad, SquadAddress).Forget();
        }

        private async UniTask LoadDocumentAsync(AddressableInitializer owner, UIDocument document, string address)
        {
            if (document == null || document.visualTreeAsset != null) { return; }
            try
            {
                VisualTreeAsset template = await owner.LoadStartupAssetAsync<VisualTreeAsset>(address);
                if (this != null && document != null && owner != null && document.visualTreeAsset == null)
                {
                    document.visualTreeAsset = template;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (this != null) { Debug.LogException(error, this); }
            }
        }
    }
}
