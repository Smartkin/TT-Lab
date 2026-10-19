"""update_pins.py with made-up releases, listings and trees: nothing is asked of GitHub, uv or git."""
import hashlib
import io
import json
import os
import subprocess
import sys
import tarfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import fetch_tools  # noqa: E402
import update_pins  # noqa: E402

DIGEST = "c8e5dedccf62084d476894e88cd0451b57f1ed288e741eb3c1263010aaffc028"


def release(tag="v2.0.0", prerelease=False, assets=None, digest=True):
    if assets is None:
        assets = list(update_pins.PS2DEV_ASSETS.values())
    return {
        "tag_name": tag,
        "prerelease": prerelease,
        "assets": [{"name": name, "size": 1000 + index, "browser_download_url": f"https://github.com/ps2dev/ps2dev/releases/download/{tag}/{name}",
                    **({"digest": f"sha256:{DIGEST.upper()}"} if digest else {})} for index, name in enumerate(assets)],
    }


def opener_of(answer):
    def opener(request):
        return io.BytesIO(json.dumps(answer).encode())
    return opener


def empty_pins():
    return {"Decomp": {"Repository": "Smartkin/twinsanity-reversed", "Commit": "a" * 40, "TreeSha256": "1" * 64, "ContractVersion": 1, "Files": 3,
                       "Bytes": 30},
            "KnownCommits": [], "Toolchain": {"Version": "", "Assets": {}}, "Uv": {"Version": "", "Assets": {}}, "Python": {"Version": "3.14.6"},
            "Requirements": {}}


class ReleaseTests(unittest.TestCase):
    def test_a_releases_assets_are_pinned_by_their_size_and_digest(self):
        pins = update_pins.asset_pins(release(), update_pins.PS2DEV_ASSETS)

        self.assertEqual({"Linux", "Windows"}, set(pins))
        self.assertEqual({"Name": "ps2dev-ubuntu-latest.tar.gz", "Size": 1000, "Sha256": DIGEST,
                          "Url": "https://github.com/ps2dev/ps2dev/releases/download/v2.0.0/ps2dev-ubuntu-latest.tar.gz"}, pins["Linux"])

    def test_rolling_releases_and_prereleases_are_refused(self):
        with self.assertRaisesRegex(update_pins.PinError, "rolling prerelease"):
            update_pins.pin_ps2dev(empty_pins(), "latest", opener_of(release()))
        with self.assertRaisesRegex(update_pins.PinError, "prerelease"):
            update_pins.asset_pins(release(tag="latest", prerelease=True), update_pins.PS2DEV_ASSETS)

    def test_assets_without_a_digest_or_missing_are_refused(self):
        with self.assertRaisesRegex(update_pins.PinError, "no SHA-256 digest"):
            update_pins.asset_pins(release(digest=False), update_pins.PS2DEV_ASSETS)
        with self.assertRaisesRegex(update_pins.PinError, "has no ps2dev-windows-latest.tar.gz"):
            update_pins.asset_pins(release(assets=["ps2dev-ubuntu-latest.tar.gz"]), update_pins.PS2DEV_ASSETS)

    def test_ps2dev_and_uv_go_into_their_pins(self):
        pins = empty_pins()

        update_pins.pin_ps2dev(pins, "v2.0.0", opener_of(release()))
        update_pins.pin_uv(pins, "0.13.1", opener_of(release(tag="0.13.1", assets=list(update_pins.UV_ASSETS.values()))))

        self.assertEqual("v2.0.0", pins["Toolchain"]["Version"])
        self.assertEqual("uv-x86_64-pc-windows-msvc.zip", pins["Uv"]["Assets"]["Windows"]["Name"])


class PythonTests(unittest.TestCase):
    LISTING = ("cpython-3.14.8-linux-x86_64-gnu                   <download available>\n"
               "cpython-3.14.6-linux-x86_64-gnu                   <download available>\n"
               "cpython-3.14.6-windows-x86_64-none                <download available>\n"
               "cpython-3.14.6+freethreaded-linux-x86_64-gnu      <download available>\n")

    def run_listing(self, listing):
        def run(command, **kwargs):
            self.assertEqual(["uv", "python", "list", "--only-downloads", "--all-versions", "--all-platforms"], command)
            self.assertEqual("1", kwargs["env"]["UV_NO_CONFIG"])
            return subprocess.CompletedProcess(command, 0, stdout=listing)
        return run

    def test_a_python_uv_installs_on_both_systems_is_pinned(self):
        pins = empty_pins()
        update_pins.pin_python(pins, "3.14.6", "uv", self.run_listing(self.LISTING))
        self.assertEqual("3.14.6", pins["Python"]["Version"])

    def test_a_python_missing_on_a_system_or_inexact_is_refused(self):
        with self.assertRaisesRegex(update_pins.PinError, "cpython-3.14.8-windows-x86_64-none"):
            update_pins.pin_python(empty_pins(), "3.14.8", "uv", self.run_listing(self.LISTING))
        with self.assertRaisesRegex(update_pins.PinError, "exact version"):
            update_pins.pin_python(empty_pins(), "3.14", "uv", self.run_listing(self.LISTING))


