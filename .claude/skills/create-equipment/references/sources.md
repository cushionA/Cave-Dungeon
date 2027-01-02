# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 登録と共有参照

[unity-scriptableobjects](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/unity/unity-scriptableobjects/SKILL.md#L31-L35) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 2. **Create the assets.** Designers use the Assets > Create menu. From code, use an editor
>    script (pattern 3) so Unity writes the `.asset` and its `.meta` with a valid GUID. Do not
>    hand-write a new `.asset` file: the `m_Script` GUID must match the script's `.meta`.
> 3. **Reference, do not copy.** MonoBehaviours hold a `[SerializeField]` reference; every
>    consumer sees the same data.

## 装備解除で元の値に戻るか

[rpg](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/genres/rpg/SKILL.md#L44-L47) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 7. **Check it.** Write a balance script or test that prints one row per level (player HP,
>    damage, hits to kill a same-level enemy, hits to survive, minutes to next level) and fails
>    when a row leaves the targets. Add a test that equips and unequips every item and asserts
>    derived stats return exactly to their old values. Run both and report the table's outliers.

## 組み合わせを選ぶ理由と他の装備への影響

[build-choice-checks](https://github.com/abagames/agentic-gamedev-skills/blob/2c1ea34e58470b7da72bf515230f54b9b9824958/.agents/skills/evaluating-gameplay-balance/references/build-choice-checks.md#L7-L13) ・ [LICENSE](../../stress-testing-game-concepts/LICENSE)

> | Check | Evidence | Finding |
> |---|---|---|
> | Does any stackable effect run away? | One policy per effect that takes it at every chance, beside the ordinary shopper | Income, reach, or power feeds itself with no bound |
> | Does each effect work for a player who is behind? | Share of time each effect is active, and what it contributes, in losing runs as well as winning ones | It needs a state only leaders reach, so a build relying on it cannot recover |
> | Does the currency keep a use? | Per phase: money held against the next purchase worth making, for a policy or person that declines unwanted offers | Money outgrows its uses; a price rise does nothing to someone who is not buying |
> | Did a committed policy get the build it wanted? | The build each run actually ended with, recorded per run | A run that failed to commit is read as a result for the build it never had |
> | Did a fix spare the other builds? | After changing a shared value, re-measure the target build and the other builds that use it | Weakening one build's lead removes another's only support |
