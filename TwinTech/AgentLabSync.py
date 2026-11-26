"""Makes AgentLabDefsPS2.json's and AgentLabDefsXbox.json's commands and the conditions what the decompilation
(twinsanity-reversed) says they are: their names, their arguments' names, types and packed fields from the classes' layouts
(clang's record layouts of include/game/commands.h), what the game never reads (unread: not in the language, written as the
NTSC tools' 0xCD filler; of a motion block's layouts only what none of them reads, its kind is the script's), the conditions'
parameters where their checks read them (the others are written as 0) and the classes' descriptions. The words, fields and
parameters the game reads an object's ID, a collision surface's or a particle system's index from get what they refer to
(REFERENCES and CONDITION_REFERENCES: a field's Reference, a whole word's in ArgumentReferences, a condition's
ParameterReference). The Xbox's commands are the PS2's where they have the PS2's size, references included; the ones whose
layout differs keep every word, named after the PS2 argument a word holds whole, and a word holding PS2 fields has them with
what they refer to (XBOX_LAYOUTS). The names the definitions had become old names and the packed fields they had the
arguments' old fields, which scripts can't use any more and get an error naming the new ones for. They're the committed
definitions' (git's HEAD, or the revision given), so running it again on its own output keeps them; after changing how it reads
the layouts, give TT Lab 1.x's last revision (10854dc3), or what changed of this version's own layouts becomes old fields. Run
LabActionGenerator.py afterwards for the .lab files.

    python AgentLabSync.py /path/to/twinsanity-reversed [--baseline <git revision>]

Needs clang, git and the decomp's build/compile_commands.json (configure.py writes it)."""
import json
import re
import shlex
import subprocess
import sys
import tempfile
from collections import Counter
from pathlib import Path

HERE = Path(__file__).resolve().parent
PS2_DEFINITIONS = HERE / "AgentLabDefsPS2.json"
XBOX_DEFINITIONS = HERE / "AgentLabDefsXbox.json"
SIZES = {"u8": 8, "s8": 8, "char": 8, "u16": 16, "s16": 16, "u32": 32, "s32": 32, "f32": 32, "u64": 64, "s64": 64}
SIGNED = {"s8", "s16", "s32", "s64"}
VECTOR = ["X", "Y", "Z", "W"]
BASE_BITS = 96
# The paths of the unions of bits met (a word of theirs takes their name)
UNIONS = set()
# The motion block's layouts (its union's members after the generic values: cycles, a body, cover): the one naming a command's
# words, its retail scripts' kind (SetMotion's cover, which none uses), and the order the others name what that one doesn't read in
MOTION_LAYOUTS = {"SetWobbleCommand": 1, "SetContactSpringyCommand": 2, "LaunchAgentRef2Command": 2,
                  "AttachMotionBlockCommand": 1, "SetMotionCommand": 3}
MOTION_FILL_ORDER = [2, 1, 3]
# The parameters of the conditions that read theirs: the decomp's description to its name
CONDITION_PARAMETERS = {
    "the head's exit point slot": "headExitPoint",
    "an object ID": "objectId",
    "the first integer property's value": "propertyValue",
    "the message": "message",
    "the key, counted from 1": "key",
    "nonzero: nothing counts without a physics body": "needsBody",
    "the attachments path's slot": "attachmentSlot",
    "the game counter": "counter",
    "the instance state's bit": "bit",
    "the key, counted from 1; 0 or 0xFF the current one": "key",
    "the key, counted from 1; 0 or 0xFF the next one": "key",
    "the agent's counter, 0 to 3": "counter",
    "the object's behaviour slot": "behaviourSlot",
    "an exit point slot": "exitPoint",
    "1 looks behind": "behind",
    "the player, 1 or 2": "player",
    "the area": "area",
}
# The conditions the builder tells apart by their index
SPLIT_CONDITIONS = {128: "FocusToRight", 129: "FocusToLeft", 130: "AgentRef1ToRight", 131: "AgentRef1ToLeft",
                    163: "FocusInstanceCounter0EqualsThreshold", 164: "FocusInstanceCounter1EqualsThreshold",
                    165: "FocusInstanceCounter2EqualsThreshold", 166: "FocusInstanceCounter3EqualsThreshold"}
