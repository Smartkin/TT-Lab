#!/usr/bin/env python3
"""Makes TT Lab.Core/Tools/Pcsx2/CutscenePatch.json, the recorded cutscenes' fixes TT Lab patches into the PS2 releases'
executables (CutscenePatch.cs), of cutscenes.s: assembled and linked with ps2dev's binutils once per release, at the release's
addresses. Run it while developing TT Lab after changing cutscenes.s, never in CI (it needs the game's executables).

    make_cutscene_patch.py --pal SLES_525.68 --ntsc200 SLUS_209.09 [--ps2dev /usr/local/ps2dev]

NTSC 1.00 gets none: its game stops a frame after a cutscene's camera is shown (ToggleCutsceneCamera's cutscene rig while a
cutscene plays, the retail executable too), so TT Lab builds no cutscenes for it. The cutscene module (PAL 0x29a068-0x29f620) is at a fixed offset in each NTSC release, the same code but for its calls and data
addresses; so is the never called SetWobble command's ParseTokens the code goes into (RETAIL_BUGS: no command's ParseTokens is
called). Every function the code calls outside the module is read from a call of the module's, and checked to be the PAL one's
code in the release. Every word replaced has to be what the PAL release has there (but for call targets and data addresses), and
the last word of the code keeps the executable's CRC (the XOR of its words) the retail one.
"""
import argparse
import json
import os
import struct
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPOSITORY = os.path.dirname(os.path.dirname(HERE))
OUTPUT = os.path.join(REPOSITORY, "TT Lab.Core", "Tools", "Pcsx2", "CutscenePatch.json")
SOURCE = os.path.join(HERE, "cutscenes.s")

LOAD_ADDRESS = 0x100000
LOAD_OFFSET = 0x1000

# The releases: GameRelease's name, the executable's CRC, the cutscene module's offset from PAL's and the commands' (the cave's)
RELEASES = [
    ("PAL 1.01", "pal", 0x1510E1D1, 0, 0),
    ("NTSC 2.00", "ntsc200", 0x8CFAB4EA, -0x858, -0x790),
]

MODULE = (0x29A068, 0x29F620)
# SetWobble's ParseTokens, 654 words: only its vtable refers to it
CAVE = (0x21BF48, 0x21C980)

# The module's functions (PAL), what the sites are named after and the code calls
MODULE_FUNCTIONS = {
    "StartReadCutscene": 0x29AA10,
    "LoadCutscenePart": 0x29ABB8,
    "StopCutscene": 0x29ACF8,
    "DestroyCutscene": 0x29DDB0,
    "ReadCutscene": 0x29E100,
    "LoadCutscene": 0x29E538,
    "CutsceneReaderMissing": 0x29E590,
    "QueueObjectMovie": 0x29E5F8,
    "QueueMovie": 0x29E790,
    "StopScriptMovie": 0x29EA38,
    "CutscenePartRead": 0x29EAC8,
    "StopCutsceneMusic": 0x29EBE8,
    "GiveBackInstances": 0x29ECF8,
    "UpdateReadyCutscene": 0x29EDE0,
    "ConstructCutscene": 0x29F580,
}

# The functions outside the module: the call of the module's (PAL) they're read from, and their PAL code's length
CALLED = {
    "RotateAndTranslate": (0x29E638, 0xE8),
    "MemoryAllocate": (0x29E680, 0x30),
    "PlayMusicRequest": (0x29E768, 0x2B0),
    "MusicSlotPrepared": (0x29AA34, 0x38),
    "PlayPreparedMusic": (0x29AA98, 0x70),
    "FadeOutMusicSlot": (0x29EBF4, 0x48),
    "GetContextClock": (0x29EB98, 0x38),
}
# StopMusic is called by PlayMusicRequest (its context slot's player stopped)
STOP_MUSIC_CALL = 0x1F4
STOP_MUSIC_LENGTH = 0x98


def word(data, address):
    return struct.unpack_from("<I", data, address - LOAD_ADDRESS + LOAD_OFFSET)[0]


def crc(data):
    value = 0
    for offset in range(0, len(data) - len(data) % 4, 4):
        value ^= struct.unpack_from("<I", data, offset)[0]
    return value


