using UnityEngine;

namespace Game.Core
{
    public static class GroundMovementLogic
    {
        private const float k_SprintSpeedMultiplier = 1.6f;

        /// <summary>実際に移動する1ステップ分だけ消費し、速度に掛ける倍率を返す。</summary>
        public static bool TrySprintStep(ref float currentStamina, float deltaTime, in MoveParams moveParams,
            out float speedMultiplier)
        {
            speedMultiplier = 1f;
            if (!(currentStamina > 0f) || !float.IsFinite(currentStamina) || !(deltaTime > 0f)
                || !float.IsFinite(deltaTime) || !float.IsFinite(moveParams.sprintStaminaPerSecond)
                || !float.IsFinite(moveParams.sprintSpeedMultiplier)) { return false; }
            float costPerSecond = moveParams.sprintStaminaPerSecond > 0f
                ? moveParams.sprintStaminaPerSecond
                : 10f;
            float cost = costPerSecond * deltaTime;
            bool enough = currentStamina >= cost;
            currentStamina = Mathf.Max(0f, currentStamina - cost);
            if (enough)
            {
                speedMultiplier = moveParams.sprintSpeedMultiplier > 0f
                    ? moveParams.sprintSpeedMultiplier : k_SprintSpeedMultiplier;
            }
            return enough;
        }
    }
}
