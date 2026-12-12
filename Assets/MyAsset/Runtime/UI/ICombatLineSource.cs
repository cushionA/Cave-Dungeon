namespace Game.Runtime
{
    /// <summary>
    /// 台詞の文章を、会話と同じデータベース（Dialogue System）から引く。
    /// 実装は Dialogue System を参照できる側（Assets/Integration）が登録する。
    /// </summary>
    public interface ICombatLineSource
    {
        bool TryResolve(string conversation, int entryId, out string speaker, out string text);
    }
}