def loose(instruction):
    """An instruction without what differs between the releases: a jump's target, an immediate's half (hi/lo pairs, gp offsets)"""
    op = instruction >> 26
    if op in (2, 3):
        return instruction & 0xFC000000
    if op in (0x09, 0x0F, 0x20, 0x21, 0x23, 0x24, 0x25, 0x28, 0x29, 0x2B, 0x31, 0x39, 0x37, 0x3F, 0x1E, 0x1F):
        return instruction & 0xFFFF0000
    return instruction


def same_code(pal, release, start, end, offset):
    return all(loose(word(pal, address)) == loose(word(release, address + offset)) for address in range(start, end, 4))


def call_target(data, address):
    instruction = word(data, address)
    if instruction >> 26 != 3:
        raise SystemExit(f"0x{address:X} isn't a call (0x{instruction:08X})")
    return (address & 0xF0000000) | ((instruction & 0x3FFFFFF) << 2)


def resolve(pal, release, module_offset):
    symbols = {name: address + module_offset for name, address in MODULE_FUNCTIONS.items()}
    for name, (call, length) in CALLED.items():
        pal_target = call_target(pal, call)
        target = call_target(release, call + module_offset)
        if not same_code(pal, release, pal_target, pal_target + length, target - pal_target):
            raise SystemExit(f"{name} at 0x{target:X} isn't the PAL release's code")
        symbols[name] = target

    pal_stop = call_target(pal, call_target(pal, CALLED["PlayMusicRequest"][0]) + STOP_MUSIC_CALL)
    stop = call_target(release, symbols["PlayMusicRequest"] + STOP_MUSIC_CALL)
    if not same_code(pal, release, pal_stop, pal_stop + STOP_MUSIC_LENGTH, stop - pal_stop):
        raise SystemExit(f"StopMusic at 0x{stop:X} isn't the PAL release's code")
    symbols["StopMusic"] = stop
    # lw v0, g_Music(gp)
    first = word(release, symbols["MusicSlotPrepared"])
    if first & 0xFFFF0000 != 0x8F820000:
        raise SystemExit(f"MusicSlotPrepared doesn't start with g_Music's load (0x{first:08X})")
    music_gp = struct.unpack("<h", struct.pack("<H", first & 0xFFFF))[0]
    return symbols, music_gp


def tool(ps2dev, name):
    path = os.path.join(ps2dev, "ee", "bin", f"mips64r5900el-ps2-elf-{name}")
    if os.name == "nt":
        path += ".exe"
    if not os.path.exists(path):
        raise SystemExit(f"No {path}: give ps2dev's folder with --ps2dev")
    return path


def site_sections(object_path, ps2dev):
    output = subprocess.run([tool(ps2dev, "readelf"), "-SW", object_path], check=True, capture_output=True, text=True).stdout
    return sorted({part for line in output.splitlines() for part in line.split() if part.startswith(".site.")})


def sections_of(elf):
    """The allocated sections of a linked ELF32: (address, bytes)"""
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


