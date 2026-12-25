#!/usr/bin/env python3
import argparse
import os
import shutil
import stat
import subprocess
import sys
import time
from pathlib import Path

INPUTS = ("Assets", "Packages", "ProjectSettings")
GAME_DLLS = "Assets/_BaDependencies/GameDlls"
STAGED = {"mod": "Assets/Mods/DrivenRides", "editor": "Assets/Editor/DrivenRidesBuild"}
DERIVED = ("Output/DrivenRides", "Library/BeeAssemblyBuilder")
REWRITTEN_BY_UNITY = {
    "Assets/Mods/Example-Options/SliderInMyDMs/SliderInMyDMs/SliderInMyDMs.csproj.meta",
    "ProjectSettings/Packages/com.unity.testtools.codecoverage/Settings.json",
    "ProjectSettings/ShaderGraphSettings.asset",
}
OWNED_MARKER = ".git/drivenrides-shared-sdk"
LOCK_OFFSET = 1 << 20


def git(folder, *args):
    return subprocess.run(["git", "-C", str(folder), *args], check=True, stdout=subprocess.PIPE).stdout.decode("utf-8")


def remove(path):
    if not os.path.lexists(path):
        return
    try:
        os.readlink(path)
    except OSError:
        pass
    else:
        os.unlink(path)
        return
    if not path.is_dir():
        path.unlink()
        return
    for folder, _, files in os.walk(path):
        for name in files:
            os.chmod(os.path.join(folder, name), stat.S_IWRITE | stat.S_IREAD)
    shutil.rmtree(path)


def ensure_checkout(sdk, url, commit):
    if not (sdk / ".git").exists():
        if sdk.exists() and any(sdk.iterdir()):
            sys.exit(f"{sdk} exists and is not an SDK checkout; refusing to replace it")
        partial = sdk.with_name(sdk.name + ".partial")
        remove(partial)
        subprocess.run(["git", "clone", "-q", "--no-checkout", "-c", "core.autocrlf=false", "-c", "core.longpaths=true",
                        url, str(partial)], check=True)
        git(partial, "checkout", "-q", "--detach", commit)
        (partial / OWNED_MARKER).write_text(commit + "\n", encoding="utf-8")
        if sdk.exists():
            sdk.rmdir()
        partial.rename(sdk)
        print(f"Cloned the SDK at {commit} into {sdk}", flush=True)
    if not (sdk / OWNED_MARKER).exists():
        sys.exit(f"{sdk} was not created by tools/shared-sdk.py; point BA_SDK at a new folder")
    head = git(sdk, "rev-parse", "HEAD").strip()
    if head != commit:
        sys.exit(f"{sdk} is at {head}, not at the pinned SDK commit {commit}")


def refuse_open_editor(sdk):
    lockfile = sdk / "Temp" / "UnityLockfile"
    if not lockfile.exists():
        return
    try:
        lockfile.open("r+b").close()
    except PermissionError:
        sys.exit(f"A Unity editor still has {sdk} open; wait for it to exit")


def tracked_changes(sdk):
    changed = git(sdk, "diff", "--name-only", "--no-renames", "-z", "HEAD").split("\0")
    return [path for path in changed if path]


def untracked_inputs(sdk):
    found = []
    for flags in ((), ("--ignored",)):
        listed = git(sdk, "ls-files", "--others", "--exclude-standard", *flags, "-z", "--", *INPUTS).split("\0")
        found += [path for path in listed if path]
    return [path for path in found if not path.startswith(GAME_DLLS + "/")]


def clean(sdk):
    for path in STAGED.values():
        remove(sdk / path)
        remove(sdk / (path + ".meta"))
    for path in DERIVED:
        remove(sdk / path)
    restore = [path for path in tracked_changes(sdk) if path in REWRITTEN_BY_UNITY]
    if restore:
        git(sdk, "checkout", "-q", "HEAD", "--", *restore)
    unexpected = sorted(tracked_changes(sdk) + untracked_inputs(sdk))
    if unexpected:
        sys.exit(f"{sdk} is not clean; refusing to build:\n  " + "\n  ".join(unexpected[:20]))


def sync_game_dlls(source, target):
    wanted = {path.name: path for path in source.glob("*.dll")}
    target.mkdir(parents=True, exist_ok=True)
    for path in list(target.iterdir()):
        if path.name.removesuffix(".meta") not in wanted:
            remove(path)
    for name, path in wanted.items():
        copy = target / name
        if not copy.exists() or copy.read_bytes() != path.read_bytes():
            shutil.copyfile(path, copy)


def prepare(args):
    sdk = Path(os.path.realpath(args.sdk))
    ensure_checkout(sdk, args.url, args.commit)
    refuse_open_editor(sdk)
    clean(sdk)
    sync_game_dlls(Path(args.game_dlls), sdk / GAME_DLLS)
    for name, path in STAGED.items():
        shutil.copytree(getattr(args, name), sdk / path, copy_function=shutil.copyfile)
    print(f"SDK clean at {args.commit}: {sdk}", flush=True)


def acquire(handle, sdk):
    import msvcrt
    waiting = False
    while True:
        handle.seek(LOCK_OFFSET)
        try:
            msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
            return
        except OSError:
            if not waiting:
                handle.seek(0)
                owner = handle.read(4096).decode("utf-8", "replace").strip()
                print(f"Waiting for the build lock on {sdk}, held by {owner or 'another build'}", flush=True)
                waiting = True
            time.sleep(1)


def lock(args):
    sdk = Path(os.path.realpath(args.sdk))
    sdk.parent.mkdir(parents=True, exist_ok=True)
    lock_path = sdk.with_name(sdk.name + ".lock")
    with open(os.open(lock_path, os.O_RDWR | os.O_CREAT | os.O_BINARY), "r+b", buffering=0) as handle:
        acquire(handle, sdk)
        handle.seek(0)
        handle.truncate()
        handle.write(f"process {os.getpid()}: {' '.join(args.command)}\n".encode("utf-8"))
        return subprocess.run(args.command).returncode


def main():
    parser = argparse.ArgumentParser()
    actions = parser.add_subparsers(dest="action", required=True)
    action = actions.add_parser("lock")
    action.add_argument("sdk")
    action.add_argument("command", nargs=argparse.REMAINDER)
    action = actions.add_parser("prepare")
    for name in ("sdk", "url", "commit", "game-dlls", *STAGED):
        action.add_argument("--" + name, required=True)
    args = parser.parse_args()
    if args.action == "lock":
        sys.exit(lock(args))
    prepare(args)


if __name__ == "__main__":
    main()
