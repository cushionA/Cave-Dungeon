# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 既存の判断経路

[game-ai](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/game-ai/SKILL.md#L43-L44) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 1. **Read the project first.** Engine, existing AI code, navigation (navmesh, `AStarGrid2D`,
>    a tile grid), and how enemies find the player today. Extend what exists.

## 選択した行動の時系列

[ai-behavior-trees-utility-ai](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/ai-behavior-trees-utility-ai/SKILL.md#L46-L48) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 7. **Prove it with a headless tick test** (below): script the Blackboard, tick N times and
>    assert the status sequence and reset counts. Then draw the running leaf and per-action
>    scores on screen while tuning.

## 中断後に何を保持するか

[ai-behavior-trees-utility-ai](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/ai-behavior-trees-utility-ai/SKILL.md#L52-L55) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> Every node returns `Success`, `Failure` or `Running`. Parents reset a child as soon as it returns
> a terminal status and when they abandon it while `Running`; the tree resets a terminal root.
> `Reset()` must be idempotent and must clear only execution-local state (timers, reservations),
> never persistent state such as a cooldown deadline.
