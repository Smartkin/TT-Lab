#!/usr/bin/env python3
"""Makes TT Lab.Core/Tools/Xbox/XboxCutscenePatch.json, the recorded cutscenes' fixes TT Lab patches into the Xbox releases'
default.xbe (XboxCutscenePatch.cs), of cutscenes_xbox.s: assembled and linked with GNU binutils for x86 (as, ld, objdump) once per
release, at the release's addresses. Run it while developing TT Lab after changing cutscenes_xbox.s, never in CI (it needs the game's
executables).

    make_xbox_cutscene_patch.py --pal <PAL disc>/default.xbe --ntsc <NTSC disc>/default.xbe [--binutils-prefix x86_64-linux-gnu-]

The video controller's functions (PAL 0x1f29c0-0x1f6fd0) are the same code in the NTSC release 0x110 further, but for call targets and
data addresses; so is the never called SetWobble command's ParseTokens the code goes into (the same as the PS2 releases', none of the
commands' ParseTokens is called), 0xe0 further. Every function the code calls outside the controller is read from a call of the
controller's and checked to be the PAL one's code, the music's pointer from MusicSlotPrepared's first instructions, Update's table of
jumps from its jump. Every site has to be what the PAL release has there (but for call targets and data addresses) and cover whole
instructions. The data has, per release, the certificate's regions and version it's told by, where its .text is and the bytes replaced
there (the retail ones and the patched ones); TT Lab gives the patched section its digest again.
"""
import argparse
import hashlib
import json
import os
import re
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPOSITORY = os.path.dirname(os.path.dirname(HERE))
OUTPUT = os.path.join(REPOSITORY, "TT Lab.Core", "Tools", "Xbox", "XboxCutscenePatch.json")
SOURCE = os.path.join(HERE, "cutscenes_xbox.s")

# The releases: DiscRelease's ID and name, the certificate's regions and version, the controller's offset from PAL's and the cave's
RELEASES = [
    ("xbox-pal", "Xbox PAL", 4, 0x13080402, 0, 0),
    ("xbox-ntsc", "Xbox NTSC", 7, 1, 0x110, 0xE0),
]

# SetWobble's ParseTokens: only its vtable refers to it, only it to its jump tables after it
CAVE = (0x196E40, 0x197448)
CAVE_TABLES_END = 0x1975A0

# The controller's functions (PAL) and their lengths: what the sites are named after and the code calls
MODULE_FUNCTIONS = {
    "CutsceneReaderMissing": (0x1F29C0, 0x10),
    "QueueMovie": (0x1F2A70, 0xA9),
    "LoadCutscenePart": (0x1F2C80, 0xA7),
    "GiveBackInstances": (0x1F32C0, 0x8F),
    "ConstructCutscene": (0x1F4150, 0x56),
    "DestroyCutscene": (0x1F41B0, 0x5E),
    "QueueObjectMovie": (0x1F4F00, 0xF1),
    "StartReadCutscene": (0x1F5000, 0xEA),
    "CutscenePartRead": (0x1F50F0, 0xC7),
    "StopCutscene": (0x1F51C0, 0x4CC),
    "CutsceneReaderRead": (0x1F5B90, 0x46),
    "StopScriptMovie": (0x1F5C10, 0x73),
    "Update": (0x1F68B0, 0x2C),
}

# The functions outside the controller: the call of the controller's (PAL) they're read from, and their PAL code's length
CALLED = {
    "RotateAndTranslate": (0x1F4F2F, 0xD0),
    "MemoryAllocate": (0x1F4F62, 0x12),
    "MemoryFree": (0x1F5C40, 0x12),
    "PlayMusicRequest": (0x1F4FDE, 0x22F),
    "MusicSlotPrepared": (0x1F5011, 0x20),
    "PlayPreparedMusic": (0x1F5080, 0x5A),
    "FadeOutMusicSlot": (0x1F5C75, 0x62),
    "GetContextClock": (0x1F5131, 0x2B),
}

# MusicSlotPrepared's second instruction loads the music's pointer (mov ecx, [g_Music]), Update's fourth jumps by its table
# (jmp [eax*4 + table]), which has 6 entries
MUSIC_POINTER = (4, b"\x8B\x0D")
UPDATE_TABLE = (8, b"\xFF\x24\x85")
UPDATE_STATES = 6
# The sites that are data, not code
DATA_SITES = {"UpdateTable"}

