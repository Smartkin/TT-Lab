#!/usr/bin/env python3
"""Updates the engine's pins, TT Lab.Core/Tools/Engine/engine-pins.json, and the decomp's requirements lock next to it
(decomp-requirements.lock). Run it while developing TT Lab, never in CI: it prints a summary of what changed for the commit message.

    update_pins.py --ps2dev <tag>                     ps2dev's toolchain release: its Linux and Windows archives, their sizes and SHA-256
                                                      (GitHub's digests); the rolling "latest" prerelease is refused
    update_pins.py --uv <version>                     uv's release, likewise
    update_pins.py --python <version>                 the Python uv installs, which the pinned uv has to list for both systems
                                                      (uv python list --only-downloads)
    update_pins.py --decomp <clone> [--commit <rev>]  the decomp's commit (the clone's tt-lab branch by default): its tree hash of
                                                      git archive, its contract version (g_TtLabDevVersion in src/main.cpp) and the lock
                                                      of its requirements.txt (uv pip compile --universal --generate-hashes); the pin it
                                                      replaces goes into KnownCommits

--python and --decomp run the pinned uv (the one --uv just pinned, else the pins'): --uv-exe or uv on the PATH when it's that version, else the
pinned release's archive for this system, downloaded into a temporary folder and checked by its size and SHA-256. The Pythons a uv lists and
the locks it writes go by its version, and TT Lab installs with the pinned one. After the toolchain's pin changes, run the decomp design's
real checks 2 and 5 on Linux and the online tests on Windows CI before a release.
"""
import argparse
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import stat
import tarfile
import tempfile
import urllib.request
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fetch_tools  # noqa: E402

PS2DEV_REPO = "ps2dev/ps2dev"
PS2DEV_ASSETS = {"Linux": "ps2dev-ubuntu-latest.tar.gz", "Windows": "ps2dev-windows-latest.tar.gz"}
UV_REPO = "astral-sh/uv"
UV_ASSETS = {"Linux": "uv-x86_64-unknown-linux-gnu.tar.gz", "Windows": "uv-x86_64-pc-windows-msvc.zip"}
# What uv calls the Python builds TT Lab installs on each system
PYTHON_KEYS = {"Linux": "cpython-{version}-linux-x86_64-gnu", "Windows": "cpython-{version}-windows-x86_64-none"}
LOCK_NAME = "decomp-requirements.lock"
LOCK_PATH = os.path.join(fetch_tools.ENGINE_FOLDER, LOCK_NAME)
MOST_RELEASE_BYTES = 8 << 20


class PinError(Exception):
    pass


def github_release(repo, tag, opener=urllib.request.urlopen):
    request = urllib.request.Request(f"https://api.github.com/repos/{repo}/releases/tags/{tag}",
                                     headers={"User-Agent": "TT-Lab-update-pins", "Accept": "application/vnd.github+json"})
    with opener(request) as response:
        return json.loads(response.read(MOST_RELEASE_BYTES))


def asset_pins(release, names):
    """The release's assets of each system as pins (name, address, size, SHA-256), refusing prereleases and assets without a digest"""
    tag = release.get("tag_name", "?")
    if tag == "latest" or release.get("prerelease"):
        raise PinError(f"{tag} is a prerelease: its assets get replaced in place, pin a tagged release")

    assets = {asset.get("name"): asset for asset in release.get("assets", [])}
    pins = {}
    for system, name in names.items():
        asset = assets.get(name)
        if asset is None:
            raise PinError(f"{tag} has no {name}")

        digest = asset.get("digest") or ""
        if not re.fullmatch(r"sha256:[0-9a-fA-F]{64}", digest):
            raise PinError(f"{tag}'s {name} has no SHA-256 digest, which TT Lab checks every download by")

        pins[system] = {"Name": name, "Url": asset["browser_download_url"], "Size": int(asset["size"]), "Sha256": digest[7:].lower()}

    return pins


def pin_ps2dev(pins, tag, opener=urllib.request.urlopen):
    if tag == "latest":
        raise PinError("latest is ps2dev's rolling prerelease, its assets get replaced in place: pin a tag (vX.Y.Z)")

    assets = asset_pins(github_release(PS2DEV_REPO, tag, opener), PS2DEV_ASSETS)
    pins["Toolchain"]["Version"] = tag
    pins["Toolchain"]["Assets"] = assets
    return f"ps2dev {tag}: " + ", ".join(f"{asset['Name']} {asset['Size']} B {asset['Sha256']}" for asset in assets.values())


