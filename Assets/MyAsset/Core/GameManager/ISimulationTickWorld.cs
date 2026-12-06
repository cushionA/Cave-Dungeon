namespace Game.Core
{
    /// <summary>入力と物理の受渡しを含む固定tickの各段階。</summary>
    public interface ISimulationTickWorld
    {
        void CaptureSimulationActors();
        void CaptureSimulationPhysics();
        // 行動段の終了時点で物理のTransformが同期済みなら真を返す。
        bool AdvanceSimulationActions(float deltaTime, float currentTime);
        void AdvanceSimulationProjectiles(float deltaTime, bool transformsCurrent);
        void CompleteSimulationTick(float deltaTime);
    }
}
