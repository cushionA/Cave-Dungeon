using System;

namespace Game.Core
{
    /// <summary>固定更新で登録と空間情報を採取してから共有シミュレーションを進める。</summary>
    public sealed class SimulationTickRunner
    {
        private bool _running;
        public long TickId { get; private set; }
        public float? CurrentTime { get; private set; }

        public void Run(ISimulationTickWorld world, float deltaTime, float currentTime)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            if (deltaTime < 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime)
                || float.IsNaN(currentTime) || float.IsInfinity(currentTime))
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "Simulation time must be finite and deltaTime nonnegative.");
            }
            if (_running) { throw new InvalidOperationException("A simulation tick cannot run recursively."); }
            _running = true;
            CurrentTime = currentTime;
            try
            {
                world.CaptureSimulationActors();
                world.CaptureSimulationPhysics();
                bool transformsCurrent = world.AdvanceSimulationActions(deltaTime, currentTime);
                world.AdvanceSimulationProjectiles(deltaTime, transformsCurrent);
                world.CompleteSimulationTick(deltaTime);
                TickId++;
            }
            finally
            {
                CurrentTime = null;
                _running = false;
            }
        }
    }
}