def pin_uv(pins, version, opener=urllib.request.urlopen):
    assets = asset_pins(github_release(UV_REPO, version, opener), UV_ASSETS)
    pins["Uv"]["Version"] = version
    pins["Uv"]["Assets"] = assets
    return f"uv {version}: " + ", ".join(f"{asset['Name']} {asset['Size']} B {asset['Sha256']}" for asset in assets.values())


def uv_version(uv, run=subprocess.run):
    """The version uv --version prints ("uv 0.13.1 (...)"), None when it doesn't run or says something else"""
    try:
        output = run([uv, "--version"], capture_output=True, text=True, check=True, env=uv_environment()).stdout
    except (OSError, subprocess.CalledProcessError):
        return None
    match = re.match(r"uv (\S+)", output.strip())
    return match.group(1) if match else None


def pinned_uv(pins, uv, folder, run=subprocess.run, opener=urllib.request.urlopen, windows=os.name == "nt"):
    """The uv of the pins: the one given when it's of the pinned version, else the pinned release's archive for this system downloaded into the
    folder, checked by its size and SHA-256 like TT Lab's installer checks it, and its uv taken out"""
    version = pins["Uv"]["Version"]
    if uv and uv_version(uv, run) == version:
        return uv

    asset = pins["Uv"]["Assets"]["Windows" if windows else "Linux"]
    print(f"{uv} isn't uv {version}, the pinned one: downloading {asset['Url']}")
    request = urllib.request.Request(asset["Url"], headers={"User-Agent": "TT-Lab-update-pins"})
    try:
        with opener(request) as response:
            data = response.read(asset["Size"] + 1)
    except OSError as error:
        raise PinError(f"The pinned uv couldn't be downloaded from {asset['Url']}: {error}") from error
    if len(data) != asset["Size"] or hashlib.sha256(data).hexdigest() != asset["Sha256"].lower():
        raise PinError(f"{asset['Url']} isn't the {asset['Name']} the pins name: its size or SHA-256 is another")

    name = "uv.exe" if windows else "uv"
    if asset["Name"].endswith(".zip"):
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            members = [member for member in archive.namelist() if member.rsplit("/", 1)[-1] == name]
            content = archive.read(members[0]) if members else None
    else:
        with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as archive:
            members = [member for member in archive.getmembers() if member.isfile() and member.name.rsplit("/", 1)[-1] == name]
            content = archive.extractfile(members[0]).read() if members else None
    if content is None:
        raise PinError(f"{asset['Name']} has no {name}")

    path = os.path.join(folder, name)
    with open(path, "wb") as file:
        file.write(content)
    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
    return path


def uv_environment():
    environment = {name: value for name, value in os.environ.items() if not name.startswith("UV_")}
    environment["UV_NO_CONFIG"] = "1"
    return environment


def listed_pythons(text):
    """The keys of the Pythons uv python list printed (its first column)"""
    return {line.split()[0] for line in text.splitlines() if line.strip()}


def pin_python(pins, version, uv, run=subprocess.run):
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise PinError(f"{version} isn't an exact version: the venvs and the lock go by one")

    listing = run([uv, "python", "list", "--only-downloads", "--all-versions", "--all-platforms"], capture_output=True, text=True,
                  check=True, env=uv_environment()).stdout
    listed = listed_pythons(listing)
    missing = [key.format(version=version) for key in PYTHON_KEYS.values() if key.format(version=version) not in listed]
    if missing:
        raise PinError(f"uv doesn't list {', '.join(missing)}: pin a version this uv installs")

    pins["Python"]["Version"] = version
    return f"Python {version}"


def contract_version(main_cpp):
    match = re.search(r"\bg_TtLabDevVersion\s*=\s*(\d+)\s*;", main_cpp)
    if match is None:
        raise PinError("src/main.cpp has no g_TtLabDevVersion: it isn't a commit of the decomp's tt-lab branch")
    return int(match.group(1))


def archive_files(tar_bytes):
    """The files of a tar (git archive's) as (path, bytes), in its order; links are refused (the decomp has none)"""
    files = []
    with tarfile.open(fileobj=io.BytesIO(tar_bytes), mode="r:") as archive:
        for member in archive.getmembers():
            if member.issym() or member.islnk():
                raise PinError(f"{member.name} is a link, the decomp's tree hash has none")
            if member.isfile():
                files.append((member.name, archive.extractfile(member).read()))
    return files


