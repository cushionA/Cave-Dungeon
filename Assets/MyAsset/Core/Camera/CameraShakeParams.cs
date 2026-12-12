namespace Game.Core
{
    /// <summary>
    /// カメラシェイク要求のペイロード。<see cref="GameEvents.OnCameraShakeRequested"/> が運ぶ。
    /// </summary>
    public readonly struct CameraShakeParams
    {
        /// <summary>要求するシェイク演出のプリセット名。</summary>
        public readonly string PresetName;

        public CameraShakeParams(string presetName)
        {
            PresetName = presetName;
        }
    }
}
