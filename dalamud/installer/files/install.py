"""Installs the bundled plugin into Dalamud on Linux, offline. install.ps1 and install.js do the same.

Dalamud's files are edited as text, one insertion each, so everything else in them stays byte for byte.
"""
import json
import os
import re
import select
import shutil
import subprocess
import sys
import textwrap
import time
import uuid
import webbrowser
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
NAME = "FFXIVSpanishTranslationManager"
LIST_TYPE = ("System.Collections.Generic.List`1[[Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud]], "
             "System.Private.CoreLib")
ENTRY_TYPE = "Dalamud.Configuration.ThirdPartyRepoSettings, Dalamud"
MESSAGES = {key: value for key, _, value in
            (line.partition("=") for line in (HERE / "messages.txt").read_text("utf-8").splitlines())}
REPOSITORY = MESSAGES["repository"]
QUIET = os.environ.get("FFXIVES_QUIET") == "1"
RED, GREEN, YELLOW, BLUE, GRAY = 31, 32, 33, 94, 90
BANNER = (HERE / "banner.txt").read_text("utf-8").splitlines()  # Ten lines of picture, then the glint.
# With enough room, only what is below the crystal scrolls, so the glint can be repeated in place.
PINNED = not QUIET and shutil.get_terminal_size().lines >= 20


def paint(color, text):
    return f"\x1b[{color}m{text}\x1b[0m"


def banner():
    """Clears the screen and plays the crystal of banner.txt, one line at a time."""
    if QUIET:
        return
    print("\x1b[2J\x1b[H")
    for line in BANNER:
        print(line, flush=True)
        time.sleep(0.04)
    print("\x1b[13r\x1b[13;1H" if PINNED else "\n", end="")
    print("  " + paint(GRAY, MESSAGES["title"]) + "\n")


def ask(prompt):
    """Reads an answer, repeating the glint every few seconds until there is one."""
    print(prompt, end="", flush=True)
    while PINNED and not select.select([sys.stdin], [], [], 4)[0]:
        for frame in BANNER[10:]:
            print(f"\x1b7\x1b[12;1H{frame}\x1b8", end="", flush=True)
            time.sleep(0.04)
    return input()


def step(key, action, detail=""):
    """Runs an action behind an animated line, which ends with its outcome."""
    if QUIET:
        return action()
    for frame in "·•●•" * 2:
        print(f"\r  {paint(BLUE, frame)} {MESSAGES[key]}", end="", flush=True)
        time.sleep(0.06)
    try:
        result = action()
    except BaseException:
        print(f"\r  {paint(RED, '×')} {MESSAGES[key]}")
        raise
    print(f"\r  {paint(GREEN, '√')} {MESSAGES[key]}" + (f"\n    {paint(GRAY, '└ ' + detail)}" if detail else ""))
    return result


def show(key, color, detail=""):
    """Shows a message and, when it has a question, returns whether the answer was yes."""
    if QUIET:
        print(key, detail)
        return False
    print("\n" + textwrap.indent(paint(color, textwrap.fill(MESSAGES[key], 74)), "  "))
    if detail:
        print("  " + paint(GRAY, detail))
    question = MESSAGES.get(f"{key}?")
    try:
        if question:
            answer = ask(f"\n  {paint(BLUE, '>')} {question} {paint(GRAY, '(' + MESSAGES['choice'] + ')')} ")
            print()
            return not answer.strip().lower().startswith("n")
        if key != "cancelled":
            ask("\n  " + paint(GRAY, MESSAGES["exit"]) + " ")
    except (EOFError, KeyboardInterrupt):
        print()
    return False


def is_running():
    """Dalamud reads its files only when the game starts, and writes its settings over whatever is there."""
    for process in Path("/proc").glob("[0-9]*/comm"):
        try:
            if process.read_text(errors="replace").startswith("ffxiv_dx11"):
                return True
        except OSError:
            pass  # The process ended meanwhile.
    return False


def has_repository(config):
    repositories = config.get("ThirdRepoList") or []
    if isinstance(repositories, dict):
        repositories = repositories["$values"]
    return any(item["Url"] == REPOSITORY and item["IsEnabled"] is True for item in repositories)