def compile_lock(uv, requirements, python_version, run=subprocess.run):
    """uv pip compile's lock of the requirements, for every system (--universal) and with every file's hashes"""
    minor = ".".join(python_version.split(".")[:2])
    with tempfile.TemporaryDirectory() as folder:
        with open(os.path.join(folder, "requirements.txt"), "wb") as file:
            file.write(requirements)
        run([uv, "pip", "compile", "--universal", "--generate-hashes", "--python-version", minor, "requirements.txt", "-o", LOCK_NAME,
             "--custom-compile-command", "python scripts/update_pins.py --decomp <clone>"],
            cwd=folder, check=True, capture_output=True, env=uv_environment())
        with open(os.path.join(folder, LOCK_NAME), "rb") as file:
            return file.read()


def decomp_pin(repository, commit, files):
    by_path = dict(files)
    if "src/main.cpp" not in by_path or "requirements.txt" not in by_path:
        raise PinError("The commit has no src/main.cpp or requirements.txt: it isn't the decomp's")
    return {"Repository": repository, "Commit": commit, "TreeSha256": fetch_tools.tree_hash(files),
            "ContractVersion": contract_version(by_path["src/main.cpp"].decode("utf-8")), "Files": len(files),
            "Bytes": sum(len(content) for _, content in files)}


def replace_decomp(pins, new):
    """The new pin in place of the old, which goes first into KnownCommits (once, the new one never)"""
    old = pins["Decomp"]
    known = [pin for pin in pins.get("KnownCommits", []) if pin["Commit"] not in (old["Commit"], new["Commit"])]
    if old["Commit"] != new["Commit"]:
        known.insert(0, old)
    pins["Decomp"] = new
    pins["KnownCommits"] = known


def pin_decomp(pins, clone, rev, uv, run=subprocess.run):
    git = ["git", "-C", clone]
    commit = run(git + ["rev-parse", "--verify", f"{rev}^{{commit}}"], capture_output=True, text=True, check=True).stdout.strip()
    files = archive_files(run(git + ["archive", "--format=tar", commit], capture_output=True, check=True).stdout)
    new = decomp_pin(pins["Decomp"]["Repository"], commit, files)
    requirements = dict(files)["requirements.txt"]
    lock = compile_lock(uv, requirements, pins["Python"]["Version"], run)
    replace_decomp(pins, new)
    pins["Requirements"] = {"Lock": LOCK_NAME, "Sha256": hashlib.sha256(lock).hexdigest(),
                            "RequirementsSha256": hashlib.sha256(requirements).hexdigest()}
    return new, lock


def save_pins(pins, path=fetch_tools.PINS_PATH):
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(json.dumps(pins, indent=2) + "\n")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ps2dev", metavar="TAG", help="pin this ps2dev release")
    parser.add_argument("--uv", metavar="VERSION", help="pin this uv release")
    parser.add_argument("--python", metavar="VERSION", help="pin this Python (an exact version uv installs)")
    parser.add_argument("--decomp", metavar="CLONE", help="pin a commit of this decomp clone")
    parser.add_argument("--commit", default="tt-lab", help="the clone's commit to pin, its tt-lab branch by default")
    parser.add_argument("--uv-exe", default=shutil.which("uv") or "uv",
                        help="the uv that runs for --python and --decomp while it's the pinned version, which is downloaded otherwise")
    args = parser.parse_args(argv)
    if not (args.ps2dev or args.uv or args.python or args.decomp):
        parser.error("nothing to pin: give --ps2dev, --uv, --python or --decomp")

    pins = fetch_tools.load_pins()
    summary = []
    try:
        if args.ps2dev:
            summary.append(pin_ps2dev(pins, args.ps2dev))
        if args.uv:
            summary.append(pin_uv(pins, args.uv))
        if args.python or args.decomp:
            with tempfile.TemporaryDirectory() as folder:
                uv = pinned_uv(pins, args.uv_exe, folder)
                if args.python:
                    summary.append(pin_python(pins, args.python, uv))
                if args.decomp:
                    new, lock = pin_decomp(pins, args.decomp, args.commit, uv)
                    with open(LOCK_PATH, "wb") as file:
                        file.write(lock)
                    summary.append(f"The decomp's {new['Commit']}: contract version {new['ContractVersion']}, {new['Files']} files, {new['Bytes']} bytes, "
                                   f"tree hash {new['TreeSha256']}; lock {pins['Requirements']['Sha256']}")
    except PinError as error:
        print(error, file=sys.stderr)
        return 1

    save_pins(pins)
    print("\n".join(summary))
    return 0


if __name__ == "__main__":
    sys.exit(main())
