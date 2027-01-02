"""間合い、被弾と継戦の指標を混ぜず、同じ開始条件で比較する。"""
import copy
import json
import tempfile
import unittest
from pathlib import Path

from gameplay_evaluation import role_report, roles


class RoleTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.config = json.loads(roles.DEFAULT.read_text(encoding="utf-8"))

    def test_angle_probe_keeps_both_sides_separate_from_favored_band(self):
        cfg = dict(self.config, angleProbe={"distance": 2, "angles": [-30, 0, 30]})
        p = roles.plan(cfg, 1, 2, "human", True)
        rows = [t for t in p["trials"] if t["zone"] == "angle" and t["seed"] == 1]
        self.assertEqual(3 * len(cfg["profiles"]), len(rows))
        self.assertEqual(1, len({r["distance"] for r in rows}))
        self.assertEqual(1, len({round(r["angle"] - r["aimAngle"], 4) for r in rows}))
        for bad in ([], [30, 30], [181], [True]):
            with self.assertRaises(ValueError):
                roles.plan(dict(cfg, angleProbe={"distance": 2, "angles": bad}), 0, 1, "precise", True)

    def test_no_compensating_step_and_skill_only_evasion(self):
        p = roles.plan(self.config, 101, 2, "human", False)
        data = {profile["id"]: profile for profile in p["profiles"]}
        self.assertEqual({"knight", "sister"}, {a["actor"] for a in data.values()})
        self.assertEqual({1, 2, 3}, {a["shape"] for a in data.values()})
        self.assertEqual(0, data["dagger"]["step"])
        self.assertEqual(0, data["fist"]["step"])
        self.assertGreater(data["dagger"]["evadeSeconds"], 0)
        self.assertEqual(0, data["fist"]["evadeSeconds"])
        self.assertEqual(0, data["sword"]["evadeSeconds"])
        self.assertNotEqual(data["sword"]["band"], data["dagger"]["band"])
        self.assertTrue(all(t["planned"] >= 0 for t in p["trials"]))

    def test_shared_error_same_in_all_policies_and_profiles(self):
        p = roles.plan(self.config, 900, 2, "human", True)
        self.assertEqual("holdout", p["split"])
        common = [t for t in p["trials"] if t["zone"] == "common" and t["aim"] == 5]
        for seed in (900, 901):
            group = [t for t in common if t["seed"] == seed]
            self.assertEqual(3 * len(p["profiles"]), len(group))
            self.assertEqual(1, len({(t["distance"], t["angle"]) for t in group}))
            self.assertEqual({"stand", "approach", "turn"}, {t["policy"] for t in group})
        self.assertEqual(len(p["trials"]), len({t["id"] for t in p["trials"]}))

    def test_invalid_bands_duplicates_and_zero_sample_rejected(self):
        with self.assertRaises(ValueError):
            roles.plan(self.config, 0, 0, "precise", False)
        for invalid in ({"band": [2, 1]}, {"outside": 1}, {"actor": "npc"}, {"hitMin": -1}):
            cfg = copy.deepcopy(self.config)
            cfg["profiles"][0].update(invalid)
            with self.assertRaises(ValueError):
                roles.plan(cfg, 0, 1, "precise", False)
        cfg = copy.deepcopy(self.config)
        cfg["profiles"].append(cfg["profiles"][0])
        with self.assertRaises(ValueError):
            roles.plan(cfg, 0, 1, "precise", False)

    def test_observed_damage_and_exposure_are_separate(self):
        row = dict(ticks=160, firstHit=20, hits=1, damage=16, taken=0, incoming=0, attacks=2, opportunities=2,
                   stamina=8, mana=0, kind="exchange", approaches=25, advance=2, requested=1, distance=1,
                   rejected=0, threats=2)
        miss = dict(row, damage=0, firstHit=-1, hits=0, taken=8, incoming=1, requested=.58, distance=.75)
        totals = roles._summary([row, miss], .02)
        self.assertEqual((.5, .5, 2.5, 1, None, .5, 1), tuple(totals[k] for k in
                          ("hitRate", "damagedRate", "dps", "damagePerStamina", "damagePerMana",
                           "approachSeconds", "limited")))

    def test_requires_counterfactual_hit_and_actual_invincibility(self):
        rows = []
        for i in range(5):
            rows.append(dict(seed=i, policy="wait", incoming=int(i != 1)))
            rows.append(dict(seed=i, policy="timed", incoming=int(i == 4), firstThreat=-1 if i == 2 else 42,
                             invulnerable=i != 3, returnedHit=True, damage=1))
        result = roles._counter(rows)["timed"]
        self.assertEqual((4, 1, 1, 1), tuple(result[k] for k in ("n", "excluded", "evaded", "countered")))

    def test_no_global_winner_when_close_range_power_has_a_price(self):
        def item(aim, dps, costs):
            return dict(aim=aim, dps=dps, policy="stand", taken=0, mana=0, stamina=costs)
        fist = dict(id="fist", common=[item(1, 40, 5), item(3, 0, 5)])
        sword = dict(id="sword", common=[item(1, 20, 5), item(3, 20, 5)])
        m, = roles._matchups([fist, sword])
        self.assertIsNone(m["dominatesAll"])
        self.assertEqual(["fist", "sword"], [r["dominates"] for r in m["cells"]])
        fist["common"][0]["stamina"] = 10
        self.assertIsNone(roles._matchups([fist, sword])[0]["cells"][0]["dominates"])

    def test_replayed_plan_rejects_missing_mixed_and_corrupt_observations(self):
        cfg = dict(self.config, profiles=self.config["profiles"][:1],
                   angleProbe={"distance": 2, "angles": [-30, 0, 30]})
        p = roles.plan(cfg, 5, 1, "precise", False)
        fixture = dict(planId=p["planId"], actor="knight", guid=p["profiles"][0]["guid"], fixedDeltaTime=.02,
                       unity="fixture", attacks=1, opportunities=1, threats=0, hits=1, damage=8, taken=0,
                       incoming=0, approaches=0, rejected=0, elapsed=20, stamina=5, mana=0, advance=0,
                       firstHit=6, firstTick=0, firstThreat=-1, returnedHit=False, invulnerable=False)
        records = [dict(fixture, id=t["id"], startDistance=t["distance"]) for t in p["trials"]]
        with tempfile.TemporaryDirectory() as temp:
            folder = Path(temp)
            (folder / "plan.json").write_text(json.dumps(p))
            raw = folder / "observations.jsonl"

            def save(rows):
                raw.write_text("\n".join(map(json.dumps, rows)), encoding="utf-8")
            save(records)
            report = roles.report(folder)
            profile, = report["profiles"]
            self.assertTrue(profile["outsideOverTarget"])
            self.assertEqual([], profile["bandBelowTarget"])
            markdown = role_report.markdown(report)
            self.assertIn("届きすぎ", markdown)
            self.assertIn(profile["intent"], markdown)
            self.assertIn("直前の無敵回避", markdown)
            self.assertIn("連打の被弾", markdown)
            self.assertIn("左右の角度", markdown)
            self.assertEqual([-30, 0, 30], [x["angle"] for x in profile["angleProbe"]])
            for changed in (records[:-1], records + records[:1]):
                save(changed)
                with self.assertRaises(ValueError):
                    roles.report(folder)
            for change in (dict(actor="sister"), dict(planId="other"), dict(firstHit=20),
                           dict(damage=-1), dict(startDistance=5), dict(hits=0), dict(attacks=0),
                           dict(invulnerable="false"), dict(guid="incorrect"), dict(firstThreat=-2),
                           dict(policy="other")):
                save([dict(records[0], **change)] + records[1:])
                with self.assertRaises(ValueError):
                    roles.report(folder)

    def test_scheduled_evasion_keeps_the_same_timing_error_for_all_moves(self):
        p = roles.plan(self.config, 4, 3, "novice", False)
        timing = [(r["seed"], r["planned"]) for r in p["trials"] if r["policy"] == "timed"]
        self.assertEqual(3, len(set(timing)))
        self.assertGreater(len({tick for seed, tick in timing}), 1)
        self.assertTrue(all(r["distance"] >= .75 for r in p["trials"]))
        self.assertTrue(any(r["requested"] < .75 for r in p["trials"]))

    def test_counter_and_mashing_face_one_attack_for_the_same_duration(self):
        cfg = dict(self.config, threatSuperArmor=True)
        p = roles.plan(cfg, 8, 1, "precise", False)
        self.assertTrue(p["enemy"]["superArmor"])
        trials = {t["policy"]: t for t in p["trials"] if t["profile"] == "dagger" and t["kind"] == "counter"}
        self.assertEqual(0, trials["rush"]["planned"])
        self.assertGreater(trials["rush"]["threatEvery"], trials["rush"]["ticks"])
        for k in ("ticks", "angle", "distance", "threatEvery"):
            self.assertEqual(trials["rush"][k], trials["timed"][k])
        rows = [dict(r, incoming=int(r["policy"] == "wait"), firstThreat=-1, invulnerable=False,
                     returnedHit=False, damage=5) for r in trials.values()]
        rush = roles._counter(rows)["rush"]
        self.assertEqual((1, 0), (rush["cleanHits"], rush["evaded"]))
        with self.assertRaises(ValueError):
            roles.plan(dict(cfg, threatSuperArmor="false"), 8, 1, "precise", False)