# What the words and fields of a class the game reads an object's ID, a collision surface's or a particle system's index from
# refer to, by the member's path in the class: the kind, the values the game gives a meaning of their own (None: nothing, Any:
# every one), whether it compares an object's whole ID rather than its low 15 bits (Whole), whether the game makes an instance of
# the object there (Spawns: CreateInstance's callers in the decomp, SpawnResidentAgent, AttachSpring's end, CreateCrateContents and
# Shoot; the build brings what scripts name there into their chunks, the other places only compare IDs), and for a list's slot the
# count the game reads the slots below of (CountedBy) and RequestFocus's hanging list (Hanging: its slots are read up to that count
# too, while the list's count isn't 0), both by the member's path. R0's census of the three discs (2026-10-19,
# AgentLab_RE/roundtrip_2.0.0/R0_decisions.md) gave the special values only where the decomp's code or the tools' parser gives
# them a meaning: DoParticle's system has none (the parser's default 0xFFFF nothing checks, no retail script has it), the
# skate controller's eight trails and the mask's unused and boost trails do (their trails' none)
REFERENCES = {
    "AddTrailCommand": {
        "trail.surface": {"Kind": "surface", "Any": "-1"},
        "trail.system": {"Kind": "particle", "None": "0xFFFF"},
    },
    "SpawnResidentAgentCommand": {"object.id": {"Kind": "object", "Spawns": True}},
    "DoParticleCommand": {"emission.system": {"Kind": "particle"}},
    "SendUserMessageCommand": {"flags.object": {"Kind": "object", "None": "0xFF"}},
    "BroadcastUserMessageCommand": {"object.id": {"Kind": "object", "Any": "0xFFFF"}},
    "ModifyCounterCommand": {"linkedObject.id": {"Kind": "object", "Any": "0xFFFF"}},
    "AttachSpringCommand": {"flags.object": {"Kind": "object", "None": "0xFFFF", "Spawns": True}},
    "AddToLinkedCounterCommand": {"counter.object": {"Kind": "object", "Any": "0xFFFF", "Whole": True}},
    "SetSurfaceCommand": {"request.surface": {"Kind": "surface"}},
    "RunSlotBehaviourOnLinkedCommand": {"target.objectId": {"Kind": "object", "None": "0xFF"}},
    "CreateCrateContentsCommand": {
        "contents.first": {"Kind": "object", "None": "0xFFFF", "Spawns": True},
        "contents.second": {"Kind": "object", "None": "0xFFFF", "Spawns": True},
    },
    "ShootCommand": {"object.id": {"Kind": "object", "Spawns": True}},
    # The seventh object (and a third hanging one) is the target word's low half, which holds the space, receiver and designator
    "RequestFocusCommand": {
        f"listedObjects{slot}": dict({"Kind": "object", "Whole": True, "CountedBy": "target.objectCount"},
                                     **({"Hanging": "choice.hangingCount"} if slot >= 4 else {}))
        for slot in range(6)
    },
    "BecomeStickyCommand": {"object.object": {"Kind": "object", "Any": "0"}},
    "AddPerceptionCommand": {f"sense.objects{slot}": {"Kind": "object", "CountedBy": "sense.objectCount"} for slot in range(8)},
    "SetMaskControllerIdsCommand": {
        f"ids{slot}": dict({"Kind": "particle"}, **({"None": "0xFFFF"} if slot in (1, 2) else {}), CountedBy="count.ids")
        for slot in range(12)
    },
    # The cutscene's number and music, TT Lab's packing of the word (TwinCutsceneWord): the patched game's reading of it
    "QueueObjectVideoCommand": {"cutscene": {"Kind": "cutscene"}},
    "SetSkateControllerIdsCommand": {
        f"ids{slot}": dict({"Kind": "particle"}, **({"None": "0xFFFF"} if slot < 8 else {}), CountedBy="counts.ids")
        for slot in range(12)
    },
}
# What the conditions' parameters refer to, by the decomp's description of the parameter (CONDITION_PARAMETERS)
CONDITION_REFERENCES = {
    "an object ID": {"Kind": "object"},
}
# The Xbox commands of another size than the PS2's: each word, the PS2 argument it holds whole, (a PS2 argument, {its field: the
# bit it starts at in the word}) for one holding some of a PS2 argument's fields, or None. The Xbox's tools laid the halfwords and
# bytes the PS2's pack into one word out in words of their own (with 0xCD filler around them), worked out from the retail scripts
# of both discs. Words of PS2 arguments keep the PS2's names, fields and what they refer to, the others are paramN; a word holding
# PS2 fields has them at their bits with what they refer to, the rest of its bits fields named after the bit they start at like the
# decomp's unused members, which the decompiler writes in hex so every byte comes back (nothing is left out of these layouts, and
# no list's slot goes in them: its count names the PS2's words). R0's census found the object of SpawnResidentAgent (8, 112) in
# word 6's low half and SendUserMessage's (54, 65) in word 1's, their upper halves the filler in every retail command
XBOX_LAYOUTS = {
    8: [0, 1, 2, 3, 4, 5, (6, {"id": 0}), None, None, None, None, None, None],
    48: [None, None, None, None, None, 1, 2, 3, 4, 5, 6, 7, 8],
    54: [0, (1, {"object": 0}), None, 2, 3],
    65: [0, (1, {"object": 0}), None, 2, 3],
    112: [0, 1, 2, 3, 4, 5, (6, {"id": 0}), None, None, None, None, None, None],
    163: [None, None],
    172: [None, None],
    184: [None, None],
    524: [0, 1, None, None],
}
# Names of no command or condition (an index the game has or hasn't got a class for), which scripts get an error for anyway
PLACEHOLDER = re.compile(r"^A?Unknown_\d+(_[A-Z_]+)?$|_DELETED$")