def symbol(elf, wanted):
    shoff, = struct.unpack_from("<I", elf, 0x20)
    shentsize, shnum, _ = struct.unpack_from("<HHH", elf, 0x2E)
    headers = [struct.unpack_from("<IIIIIIIIII", elf, shoff + i * shentsize) for i in range(shnum)]
    for _, kind, _, _, offset, size, link, _, _, entsize in headers:
        if kind != 2:
            continue
        strings = headers[link][4]
        for index in range(size // entsize):
            name, value = struct.unpack_from("<II", elf, offset + index * entsize)
            end = elf.index(b"\0", strings + name)
            if elf[strings + name:end].decode() == wanted:
                return value
    raise SystemExit(f"The linked patch has no {wanted}")


def build(ps2dev, symbols, music_gp, folder):
    obj = os.path.join(folder, "cutscenes.o")
    subprocess.run([tool(ps2dev, "as"), "-EL", "-march=r5900", "-mabi=n32", "-mno-shared", "-G0", "-no-pad-sections",
                    f"--defsym=MUSIC_GP={music_gp}", "-o", obj, SOURCE], check=True)
    lines = ["SECTIONS", "{", f"  .cave 0x{CAVE[0] + symbols['_cave_offset']:X} : {{ *(.cave) }}"]
    for section in site_sections(obj, ps2dev):
        _, function, offset = section.split(".")[1:]
        address = symbols[function] + int(offset, 16)
        lines.append(f"  {section} 0x{address:X} : {{ *({section}) }}")
    lines += ["  /DISCARD/ : { *(*) }", "}"]
    script = os.path.join(folder, "patch.ld")
    with open(script, "w") as file:
        file.write("\n".join(lines) + "\n")
    linked = os.path.join(folder, "patch.elf")
    definitions = [f"--defsym={name}=0x{address:X}" for name, address in symbols.items() if not name.startswith("_")]
    subprocess.run([tool(ps2dev, "ld"), "-m", "elf32lr5900n32", "-T", script, "-o", linked, *definitions, obj], check=True)
    with open(linked, "rb") as file:
        return file.read()


def patch_release(pal, release, release_crc, module_offset, cave_offset, ps2dev):
    if crc(release) != release_crc:
        raise SystemExit(f"The executable's CRC is {crc(release):08X}, not {release_crc:08X}")
    if not same_code(pal, release, MODULE[0], MODULE[1], module_offset):
        raise SystemExit("The cutscene module isn't the PAL release's code")
    if not same_code(pal, release, CAVE[0], CAVE[1], cave_offset):
        raise SystemExit("SetWobble's ParseTokens isn't the PAL release's code")
    symbols, music_gp = resolve(pal, release, module_offset)
    symbols["_cave_offset"] = cave_offset
    with tempfile.TemporaryDirectory() as folder:
        linked = build(ps2dev, symbols, music_gp, folder)
    balance = symbol(linked, "CrcBalance")
    words = {}
    sections = sections_of(linked)
    cave_address, cave_code = sections[".cave"]
    if cave_address + len(cave_code) > CAVE[1] + cave_offset:
        raise SystemExit(f"The code is 0x{len(cave_code):X} bytes, the cave 0x{CAVE[1] - CAVE[0]:X}")
    for name, (address, data) in sections.items():
        for index in range(0, len(data), 4):
            here = address + index
            if name != ".cave":
                pal_here = here - module_offset
                if loose(word(pal, pal_here)) != loose(word(release, here)):
                    raise SystemExit(f"{name}: 0x{here:X} isn't the PAL release's instruction")
            words[here] = struct.unpack_from("<I", data, index)[0]
    changes = 0
    for address, new in words.items():
        if address != balance:
            changes ^= word(release, address) ^ new
    words[balance] = word(release, balance) ^ changes
    replaced = [(address, word(release, address), new) for address, new in sorted(words.items()) if word(release, address) != new]
    check = bytearray(release)
    for address, _, new in replaced:
        struct.pack_into("<I", check, address - LOAD_ADDRESS + LOAD_OFFSET, new)
    if crc(check) != release_crc:
        raise SystemExit("The patched executable's CRC isn't the retail one")
    return replaced


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--pal", required=True)
    parser.add_argument("--ntsc200", required=True)
    parser.add_argument("--ps2dev", default=os.environ.get("PS2DEV", "/usr/local/ps2dev"))
    parser.add_argument("--out", default=OUTPUT)
    arguments = parser.parse_args()
    executables = {}
    for key in ("pal", "ntsc200"):
        with open(getattr(arguments, key), "rb") as file:
            executables[key] = file.read()

    releases = []
    for name, key, release_crc, module_offset, cave_offset in RELEASES:
        try:
            replaced = patch_release(executables["pal"], executables[key], release_crc, module_offset, cave_offset, arguments.ps2dev)
        except SystemExit as exit:
            raise SystemExit(f"{name}: {exit}")
        releases.append({"Release": name, "Crc": f"{release_crc:08X}",
                         "Words": [[f"{address:08X}", f"{old:08X}", f"{new:08X}"] for address, old, new in replaced]})
        print(f"{name}: {len(replaced)} words")

    # A word a line: address, the retail word, the patched one
    lines = ["{", '  "Format": 1,', '  "Source": "scripts/cutscene_patch/cutscenes.s",', '  "Releases": [']
    for index, release in enumerate(releases):
        lines += ["    {", f'      "Release": {json.dumps(release["Release"])},', f'      "Crc": "{release["Crc"]}",', '      "Words": [']
        lines += [f"        {json.dumps(word)}{',' if i + 1 < len(release['Words']) else ''}" for i, word in enumerate(release["Words"])]
        lines += ["      ]", "    }" + ("," if index + 1 < len(releases) else "")]
    lines += ["  ]", "}"]
    with open(arguments.out, "w", newline="\n") as file:
        file.write("\n".join(lines) + "\n")
    print(f"Wrote {arguments.out}")


if __name__ == "__main__":
    main()
