#!/usr/bin/env python3
"""Downloads the tools TT Lab ships next to its executable: the twinstudio tools (twinmusic, twinpss) of a release, and the decomp's
sources at the commit TT Lab pins.

Usage: fetch_tools.py [--os Windows|Linux] [--tool <name>] [--decomp] [--out <folder>] [--version <tag>]

--os fetches each twinstudio tool's zip of the release into <out>/<tool>/, which is where TT Lab looks for them (tools next to its
executable), --tool only that tool's (the converter ships twinpss alone). --decomp fetches the pinned commit of the decomp (TT Lab.Core/Tools/Engine/engine-pins.json) from GitHub into
<out>/decomp/<commit>/ and checks its tree hash: GitHub's archives aren't the same bytes every time, their files are. The default <out>,
TT Lab/tools, is git-ignored and copied to TT Lab's build output (TT Lab.csproj), where TT Lab looks for the shipped tree.
"""
import argparse
import copy
import hashlib
import io
import json
import os
import shutil
import stat
import sys
import tarfile
import urllib.request
import zipfile

REPO = "Smartkin/twinstudio"
TOOLS = ("twinmusic", "twinpss")
OS_NAMES = {"windows": "windows-latest", "linux": "ubuntu-latest"}

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ENGINE_FOLDER = os.path.join(ROOT, "TT Lab.Core", "Tools", "Engine")
PINS_PATH = os.path.join(ENGINE_FOLDER, "engine-pins.json")
# More than the decomp's sources will ever be: a codeload answer past it isn't them
MOST_DECOMP_BYTES = 256 << 20
USER_AGENT = "TT-Lab-fetch-tools"


def asset_url(version, name):
    if version == "latest":
        return f"https://github.com/{REPO}/releases/latest/download/{name}"
    return f"https://github.com/{REPO}/releases/download/{version}/{name}"


def fetch(tool, os_name, version, out):
    name = f"{tool}-{OS_NAMES[os_name]}.zip"
    url = asset_url(version, name)
    print(f"Downloading {url}")
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(request) as response:
        data = response.read()

    folder = os.path.join(out, tool)
    os.makedirs(folder, exist_ok=True)
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        archive.extractall(folder)
        # Python doesn't keep the executable bit the zip has
        if os_name != "windows":
            for info in archive.infolist():
                mode = (info.external_attr >> 16) & 0o777
                path = os.path.join(folder, info.filename)
                if info.is_dir() or not os.path.isfile(path):
                    continue
                if mode & stat.S_IXUSR or os.path.basename(path) == tool:
                    os.chmod(path, os.stat(path).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)

    print(f"{tool} is in {folder}")


def load_pins(path=PINS_PATH):
    with open(path, encoding="utf-8") as file:
        return json.load(file)


def tree_hash(files):
    """The decomp's tree hash (EngineTools.TreeSha256 in TT Lab.Core): the SHA-256 of sha256sum's lines of every file, "<sha256>  <path>\\n",
    sorted by path (UTF-8, byte by byte, which Python's order of str is), each file's bytes hashed as they are. files: (path, bytes) pairs, the
    paths relative with '/'"""
    lines = sorted((path, hashlib.sha256(content).hexdigest()) for path, content in files)
    text = "".join(f"{digest}  {path}\n" for path, digest in lines)
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def folder_files(folder):
    """Every file under the folder, (path relative with '/', bytes)"""
    for parent, folders, names in os.walk(folder):
        folders.sort()
        for name in sorted(names):
            path = os.path.join(parent, name)
            with open(path, "rb") as file:
                yield os.path.relpath(path, folder).replace(os.sep, "/"), file.read()


def tree_hash_of_folder(folder):
    return tree_hash(folder_files(folder))


def extract_tree(data, destination):
    """A tar.gz of the decomp's files into a folder that isn't there yet, without the archive's single top folder (GitHub's archives have
    the repository and commit as one): no links (the decomp has none), nothing outside the folder (tarfile's data filter)"""
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as archive:
        members = archive.getmembers()
        tops = {member.name.split("/", 1)[0] for member in members}
        if len(tops) != 1:
            raise ValueError(f"The archive has {len(tops)} top folders, GitHub's has one")

        top = tops.pop()
        kept = []
        for member in members:
            if member.name == top:
                continue
            if member.issym() or member.islnk():
                raise ValueError(f"{member.name} is a link, the decomp's sources have none")
            stripped = copy.copy(member)
            stripped.name = member.name[len(top) + 1:]
            kept.append(stripped)

        os.makedirs(destination)
        archive.extractall(destination, members=kept, filter="data")


def download(url, most_bytes=MOST_DECOMP_BYTES, opener=urllib.request.urlopen):
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    with opener(request) as response:
        data = response.read(most_bytes + 1)

    if len(data) > most_bytes:
        raise ValueError(f"{url} is more than {most_bytes} bytes, it isn't the decomp's sources")
    return data


def fetch_decomp(out, pins, opener=urllib.request.urlopen):
    """The pinned commit's tree into <out>/decomp/<commit>, checked by its tree hash; a folder there already that has it is kept"""
    decomp = pins["Decomp"]
    commit = decomp["Commit"]
    target = os.path.join(out, "decomp", commit)
    if os.path.isdir(target) and tree_hash_of_folder(target) == decomp["TreeSha256"]:
        print(f"The decomp's {commit} is in {target} already")
        return target

    url = f"https://codeload.github.com/{decomp['Repository']}/tar.gz/{commit}"
    print(f"Downloading {url}")
    data = download(url, opener=opener)
    partial = target + ".partial"
    shutil.rmtree(partial, ignore_errors=True)
    try:
        extract_tree(data, partial)
        actual = tree_hash_of_folder(partial)
        if actual != decomp["TreeSha256"]:
            raise ValueError(f"The decomp's {commit} from GitHub has the tree hash {actual}, TT Lab pins {decomp['TreeSha256']}")
        shutil.rmtree(target, ignore_errors=True)
        os.replace(partial, target)
    except BaseException:
        shutil.rmtree(partial, ignore_errors=True)
        raise

    print(f"The decomp's {commit} is in {target}")
    return target


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--os", help="Windows or Linux (GitHub's runner.os): fetch the twinstudio tools for it")
    parser.add_argument("--tool", choices=TOOLS, help="only this one of the twinstudio tools")
    parser.add_argument("--decomp", action="store_true", help="fetch the decomp's sources at the commit TT Lab pins")
    parser.add_argument("--out", default=os.path.join("TT Lab", "tools"), help="the tools folder, tools/ next to TT Lab")
    parser.add_argument("--version", default="latest", help="a twinstudio release tag, the latest release by default")
    args = parser.parse_args(argv)
    if not args.os and not args.decomp:
        parser.error("nothing to fetch: give --os, --decomp or both")

    if args.os:
        os_name = args.os.lower()
        if os_name not in OS_NAMES:
            print(f"No twinstudio build for {args.os}", file=sys.stderr)
            return 1

        for tool in (args.tool,) if args.tool else TOOLS:
            fetch(tool, os_name, args.version, args.out)

    if args.decomp:
        fetch_decomp(args.out, load_pins())

    return 0


if __name__ == "__main__":
    sys.exit(main())