class Member:
    def __init__(self, bit, width, type_, name, depth):
        self.bit, self.width, self.type, self.name, self.depth = bit, width, type_, name, depth
        self.children = []
        self.size = 0


def dump_layouts(decomp):
    database = json.loads((decomp / "build" / "compile_commands.json").read_text())
    entry = next(e for e in database if e["file"].endswith("src/game/commands.cpp"))
    arguments = entry.get("arguments") or shlex.split(entry["command"])
    headers = (decomp / "include/game/commands.h").read_text() + (decomp / "include/game/conditions.h").read_text()
    names = sorted(set(re.findall(r"^class (\w+) : public Script(?:Command|Condition)", headers, re.M)))
    with tempfile.TemporaryDirectory() as folder:
        source = Path(folder) / "layouts.cpp"
        source.write_text('#include "game/commands.h"\n#include "game/conditions.h"\n' +
                          "".join(f"unsigned long g_Size_{n} = sizeof({n});\n" for n in names))
        command = ["clang++", "--target=mips64el-unknown-elf"]
        skip = False
        for argument in arguments[1:]:
            if skip:
                skip = False
                continue
            if argument in ("-o", "-MF", "-MT"):
                skip = True
                continue
            if argument.startswith(("-march", "-ffixed")) or argument in ("-c", "-MD", "-MMD") or argument.endswith(".cpp"):
                continue
            command.append(argument)
        command += ["-fsyntax-only", "-Xclang", "-fdump-record-layouts-complete", str(source)]
        result = subprocess.run(command, capture_output=True, text=True, cwd=entry["directory"])
        if result.returncode != 0:
            raise SystemExit(result.stderr)
        return result.stdout


def parse_layouts(text):
    records = {}
    lines = text.splitlines()
    i = 0
    while i < len(lines):
        if not lines[i].startswith("*** Dumping AST Record Layout"):
            i += 1
            continue
        i += 1
        head = re.match(r"\s*(\d+) \| (class|struct|union) (.+?)\s*$", lines[i])
        if not head:
            continue
        root = Member(0, None, head.group(2), head.group(3), -1)
        stack = [root]
        i += 1
        while i < len(lines) and not lines[i].strip().startswith("| [sizeof"):
            m = re.match(r"\s*(\d+)(?::(\d+)-(\d+))? \|( +)(.*)$", lines[i])
            if m:
                byte, depth, text_ = int(m.group(1)), (len(m.group(4)) - 1) // 2, m.group(5).strip()
                if m.group(2) is not None:
                    bit, width = byte * 8 + int(m.group(2)), int(m.group(3)) - int(m.group(2)) + 1
                else:
                    bit, width = byte * 8, None
                if text_.endswith("(base)") or text_.endswith("(primary base)"):
                    member = Member(bit, width, text_, "(base)", depth)
                else:
                    tm = re.match(r"(.+?)\s+(\w+)$", text_)
                    member = Member(bit, width, tm.group(1), tm.group(2), depth) if tm else Member(bit, width, text_, "", depth)
                while stack and stack[-1].depth >= depth:
                    stack.pop()
                stack[-1].children.append(member)
                stack.append(member)
            i += 1
        size = re.search(r"sizeof=(\d+)", lines[i]) if i < len(lines) else None
        root.size = int(size.group(1)) if size else 0
        records.setdefault(root.name, root)
    return records


def class_comments(text, base):
    found = {}
    lines = text.splitlines()
    for i, line in enumerate(lines):
        m = re.match(rf"class (\w+) : public {base}\b", line)
        if not m:
            continue
        j = i - 1
        comment = []
        while j >= 0 and lines[j].startswith("//"):
            comment.insert(0, lines[j][2:].strip())
            j -= 1
        joined = " ".join(comment)
        im = re.match(r"([0-9][0-9, ]*?)(?=$|:|\s\()", joined)
        indexes = sorted(int(x) for x in re.findall(r"\d+", im.group(1))) if im else []
        description = joined[im.end():].strip() if im else ""
        description = description[1:].strip() if description.startswith(":") else description
        if description.startswith("(") and description.endswith(")"):
            description = description[1:-1]
        found[m.group(1)] = (indexes, description)
    return found


