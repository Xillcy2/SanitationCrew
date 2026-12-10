"""Installs Sanitation Crew into Kenshi\\mods\\SanitationCrew, and optionally writes the shareable zip.

Copies the package in dist/ (DLLS: the entry SanitationCrew.dll, the two builds SanitationCrew.Classic.dll and SanitationCrew.Modern.dll, the
Meitou.Modding.dll shim, meitou.json), the shipped files (SHIPPED) and the generated data from out/ (SanitationCrew.mod, bodies/*.bod2). The settings
live on the game's own Mod settings page, so there is no settings file. Refuses while the game runs (it holds the DLLs open).

    python3 tools/install.py                   # into the Kenshi folder the Meitou launcher uses (launcher.json)
    python3 tools/install.py --kenshi PATH     # another Kenshi folder
    python3 tools/install.py --zip PATH.zip    # also write the shareable zip (a SanitationCrew folder with the same files)
Package (python3 ../_dual/package.py SanitationCrew: both game layouts into dist/, MeitouMods/_dual/README.md) and generate first.
"""
import argparse, json, os, pathlib, shutil, subprocess, sys, zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
NAME = "SanitationCrew"
DIST = ROOT / "dist"
DLLS = [f"{NAME}.dll", f"{NAME}.Classic.dll", f"{NAME}.Modern.dll", "Meitou.Modding.dll", "meitou.json"]
SHIPPED = ["README.txt"]
OUT = ROOT / "out"
GENERATED = [f"{NAME}.mod"]


def bodies() -> list[pathlib.Path]:
    return sorted((OUT / "bodies").glob("*.bod2")) if (OUT / "bodies").is_dir() else []


def windows_path(path: str) -> pathlib.Path:
    if os.name == "nt" or len(path) < 2 or path[1] != ":":
        return pathlib.Path(path)
    return pathlib.Path("/mnt") / path[0].lower() / path[3:].replace("\\", "/")


def kenshi_folder() -> pathlib.Path:
    candidates = [pathlib.Path(os.environ["LOCALAPPDATA"]) / "Meitou"] if os.environ.get("LOCALAPPDATA") else []
    candidates += sorted(pathlib.Path("/mnt/c/Users").glob("*/AppData/Local/Meitou")) if pathlib.Path("/mnt/c/Users").exists() else []
    folder = next((c for c in candidates if (c / "launcher.json").exists()), None)
    if folder is None:
        sys.exit("Meitou's launcher.json not found: pass --kenshi")
    path = json.loads((folder / "launcher.json").read_text(encoding="utf-8-sig")).get("KenshiPath")
    if not path:
        sys.exit("launcher.json has no KenshiPath: pass --kenshi")
    return windows_path(path)


def game_running() -> bool:
    tasklist = "tasklist" if os.name == "nt" else "/mnt/c/Windows/System32/tasklist.exe"
    try:
        out = subprocess.run([tasklist], capture_output=True, text=True, check=True).stdout.lower()
    except (OSError, subprocess.CalledProcessError):
        return False
    return "meitouclient.exe" in out


def files() -> list[tuple[pathlib.Path, str]]:
    return ([(DIST / f, f) for f in DLLS] + [(ROOT / f, f) for f in SHIPPED] + [(OUT / f, f) for f in GENERATED]
            + [(b, f"bodies/{b.name}") for b in bodies()])


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--kenshi")
    parser.add_argument("--zip")
    args = parser.parse_args()
    missing = [str(src) for src, _ in files() if not src.exists()]
    if missing:
        sys.exit(f"missing: {', '.join(missing)} (python3 ../_dual/package.py {NAME}, then SanitationCrewTools generate)")
    if game_running():
        sys.exit("the game is running: close it first (it holds the DLLs open)")
    target = (windows_path(args.kenshi) if args.kenshi else kenshi_folder()) / "mods" / NAME
    (target / "bodies").mkdir(parents=True, exist_ok=True)
    for src, rel in files():
        shutil.copy2(src, target / rel)
    print(f"installed into {target} ({len(files())} files)")
    if args.zip:
        with zipfile.ZipFile(windows_path(args.zip), "w", zipfile.ZIP_DEFLATED) as z:
            for src, rel in files():
                z.write(src, f"{NAME}/{rel}")
        print(f"wrote {args.zip}")


if __name__ == "__main__":
    main()
