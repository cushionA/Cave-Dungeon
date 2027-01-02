"""戦闘の操作性評価。マスタの参照解決、計画境界、欠測、対応付けを壊さない。"""
import action_feel
import copy
import json
import tempfile
import unittest
from pathlib import Path

from gameplay_evaluation import reach, paired, players, frames, spacing


class ReachTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.attack = reach.profile("PLACEHOLDER_ExpeditionSwordLight1")

    def test_authored_frames_and_standing_reach(self):
        a = self.attack
        self.assertAlmostEqual(2, a["front"])
        self.assertAlmostEqual(1, a["step"])
        self.assertIsNone(a["cancelAt"])
        self.assertAlmostEqual(.12, a["dodgeBuffer"])
        self.assertEqual([8, 9, 10], a["boundaryTicks"]["dodgeBufferStart"])
        self.assertEqual([4, 5, 6], a["boundaryTicks"]["activeStart"])
        self.assertEqual([29, 30, 31], a["boundaryTicks"]["comboExpiry"])
        self.assertNotEqual(a["attackGuid"], a["motionGuid"])

    def test_plan_crosses_two_axes_and_keeps_external_controls(self):
        plan = reach.plan(self.attack, [-.4, 0], [.75, 1])
        cases = plan["trials"]
        self.assertEqual(len(cases), len({c["id"] for c in cases}))
        self.assertEqual(4, len({(c["reachDelta"], c["stepScale"]) for c in cases}))
        self.assertTrue(any(c["wall"] for c in cases))
        self.assertTrue(any(c["angle"] < 0 for c in cases))
        self.assertTrue(any(c["height"] > 0 for c in cases))
        with self.assertRaises(ValueError):
            reach.plan(self.attack, [-2, 0], [1])

    def test_pose_diff_aligns_ticks_and_rejects_mismatched_trials(self):
        plan = reach.plan(self.attack, [0], [1])
        plan.pop("planId")
        plan["trials"] = [next(c for c in plan["trials"] if c["visual"])]
        plan["planId"] = reach.identity(plan)
        trial = plan["trials"][0]
        sample = dict(tick=1, phase="Active", gap=.12, forwardEdge=2, tip=dict(x=1, y=1, z=2))
        row = dict(id=trial["id"], planId=plan["planId"], attackGuid=plan["attackGuid"], fixedDeltaTime=.02,
                   activeTick=1, recoveryTick=2, endTick=3, advance=1., contactTick=1, contactAdvance=.8, damage=18,
                   blade=[sample], targetRadius=.3, targetHeight=1.6, unity="fixture", front=2., visualRevision="A")
        with tempfile.TemporaryDirectory() as d:
            a, b = Path(d) / "a", Path(d) / "b"
            for directory in (a, b):
                directory.mkdir()
                (directory / "plan.json").write_text(json.dumps(plan))
                (directory / "observations.jsonl").write_text(json.dumps(row))
            self.assertEqual([], reach.pose_diff(a, b)["changes"])
            row.update(visualRevision="B", blade=[dict(sample, tip=dict(x=1, y=1, z=2.25))])
            (b / "observations.jsonl").write_text(json.dumps(row))
            result = reach.pose_diff(a, b)
            self.assertEqual(["A", "B"], result["visualRevisions"])
            self.assertEqual(.25, result["changes"][0]["maxTipShift"])
            self.assertEqual(1, result["changes"][0]["tick"])
            for invalid in (dict(unity="other"), dict(blade=[]), dict(visualRevision=""),
                            dict(blade=[dict(sample, tip=dict(x=1, y=1, z=float("nan")))])):
                (b / "observations.jsonl").write_text(json.dumps(dict(row, **invalid)))
                with self.assertRaises(ValueError):
                    reach.pose_diff(a, b)

    def test_probe_requires_two_fresh_hits_and_both_guard_contacts(self):
        with tempfile.TemporaryDirectory() as d:
            directory = Path(d)
            with self.assertRaises(ValueError):
                action_feel.probe_report(directory, "all")
            for name in ("static", "approach"):
                for index in range(2):
                    row = dict(scenario=name, dropped=0, rows=[dict(kind="Input", request=1),
                               dict(kind="Started", request=1), dict(kind="Marker", reason="detonated")])
                    (directory / f"{name}-{index}.json").write_text(json.dumps(row))
            self.assertEqual(2, len(action_feel.probe_report(directory, "static")["traces"]))
            with self.assertRaises(ValueError):
                action_feel.probe_report(directory, "all")
            for index in range(2):
                (directory / f"guard-{index}.json").write_text(json.dumps(
                    dict(scenario="guard", guard="Guarded", cost=3.6, projectile=bool(index))))
            self.assertEqual(6, len(action_feel.probe_report(directory, "all")["traces"]))
            (directory / "guard-1.json").write_text('{"scenario":"guard","guard":"None"}')
            with self.assertRaises(ValueError):
                action_feel.probe_report(directory, "all")

    def test_multiple_boundaries_and_no_fabricated_limit(self):
        self.assertEqual([(1, 2), (2, 3), (3, 5)],
                         reach.brackets([(2, True), (1, False), (5, True), (3, False)]))
        self.assertEqual([], reach.brackets([(1, True), (2, True)]))

    def test_invalid_or_stale_runs_fail_closed(self):
        plan = reach.plan(self.attack, [0], [1])
        with tempfile.TemporaryDirectory() as d:
            directory = Path(d)
            (directory / "plan.json").write_text(json.dumps(plan))
            for lines in ([], [{"id": "unknown"}], [{"id": plan["trials"][0]["id"], "planId": "other"}]):
                (directory / "observations.jsonl").write_text("\n".join(map(json.dumps, lines)))
                with self.assertRaises(ValueError):
                    reach.read_run(directory)

    def test_aim_plan_reuses_each_error_and_separates_seeds(self):
        plan = reach.plan(self.attack, [-.5, 0], [.75, 1])
        measured = spacing.plan(plan, [2.5, 3], [42, 4], "human")
        self.assertEqual(32, len(measured["trials"]))
        self.assertEqual(measured, spacing.plan(plan, [2.5, 3], [42, 4], "human"))
        for seed in range(42, 46):
            errors = {(round(x["distance"] - x["aim"], 4), x["angle"]) for x in measured["trials"]
                      if x["seed"] == seed}
            self.assertEqual(1, len(errors))
        with self.assertRaises(ValueError):
            spacing.plan(plan, [2.5, 2.5], [42, 4], "human")

    def test_common_measurements_do_not_turn_aims_into_reach_limits(self):
        base = reach.plan(self.attack, [-.5, 0], [1])
        plan = spacing.plan(base, [2.5, 3], [42, 3], "human")
        with tempfile.TemporaryDirectory() as d:
            directory = Path(d)
            (directory / "plan.json").write_text(json.dumps(plan))
            observations = []
            for trial in plan["trials"]:
                hit = trial["aim"] == 2.5 or trial["reachDelta"] == 0
                observations.append(dict(id=trial["id"], planId=plan["planId"], attackGuid=plan["attackGuid"],
                                         fixedDeltaTime=.02, activeTick=6, recoveryTick=16, endTick=23, advance=1.,
                                         damage=18 if hit else 0, contactTick=6 if hit else -1, contactAdvance=1.,
                                         blade=[], targetRadius=.3, targetHeight=1.6, unity="fixture",
                                         front=2 + trial["reachDelta"]))
            path = directory / "observations.jsonl"
            path.write_text("\n".join(map(json.dumps, observations)))
            result = spacing.compare(directory)
            self.assertEqual([0, 3], [r["losses"] for r in result["comparisons"]])
            self.assertNotIn("variants", reach.report(directory))
            with self.assertRaises(ValueError):
                reach.refine(directory)
            for invalid in (dict(contactTick=5), dict(targetRadius=.6), dict(fixedDeltaTime=.01),
                            dict(front=2.8), dict(endTick=-1), dict(damage=-1)):
                broken = [dict(observations[0], **invalid)] + observations[1:]
                path.write_text("\n".join(map(json.dumps, broken)))
                with self.assertRaises(ValueError):
                    reach.read_run(directory)


