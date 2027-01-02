# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 敵の役割を見分ける手掛かり

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L58-L61) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Each enemy has a distinct job and a tell,** not a reskin with more health: a pack that circles and splits, a
>   caster that keeps distance and shields an ally until the caster is hit, a ceiling clinger that drops, a long narrow
>   lane attacker, a shield bearer that blocks frontal hits until a heavy hit breaks the guard, a grabber that throws
>   the player into the others.

## 集団で補い合う行動

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L66-L67) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Groups have roles:** a lookout that calls others, a leader that buffs, a support that heals or shields. Killing
>   the right one first is a decision.

## ボスの段階を変える理由

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L99-L100) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Two or more phases that change the rules,** not just the speed: a boss that sits and parries, then duels, then
>   turns the lights out so only the player's own light and spells show the room.

## 共有する設定と個体の状態

[unity-scriptableobjects](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/unity/unity-scriptableobjects/SKILL.md#L34-L41) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 3. **Reference, do not copy.** MonoBehaviours hold a `[SerializeField]` reference; every
>    consumer sees the same data.
> 4. **Keep mutable runtime state out of serialized fields** (`[System.NonSerialized]`) and
>    reset it when Play mode starts (pattern 2), because Play-mode edits to an asset persist in
>    the Editor.
> 5. **Make sure builds include the asset.** Only assets referenced from a scene in the build,
>    from another included asset, from a `Resources` folder or from Addressables ship in the
>    player.