ADDRESS = re.compile(r"0x([0-9a-f]+)")


class Xbe:
    def __init__(self, path):
        with open(path, "rb") as file:
            self.data = file.read()
        if self.data[:4] != b"XBEH":
            raise SystemExit(f"{path} isn't an XBE")
        self.base, = struct.unpack_from("<I", self.data, 0x104)
        certificate, count, headers = struct.unpack_from("<I", self.data, 0x118)[0], *struct.unpack_from("<II", self.data, 0x11C)
        self.regions, self.version = struct.unpack_from("<I", self.data, certificate - self.base + 0xA0)[0], \
            struct.unpack_from("<I", self.data, certificate - self.base + 0xAC)[0]
        self.sections = {}
        for index in range(count):
            header = headers - self.base + index * 0x38
            _, address, _, offset, size, name = struct.unpack_from("<IIIIII", self.data, header)
            name = self.data[name - self.base:self.data.index(b"\0", name - self.base)].decode()
            self.sections[name] = (address, offset, size, self.data[header + 0x24:header + 0x38])

    def offset(self, address):
        for section_address, offset, size, _ in self.sections.values():
            if section_address <= address < section_address + size:
                return address - section_address + offset
        raise SystemExit(f"0x{address:X} isn't in the XBE's sections")

    def read(self, address, length):
        return self.data[self.offset(address):self.offset(address) + length]

    def word(self, address):
        return struct.unpack("<I", self.read(address, 4))[0]

    def text(self):
        address, offset, size, digest = self.sections[".text"]
        return address, offset, self.data[offset:offset + size], digest


def digest(section):
    return hashlib.sha1(struct.pack("<I", len(section)) + section).digest()


class Disassembler:
    def __init__(self, prefix, folder):
        self.prefix = prefix
        self.folder = folder
        self.files = {}

    def tool(self, name):
        return self.prefix + name

    def instructions(self, xbe, address, length):
        """(address, normalized text) of every instruction from the address, linearly"""
        text_address, _, text, _ = xbe.text()
        key = id(xbe)
        if key not in self.files:
            path = os.path.join(self.folder, f"text{len(self.files)}.bin")
            with open(path, "wb") as file:
                file.write(text)
            self.files[key] = path
        output = subprocess.run([self.tool("objdump"), "-D", "-b", "binary", "-m", "i386", "-M", "intel", "--no-show-raw-insn",
                                 f"--adjust-vma=0x{text_address:X}", f"--start-address=0x{address:X}",
                                 f"--stop-address=0x{address + length:X}", self.files[key]],
                                check=True, capture_output=True, text=True).stdout
        result = []
        for line in output.splitlines():
            match = re.match(r"^\s*([0-9a-f]+):\t(.*)$", line)
            if match:
                result.append((int(match.group(1), 16), normalize(match.group(2), address, length)))
        return result


def normalize(text, start, length):
    """An instruction without what differs between the releases: addresses in the image, branches into the code by their place there"""
    def replace(match):
        value = int(match.group(1), 16)
        if start <= value < start + length:
            return f"L{value - start:X}"
        return "A" if 0x10000 <= value < 0x600000 else match.group(0)

    return ADDRESS.sub(replace, text.split("#")[0].strip())


def same_code(disassembler, pal, release, address, length, other):
    a = [text for _, text in disassembler.instructions(pal, address, length)]
    b = [text for _, text in disassembler.instructions(release, other, length)]
    return a == b


def call_target(xbe, address):
    data = xbe.read(address, 5)
    if data[0] != 0xE8:
        raise SystemExit(f"0x{address:X} isn't a call ({data.hex()})")
    return (address + 5 + struct.unpack("<i", data[1:])[0]) & 0xFFFFFFFF