def leaves(member, path, out, layouts):
    t = member.type
    if member.width is not None:
        out.append((member.bit, member.width, t.split()[-1], path))
        return
    if "TaggedValue" in t:
        out.append((member.bit, 32, "TaggedValue", path))
        return
    if "*" in t:
        out.append((member.bit, 32, "pointer", path))
        return
    array = re.match(r"(.+)\[(\d+)\]$", t)
    if array:
        element, count = array.group(1).strip().split()[-1], int(array.group(2))
        size = SIZES.get(element, 32)
        axes = element == "f32" and count in (3, 4)
        suffixes = VECTOR if axes else [str(k) for k in range(count)]
        stem = path[-1]
        if axes and stem.endswith("s") and not stem.endswith(("ss", "us", "is")):
            stem = stem[:-1]
        within_word = (member.bit - BASE_BITS) // 32 == (member.bit - BASE_BITS + size * count - 1) // 32
        if stem.startswith("unused") and within_word:
            # Bytes nothing reads stay one field
            out.append((member.bit, size * count, element, path))
            return
        for k in range(count):
            out.append((member.bit + k * size, size, element, path[:-1] + [stem + suffixes[k]]))
        return
    if t.startswith("union"):
        bitfields = [c for c in member.children if c.type.startswith("struct") and c.name == "" and
                     any(g.width is not None for g in c.children)]
        if bitfields:
            UNIONS.add(tuple(path))
            for g in bitfields[0].children:
                leaves(g, path + [g.name], out, layouts)
            return
        structs = [c for c in member.children if c.type.startswith("struct") and c.children]
        if structs:
            for g in structs[-1].children:
                leaves(g, path + [g.name], out, layouts)
            return
        first = member.children[0]
        leaves(first, path + [first.name] if first.name else path, out, layouts)
        return
    if t.startswith("struct") or t.startswith("class"):
        for c in member.children:
            if c.name:
                leaves(c, path + [c.name], out, layouts)
            elif c.type.startswith("union") and "MotionBlock" in t:
                kind_layouts(c, layouts["motion"], path, out, layouts)
            elif c.type.startswith("union"):
                choice = c.children[0]
                if choice.name:
                    leaves(choice, path + [choice.name], out, layouts)
                else:
                    for g in choice.children:
                        leaves(g, path + [g.name], out, layouts)
            else:
                for g in c.children:
                    leaves(g, path + [g.name], out, layouts)
        return
    out.append((member.bit, SIZES.get(t.split()[-1], 32), t.split()[-1], path))


