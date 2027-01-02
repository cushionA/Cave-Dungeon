# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 必要経験値を所要時間から試算

[rpg](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/genres/rpg/SKILL.md#L37-L39) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> 3. **Derive the XP table** from those minutes: `xp_to_next(L) = expected_xp_per_minute(L) *
>    minutes_for_level(L)`, where XP per minute comes from the enemies and quests at that
>    level. A bare formula such as `100 * L^2` is a fine first fill, but tune against minutes.

## プレイ方針を変えて比較

[sim-economy](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/sim-economy.md#L47-L49) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Model the economy before tuning by feel.** A simulator loads the game's real rule files (for example in a Node
>   `vm` sandbox) and plays whole days with weak, average and good bots: reaction delay, input noise, aim time, hit
>   chance and a sensible greedy shop order.

## 数値の根拠

[sim-economy](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/sim-economy.md#L54-L55) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Comment where every measured number came from** ("a served customer is replaced about 8.5 s after the sale,
>   measured in game").

## 装備の購入時期と通貨の使い道

[build-choice-checks](https://github.com/abagames/agentic-gamedev-skills/blob/2c1ea34e58470b7da72bf515230f54b9b9824958/.agents/skills/evaluating-gameplay-balance/references/build-choice-checks.md#L7-L13) ・ [LICENSE](../../stress-testing-game-concepts/LICENSE)

> | Check | Evidence | Finding |
> |---|---|---|
> | Does any stackable effect run away? | One policy per effect that takes it at every chance, beside the ordinary shopper | Income, reach, or power feeds itself with no bound |
> | Does each effect work for a player who is behind? | Share of time each effect is active, and what it contributes, in losing runs as well as winning ones | It needs a state only leaders reach, so a build relying on it cannot recover |
> | Does the currency keep a use? | Per phase: money held against the next purchase worth making, for a policy or person that declines unwanted offers | Money outgrows its uses; a price rise does nothing to someone who is not buying |
> | Did a committed policy get the build it wanted? | The build each run actually ended with, recorded per run | A run that failed to commit is read as a result for the build it never had |
> | Did a fix spare the other builds? | After changing a shared value, re-measure the target build and the other builds that use it | Weakening one build's lead removes another's only support |