class ComparisonTests(unittest.TestCase):
    def test_early_and_late_boundaries(self):
        self.assertEqual([280, 470], frames.dodge_window(400, 120, 550, 80, 200))
        self.assertIsNone(frames.dodge_window(500, 120, 550, 80, 200))
        self.assertEqual([402, 470], frames.dodge_window(400, 120, 550, 80, 69))

    def test_pairs_are_matched_and_missing_never_becomes_failure(self):
        def row(seed, variant, hit):
            return dict(variant=variant, seed=seed, success=hit, enemy="guard", terrain="flat",
                        scenario="approach", ability="precise", policy="attack", split="holdout")
        data = [row(i, a, b) for i in range(6) for a, b in [("a", False), ("b", True)]]
        data += [row(10, "a", True), row(12, "b", False)]
        result = paired.compare(data, "a", "b")
        self.assertEqual((6, 6, 0, 2), tuple(result[k] for k in ("pairs", "gains", "losses", "unpaired")))
        self.assertAlmostEqual(.03125, result["pExact"])
        self.assertEqual(1, result["difference"])
        for extra in (data[0], dict(data[0], seed=33, success="false"), dict(data[0], policy="spam")):
            with self.assertRaises(ValueError):
                paired.compare(data + [extra], "a", "b")

    def test_visible_only_for_human_model_and_stable_seed(self):
        event = dict(timeMs=300, visible=True, distance=2, angle=10, cue="swing")
        a = players.replay([event], "human", "attack", seed=9)
        b = players.replay([dict(event, hiddenHitMs=14)], "human", "attack", seed=9)
        self.assertEqual(a, b)
        self.assertFalse(players.replay([dict(event, visible=False)], "precise", "attack", seed=1))
        self.assertNotEqual(players.replay([event], "precise", "attack", seed=9),
                            players.replay([event], "precise", "guard", seed=9))

    def test_calibration_rejects_simulated_data(self):
        with self.assertRaises(ValueError):
            players.calibrate([dict(series="scripted", delayMs=100)])

    def test_expired_invulnerability(self):
        self.assertIsNone(frames.dodge_window(400, 120, 550, 80, 0))
        self.assertEqual([470, 470], frames.dodge_window(400, 120, 550, 80, 1))

    def test_trace_detects_injected_shift_dropped_input_and_lost_contact(self):
        rows = [dict(tick=0, kind="Input", reason="Attack", request=1, realtime=1),
                dict(tick=1, kind="Started", phase="Anticipation", request=1, realtime=1.02),
                dict(tick=6, kind="PhaseChanged", phase="Active", request=1, realtime=1.12),
                dict(tick=6, kind="Damage", target=55, targetGeneration=1, hpLost=18, request=1, realtime=1.12)]
        data = dict(rows=rows, dropped=0, session="a", series="scripted", scenario="test", fixedDeltaTime=.02)
        observed = frames.timeline(data)
        self.assertTrue(observed["complete"])
        self.assertEqual(120, observed["requests"][0]["firstMs"]["HpLost"])
        replay = dict(data, session="b", rows=[dict(row, request=44, tick=row["tick"] + 10) for row in rows])
        self.assertTrue(frames.first_divergence(data, replay)["matches"])
        for index in (0, 2, 3):
            altered = copy.deepcopy(replay)
            if index == 2:
                altered["rows"][index]["tick"] += 1
            else:
                del altered["rows"][index]
            self.assertEqual(index, frames.first_divergence(data, altered)["eventIndex"])
        partial = dict(data, dropped=1)
        with self.assertRaises(ValueError):
            frames.first_divergence(partial, replay)
        self.assertIsNone(frames.timeline(partial)["summary"]["contact"])

    def test_calibration_preserves_correlations_and_requires_fresh_sessions(self):
        human = dict(series="human", participant="p", device="pad", session="A", split="calibration",
                     missed=False, delayMs=170, distanceError=.3, angleError=-4,
                     holdMs=85, intervalMs=200, reacquireMs=80)
        model = players.calibrate([human])
        cue = dict(timeMs=100, session="B", visible=True, distance=2.3, angle=5, cue="swing", switched=True)
        command, = players.replay([cue, dict(cue, timeMs=110)], "calibrated", "attack", seed=3, model=model)
        self.assertEqual((350, 435, "approach", 1.), tuple(command[k] for k in
                         ("pressMs", "releaseMs", "action", "aimDegrees")))
        for session in ("A", None):
            with self.assertRaises(ValueError):
                players.replay([dict(cue, session=session)], "calibrated", "attack", seed=3, model=model)
        with self.assertRaises(ValueError):
            players.calibrate([human, dict(human, device="keyboard")])

    def test_optional_stats_cross_check(self):
        try:
            import scipy
            import statsmodels
        except ImportError:
            self.skipTest("追加の統計ライブラリがない環境")
        rows = [dict(scenario="reach", enemy="dummy", terrain="flat", ability="precise", policy="attack",
                     split="holdout", seed=i, variant=v, success=i < n)
                for i in range(20) for v, n in [("a", 7), ("b", 13)]]
        result = paired.compare(rows, "a", "b", intervals=True)
        low, high = result["difference95Bonferroni"]
        self.assertLess(low, .3)
        self.assertGreater(high, .3)
        self.assertAlmostEqual(.03125, result["pExact"])
        # D = 20、片側に必ず偏るとき、両側で棄却できる。
        self.assertEqual(1, paired.budget(1., 0., limit=20)["power"])