def resolve(disassembler, pal, release, module_offset):
    symbols = {}
    for name, (address, length) in MODULE_FUNCTIONS.items():
        if not same_code(disassembler, pal, release, address, length, address + module_offset):
            raise SystemExit(f"{name} at 0x{address + module_offset:X} isn't the PAL release's code")
        symbols[name] = address + module_offset

    for name, (call, length) in CALLED.items():
        pal_target = call_target(pal, call)
        target = call_target(release, call + module_offset)
        if not same_code(disassembler, pal, release, pal_target, length, target):
            raise SystemExit(f"{name} at 0x{target:X} isn't the PAL release's code")
        symbols[name] = target

    at, opcode = MUSIC_POINTER
    loaded = release.read(symbols["MusicSlotPrepared"] + at, len(opcode) + 4)
    if loaded[:len(opcode)] != opcode:
        raise SystemExit(f"MusicSlotPrepared doesn't load the music's pointer ({loaded.hex()})")
    symbols["G_MUSIC"] = struct.unpack("<I", loaded[len(opcode):])[0]

    at, opcode = UPDATE_TABLE
    jump = release.read(symbols["Update"] + at, len(opcode) + 4)
    if jump[:len(opcode)] != opcode:
        raise SystemExit(f"Update doesn't jump by a table ({jump.hex()})")
    table = struct.unpack("<I", jump[len(opcode):])[0]
    pal_table = struct.unpack("<I", pal.read(MODULE_FUNCTIONS["Update"][0] + at + len(opcode), 4))[0]
    for state in range(UPDATE_STATES):
        if release.word(table + state * 4) - module_offset != pal.word(pal_table + state * 4):
            raise SystemExit(f"Update's table of jumps at 0x{table:X} isn't the PAL release's")
    symbols["UpdateTable"] = table
    return symbols


def check_cave(disassembler, pal, release, cave_offset):
    start, end = CAVE[0] + cave_offset, CAVE[1] + cave_offset
    if not same_code(disassembler, pal, release, CAVE[0], CAVE[1] - CAVE[0], start):
        raise SystemExit(f"SetWobble's ParseTokens at 0x{start:X} isn't the PAL release's code")
    # No branch or call into it from anywhere but itself, one pointer to it in the data (its vtable's)
    text_address, _, text, _ = release.text()
    own = range(start, CAVE_TABLES_END + cave_offset)
    for index in range(len(text) - 6):
        here = text_address + index
        if here in own:
            continue
        if text[index] in (0xE8, 0xE9):
            target = here + 5 + struct.unpack_from("<i", text, index + 1)[0]
        elif text[index] == 0x0F and 0x80 <= text[index + 1] <= 0x8F:
            target = here + 6 + struct.unpack_from("<i", text, index + 2)[0]
        else:
            continue
        if start <= target < end:
            raise SystemExit(f"0x{here:X} may branch into SetWobble's ParseTokens (0x{target:X})")
    pointers = []
    for name in (".rdata", ".data"):
        address, offset, size, _ = release.sections[name]
        for index in range(0, size - 3, 4):
            value, = struct.unpack_from("<I", release.data, offset + index)
            if start <= value < end:
                pointers.append((address + index, value))
    if len(pointers) != 1 or pointers[0][1] != start:
        raise SystemExit(f"SetWobble's ParseTokens has other pointers to it: {[(hex(a), hex(v)) for a, v in pointers]}")
    return start, end


def site_sections(prefix, object_path):
    output = subprocess.run([prefix + "readelf", "-SW", object_path], check=True, capture_output=True, text=True).stdout
    return sorted({part for line in output.splitlines() for part in line.split() if part.startswith(".site.")})


def sections_of(elf):
    """The allocated sections of a linked ELF32: name to (address, bytes)"""
    shoff, = struct.unpack_from("<I", elf, 0x20)
    shentsize, shnum, shstrndx = struct.unpack_from("<HHH", elf, 0x2E)
    headers = [struct.unpack_from("<IIIIIIIIII", elf, shoff + i * shentsize) for i in range(shnum)]
    names = headers[shstrndx]
    result = {}
    for name, kind, flags, address, offset, size, *_ in headers:
        if flags & 2 and kind == 1 and size:
            end = elf.index(b"\0", names[4] + name)
            result[elf[names[4] + name:end].decode()] = (address, elf[offset:offset + size])
    return result


def build(prefix, symbols, cave, folder):
    obj = os.path.join(folder, "cutscenes_xbox.o")
    subprocess.run([prefix + "as", "--32", "-o", obj, SOURCE], check=True)
    lines = ["SECTIONS", "{", f"  .cave 0x{cave[0]:X} : {{ *(.cave) }}"]
    for section in site_sections(prefix, obj):
        _, function, offset = section.split(".")[1:]
        lines.append(f"  {section} 0x{symbols[function] + int(offset, 16):X} : {{ *({section}) }}")
    lines += ["  /DISCARD/ : { *(*) }", "}"]
    script = os.path.join(folder, "patch.ld")
    with open(script, "w") as file:
        file.write("\n".join(lines) + "\n")
    linked = os.path.join(folder, "patch.elf")
    definitions = [f"--defsym={name}=0x{address:X}" for name, address in symbols.items()]
    subprocess.run([prefix + "ld", "-m", "elf_i386", "-T", script, "-o", linked, *definitions, obj], check=True)
    with open(linked, "rb") as file:
        return file.read()


