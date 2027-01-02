# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 演出の発火元

[game-feel](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/game-feel/SKILL.md#L29-L32) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 1. **Find the event.** Try the interaction with effects off. Does the input register
>    on time? Can the player tell whether it worked? Hook a real state change such as `hit`,
>    `landed` or `picked_up`. If the mechanic emits none, add a signal or C# event first
>    instead of polling. If prediction or rollback replays it, suppress duplicate cues.

## 武器の軌跡と発生位置

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L12-L13) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Trails and sparks come from the weapon or hand,** taken from the art (detected blade points, a muzzle point), never
>   floating beside the sprite.

## 画面外の危険と予告の統一

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L26-L27) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Tells for things off screen or in the dark:** eyes in the dark, dust at the edge, a sound from the side.
> - **One telegraph module** used by every enemy in every area, so the language never drifts.

## 同条件での見え方と処理時間

[game-visuals](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/disciplines/game-visuals/SKILL.md#L57-L60) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> Compare the same route with and without the change. Keep camera, exposure, time of day
> and seed comparable. Inspect a still, slow pan and busy moment at play size. Try another
> angle and the least capable available target. Check frame time, visual clarity and any
> new errors.
