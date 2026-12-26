import os
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

TOOL = Path(__file__).with_name("shared-sdk.py")
SETTINGS = "ProjectSettings/ShaderGraphSettings.asset"
GAME_DLLS = "Assets/_BaDependencies/GameDlls"
STAGED_SCRIPT = "Assets/Mods/DrivenRides/Scripts/Mod.cs"


def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(text.encode("utf-8"))


def git(folder, *args):
    command = ["git", "-C", str(folder), "-c", "user.name=t", "-c", "user.email=t@t", *args]
    return subprocess.run(command, check=True, capture_output=True, text=True).stdout.strip()


class SharedSdkTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(temp.cleanup)
        self.root = Path(os.path.realpath(temp.name))
        self.origin = self.root / "origin"
        write(self.origin / ".gitignore", "Library/\nOutput/\nTemp/\n*.csproj\n*.dll\n*.dll.meta\n")
        write(self.origin / "Assets/Editor/Builder.cs", "builder\n")
        write(self.origin / "Assets/Mods/Example/Example.cs", "example\n")
        write(self.origin / "Packages/manifest.json", "{}\n")
        write(self.origin / SETTINGS, "pinned\n")
        git(self.root, "init", "-q", str(self.origin))
        git(self.origin, "add", "-A")
        git(self.origin, "commit", "-q", "-m", "pinned")
        self.commit = git(self.origin, "rev-parse", "HEAD")
        self.sdk = self.root / "shared" / "sdk"
        self.dlls = self.root / "dlls"
        write(self.dlls / "BigAmbitions.dll", "game one")
        self.first = self.checkout("first")
        self.second = self.checkout("second")

    def checkout(self, name):
        repo = self.root / name
        write(repo / "mod/Scripts/Mod.cs", name)
        write(repo / f"mod/Scripts/Only-{name}.cs", name)
        write(repo / "editor/BatchBuild.cs", name)
        return repo

    def prepare(self, repo, commit=None):
        return subprocess.run(
            [sys.executable, str(TOOL), "prepare", "--sdk", str(self.sdk), "--url", str(self.origin),
             "--commit", commit or self.commit, "--game-dlls", str(self.dlls), "--mod", str(repo / "mod"),
             "--editor", str(repo / "editor")], capture_output=True, text=True)

    def assert_prepared(self, repo):
        result = self.prepare(repo)
        self.assertEqual(result.returncode, 0, result.stderr)

    def assert_refused(self, reason):
        result = self.prepare(self.first)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(reason, result.stderr)

    def test_second_checkout_keeps_the_library_and_replaces_everything_staged(self):
        self.assert_prepared(self.first)
        write(self.sdk / "Library/ArtifactDB", "imported")
        write(self.sdk / "Library/BeeAssemblyBuilder/DrivenRides.dll", "first")
        write(self.sdk / "Output/DrivenRides/DrivenRides.dll", "first")
        write(self.sdk / "Assets/Mods/DrivenRides.meta", "first")
        self.assert_prepared(self.second)
        self.assertEqual((self.sdk / "Library/ArtifactDB").read_text(), "imported")
        self.assertEqual((self.sdk / STAGED_SCRIPT).read_text(), "second")
        self.assertEqual((self.sdk / "Assets/Editor/DrivenRidesBuild/BatchBuild.cs").read_text(), "second")
        for stale in ("Library/BeeAssemblyBuilder", "Output/DrivenRides", "Assets/Mods/DrivenRides.meta",
                      "Assets/Mods/DrivenRides/Scripts/Only-first.cs"):
            self.assertFalse((self.sdk / stale).exists(), stale)

    def test_staged_files_get_new_timestamps(self):
        os.utime(self.first / "mod/Scripts/Mod.cs", (1000, 1000))
        self.assert_prepared(self.first)
        self.assertGreater((self.sdk / STAGED_SCRIPT).stat().st_mtime, 1000)

    def test_game_dlls_match_the_source_exactly(self):
        write(self.dlls / "Removed.dll", "old")
        self.assert_prepared(self.first)
        folder = self.sdk / GAME_DLLS
        write(folder / "Removed.dll.meta", "old")
        os.utime(folder / "BigAmbitions.dll", (1000, 1000))
        (self.dlls / "Removed.dll").unlink()
        self.assert_prepared(self.first)
        self.assertEqual([path.name for path in folder.iterdir()], ["BigAmbitions.dll"])
        self.assertEqual((folder / "BigAmbitions.dll").stat().st_mtime, 1000)
        write(self.dlls / "BigAmbitions.dll", "game two")
        self.assert_prepared(self.first)
        self.assertEqual((folder / "BigAmbitions.dll").read_text(), "game two")

    def test_settings_rewritten_by_unity_are_restored(self):
        self.assert_prepared(self.first)
        write(self.sdk / SETTINGS, "rewritten\n")
        self.assert_prepared(self.first)
        self.assertEqual((self.sdk / SETTINGS).read_text(), "pinned\n")

    def test_other_changes_are_refused(self):
        self.assert_prepared(self.first)
        for path, text in (("Assets/Editor/Builder.cs", "edited\n"), ("Assets/Mods/Other/Other.cs", "other\n"),
                           ("Assets/Mods/Other/Other.dll", "ignored\n")):
            with self.subTest(path=path):
                write(self.sdk / path, text)
                self.assert_refused(path)
                self.assertEqual((self.sdk / path).read_text(), text)
                if path == "Assets/Editor/Builder.cs":
                    git(self.sdk, "checkout", "--", path)
                else:
                    (self.sdk / path).unlink()
        self.assert_prepared(self.first)

    def test_another_commit_is_refused(self):
        self.assert_prepared(self.first)
        git(self.sdk, "commit", "-q", "--allow-empty", "-m", "moved")
        self.assert_refused("not at the pinned SDK commit")

    def test_folders_made_by_someone_else_are_refused(self):
        write(self.sdk / "notes.txt", "mine")
        self.assert_refused("not an SDK checkout")
        (self.sdk / "notes.txt").unlink()
        git(self.root, "clone", "-q", str(self.origin), str(self.sdk))
        self.assert_refused("was not created by")

    def test_interrupted_clone_is_replaced(self):
        write(self.root / "shared/sdk.partial/.git/HEAD", "broken")
        self.assert_prepared(self.first)
        self.assertFalse((self.root / "shared/sdk.partial").exists())

    @unittest.skipUnless(sys.platform == "win32", "directory junctions are Windows only")
    def test_junction_is_removed_without_touching_its_target(self):
        self.assert_prepared(self.first)
        write(self.sdk / STAGED_SCRIPT, "stale")
        moved = self.root / "elsewhere"
        (self.sdk / "Assets/Mods/DrivenRides").rename(moved)
        subprocess.run(["cmd", "/c", "mklink", "/J", str(self.sdk / "Assets/Mods/DrivenRides"), str(moved)],
                       check=True, capture_output=True)
        self.assert_prepared(self.second)
        self.assertEqual((moved / "Scripts/Mod.cs").read_text(), "stale")
        self.assertEqual((self.sdk / STAGED_SCRIPT).read_text(), "second")

    @unittest.skipUnless(sys.platform == "win32", "the build lock is Windows only")
    def test_lock_serialises_builds_and_a_killed_holder_releases_it(self):
        started = self.root / "started"
        hold = f"import pathlib,time; pathlib.Path({str(started)!r}).touch(); time.sleep(5)"
        lock = [sys.executable, str(TOOL), "lock", str(self.sdk), sys.executable, "-c"]
        holder = subprocess.Popen([*lock, hold])
        self.addCleanup(holder.wait)
        while not started.exists():
            self.assertIsNone(holder.poll())
            time.sleep(0.05)
        waiter = subprocess.Popen([*lock, "print('ran'); raise SystemExit(7)"], stdout=subprocess.PIPE, text=True)
        self.addCleanup(waiter.stdout.close)
        self.assertIn(f"held by process {holder.pid}", waiter.stdout.readline())
        self.assertIsNone(waiter.poll())
        holder.kill()
        self.assertEqual(waiter.stdout.read().strip(), "ran")
        self.assertEqual(waiter.wait(), 7)


if __name__ == "__main__":
    unittest.main()
