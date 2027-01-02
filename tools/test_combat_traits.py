"""マスタにある性質と測定しなければ分からない項目を混同しない。"""
import unittest

from gameplay_evaluation import traits


class TraitTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = traits.report()
        cls.attacks = {t["id"]: t for t in cls.data["attacks"]}
        cls.characters = {t["id"]: t for t in cls.data["characters"]}
        cls.gear = {t["id"]: t for t in cls.data["equipment"]}

    def test_dagger_uses_current_ai_range_without_legacy_evaluation_fields(self):
        attack = self.attacks["DaggerParry"]
        self.assertEqual(0, attack["aiMax"])
        self.assertIsNone(attack["aiMin"])
        self.assertIsNone(attack["aiWindup"])
        self.assertIsNone(attack["aiThreat"])
        self.assertEqual("DaggerReversal", attack["shape"]["counterStrike"])
        report = traits.markdown(self.data)
        self.assertIn("当身 → DaggerReversal", report)
        self.assertIn("通過区間・幅 1.76", report)

    def test_swing_direction_is_not_inferred_from_the_hit_box(self):
        slam = self.attacks["PLACEHOLDER_ExpeditionSwordLight3"]
        sweep = self.attacks["PLACEHOLDER_ExpeditionEmberCleave"]
        self.assertEqual(slam["shape"], sweep["shape"])
        self.assertNotEqual(slam["motion"], sweep["motion"])
        self.assertNotEqual(slam["pre"], sweep["pre"])
        self.assertEqual((1.8, 2), (slam["multiplier"], sweep["multiplier"]))
        self.assertNotEqual(slam["step"], sweep["step"])
        self.assertTrue(any(a["source"] == "PLACEHOLDER_ExpeditionCinderCore" and a["twoHands"]
                            for a in sweep["bindings"]))

    def test_guard_attack_checks_effect_duration_and_slot_even_without_feature(self):
        a = self.attacks["PLACEHOLDER_ExpeditionSwordGuard"]
        self.assertEqual(0, a["feature"])
        self.assertIn("guardAttack", {r["slot"] for r in a["bindings"]})
        self.assertEqual({"GuardPoint", "GuardAttack", "SuperArmor"}, {e["type"] for e in a["effects"]})
        self.assertTrue(all(e["end"] == .3 for e in a["effects"]))
        self.assertFalse(self.attacks["PLACEHOLDER_ExpeditionSwordLight1"]["effects"])

    def test_guard_light_shares_sword_motion_but_shield_bash_has_its_own(self):
        guard = self.attacks["PLACEHOLDER_ExpeditionSwordGuard"]
        bash = self.attacks["PLACEHOLDER_ExpeditionPracticeShieldBash3D"]
        self.assertEqual(guard["motionGuid"], self.attacks["PLACEHOLDER_ExpeditionSwordLight1"]["motionGuid"])
        self.assertNotEqual(guard["motionGuid"], bash["motionGuid"])
        self.assertEqual("盾", bash["equipmentSource"])
        self.assertTrue(self.gear["PLACEHOLDER_ExpeditionIronShield3D"]["preferWeaponTechnique"])
        self.assertFalse(self.gear["PLACEHOLDER_ExpeditionPracticeShield3D"]["preferWeaponTechnique"])
        self.assertIn("盾打撃", traits.markdown(self.data))

    def test_charge_block_and_equipment_are_distinct_from_character_stats(self):
        a = self.attacks["PLACEHOLDER_ExpeditionCinderHeavy"]
        self.assertEqual((.5, 1, 2.5), (a["chargeMin"], a["chargeMax"], a["chargeMultiplier"]))
        self.assertTrue(a["movementBlocked"])
        self.assertEqual((36, 36), (a["guardDamage"], a["armorBreak"]))
        self.assertEqual(6, self.gear["PLACEHOLDER_ExpeditionHeavyCrossbow"]["weight"])
        guard = self.gear["PLACEHOLDER_ExpeditionIronShield3D"]
        self.assertEqual((4, .4, .6), (guard["weight"], guard["guard"]["guardStrength"], guard["guard"]["slashCut"]))
        self.assertIsNone(self.gear["PLACEHOLDER_ExpeditionSwordEquipment"]["guard"])
        self.assertEqual("敵", self.characters["BasicEnemyInfo"]["team"])
        self.assertEqual("味方", self.characters["CompanionInfo"]["team"])
        self.assertNotEqual(self.characters["CompanionInfo"]["speed"], self.characters["PlayerInfo"]["speed"])
        self.assertIsNone(self.characters["PlayerInfo"]["armor"])

    def test_context_and_unknowns_are_visible(self):
        report = traits.markdown(self.data)
        for text in ("横振り", "後隙", "ガード攻撃", "火断ち", "不明", "移動", "重量", "ひるみ無効", "BasicEnemyInfo"):
            self.assertIn(text, report)
        self.assertNotIn("None", report)