def add_repository(text):
    if has_repository(json.loads(text.decode("utf-8-sig"))):
        return text
    entry = json.dumps({"$type": ENTRY_TYPE, "Url": REPOSITORY, "IsEnabled": True}).encode()
    disabled = re.search(rb'\{[^{}]*"Url"\s*:\s*"' + re.escape(REPOSITORY.encode()) + rb'"[^{}]*\}', text)
    values = re.search(rb'"ThirdRepoList"\s*:\s*(\{\s*"\$type"\s*:\s*"[^"]*"\s*,\s*"\$values"\s*:\s*)?\[(?=\s*(\])?)', text)
    if disabled:
        enabled = re.sub(rb'("IsEnabled"\s*:\s*)false', rb"\1true", disabled.group())
        result = text[:disabled.start()] + enabled + text[disabled.end():]
    elif values:
        result = text[:values.end()] + entry + (b"" if values.group(2) else b",") + text[values.end():]
    else:
        # Dalamud reads the type of an object only when it comes first.
        start = re.match(rb'(\xef\xbb\xbf)?\s*\{(\s*"\$type"\s*:\s*"[^"]*"\s*,)?', text).end()
        new = b'"ThirdRepoList":{"$type":"' + LIST_TYPE.encode() + b'","$values":[' + entry + b"]},"
        result = text[:start] + new + text[start:]
    if not has_repository(json.loads(result.decode("utf-8-sig"))):
        raise ValueError("ThirdRepoList")
    return result


def write(path, content):
    temporary = path.with_name(f".{path.name}.ffxives.tmp")
    try:
        with open(temporary, "wb") as file:
            file.write(content)
            file.flush()
            os.fsync(file.fileno())
        shutil.copymode(path, temporary)
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def installed_id(plugin):
    """The id Dalamud knows the installed plugin by, or None. It ties it to the user's collections."""
    for path in plugin.glob(f"*/{NAME}.json"):
        try:
            manifest = json.loads(path.read_text("utf-8-sig"))
            # Uninstalled from the game: Dalamud remembers that id as turned off.
            if not manifest.get("ScheduledForDeletion"):
                return str(uuid.UUID(manifest["WorkingPluginId"]))
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            pass  # Damaged: it is about to be replaced.
    return None


def prepare_plugin(staging, plugin):
    """Unpacks the plugin the way Dalamud's own installer leaves it, and returns its version."""
    with zipfile.ZipFile(next(HERE.glob(f"{NAME}-*.zip"))) as package:
        package.extractall(staging)
    path = staging / f"{NAME}.json"
    text = path.read_text("utf-8-sig")
    manifest = json.loads(text)
    version = manifest["AssemblyVersion"]
    if (manifest["InternalName"] != NAME or not re.fullmatch(r"\d+(\.\d+){3}", version)
            or not (staging / f"{NAME}.dll").is_file()):
        raise ValueError(f"{NAME}.json")
    # Where updates come from, and the id of this installation.
    manifest |= {"InstalledFromUrl": REPOSITORY, "WorkingPluginId": installed_id(plugin) or str(uuid.uuid4())}
    path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), "utf-8")
    return version


def install(config, undo):
    """Prepares one Dalamud, replacing the plugin when it is already there. Returns where the old one waits."""
    plugin = config.parent / "installedPlugins" / NAME
    original = config.read_bytes()
    updated = add_repository(original)
    # Beside installedPlugins: same disk, and out of what Dalamud scans.
    staging, old = (config.parent / f".{NAME}.ffxives.{name}" for name in ("tmp", "old"))
    for leftover in (staging, old):
        shutil.rmtree(leftover, ignore_errors=True)

    def restore():
        shutil.rmtree(plugin, ignore_errors=True)
        if old.exists():
            os.rename(old, plugin)

    def replace():
        if plugin.exists():
            os.rename(plugin, old)
        undo.append(restore)
        plugin.mkdir(parents=True)
        os.rename(staging, plugin / version)

    try:
        version = step("prepare", lambda: prepare_plugin(staging, plugin))
        if updated != original:
            shutil.copy2(config, config.with_name(f"{config.name}.ffxives.bak"))
            undo.append(lambda: write(config, original))
            step("updates", lambda: write(config, updated))
        step("copy", replace, f"v{version}")
    finally:
        shutil.rmtree(staging, ignore_errors=True)
    return old


def main():
    banner()
    home = Path.home()
    roots = {root.resolve() for root in (home / ".xlcore", home / ".var/app/dev.goats.xivlauncher/.xlcore") if root.is_dir()}
    if not roots:
        if show("missing", YELLOW):
            webbrowser.open(MESSAGES["launcher"])
        return 1
    configs = [path.resolve() for root in roots
               for path in [root / "dalamudConfig.json", root / "dalamudconfig.json"] if path.is_file()]
    if not configs:
        show("unused", YELLOW)
        return 1
    for config in configs:
        step("find", lambda: None, str(config.parent))
    while step("closed", is_running):
        if not show("running", YELLOW):
            show("cancelled", GRAY)
            return 1

    undo = []
    try:
        replaced = [install(config, undo) for config in configs]
    except (Exception, KeyboardInterrupt) as error:  # Whatever went wrong, the user gets their files back.
        for restore in reversed(undo):
            restore()
        show("failed", RED, f"{type(error).__name__}: {error}")
        return 1
    for old in replaced:
        shutil.rmtree(old, ignore_errors=True)
    if show("done", GREEN):
        webbrowser.open(MESSAGES["guide"])
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    finally:
        if PINNED:
            print("\x1b7\x1b[r\x1b8", end="", flush=True)