def kind_layouts(union, own, path, out, layouts):
    # The block's kind (its motion bits, script data) picks the layout the game reads, so only what no layout reads is unread:
    # the command's own layout names the words, the others' members what it doesn't read, and a word the layouts split
    # otherwise (the cycles' mover byte in a body's float) is one plain word named after the own layout's member in it
    def of(index):
        found = []
        for g in union.children[index].children:
            leaves(g, path + [g.name], found, layouts)
        return found

    def bits(leaf):
        return set(range(leaf[0], leaf[0] + leaf[1]))

    own_leaves = of(own)
    taken = [leaf for leaf in own_leaves if not unread(leaf[3], leaf[2])]
    covered = set().union(*map(bits, taken))
    read = set(covered)
    for index in MOTION_FILL_ORDER:
        if index == own:
            continue
        for leaf in of(index):
            if unread(leaf[3], leaf[2]):
                continue
            read |= bits(leaf)
            if not bits(leaf) & covered:
                taken.append(leaf)
                covered |= bits(leaf)
    for word in sorted({(bit - BASE_BITS) // 32 for bit in read - covered}):
        inside = [leaf for leaf in taken if (leaf[0] - BASE_BITS) // 32 == word]
        named = [leaf for leaf in inside if leaf in own_leaves] or inside
        start = BASE_BITS + word * 32
        taken = [leaf for leaf in taken if leaf not in inside] + [(start, 32, "u32", path + [named[0][3][len(path)]])]
        covered |= set(range(start, start + 32))
    out.extend(sorted(taken + [leaf for leaf in own_leaves if not bits(leaf) & covered]))


def gaps(used):
    # The runs of a word's bits no member covers (used's clear bits): the bit each starts at and its width, which the PS2's
    # words and the Xbox's own layouts name their own way
    start = 0
    while start < 32:
        if used >> start & 1:
            start += 1
            continue
        end = start
        while end < 32 and not used >> end & 1:
            end += 1
        yield start, end - start
        start = end


def field_type(width, ctype):
    return "bool" if width == 1 else ("sint" if ctype in SIGNED else "int")


def words(root, layouts):
    out = []
    for member in root.children:
        if member.name != "(base)":
            leaves(member, [member.name] if member.name else [], out, layouts)
    count = (root.size * 8 - BASE_BITS) // 32
    grouped = [[] for _ in range(count)]
    for bit, width, ctype, path in out:
        index = (bit - BASE_BITS) // 32
        if width > 32:
            grouped[index].append((bit, 32, ctype, path + ["Low"]))
            grouped[index + 1].append((bit + 32, 32, ctype, path + ["High"]))
            continue
        assert (bit - BASE_BITS + width - 1) // 32 == index, (root.name, path)
        grouped[index].append((bit, width, ctype, path))
    for index, word in enumerate(grouped):
        start = BASE_BITS + index * 32
        # Bits no member covers: what the layout leaves between its members
        used = 0
        for bit, width, _, _ in word:
            used |= ((1 << width) - 1) << (bit - start)
        for gap, width in gaps(used):
            word.append((start + gap, width, "u32", [f"unused{(start - BASE_BITS) // 8 + gap // 8:X}"]))
        word.sort()
    return grouped


def unread(path, ctype):
    # Members nothing reads are unusedN, or in one (a struct nothing reads), and pointers are the game's own (set when it runs)
    return ctype == "pointer" or any(part.startswith("unused") for part in path)


def name_word(word, start):
    if len(word) == 1 and word[0][1] == 32:
        return None
    parents = {tuple(p[:-1]) for _, _, _, p in word if not p[-1].startswith("unused")}
    bases = []
    for _, _, _, p in word:
        b = re.sub(r"(\d+|[XYZW])$", "", p[-1]) if re.search(r"[a-z](\d+|[XYZW])$", p[-1]) else p[-1]
        if not b.startswith("unused") and b not in bases:
            bases.append(b)
    if len(bases) == 1:
        return bases[0]
    if len(parents) == 1 and list(parents)[0] in UNIONS:
        return list(parents)[0][-1]
    return "And".join(bases[:1] + [b[:1].upper() + b[1:] for b in bases[1:]]) if bases else "unused"


def command_arguments(root, old, layouts):
    grouped = words(root, layouts)
    plain_names = Counter(p[-1] for word in grouped for _, w, _, p in word if len(word) == 1 and w == 32)
    old_types = old.get("Arguments", [])
    arguments = []
    for index, word in enumerate(grouped):
        start = BASE_BITS + index * 32
        old_type = old_types[index].lower() if index < len(old_types) else None
        if len(word) == 1 and word[0][1] == 32:
            _, _, ctype, path = word[0]
            name = path[-1]
            if len(path) > 1 and plain_names[name] > 1:
                name = path[-2] + name[:1].upper() + name[1:]
            if ctype == "f32":
                kind = "single"
            elif ctype == "s32":
                kind = "int32"
            elif ctype == "TaggedValue":
                kind = old_type if old_type in ("tfloat", "tint", "tangle") else "tint"
            elif ctype == "pointer":
                kind = "hex"
            else:
                kind = "int32" if old_type == "int32" else "hex"
            arguments.append({"name": name, "type": kind, "unread": unread(path, ctype), "path": ".".join(path)})
            continue
        fields = [{"Name": p[-1], "Bit": b - start, "Width": w, "Type": field_type(w, c)} for b, w, c, p in word]
        for field, (_, _, ctype, path) in zip(fields, word):
            if unread(path, ctype):
                field["Unread"] = True
        arguments.append({"name": name_word(word, start), "type": "hex", "fields": fields,
                          "unread": all(f.get("Unread") for f in fields), "paths": [".".join(p) for _, _, _, p in word]})
    counts = Counter(a["name"] for a in arguments)
    seen = Counter()
    for a in arguments:
        if counts[a["name"]] > 1:
            seen[a["name"]] += 1
            a["name"] = f"{a['name']}{seen[a['name']]}"
    return arguments


def add_references(cls, arguments):
    # The class's REFERENCES on its fields (a field's Reference) and whole words (the ArgumentReferences returned), the counts
    # named by the definitions' names of their argument and field
    places = {}
    for index, argument in enumerate(arguments):
        if "fields" in argument:
            for field, path in zip(argument["fields"], argument["paths"]):
                places[path] = (index, argument["name"] + "." + field["Name"], field)
        else:
            places[argument["path"]] = (index, argument["name"], None)
    references = {}
    for path, reference in REFERENCES.get(cls, {}).items():
        if path not in places:
            raise SystemExit(f"REFERENCES names {cls}'s {path}, which it doesn't have")
        index, _, field = places[path]
        if field.get("Unread") if field is not None else arguments[index]["unread"]:
            raise SystemExit(f"REFERENCES names {cls}'s {path}, which the game never reads")
        reference = dict(reference)
        for key in ("CountedBy", "Hanging"):
            if key in reference:
                if reference[key] not in places:
                    raise SystemExit(f"REFERENCES counts {cls}'s {path} by {reference[key]}, which it doesn't have")
                reference[key] = places[reference[key]][1]
        if field is None:
            references[str(index)] = reference
        else:
            field["Reference"] = reference
    return {key: references[key] for key in sorted(references, key=int)}


def same_layout(old_fields, new_fields):
    # A field that only gained or lost a reference is the same field
    return [(f["Name"], f["Bit"], f["Width"]) for f in old_fields] == [(f["Name"], f["Bit"], f["Width"]) for f in new_fields]


def numbered_names(base, indexes, old_names):
    # One name per index of a class: base, base2, base3... in index order, but an index whose old name is one of them keeps it
    candidates = [base if n == 0 else f"{base}{n + 1}" for n in range(len(indexes))]
    names = {index: old_names[index] for index in indexes if old_names.get(index) in candidates}
    free = iter(name for name in candidates if name not in names.values())
    return {index: names[index] if index in names else next(free) for index in indexes}


def names_of(entry):
    # The names a command or condition of either format of the definitions went by, but the placeholders
    names = [entry.get("Name")] + entry.get("OldNames", []) + entry.get("Aliases", [])
    return [name for name in dict.fromkeys(names) if name and not PLACEHOLDER.search(name)]


def old_fields_of(entry, fields):
    # The packed fields of the arguments a command had, where they aren't its fields now
    old_fields = {}
    for position, previous in (entry.get("OldFields") or {}).items():
        old_fields[position] = previous
    for position, previous in (entry.get("ArgumentFields") or {}).items():
        current = fields.get(position)
        if position not in old_fields and (current is None or not same_layout(previous, current)):
            old_fields[position] = [{key: field[key] for key in ("Name", "Bit", "Width", "Type") if key in field} for field in previous]
    return {position: old_fields[position] for position in sorted(old_fields, key=int)}


def check_unique(entries, kind):
    owners = {}
    for index, entry in entries.items():
        for name in [entry["Name"]] + entry.get("OldNames", []):
            owners.setdefault(name, set()).add(index)
    clashes = {name: sorted(indexes, key=int) for name, indexes in owners.items() if len(indexes) > 1}
    if clashes:
        raise SystemExit(f"{kind} names that would mean other {kind}s than before: {clashes}")


def committed(revision, path):
    # The file as the revision has it, relative to this folder
    return subprocess.run(["git", "show", f"{revision}:./{path}"], cwd=HERE, capture_output=True, text=True, check=True,
                          encoding="utf-8").stdout.lstrip("﻿")


def load_definitions(text):
    return json.loads(re.sub(r"(?m)^\s*//.*$|(?<=[,\[{\"0-9])\s*//.*$", "", text))


def baseline_conditions(revision, definitions):
    # The names every condition index went by: the definitions' own, else the hand-written ConditionDefinitions.lab's (a line each)
    if "Conditions" in definitions:
        return {int(index): names_of(entry) for index, entry in definitions["Conditions"].items()}
    names = {}
    for index, line in enumerate(committed(revision, "AgentLab/ConditionDefinitions.lab").splitlines()):
        m = re.match(r"\s*~?condition (\w+)\(([^)]*)\)\s*(?:\[([^\]]*)\])?", line)
        if m:
            names[index] = [n for n in [m.group(1)] + [a.strip() for a in (m.group(3) or "").split(",") if a.strip()]
                            if not PLACEHOLDER.search(n)]
    return names


def sync_commands(records, commands_h, command_map):
    synced = {}
    for cls, (indexes, description) in class_comments(commands_h, "ScriptCommand").items():
        if not indexes:
            continue
        base = cls[:-len("Command")] if cls.endswith("Command") else cls
        layouts = {"motion": MOTION_LAYOUTS.get(cls, 0)}
        old_names = {i: (names_of(command_map.get(str(i), {})) or [None])[0] for i in indexes}
        names = numbered_names(base, indexes, old_names)
        for index in indexes:
            old = command_map.get(str(index), {})
            name = names[index]
            arguments = command_arguments(records[cls], old, layouts)
            references = add_references(cls, arguments)
            entry = {"Name": name, "Arguments": [a["type"] for a in arguments], "ArgumentNames": [a["name"] for a in arguments]}
            fields = {str(i): a["fields"] for i, a in enumerate(arguments) if "fields" in a}
            if fields:
                entry["ArgumentFields"] = fields
            if references:
                entry["ArgumentReferences"] = references
            unread_words = [i for i, a in enumerate(arguments) if a["unread"]]
            if unread_words:
                entry["Unread"] = unread_words
            old_fields = old_fields_of(old, fields)
            if old_fields:
                entry["OldFields"] = old_fields
            previous = [n for n in names_of(old) if n != name]
            if previous:
                entry["OldNames"] = previous
            if description:
                entry["Description"] = description[:1].upper() + description[1:]
            synced[str(index)] = entry
    # Commands the game has no class for: their names get an error saying so
    for index, old in command_map.items():
        names = names_of(old)
        if index not in synced and names:
            synced[index] = {"Name": names[0], "Deleted": True}
            if names[1:]:
                synced[index]["OldNames"] = names[1:]
    command_map = {k: synced[k] for k in sorted(synced, key=int)}
    check_unique(command_map, "command")
    return command_map


def sync_conditions(conditions_h, old_names):
    conditions = {}
    for cls, (indexes, description) in class_comments(conditions_h, "ScriptCondition").items():
        base = cls[:-len("Condition")] if cls.endswith("Condition") else cls
        numbered = [i for i in indexes if i not in SPLIT_CONDITIONS]
        names = numbered_names(base, numbered, {i: (old_names.get(i) or [None])[0] for i in numbered})
        for index in indexes:
            name = SPLIT_CONDITIONS.get(index) or names[index]
            entry = {"Name": name}
            parameter = description.removeprefix("its parameter ").strip() if description.startswith("its parameter") else None
            if parameter:
                entry["Parameter"] = CONDITION_PARAMETERS[parameter]
                if parameter in CONDITION_REFERENCES:
                    entry["ParameterReference"] = dict(CONDITION_REFERENCES[parameter])
                entry["Description"] = f"{entry['Parameter']}: {parameter}"
            elif description:
                entry["Description"] = description[:1].upper() + description[1:]
            previous = [n for n in old_names.get(index, []) if n != name]
            if previous:
                entry["OldNames"] = previous
            conditions[str(index)] = entry
    for index, names in old_names.items():
        if str(index) not in conditions and names:
            conditions[str(index)] = {"Name": names[0], "Deleted": True}
            if names[1:]:
                conditions[str(index)]["OldNames"] = names[1:]
    conditions = {k: conditions[k] for k in sorted(conditions, key=int)}
    check_unique(conditions, "condition")
    return conditions


def xbox_reference(ps2, reference, where):
    # What a PS2 word or field refers to where an Xbox layout has it, but a list's slot: its count names the PS2's words
    if reference.get("CountedBy") or reference.get("Hanging"):
        raise SystemExit(f"XBOX_LAYOUTS lays out {ps2['Name']}'s {where}, a slot of a list counted by the PS2's words")
    return dict(reference)


def xbox_field(ps2, field, where):
    # A PS2 field in an Xbox layout, which leaves nothing out
    copy = {k: v for k, v in field.items() if k != "Unread"}
    if "Reference" in copy:
        copy["Reference"] = xbox_reference(ps2, copy["Reference"], where)
    return copy


def xbox_word_fields(ps2, source, bits):
    # A word of an Xbox layout holding fields of a PS2 argument: them at their bits in it, and the rest of the word fields named
    # after the bit they start at, like the decomp's unused members
    argument = ps2["ArgumentNames"][source]
    own = {field["Name"]: field for field in ps2.get("ArgumentFields", {}).get(str(source), [])}
    fields = []
    used = 0
    for name, bit in bits.items():
        if name not in own:
            raise SystemExit(f"XBOX_LAYOUTS puts {ps2['Name']}'s {argument}.{name} in a word, {argument} has no such field")
        field = xbox_field(ps2, own[name], f"{argument}.{name}")
        field["Bit"] = bit
        mask = ((1 << field["Width"]) - 1) << bit
        if bit + field["Width"] > 32 or used & mask:
            raise SystemExit(f"XBOX_LAYOUTS puts {ps2['Name']}'s {argument}.{name} at bit {bit}, where it doesn't fit")
        used |= mask
        fields.append(field)
    for start, width in gaps(used):
        fields.append({"Name": f"unused{start}", "Bit": start, "Width": width, "Type": field_type(width, "u32")})
    return sorted(fields, key=lambda field: field["Bit"])


def xbox_commands(ps2_map, ps2_sizes, xbox_sizes, xbox_map):
    commands = {}
    for index in range(len(xbox_sizes)):
        key = str(index)
        old = xbox_map.get(key, {})
        ps2 = ps2_map.get(key)
        if not xbox_sizes[index]:
            names = names_of(old) or (names_of(ps2) if ps2 else [])
            if names:
                commands[key] = {"Name": names[0], "Deleted": True}
                if names[1:]:
                    commands[key]["OldNames"] = names[1:]
            continue
        if ps2 is None or ps2.get("Deleted"):
            raise SystemExit(f"Xbox command {index} has no PS2 command of its index")
        previous = [n for n in dict.fromkeys(ps2.get("OldNames", []) + names_of(old)) if n != ps2["Name"]]
        if xbox_sizes[index] == ps2_sizes[index]:
            entry = {k: v for k, v in ps2.items() if k != "OldNames"}
        else:
            layout = XBOX_LAYOUTS.get(index)
            count = (xbox_sizes[index] - 0xC) // 4
            if layout is None or len(layout) != count:
                raise SystemExit(f"Xbox command {index} ({ps2['Name']}) has {count} words, XBOX_LAYOUTS doesn't say what they are")
            entry = {"Name": ps2["Name"], "Arguments": [], "ArgumentNames": []}
            fields = {}
            references = {}
            for word, source in enumerate(layout):
                if source is None or isinstance(source, tuple):
                    entry["Arguments"].append("hex")
                    entry["ArgumentNames"].append(f"param{word + 1}")
                    if source is not None:
                        fields[str(word)] = xbox_word_fields(ps2, *source)
                    continue
                name = ps2["ArgumentNames"][source]
                entry["Arguments"].append(ps2["Arguments"][source])
                entry["ArgumentNames"].append(name)
                if str(source) in ps2.get("ArgumentFields", {}):
                    fields[str(word)] = [xbox_field(ps2, field, f"{name}.{field['Name']}")
                                         for field in ps2["ArgumentFields"][str(source)]]
                if str(source) in ps2.get("ArgumentReferences", {}):
                    references[str(word)] = xbox_reference(ps2, ps2["ArgumentReferences"][str(source)], name)
            if fields:
                entry["ArgumentFields"] = fields
            if references:
                entry["ArgumentReferences"] = references
            if "Description" in ps2:
                entry["Description"] = ps2["Description"]
        if previous:
            entry["OldNames"] = previous
        commands[key] = entry
    check_unique(commands, "Xbox command")
    return commands


def dump(value, depth=0, inline=False):
    # The tables a line each, an entry's lists and fields on a line of their own
    if isinstance(value, list):
        if not value:
            return "[]"
        if depth == 1:
            pad = "\t" * (depth + 1)
            return "[\n" + ",\n".join(pad + dump(item, depth + 1, True) for item in value) + "\n" + "\t" * depth + "]"
        return "[ " + ", ".join(dump(item, depth + 1, True) for item in value) + " ]"
    if isinstance(value, dict):
        if not value:
            return "{}"
        # A dict of plain values inside an entry's (a reference) on one line
        if inline or (depth >= 3 and not any(isinstance(item, (dict, list)) for item in value.values())):
            return "{ " + ", ".join(json.dumps(key) + ": " + dump(item, depth + 1, True) for key, item in value.items()) + " }"
        pad = "\t" * (depth + 1)
        return "{\n" + ",\n".join(pad + json.dumps(key) + ": " + dump(item, depth + 1) for key, item in value.items()) + "\n" + "\t" * depth + "}"
    return json.dumps(value, ensure_ascii=False)


def write(path, definitions):
    path.write_text(dump(definitions) + "\n", encoding="utf-8")


def main():
    decomp = Path(sys.argv[1]).resolve()
    revision = sys.argv[sys.argv.index("--baseline") + 1] if "--baseline" in sys.argv else "HEAD"
    records = parse_layouts(dump_layouts(decomp))
    commands_h = (decomp / "include/game/commands.h").read_text()
    conditions_h = (decomp / "include/game/conditions.h").read_text()
    ps2 = load_definitions(committed(revision, PS2_DEFINITIONS.name))
    xbox = load_definitions(committed(revision, XBOX_DEFINITIONS.name))
    conditions = sync_conditions(conditions_h, baseline_conditions(revision, ps2))
    ps2["CommandMap"] = sync_commands(records, commands_h, ps2["CommandMap"])
    # The conditions are both versions', ConditionDefinitions.lab is made of the PS2 definitions' list
    ps2.pop("ConditionMap", None)
    ps2["Conditions"] = conditions
    xbox.pop("ConditionMap", None)
    xbox["CommandMap"] = xbox_commands(ps2["CommandMap"], [int(size, 16) for size in ps2["CommandSizes"]],
                                       [int(size, 16) for size in xbox["CommandSizes"]], xbox["CommandMap"])
    write(PS2_DEFINITIONS, ps2)
    write(XBOX_DEFINITIONS, xbox)
    live = sum(1 for entry in ps2["CommandMap"].values() if not entry.get("Deleted"))
    print(f"{live} PS2 commands, {sum(1 for entry in xbox['CommandMap'].values() if not entry.get('Deleted'))} Xbox commands, "
          f"{sum(1 for entry in conditions.values() if not entry.get('Deleted'))} conditions")


if __name__ == "__main__":
    main()
