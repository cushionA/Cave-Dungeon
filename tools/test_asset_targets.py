"""Addressables に直接登録した素材台帳の代表欄を、実際の Unity Text と照合する。"""

import json
from pathlib import Path
import re
import unittest

from asset_promote import MANIFEST, ROOT, TYPES, target_property
from check_ui import guid, included_addresses


class AssetTargetTests(unittest.TestCase):
    def test_registered_material_and_clip_targets_resolve_current_asset(self):
        errors = []
        catalog = included_addresses(ROOT, errors)
        self.assertEqual([], errors)
        registered = {value for group in catalog.values() for value in group}
        checked = set()
        for row in json.loads((ROOT / MANIFEST).read_text(encoding="utf-8-sig")):
            target = row.get("target")
            path = row.get("placeholder" if row["status"] == "pending" else "path")
            if not target or not path or Path(path).suffix not in (".mat", ".anim"):
                continue
            with self.subTest(asset=row["id"]):
                asset = ROOT / path
                identifier = guid(asset)
                self.assertTrue(asset.is_file() and identifier, path)
                if identifier not in registered:
                    continue
                checked.add(asset.suffix)
                local = TYPES[asset.suffix][-1]
                # 交換後の台帳は Renderer の配列添字も記録する。
                prop = target["property"]
                probe = dict(target, property="m_Materials") if re.fullmatch(r"m_Materials\.Array\.data\[\d+\]", prop) else target
                resolved = target_property(ROOT / target["file"], probe, local, identifier)
                if prop != "m_Materials":
                    self.assertEqual(prop, resolved)
        self.assertEqual({".anim", ".mat"}, checked)