class DecompTests(unittest.TestCase):
    FILES = [("README.md", b"# A made-up decomp\n"), ("requirements.txt", b"ninja\n"),
             ("src/main.cpp", b"extern \"C\"\n{\n    const u32 g_TtLabDevVersion = 2;\n}\n")]

    def test_the_contract_version_is_read_from_main_cpp(self):
        self.assertEqual(1, update_pins.contract_version("const u32 g_TtLabDevVersion = 1;"))
        with self.assertRaisesRegex(update_pins.PinError, "tt-lab branch"):
            update_pins.contract_version("int main() {}")

    def test_a_commits_pin_has_its_tree_hash_files_and_contract(self):
        pin = update_pins.decomp_pin("Smartkin/twinsanity-reversed", "b" * 40, self.FILES)

        self.assertEqual(fetch_tools.tree_hash(self.FILES), pin["TreeSha256"])
        self.assertEqual(2, pin["ContractVersion"])
        self.assertEqual(3, pin["Files"])
        self.assertEqual(sum(len(content) for _, content in self.FILES), pin["Bytes"])

    def test_the_replaced_pin_goes_first_into_the_known_commits(self):
        pins = empty_pins()
        old = pins["Decomp"]
        pins["KnownCommits"] = [{"Commit": "c" * 40}, {"Commit": "b" * 40}]

        update_pins.replace_decomp(pins, {"Commit": "b" * 40})

        self.assertEqual("b" * 40, pins["Decomp"]["Commit"])
        self.assertEqual([old["Commit"], "c" * 40], [pin["Commit"] for pin in pins["KnownCommits"]])
        # Pinned again, nothing moves
        update_pins.replace_decomp(pins, {"Commit": "b" * 40})
        self.assertEqual([old["Commit"], "c" * 40], [pin["Commit"] for pin in pins["KnownCommits"]])

    def test_git_archives_files_are_read_and_links_refused(self):
        def tar(entries):
            data = io.BytesIO()
            with tarfile.open(fileobj=data, mode="w") as archive:
                for name, content in entries:
                    info = tarfile.TarInfo(name)
                    if content is None:
                        info.type = tarfile.SYMTYPE
                        info.linkname = "README.md"
                        archive.addfile(info)
                    else:
                        info.size = len(content)
                        archive.addfile(info, io.BytesIO(content))
            return data.getvalue()

        self.assertEqual(self.FILES, update_pins.archive_files(tar(self.FILES)))
        with self.assertRaisesRegex(update_pins.PinError, "is a link"):
            update_pins.archive_files(tar(self.FILES + [("link", None)]))

    def test_a_commit_is_pinned_with_its_lock(self):
        archive = io.BytesIO()
        with tarfile.open(fileobj=archive, mode="w") as tar:
            for name, content in self.FILES:
                info = tarfile.TarInfo(name)
                info.size = len(content)
                tar.addfile(info, io.BytesIO(content))
        commands = []

        def run(command, **kwargs):
            commands.append(command)
            if command[3:5] == ["rev-parse", "--verify"]:
                return subprocess.CompletedProcess(command, 0, stdout="d" * 40 + "\n")
            if command[3] == "archive":
                return subprocess.CompletedProcess(command, 0, stdout=archive.getvalue())
            self.assertEqual(["uv", "pip", "compile", "--universal", "--generate-hashes", "--python-version", "3.14", "requirements.txt"], command[:8])
            with open(os.path.join(kwargs["cwd"], "requirements.txt"), "rb") as file:
                self.assertEqual(b"ninja\n", file.read())
            with open(os.path.join(kwargs["cwd"], update_pins.LOCK_NAME), "wb") as file:
                file.write(b"ninja==1.13.2\n")
            return subprocess.CompletedProcess(command, 0, stdout=b"")

        pins = empty_pins()
        new, lock = update_pins.pin_decomp(pins, "/clone", "tt-lab", "uv", run)

        self.assertEqual(["git", "-C", "/clone", "rev-parse", "--verify", "tt-lab^{commit}"], commands[0])
        self.assertEqual("d" * 40, new["Commit"])
        self.assertEqual(b"ninja==1.13.2\n", lock)
        self.assertEqual(hashlib.sha256(lock).hexdigest(), pins["Requirements"]["Sha256"])
        self.assertEqual(hashlib.sha256(b"ninja\n").hexdigest(), pins["Requirements"]["RequirementsSha256"])
        self.assertEqual("a" * 40, pins["KnownCommits"][0]["Commit"])


if __name__ == "__main__":
    unittest.main()
