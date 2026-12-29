"""Codex Cloud で検証済みの Pixel Crushers 一式を用意する。"""
import argparse
from contextlib import contextmanager
import fcntl
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

import pixel_packages as pixel


CLOUD = Path("/workspace/.cave-dungeon")
PRIVATE = Path(os.getenv("CAVE_PRIVATE_ASSETS_DIR", CLOUD / "private-assets")) / "pixel-2026-12-29"
EDITOR = "6000.7.0f1"


def download_packages(project, scratch):
    """本体を開かず、認証済み Editor の My Assets から独立したキャッシュに取得する。"""
    version = project / "ProjectSettings/ProjectVersion.txt"
    if f"m_EditorVersion: {EDITOR}" not in version.read_text().splitlines():
        raise ValueError(f"My Assets の自動取得に対応する Editor は {EDITOR} です。")
    cli = CLOUD / "unity/official-cli/bin/unity"
    status = subprocess.check_output([cli, "auth", "status", "--format", "json"],
                                     stderr=subprocess.DEVNULL, timeout=30)
    if json.loads(status).get("data", {}).get("loggedIn") is not True:
        raise ValueError("Unity のログインが必要です。")

    cache = scratch / "cache"
    cache.mkdir()
    probe = scratch / "project"
    for name in ("Assets/Editor", "ProjectSettings", "Packages"):
        (probe / name).mkdir(parents=True)
    shutil.copyfile(version, probe / "ProjectSettings/ProjectVersion.txt")
    shutil.copyfile(Path(__file__).with_name("DownloadPixelPackages.cs"),
                    probe / "Assets/Editor/DownloadPixelPackages.cs")
    (probe / "Packages/manifest.json").write_text('{"dependencies":{"com.unity.modules.uielements":"1.0.0"}}')
    env = dict(os.environ, ASSETSTORE_CACHE_PATH=str(cache), UNITY_PROJECT_PATH=str(probe))
    env["PATH"] += ":" + str(CLOUD / "unity/os-root/usr/bin")
    log = scratch / "editor.log"
    print("[pixel] My Assets から検証済みの3製品を取得します。", flush=True)
    result = subprocess.run([
        "timeout", "--kill-after=15", "360", "xvfb-run", "-a", "-s", "-screen 0 1600x1000x24 -nolisten tcp",
        cli, "open", probe, "--editor-path", CLOUD / f"unity/editors/{EDITOR}/Editor/Unity", "--wait",
        "--args", f"-logFile {log} -executeMethod DownloadPixelPackages.Begin",
        "--format", "json", "--no-log-proxy",
    ], cwd=probe, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    if result.returncode:
        raise ValueError("My Assets の取得に失敗しました。認証・配布版を確認してください。")
    return cache


def prepare(project, archive, cache, dest, download):
    if archive.exists():
        pixel.stage_archive(archive, dest)
        return
    injected = Path(os.getenv("UNITY_PRIVATE_ASSETS_ARCHIVE", ""))
    if injected.is_file() and hashlib.sha256(injected.read_bytes()).hexdigest() == pixel.ARCHIVE_SHA256:
        pixel.stage_archive(injected, dest)
        return
    saved = archive.parent / "packages"
    if saved.exists():
        pixel.stage_packages(saved, dest)
        return
    try:
        pixel.stage_packages(cache, dest)
        return
    except ValueError:
        if not download:
            raise
    # Unity の既存キャッシュは上書きしない。照合済みの3ファイルだけを他の作業ツリーと共有する。
    archive.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=archive.parent) as tmp:
        fresh = download_packages(project, Path(tmp))
        pixel.stage_packages(fresh, dest)
        keep = Path(tmp) / "packages"
        keep.mkdir()
        for name in pixel.PACKAGES:
            next(fresh.rglob(name)).rename(keep / name)
        if not saved.exists():
            keep.rename(saved)


def editable(project):
    if (project / "Temp/UnityLockfile").exists():
        raise ValueError("対象の Unity Editor を閉じてから再実行してください。")
    if subprocess.check_output(["git", "ls-files", "--", *pixel.ROOTS], cwd=project):
        raise ValueError("差し替え先に Git 追跡ファイルがあります。")
    for name in pixel.ROOTS:
        path = name if name.endswith(".meta") else name + "/"
        if subprocess.run(["git", "check-ignore", "-q", "--", path], cwd=project).returncode:
            raise ValueError(f"Git の除外設定を確認してください。{name}")


def install(project, staged, backup, original):
    moved = []
    try:
        for name in pixel.ROOTS:
            target = project / name
            target.parent.mkdir(parents=True, exist_ok=True)
            if target.exists():
                old = backup / name
                old.parent.mkdir(parents=True, exist_ok=True)
                target.rename(old)
                moved.append((old, target))
            (staged / name).rename(target)
            moved.append((target, staged / name))
        if pixel.tree_hash(backup) != original:
            raise ValueError("差し替え中の変更を検出したため、変更を戻しました。")
        if pixel.tree_hash(project) not in pixel.CURRENT:
            raise ValueError("配置後の照合に失敗しました。")
    except BaseException:
        for source, dest in reversed(moved):
            source.rename(dest)
        raise


def ensure(project, archive, cache, *, check=False, download=False):
    with open_dir(project) as directory:
        fcntl.flock(directory, fcntl.LOCK_EX)
        original = pixel.tree_hash(project)
        if original in pixel.CURRENT:
            return
        if check:
            raise ValueError("固定版と一致しません。python3 -B tools/ensure_pixel_crushers.py --download を実行してください。")
        if original not in pixel.LEGACY and any((project / name).exists() for name in pixel.ROOTS):
            raise ValueError("未知の版またはローカル変更を検出したため、差し替えを中止しました。")
        editable(project)
        library = project / "Library"
        if library.is_symlink():
            raise ValueError("作業領域にシンボリックリンクは使用できません。")
        library.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="pixel-", dir=library) as tmp:
            staged = Path(tmp) / "stage"
            prepare(project, archive, cache, staged, download)
            editable(project)
            if pixel.tree_hash(project) != original or pixel.tree_hash(staged) not in pixel.CURRENT:
                raise ValueError("準備中の変更を検出したため、差し替えを中止しました。")
            install(project, staged, Path(tmp) / "backup", original)


@contextmanager
def open_dir(project):
    fd = os.open(project, os.O_RDONLY | os.O_DIRECTORY)
    try:
        yield fd
    finally:
        os.close(fd)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parents[1])
    options = parser.add_mutually_exclusive_group()
    options.add_argument("--check", action="store_true")
    options.add_argument("--download", action="store_true", help="キャッシュがないときは Unity の My Assets を使う")
    args = parser.parse_args()
    cache = Path(os.getenv("ASSETSTORE_CACHE_PATH", Path.home() / ".local/share/unity3d"))
    os.umask(0o077)
    try:
        ensure(args.project.resolve(), PRIVATE / "private-assets.tar.gz", cache / "Asset Store-5.x/Pixel Crushers",
               check=args.check, download=args.download)
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, f"[pixel] {error}\n")
    print("[pixel] Dialogue System 2.4.1 (配布ヘッダー 2.4.0) / Quest Machine 1.2.79 / Love/Hate 1.10.78 / Common 照合済み")


if __name__ == "__main__":
    main()
