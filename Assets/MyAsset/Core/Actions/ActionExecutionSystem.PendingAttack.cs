using System.Collections.Generic;

namespace Game.Core
{
    public sealed partial class ActionExecutionSystem
    {
        /// <summary>攻撃・詠唱の実行中と次の更新を待つ予約中（自動派生を含む）を同じ個体で判定する。</summary>
        public bool HasPendingAttack(ActorRef owner)
        {
            if (!owner.IsValid) { return false; }
            if (_activeByOwner.TryGetValue(owner.Hash, out List<Instance> active))
            {
                foreach (Instance state in active)
                {
                    if (state.execution.ownerRef == owner && IsAttack(state.execution.definition)) { return true; }
                }
            }
            foreach (QueuedRequest queued in _requests)
            {
                if (Matches(queued.request)) { return true; }
            }
            for (int i = _tickRequestIndex; i < _tickRequests.Count; i++)
            {
                if (Matches(_tickRequests[i].request)) { return true; }
            }
            return false;

            bool Matches(in ActionRequest request) => request.ownerRef == owner
                && _definitions.TryGetValue(request.definitionId, out ActionDefinitionSnapshot definition)
                && IsAttack(definition);

            static bool IsAttack(ActionDefinitionSnapshot definition) => !definition.motionOnly
                && (definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0;
        }
    }
}
