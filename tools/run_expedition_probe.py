"""Run one Linux mock Player under the current display with a clean save profile."""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


def records(log):
    lines = [line for line in log.splitlines() if line.startswith("[ExpeditionProbe] ")]
    phases = [line.split()[1] for line in lines if " elapsedMs=" in line]
    expected = ["title", "world", "passage-a", "passage-b", "release-a", "revisit-a", "done"]
    if (phases != expected
            or any(line.startswith("[ExpeditionProbe] failed") for line in lines)
            or re.search(r"^\w*Exception:", log, re.MULTILINE)):
        raise RuntimeError("Player did not complete cleanly.\n" + "\n".join(lines))
    return lines


def run(player):
    with tempfile.TemporaryDirectory(prefix="cave-probe-") as folder:
        root = Path(folder)
        env = dict(os.environ, CAVE_PLAYER_PROBE="1", CAVE_ENTRY_TIMING="1")
        for key in ("CONFIG", "DATA", "CACHE"):
            directory = root / key.lower()
            directory.mkdir()
            env[f"XDG_{key}_HOME"] = str(directory)
        log = root / "player.log"
        try:
            subprocess.run([str(player.resolve()), "-force-glcore", "-screen-width", "800",
                            "-screen-height", "450", "-screen-fullscreen", "0", "-logFile", str(log)],
                           env=env, timeout=255, check=True, stdout=subprocess.DEVNULL)
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
            if log.exists():
                records(log.read_text(errors="replace"))
            raise
        return records(log.read_text(errors="replace"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    args = parser.parse_args()
    if not sys.platform.startswith("linux"):
        parser.error("Linux is required")
    import resource

    print(*run(args.player), sep="\n")
    print("peakRSSKiB", resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss)
