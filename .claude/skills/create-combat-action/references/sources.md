# 採用した観点と出典

以下は固定版から選んだ原文の抜粋。見出しと並びを変更した。実行手順は[本作の制作手順](../SKILL.md)を使い、例示の操作や数値は対象の仕様に照らして判断する。

## 発動前の条件と取消後に残す状態

[mechanic-specification](https://github.com/staskozin/game-design-architect/blob/a1fb6ff1c30d5316e5227dcbf8e81cd64738a924/skills/mechanic-specification/SKILL.md#L14-L14) ・ [LICENSE](../../../refs/external/content-skills/architect/LICENSE)

> 3. Проверь **контракт механики** по [framework.md](https://github.com/staskozin/game-design-architect/blob/a1fb6ff1c30d5316e5227dcbf8e81cd64738a924/references/framework.md): предусловия, входные данные и инициирующие события, результат, инварианты, взаимодействия. Зафиксируй правила переходов, приоритеты и ограничения. Если применимо, определи владение сущностями, сохранение, конкурентные операции, оффлайн/возврат, отмену и восстановление после ошибки. Контракт не требует отдельного раздела в каждом ТЗ.

## 追加入力と移動の役割

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L40-L43) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **A second press does something new:** a summoned object can be pressed again to swap places with it, detonate it
>   or kick it.
> - **Movement pays off:** a dash that leaves something behind, ends in a burst, passes through enemies or sets up the
>   next attack.

## 派生を中断する試験

[action-combat](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/action-combat.md#L126-L127) ・ [LICENSE](../../../refs/external/content-skills/xyloforge/LICENSE)

> - **Cancel paths:** dash, get hit or fall out of every skill mid-cast and check that the skill's cleanup ran (the
>   player visible, movement restored, looping sounds stopped).

## Controller を使う経路の照合

[unity-animation](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/blob/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74/skills/unity/unity-animation/SKILL.md#L131-L133) ・ [LICENSE](../../procedural-gen/LICENSE) ・ [NOTICE](../../procedural-gen/NOTICE)

> - **No Editor needed:** grep the `.controller` for `m_AnimatorParameters` and the state
>   names, and compare them with every string or `StringToHash` argument in the scripts. A typo
>   does nothing at runtime, so this catches the most common bug for free.
