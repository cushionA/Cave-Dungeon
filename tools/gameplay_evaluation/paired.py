"""同じ敵・地形・方策で一つの独立な seed に対して一組の二値結果を比較する。"""
from math import comb

from .reach import number


def compare(rows, baseline, candidate, *, intervals=False):
    if baseline == candidate:
        raise ValueError("異なる案を指定してください")
    index, cells = {}, set()
    for row in rows:
        fields = ("scenario", "enemy", "terrain", "ability", "policy", "split")
        cell = tuple(row[k] for k in fields)
        if not all(isinstance(v, str) and v.strip() for v in cell) or row["split"] not in ("search", "holdout"):
            raise ValueError("シナリオ、敵、地形、能力、戦法、分割を指定してください")
        cells.add(cell)
        seed, variant = row["seed"], row["variant"]
        if type(seed) is not int or variant not in (baseline, candidate):
            raise ValueError("seed か比較案が不正です")
        if (seed, variant) in index:
            raise ValueError(f"同じ seed と案の重複です {seed} {variant}")
        result = row["success"]
        if type(result) is not bool and not (result is None and row.get("missingReason")):
            raise ValueError("success は真偽値、欠測は null と missingReason で記録します")
        index[seed, variant] = result
    if len(cells) != 1:
        raise ValueError("同じ条件だけを比較してください。探索と独立検証、能力と戦法は別集計です")
    missing, differences = [], []
    for seed in sorted({s for s, _ in index}):
        a, b = index.get((seed, baseline)), index.get((seed, candidate))
        if a is None or b is None:
            missing.append(seed)
        else:
            differences.append((a, b))
    n = len(differences)
    if not n:
        raise ValueError("有効な組がありません")
    gains, losses = (differences.count(t) for t in [(False, True), (True, False)])
    d = gains + losses
    if d < 1000:
        p = min(1., 2 * sum(comb(d, k) for k in range(min(gains, losses) + 1)) / 2 ** d)
    else:
        from scipy.stats import binomtest
        p = float(binomtest(gains, d, .5).pvalue)
    result = dict(condition=dict(zip(fields, cells.pop())), baseline=baseline, candidate=candidate,
                  pairs=n, unpaired=len(missing), excludedSeeds=missing, gains=gains, losses=losses,
                  baselineRate=sum(a for a, _ in differences) / n,
                  candidateRate=sum(b for _, b in differences) / n,
                  difference=(gains - losses) / n, pExact=p)
    if intervals:
        from statsmodels.stats.proportion import proportion_confint
        from statsmodels.stats.contingency_tables import mcnemar
        # 増・減それぞれの二項区間を同時被覆させて差の保守的な区間を得る。
        gl, gu = proportion_confint(gains, n, alpha=.025, method="beta")
        ll, lu = proportion_confint(losses, n, alpha=.025, method="beta")
        result["difference95Bonferroni"] = [float(gl - lu), float(gu - ll)]
        table = [[differences.count((False, False)), gains], [losses, differences.count((True, True))]]
        if abs(mcnemar(table, exact=True).pvalue - p) > 1e-9:
            raise ValueError("McNemar 検定の照合に失敗しました")
    return result


def budget(gain, loss, target=.8, alpha=.05, limit=20000):
    """改善と悪化の仮定から両側正確検定の検出力を計算。上限まで段階的に予算を増やす。"""
    from scipy.stats import binom
    import numpy as np
    discordance = number(gain) + number(loss)
    if not (min(gain, loss) >= 0 and 0 < discordance <= 1 and gain != loss
            and 0 < number(alpha) < number(target) < 1):
        raise ValueError("改善・悪化の確率、目標検出力、有意水準を確認してください")
    # 不一致数 D で条件付ける。D が少ないと、全件片側でも有意にならない。
    d = np.arange(limit + 1)
    lower = binom.ppf(alpha / 2, d, .5)
    lower -= (binom.cdf(lower, d, .5) > alpha / 2)
    prob = gain / discordance
    reject = binom.cdf(lower, d, prob) + binom.sf(d - lower - 1, d, prob)

    def power(n):
        return float(np.sum(binom.pmf(d[:n + 1], n, discordance) * reject[:n + 1]))

    n = 20
    while n < limit and power(n) < target:
        n = min(limit, int(n * 1.10) + 1)
    achieved = power(n)
    return dict(source="hypothesis", gain=gain, loss=loss, alpha=alpha, target=target,
                adequatePairs=n if achieved >= target else None, checkedPairs=n, power=achieved)
