import base64
import hashlib
import json
import re
import unittest

from asset_report import build_html


class AssetReportTests(unittest.TestCase):
    def rows(self, html):
        return json.loads(re.search(r'<script type="application/json" id="assets">(.*?)</script>', html, re.S)[1])

    def test_offline_metadata_and_precise_ids(self):
        result = dict(id="prayer", description="封印の祈り", feature="Expedition", priority="high",
                      target={"object": "シスター", "property": "clip", "bytes": "PRIVATE"},
                      references=[dict(file="Assets/Move.asset", localId=-8041038728435681692, line=5)],
                      addresses=[dict(group="Shared", address="clip/prayer", labels=["attack"], line=5)],
                      binding={"localId": 8041038728435681692}, scenes=["Assets/Forest.unity"],
                      warnings=["shared"], bytes="PRIVATE", preview="https://example.org/image.png")
        output = build_html([result])
        row = self.rows(output)[0]
        self.assertEqual(result["scenes"], row["scenes"])
        self.assertEqual(["attack"], row["addresses"][0]["labels"])
        self.assertEqual("シスター", row["target"]["object"])
        self.assertEqual("-8041038728435681692", row["references"][0]["localId"])
        self.assertEqual("8041038728435681692", row["binding"]["localId"])
        self.assertNotIn("PRIVATE", output)
        self.assertNotRegex(output, r"(?:https?:| src=| href=|fetch\(|innerHTML)")
        self.assertIn("default-src 'none'", output)
        script = re.search(r"<script>(.*?)</script>", output, re.S)[1].encode()
        digest = base64.b64encode(hashlib.sha256(script).digest()).decode()
        self.assertIn(f"script-src 'sha256-{digest}'", output)

    def test_untrusted_names_do_not_end_the_data_block(self):
        attack = '</script><img src=x onerror="alert(1)"><script>&\u2028\u2029'
        output = build_html([{"id": attack, "type": attack, "target": {"file": attack},
                              "scenes": [attack], "warnings": [attack]}])
        self.assertEqual(2, output.count("</script>"))
        self.assertNotIn("<img", output)
        self.assertEqual(attack, self.rows(output)[0]["target"]["file"])

    def test_empty_report_and_file_search(self):
        empty = build_html([])
        self.assertEqual([], self.rows(empty))
        self.assertIn("該当する素材がありません", empty)
        row = self.rows(build_html([dict(id="asset", status="file", current="Assets/素材.fbx")]))[0]
        self.assertEqual("Assets/素材.fbx", row["current"])
        self.assertEqual([], row["references"])

    def test_suggestion_keeps_only_preview_guidance(self):
        hint = dict(route="visual", next="visual から promote のプレビューへ")
        html = build_html([dict(id="body", suggestion=dict(hint, private="PRIVATE"))])
        self.assertEqual(hint, self.rows(html)[0]["suggestion"])
        self.assertIn("交換候補", html)
        self.assertNotIn("PRIVATE", html)


if __name__ == "__main__":
    unittest.main()
