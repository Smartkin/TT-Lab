"""fetch_tools.py: the decomp's tree hash (the same as TT Lab.Core's EngineTools.TreeSha256), GitHub's archive of the pinned commit unpacked
and checked, and the pins file's shape. Nothing is downloaded: the archives are made here and handed over by a fake opener."""
import hashlib
import io
import json
import os
import re
import sys
import tarfile
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import fetch_tools  # noqa: E402

# TT Lab.Core.Tests' EngineToolsTests asserts the same hash of the same tree
MADE_UP_TREE = [
    ("README.md", b"# A made-up decomp\n"),
    ("src/game/a.cpp", b"int a = 1;\n"),
    ("src/game-b.cpp", b"int b;\n"),
    ("include/game/a.h", b"extern int a;\n"),
    ("tools/build.py", b'print("build")\n'),
]
MADE_UP_TREE_SHA256 = "460c689eee81efe24af24d77f5addba4fabcc7082fff220ed07134b962f356bd"
COMMIT = "0123456789abcdef0123456789abcdef01234567"


def tar_gz(entries, top=None, global_header=None):
    """A tar.gz of (name, bytes) files, ("name", None) folders and ("name", "->target") links, under a top folder when given"""
    data = io.BytesIO()
    pax = {"comment": global_header} if global_header else {}
    with tarfile.open(fileobj=data, mode="w:gz", format=tarfile.PAX_FORMAT, pax_headers=pax) as archive:
        if top:
            info = tarfile.TarInfo(top)
            info.type = tarfile.DIRTYPE
            archive.addfile(info)
        for name, content in entries:
            info = tarfile.TarInfo(f"{top}/{name}" if top else name)
            if content is None:
                info.type = tarfile.DIRTYPE
                archive.addfile(info)
            elif isinstance(content, str):
                info.type = tarfile.SYMTYPE
                info.linkname = content[2:]
                archive.addfile(info)
            else:
                info.size = len(content)
                archive.addfile(info, io.BytesIO(content))
    return data.getvalue()


class Opener:
    """urlopen standing for GitHub: the archive of the URLs it has, every request kept"""

    def __init__(self, served):
        self.served = served
        self.requested = []

    def __call__(self, request):
        url = request.full_url
        self.requested.append(url)
        if url not in self.served:
            raise OSError(f"404 {url}")
        return io.BytesIO(self.served[url])


def pins_of(tree_hash):
    return {"Decomp": {"Repository": "Smartkin/twinsanity-reversed", "Commit": COMMIT, "TreeSha256": tree_hash}}


class TreeHashTests(unittest.TestCase):
    def test_a_made_up_trees_hash_is_tt_labs(self):
        self.assertEqual(MADE_UP_TREE_SHA256, fetch_tools.tree_hash(MADE_UP_TREE))
        self.assertEqual(MADE_UP_TREE_SHA256, fetch_tools.tree_hash(reversed(MADE_UP_TREE)))

    def test_its_lines_are_sha256sums(self):
        lines = "".join(f"{hashlib.sha256(content).hexdigest()}  {path}\n" for path, content in sorted(MADE_UP_TREE))
        self.assertEqual(hashlib.sha256(lines.encode()).hexdigest(), fetch_tools.tree_hash(MADE_UP_TREE))
        # The whole path decides the order, not each folder: "game-b.cpp" before "game/a.cpp"
        self.assertLess(lines.index("src/game-b.cpp"), lines.index("src/game/a.cpp"))

    def test_a_folders_hash_is_its_files(self):
        with tempfile.TemporaryDirectory() as folder:
            for path, content in MADE_UP_TREE:
                os.makedirs(os.path.dirname(os.path.join(folder, path)), exist_ok=True)
                with open(os.path.join(folder, path), "wb") as file:
                    file.write(content)
            self.assertEqual(MADE_UP_TREE_SHA256, fetch_tools.tree_hash_of_folder(folder))


class FetchDecompTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.out = self.folder.name
        self.url = f"https://codeload.github.com/Smartkin/twinsanity-reversed/tar.gz/{COMMIT}"
        self.archive = tar_gz(MADE_UP_TREE, top=f"twinsanity-reversed-{COMMIT}", global_header=COMMIT)

    def tearDown(self):
        self.folder.cleanup()

    def test_githubs_archive_is_unpacked_without_its_top_folder_and_checked(self):
        opener = Opener({self.url: self.archive})

        target = fetch_tools.fetch_decomp(self.out, pins_of(MADE_UP_TREE_SHA256), opener)

        self.assertEqual(os.path.join(self.out, "decomp", COMMIT), target)
        self.assertEqual(MADE_UP_TREE_SHA256, fetch_tools.tree_hash_of_folder(target))
        self.assertFalse(os.path.exists(os.path.join(target, "pax_global_header")))
        # Fetched once
        fetch_tools.fetch_decomp(self.out, pins_of(MADE_UP_TREE_SHA256), opener)
        self.assertEqual([self.url], opener.requested)

    def test_a_tree_of_another_hash_is_refused_and_leaves_nothing(self):
        with self.assertRaisesRegex(ValueError, "tree hash"):
            fetch_tools.fetch_decomp(self.out, pins_of("0" * 64), Opener({self.url: self.archive}))
        self.assertEqual([], os.listdir(os.path.join(self.out, "decomp")))

    def test_links_escapes_and_several_top_folders_are_refused(self):
        for archive in (tar_gz([("a.txt", b"a"), ("b", "->a.txt")], top="top"),
                        tar_gz([("../escape.txt", b"x")], top="top"),
                        tar_gz([("one/a.txt", b"a"), ("two/b.txt", b"b")])):
            with self.subTest(), tempfile.TemporaryDirectory() as folder:
                with self.assertRaises((ValueError, tarfile.FilterError)):
                    fetch_tools.extract_tree(archive, os.path.join(folder, "tree"))
                self.assertFalse(os.path.exists(os.path.join(folder, "escape.txt")))

    def test_an_answer_past_the_limit_is_refused(self):
        with self.assertRaisesRegex(ValueError, "isn't the decomp's sources"):
            fetch_tools.download(self.url, 16, Opener({self.url: b"x" * 17}))

    def test_something_has_to_be_fetched(self):
        with self.assertRaises(SystemExit):
            fetch_tools.main([])

    def test_a_tool_can_be_fetched_alone(self):
        fetched = []
        original = fetch_tools.fetch
        fetch_tools.fetch = lambda tool, os_name, version, out: fetched.append(tool)
        try:
            self.assertEqual(0, fetch_tools.main(["--os", "Linux", "--tool", "twinpss", "--out", "tools"]))
            self.assertEqual(["twinpss"], fetched)
            fetched.clear()
            self.assertEqual(0, fetch_tools.main(["--os", "Linux", "--out", "tools"]))
            self.assertEqual(list(fetch_tools.TOOLS), fetched)
        finally:
            fetch_tools.fetch = original


class PinsFileTests(unittest.TestCase):
    """The pins TT Lab embeds: a 40 hex digit commit, 64 hex digit hashes, both systems' archives, never a rolling release, the lock pinned"""

    def test_the_pins_files_shape(self):
        pins = fetch_tools.load_pins()
        hex64 = re.compile(r"^[0-9a-f]{64}$")
        self.assertRegex(pins["Decomp"]["Commit"], r"^[0-9a-f]{40}$")
        for pin in [pins["Decomp"]] + pins["KnownCommits"]:
            self.assertRegex(pin["Commit"], r"^[0-9a-f]{40}$")
            self.assertRegex(pin["TreeSha256"], hex64)
            self.assertGreaterEqual(pin["ContractVersion"], 1)
        for release in (pins["Toolchain"], pins["Uv"]):
            self.assertNotIn("latest", release["Version"])
            self.assertEqual({"Linux", "Windows"}, set(release["Assets"]))
            for asset in release["Assets"].values():
                self.assertRegex(asset["Sha256"], hex64)
                self.assertGreater(asset["Size"], 0)
                self.assertTrue(asset["Url"].startswith("https://github.com/"))
                self.assertNotIn("/latest/", asset["Url"])
                self.assertTrue(asset["Url"].endswith("/" + asset["Name"]))
        self.assertRegex(pins["Python"]["Version"], r"^\d+\.\d+\.\d+$")
        with open(os.path.join(fetch_tools.ENGINE_FOLDER, pins["Requirements"]["Lock"]), "rb") as file:
            lock = file.read().replace(b"\r\n", b"\n")
        self.assertEqual(pins["Requirements"]["Sha256"], hashlib.sha256(lock).hexdigest())
        self.assertRegex(pins["Requirements"]["RequirementsSha256"], hex64)

    def test_the_pins_file_is_written_the_way_update_pins_writes_it(self):
        with open(fetch_tools.PINS_PATH, encoding="utf-8") as file:
            text = file.read()
        self.assertEqual(json.dumps(json.loads(text), indent=2) + "\n", text.replace("\r\n", "\n"))


if __name__ == "__main__":
    unittest.main()
