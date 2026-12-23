"""Runs the real installer of this system against made-up Dalamud folders: python3 tests/installer/test_installer.py

The three installers must do the same, so every system runs the same cases. Needs nothing but Python.
"""
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[2] / "dalamud" / "installer" / "files"
NAME = "FFXIVSpanishTranslationManager"
VERSION = "9.9.9.0"
OLD_ID = "11111111-2222-3333-4444-555555555555"
REPOSITORY = dict(line.split("=", 1) for line in
                  (SOURCE / "messages.txt").read_text("utf-8").splitlines())["repository"]
OURS = {"$type": "Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud", "Url": REPOSITORY, "IsEnabled": True}
OTHER = {"$type": "Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud", "Url": "https://example.com/ñ", "IsEnabled": True}


def typed(*items):
    return {"$type": "List", "$values": list(items)}


class InstallerTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        # An accent and a space: Windows account names have them.
        self.home = Path(folder.name) / "José Ruiz"
        self.files = self.home / "download" / "files"
        shutil.copytree(SOURCE, self.files)
        with zipfile.ZipFile(self.files / f"{NAME}-9.9.9.zip", "w") as package:
            package.writestr(f"{NAME}.dll", b"new")
            package.writestr(f"{NAME}.json", json.dumps({"InternalName": NAME, "AssemblyVersion": VERSION}))
        self.environment = {**os.environ, "HOME": str(self.home), "FFXIVES_QUIET": "1"}
        if sys.platform == "win32":
            self.root = self.home / "XIVLauncher"
            self.environment["APPDATA"] = str(self.home)
            self.command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(self.files / "install.ps1")]
        elif sys.platform == "darwin":
            self.root = self.home / "Library" / "Application Support" / "XIV on Mac"
            self.command = ["osascript", "-l", "JavaScript", str(self.files / "install.js"), str(self.files), "24"]
        else:
            self.root = self.home / ".xlcore"
            self.command = [sys.executable, str(self.files / "install.py")]
        self.root.mkdir(parents=True)
        self.config = self.root / "dalamudConfig.json"
        self.plugin = self.root / "installedPlugins" / NAME

    def install(self, config, expected=0):
        self.config.write_text(config if isinstance(config, str) else json.dumps(config, ensure_ascii=False, indent=2), "utf-8")
        before = self.config.read_bytes()
        result = subprocess.run(self.command, env=self.environment, capture_output=True, timeout=120)
        self.assertEqual(expected, result.returncode, (result.stdout, result.stderr))
        # Nothing of its own stays behind, whatever happened.
        self.assertEqual([], [path.name for path in self.root.iterdir() if path.name.startswith(f".{NAME}")])
        return before

    def add_old_plugin(self, **manifest):
        folder = self.plugin / "0.1.0.0"
        folder.mkdir(parents=True)
        (folder / f"{NAME}.json").write_text(json.dumps({"WorkingPluginId": OLD_ID, **manifest}), "utf-8")

    def manifest(self):
        self.assertEqual([VERSION], [path.name for path in self.plugin.iterdir()])
        self.assertEqual(b"new", (self.plugin / VERSION / f"{NAME}.dll").read_bytes())
        return json.loads((self.plugin / VERSION / f"{NAME}.json").read_text("utf-8-sig"))

    def test_adds_the_repository_and_keeps_everything_else(self):
        for case, config, others in [
            ("no list", {"$type": "Configuration", "Name": "ñ"}, []),
            ("empty list", {"$type": "Configuration", "ThirdRepoList": typed(), "Name": "ñ"}, []),
            ("another repository", {"$type": "Configuration", "ThirdRepoList": typed(OTHER), "Name": "ñ"}, [OTHER]),
            ("ours, turned off", {"$type": "Configuration", "ThirdRepoList": typed({**OURS, "IsEnabled": False}, OTHER), "Name": "ñ"}, [OTHER]),
            ("plain list", {"ThirdRepoList": [OTHER], "Name": "ñ"}, [OTHER]),
        ]:
            with self.subTest(case):
                before = self.install(config)
                after = json.loads(self.config.read_text("utf-8"))
                repositories = after.pop("ThirdRepoList")
                repositories = repositories["$values"] if isinstance(repositories, dict) else repositories
                config.pop("ThirdRepoList", None)
                self.assertEqual(config, after)
                self.assertEqual([OURS], [item for item in repositories if item["Url"] == REPOSITORY])
                self.assertEqual(others, [item for item in repositories if item["Url"] != REPOSITORY])
                self.assertEqual(before, (self.root / "dalamudConfig.json.ffxives.bak").read_bytes())
                self.assertEqual(REPOSITORY, self.manifest()["InstalledFromUrl"])

    def test_leaves_a_ready_configuration_untouched(self):
        before = self.install({"$type": "Configuration", "ThirdRepoList": typed(OTHER, OURS)})
        self.assertEqual(before, self.config.read_bytes())

    def test_an_update_keeps_the_id_of_the_installed_plugin(self):
        self.add_old_plugin()
        self.install({"$type": "Configuration", "ThirdRepoList": typed(OURS)})
        self.assertEqual(OLD_ID, self.manifest()["WorkingPluginId"])

    def test_an_uninstalled_plugin_comes_back_with_a_new_id(self):
        self.add_old_plugin(ScheduledForDeletion=True)
        self.install({"$type": "Configuration", "ThirdRepoList": typed(OURS)})
        self.assertNotEqual(OLD_ID, self.manifest()["WorkingPluginId"])

    def test_a_failure_changes_nothing(self):
        self.add_old_plugin()
        for case, config in [("damaged", '{"ThirdRepoList": ['), ("null list", {"$type": "Configuration", "ThirdRepoList": None})]:
            with self.subTest(case):
                before = self.install(config, expected=1)
                self.assertEqual(before, self.config.read_bytes())
                self.assertEqual(["0.1.0.0"], [path.name for path in self.plugin.iterdir()])


if __name__ == "__main__":
    unittest.main()
