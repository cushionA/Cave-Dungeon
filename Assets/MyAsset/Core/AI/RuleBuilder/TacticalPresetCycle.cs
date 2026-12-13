namespace Game.Core
{
    /// <summary>保存済みの戦術プリセットを、前後へ順に選ぶ。</summary>
    public static class TacticalPresetCycle
    {
        /// <summary>
        /// 現在の戦術の次（step が正）または前（step が負）のプリセットを選ぶ。末尾の次は先頭に戻る。
        /// 現在の戦術がどのプリセットとも結びつかないときは、次なら先頭、前なら末尾を選ぶ。
        /// プリセットがない、step が 0、または現在の戦術が唯一のプリセットのときは false を返す。
        /// </summary>
        public static bool TryStep(CompanionAIConfig[] presets, string currentConfigId, int step, out CompanionAIConfig selected)
        {
            selected = default;
            if (presets == null || presets.Length == 0 || step == 0) { return false; }
            int current = -1;
            if (!string.IsNullOrEmpty(currentConfigId))
            {
                for (int i = 0; i < presets.Length; i++)
                {
                    if (string.Equals(presets[i].configId, currentConfigId, System.StringComparison.Ordinal))
                    {
                        current = i;
                        break;
                    }
                }
            }

            int index;
            if (current < 0) { index = step > 0 ? 0 : presets.Length - 1; }
            else if (presets.Length == 1) { return false; }
            else { index = (current + (step > 0 ? 1 : -1) + presets.Length) % presets.Length; }
            selected = AIConfigurationCopy.Clone(presets[index]);
            return true;
        }
    }
}