def patch_release(disassembler, pal, release, regions, version, module_offset, cave_offset, prefix):
    if (release.regions, release.version) != (regions, version):
        raise SystemExit(f"The XBE's certificate is regions {release.regions:X} version {release.version:X8}, not {regions:X} {version:X8}")
    text_address, text_offset, text, stored = release.text()
    if digest(text) != stored:
        raise SystemExit("The XBE's .text isn't what its digest says: a modified executable?")
    symbols = resolve(disassembler, pal, release, module_offset)
    cave = check_cave(disassembler, pal, release, cave_offset)
    with tempfile.TemporaryDirectory() as folder:
        linked = build(prefix, symbols, cave, folder)

    patches = []
    for name, (address, code) in sorted(sections_of(linked).items(), key=lambda item: item[1][0]):
        if name == ".cave":
            if address + len(code) > cave[1]:
                raise SystemExit(f"The code is 0x{len(code):X} bytes, the cave 0x{cave[1] - cave[0]:X}")
        else:
            function = name.split(".")[2]
            if function not in DATA_SITES:
                boundaries = {here for here, _ in disassembler.instructions(release, symbols[function], MODULE_FUNCTIONS[function][1])}
                boundaries.add(symbols[function] + MODULE_FUNCTIONS[function][1])
                if address not in boundaries or address + len(code) not in boundaries:
                    raise SystemExit(f"{name} at 0x{address:X} doesn't cover whole instructions")
        at = address - text_address
        if at < 0 or at + len(code) > len(text):
            raise SystemExit(f"{name} at 0x{address:X} isn't in .text")
        patches.append((address, bytes(text[at:at + len(code)]), code))
    return {"Address": text_address, "Offset": text_offset, "Size": len(text), "Patches": patches}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--pal", required=True)
    parser.add_argument("--ntsc", required=True)
    parser.add_argument("--binutils-prefix", default="", help="the prefix of binutils for x86 (as, ld, objdump, readelf)")
    parser.add_argument("--out", default=OUTPUT)
    arguments = parser.parse_args()
    executables = {"xbox-pal": Xbe(arguments.pal), "xbox-ntsc": Xbe(arguments.ntsc)}

    releases = []
    with tempfile.TemporaryDirectory() as folder:
        disassembler = Disassembler(arguments.binutils_prefix, folder)
        for release_id, name, regions, version, module_offset, cave_offset in RELEASES:
            try:
                made = patch_release(disassembler, executables["xbox-pal"], executables[release_id], regions, version, module_offset,
                                     cave_offset, arguments.binutils_prefix)
            except SystemExit as exit:
                raise SystemExit(f"{name}: {exit}")
            releases.append((release_id, name, regions, version, made))
            print(f"{name}: {len(made['Patches'])} sites, {sum(len(code) for _, _, code in made['Patches'])} bytes")

    # A site a line: address, the retail bytes, the patched ones
    lines = ["{", '  "Format": 1,', '  "Source": "scripts/cutscene_patch/cutscenes_xbox.s",', '  "Releases": [']
    for index, (release_id, name, regions, version, made) in enumerate(releases):
        lines += ["    {", f'      "Release": "{release_id}",', f'      "Name": "{name}",', f'      "Regions": "{regions:08X}",',
                  f'      "Version": "{version:08X}",', '      "Section": ".text",', f'      "Address": "{made["Address"]:08X}",',
                  f'      "Offset": "{made["Offset"]:08X}",', f'      "Size": "{made["Size"]:08X}",', '      "Patches": [']
        patches = made["Patches"]
        lines += [f'        {json.dumps([f"{address:08X}", old.hex().upper(), new.hex().upper()])}{"," if i + 1 < len(patches) else ""}'
                  for i, (address, old, new) in enumerate(patches)]
        lines += ["      ]", "    }" + ("," if index + 1 < len(releases) else "")]
    lines += ["  ]", "}"]
    with open(arguments.out, "w", newline="\n") as file:
        file.write("\n".join(lines) + "\n")
    print(f"Wrote {arguments.out}")


if __name__ == "__main__":
    main()
