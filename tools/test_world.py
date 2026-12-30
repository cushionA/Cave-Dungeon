"""マップ、操作によるフラグ、追加読み込みの照合。"""

from pathlib import Path
import re
import unittest
from unittest.mock import patch

import world


class WorldTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = world.build(world.ROOT)

    def test_serialized_routes_match(self):
        self.assertFalse(self.data["issues"], self.data["issues"][:5])

    def test_region_label_and_flag_cross_references(self):
        filtered = world.search(self.data, "取水堰")
        self.assertTrue(any(i["path"].endswith("Reach01.unity") for i in filtered["scenes"]))
        self.assertTrue(any(c["argument"] == "long-expedition.01.first" for c in filtered["events"]))
        result = world.search(self.data, "long-expedition.01.first")
        self.assertTrue(any(s["path"].endswith("Reach01.unity") for s in result["scenes"]))
        flag = next(i for i in result["flags"] if i["id"] == "long-expedition.01.first")
        self.assertEqual(flag["scope"], "global")
        self.assertEqual({row["operation"] for row in flag["uses"]}, {"read", "write"})
        self.assertTrue(any(c["event"] == "onPulled" and c["method"] == "MarkGlobalFlag" for c in result["events"]))

    def test_autosave_reads_and_cannot_complete_a_flag(self):
        flags = {f["id"]: f for f in self.data["flags"]}
        roles = {u["field"]: u["operation"] for u in flags["long-expedition.complete"]["uses"]}
        self.assertEqual(roles["completionFlag"], "read")
        self.assertEqual(roles["MarkGlobalFlag"], "write")
        event = flags["expedition.mock.mine-seal-opened"]
        self.assertTrue(any(u["operation"] == "read/write" for u in event["uses"]))

    def test_route_missing_or_direction_reversed(self):
        hub = world.HUB.as_posix()
        first = (world.REACHES / "Reach01.unity").as_posix()
        scenes = {s["path"]: s for s in self.data["scenes"]}
        scenes[first] = dict(scenes[first], routes=[])
        self.assertIn(first, "\n".join(world.boundary_errors(scenes)))
        scenes = {s["path"]: s for s in self.data["scenes"]}
        scenes[hub] = dict(scenes[hub], routes=[dict(row, direction=0) for row in scenes[hub]["routes"]])
        self.assertIn(hub, "\n".join(world.boundary_errors(scenes)))

    def test_numeric_order_keeps_reach_100_after_the_existing_reaches(self):
        scenes = {s["path"]: s for s in self.data["scenes"]}
        extra = (world.REACHES / "Reach100.unity").as_posix()
        previous = max(p for p in scenes if Path(p).parent == world.REACHES)
        scenes[extra] = dict(routes=[])
        broken = {message.split(" ", 1)[0] for message in world.boundary_errors(scenes)}
        self.assertEqual(broken, {previous, extra})

    def test_passage_barrier_must_not_be_a_trigger(self):
        path = world.ROOT / world.REACHES / "Reach46.unity"
        source = path.read_text(encoding="utf-8-sig")
        barrier = re.search(r"  passageBarrier: \{fileID: ([1-9]\d*)\}", source)[1]
        changed, count = re.subn(rf"(^--- !u!65 &{barrier}\nBoxCollider:\n(?:  .*\n)*?  m_IsTrigger: )0",
                                 r"\g<1>1", source, flags=re.M)
        self.assertEqual(count, 1)
        read = Path.read_text

        def modified(file, *args, **kwargs):
            return changed if file == path else read(file, *args, **kwargs)

        with patch.object(Path, "read_text", modified):
            issues = world.build(world.ROOT)["issues"]
        self.assertTrue(any("Reach46.unity" in issue and "passageBarrier" in issue for issue in issues), issues)

    def test_event_target_requires_full_path_for_catalog_lookup(self):
        scenes = {s["path"]: s for s in self.data["scenes"]}
        path = "Assets/Scenes/ExpeditionMock3DScene.unity"
        scenes[path] = dict(scenes[path], entries=[dict(line=1, eventScenePath="ExpeditionEvent3DScene")])
        self.assertIn(path, "\n".join(world.event_errors(scenes)))

    def test_event_target_needs_playback(self):
        scenes = {s["path"]: s for s in self.data["scenes"]}
        path = "Assets/Scenes/ExpeditionEvent3DScene.unity"
        scenes[path] = dict(scenes[path], playback=[])
        self.assertIn("ExpeditionEventPlayback3D", "\n".join(world.event_errors(scenes)))

    def test_swapping_flag_with_another_registered_flag_is_detected(self):
        flags = [dict(row, uses=[u for u in row["uses"] if u["operation"] != "write"])
                 if row["id"] == "long-expedition.01.first" else row for row in self.data["flags"]]
        self.assertIn("long-expedition.01.first", "\n".join(world.writer_errors(flags)))


if __name__ == "__main__":
    unittest.main()
