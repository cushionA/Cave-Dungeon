"""架空の配布物だけで、復元範囲と版の照合を検査する。"""
import gzip
import hashlib
import io
import json
from pathlib import Path
import struct
import tarfile
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import pixel_packages as pixel
else:
    import pixel_packages as pixel


PC = "Assets/Plugins/Pixel Crushers"
ED = "Assets/Editor Default Resources"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def file_digest(files):
    return digest("".join(f"{digest(files[k])}  {k}\n" for k in sorted(files)).encode())


def archive(entries):
    data = io.BytesIO()
    with tarfile.open(fileobj=data, mode="w") as tar:
        for name, body in entries.items():
            item = tarfile.TarInfo(name)
            item.size = len(body)
            tar.addfile(item, io.BytesIO(body))
    return gzip.compress(data.getvalue(), mtime=0)


def package(title, files):
    entries = {}
    for index, (path, data) in enumerate(files.items()):
        key = f"{index:032x}/"
        entries[key + "pathname"] = path.encode()
        entries[key + "asset.meta"] = b"guid: example\n"
        if data is None:
            entries[key + "asset.meta"] += b"folderAsset: yes\n"
        else:
            entries[key + "asset"] = data
    body = archive(entries)
    header = json.dumps(dict(id=1, title=title, version="0.1", upload_id=2)).encode()
    extra = struct.pack("<H2sH", len(header) + 4, b"A$", len(header)) + header
    return body[:3] + b"\x04" + body[4:10] + extra + body[10:]


class PixelPackagesTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.cache = self.root / "cache"
        self.dest = self.root / "stage"
        self.archive = self.root / "private.tar.gz"
        self.names = list(pixel.PACKAGES)

    def cache_packages(self, *items):
        pins = {}
        for name, files in zip(self.names, items):
            path = self.cache / "nested" / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(package(name, files))
            pins[name] = digest(path.read_bytes())
        self.assertEqual(3, len(pins))
        lock = patch.object(pixel, "PACKAGES", pins)
        lock.start()
        self.addCleanup(lock.stop)

    def test_tree_omits_only_generated_and_unmanaged_files(self):
        file = PC + "/Common/fixture.cs"
        ignored = (PC + ".meta", PC + "/Common/checked.txt", PC + "/Common/checked.txt.meta",
                   ED + "/Other/file.png", "Assets/Plugins/Other.cs")
        for name in (file, *ignored):
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"fixture")
        expected = digest(f"{digest(b'fixture')}  {file}\n".encode())
        self.assertEqual(expected, pixel.tree_hash(self.root))
        (self.root / (file + ".meta")).write_bytes(b"extra")
        self.assertNotEqual(expected, pixel.tree_hash(self.root))

    def test_links_are_not_followed_or_hidden_by_ignored_names(self):
        common = self.root / PC / "Common"
        common.mkdir(parents=True)
        (common / "checked.txt").symlink_to(self.root / "missing")
        with self.assertRaises(ValueError):
            pixel.tree_hash(self.root)

    def test_packages_keep_first_origin_and_only_supported_resources(self):
        a = PC + "/Common/fixture.cs"
        b = ED + "/Dialogue System/sample.uss"
        c = ED + "/Quest Machine/sample.png"
        self.cache_packages({a: b"x", b: b"y", ED: None, "Assets/Gizmos/other.png": b"z"},
                            {a: b"x", c: b"z", PC + "/Quest Machine/Demo/unused.cs": b"d",
                             ED + "/Quest Machine/unsupported.uss": b"style"},
                            {a: b"x", PC + "/LoveHate/Example/unused.cs": b"e"})
        expected = {a: b"x", b: b"y", c: b"z", ED + ".meta": b"guid: example\nfolderAsset: yes\n"}
        for path, source in ((a, self.names[0]), (b, self.names[0]), (c, self.names[1])):
            expected[path + ".meta"] = (
                f"guid: example\nAssetOrigin:\n  serializedVersion: 1\n  productId: 1\n"
                f'  packageName: {source}\n  packageVersion: 0.1\n  assetPath: "{path}"\n  uploadId: 2\n'
            ).encode()
        with self.assertRaises(ValueError):
            pixel.stage_packages(self.cache, self.dest)
        self.assertFalse(self.dest.exists())
        with patch.object(pixel, "_STAGED", file_digest(expected)):
            pixel.stage_packages(self.cache, self.dest)
        self.assertEqual(file_digest(expected), pixel.tree_hash(self.dest))

    def test_modified_or_missing_package_stops_before_extraction(self):
        self.cache_packages({PC + "/Common/fixture.cs": b"x"}, {}, {})
        last = self.cache / "nested" / self.names[-1]
        last.write_bytes(b"edited")
        for state in ("modified", "missing"):
            if state == "missing":
                last.unlink()
            with self.subTest(state=state), self.assertRaises(ValueError):
                pixel.stage_packages(self.cache, self.dest)
            self.assertFalse(self.dest.exists())

    def test_archive_ignores_other_products_and_machine_generated_files(self):
        name = PC + "/Common/test.cs"
        data = {name: b"one", ED + ".meta": b"two"}
        self.archive.write_bytes(archive({**data, PC + ".meta": b"tracked",
                                         PC + "/Common/checked.txt": b"generated",
                                         PC + "/Common/checked.txt.meta": b"generated",
                                         "Assets/Plugins/Sirenix/another.cs": b"ignored"}))
        with patch.object(pixel, "ARCHIVE_SHA256", digest(self.archive.read_bytes())), \
                patch.object(pixel, "_STAGED", file_digest(data)):
            pixel.stage_archive(self.archive, self.dest)
            with self.assertRaises(ValueError):
                pixel.stage_archive(self.archive, self.dest)
        self.assertEqual(data, {f.relative_to(self.dest).as_posix(): f.read_bytes()
                                for f in self.dest.rglob("*") if f.is_file()})

    def test_archive_rejects_wrong_hash_and_path_escape(self):
        self.archive.write_bytes(archive({PC + "/../../../escaped": b"no"}))
        with self.assertRaises(ValueError):
            pixel.stage_archive(self.archive, self.dest)
        with patch.object(pixel, "ARCHIVE_SHA256", digest(self.archive.read_bytes())):
            with self.assertRaises(ValueError):
                pixel.stage_archive(self.archive, self.dest)
        self.assertFalse(self.dest.exists())

    def test_retired_paths_match_setup(self):
        setup = Path(__file__).resolve().parents[1] / "scripts/setup-codex-unity.sh"
        expected = {"Assets/" + line.split("'")[1] for line in setup.read_text().splitlines()
                    if line.startswith("    'Plugins/Pixel Crushers/")}
        self.assertEqual(expected, set(pixel._RETIRED))
