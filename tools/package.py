"""Construit dist/Multi-Claude-vX.Y.Z.zip : l'exe et les seuls fichiers dont il a besoin."""
import subprocess
import sys
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parent.parent
FILES = [
    "MultiClaude.exe", "backend.py", "activity.py", "engine.py", "usage.py", "main.py", "afk.py", "launcher.pyw",
    "LICENSE", "README.md", "CHANGELOG.md",
    "docs/ilot.png", "docs/repos.png", "docs/styles.png", "docs/verre.png", "docs/menus.png",
]


def main() -> None:
    if len(sys.argv) != 2:
        raise SystemExit("Usage : python tools/package.py 3.0.0")
    subprocess.run(["cmd", "/c", str(ROOT / "build.bat")], check=True, stdin=subprocess.DEVNULL)
    target = ROOT / "dist" / f"Multi-Claude-v{sys.argv[1]}.zip"
    target.parent.mkdir(exist_ok=True)
    with ZipFile(target, "w", ZIP_DEFLATED) as archive:
        for name in FILES:
            archive.write(ROOT / name, f"Multi-Claude/{name}")
    print(target)


if __name__ == "__main__":
    main()
