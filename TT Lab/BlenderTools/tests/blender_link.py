"""Links the fixture model of a project made up in a temporary folder to a TT Lab stood in for by a process of its own (fake_tt_lab.py), in Blender:

    blender --background --factory-startup --python tests/blender_link.py

The model links to the TT Lab with its project open, a setting changed in Blender goes there once it stayed for a moment, what TT Lab
changes comes in as an undo step, a material and picture made in Blender are made in TT Lab, and saving the blend file writes the model
through TT Lab and saves what Blender made and changed. Then a copy of the model drawing another project's material is put in another
model's place (TT Lab's Use an Existing Blend File): the material is made the model's own, the copy written over the model and the blend
file saved. Prints LINK OK."""
import json
import os
import shutil
import sys
import tempfile
import time

import bpy

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
STATE = tempfile.mkdtemp(prefix="ttt_link_state_")
os.environ["XDG_STATE_HOME"] = STATE

import twin_tech_tools  # noqa: E402
from twin_tech_tools import gs_material, link_sync, material_settings, materials, save_hook, tlm, tlm_blender  # noqa: E402
from fake_tt_lab import FakeTTLab  # noqa: E402

FIXTURES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures")
PACKAGE = "Global PS2_Test"
FUR = "res://%s/Material/Crash Fur" % PACKAGE
UUID = "11111111-2222-3333-4444-555555555555"


def check(condition, message):
    if not condition:
        raise AssertionError(message)


def tlm_blender_png_hash(image):
    import hashlib

    return hashlib.sha256(tlm_blender._png_bytes(image) or b"").hexdigest()


def tick_until(condition, seconds=5.0):
    end = time.time() + seconds
    while not condition() and time.time() < end:
        link_sync._last_look[0] = 0.0 if not link_sync._links else link_sync._last_look[0]
        link_sync.tick()
        time.sleep(0.05)

    return condition()


def make_project(root):
    os.makedirs(root, exist_ok=True)
    with open(os.path.join(root, "Test.tson"), "w", encoding="utf-8") as file:
        json.dump({"UUID": UUID, "Name": "Test"}, file)

    model = os.path.join(root, "assets", PACKAGE, "OGI", "Crash.tlm")
    os.makedirs(os.path.dirname(model))
    shutil.copy(os.path.join(FIXTURES, "ogi.tlm"), model)
    folder = os.path.join(root, "assets", PACKAGE, "Material")
    os.makedirs(folder)
    with open(os.path.join(folder, "Crash Fur.json"), "w", encoding="utf-8") as file:
        json.dump({"URI": {"_uri": FUR}, "Type": "TT_Lab.Assets.Graphics.Material, TT Lab", "Alias": "Crash Fur", "Package": {"_uri": "res://" + PACKAGE}}, file)

    with open(os.path.join(folder, "Crash Fur.data"), "w", encoding="utf-8") as file:
        json.dump(gs_material.new_material("CRASH_FUR", skin=True, textured=False), file)

    return model


def clear_replacements():
    """The scene's models stand for the files they have, none waiting to replace another."""
    for blender_object in bpy.data.objects:
        link_sync._drop_replacement(blender_object)


def use_for_another_model(fake, root, model, project_root, directory):
    """TT Lab's Use an Existing Blend File: a copy of the model drawing another project's material is put in the place of another model."""
    from twin_tech_tools import materials

    target = os.path.join(project_root, "assets", PACKAGE, "OGI", "Target.tlm")
    target_uri = "res://%s/OGI/Target" % PACKAGE
    custom = tlm_blender.import_file(bpy.context, model)
    custom.name = "Custom"
    skin = next(child for child in tlm_blender._descendants(custom) if tlm_blender.role_of(child) == "skin")
    foreign = bpy.data.materials["Crash Fur"].copy()
    foreign.name = "Foreign"
    foreign[tlm_blender.URI_PROPERTY] = "res://Elsewhere/Material/Foreign"
    skin.data = skin.data.copy()
    for index, slot in enumerate(skin.data.materials):
        if slot is not None and slot.name == "Crash Fur":
            skin.data.materials[index] = foreign

    # What can take a game model's place: the scene's game models, not a retarget's source or another kind of model
    source = bpy.data.objects.new("Source", None)
    source[tlm_blender.ROOT_PROPERTY] = "Ogi"
    source["ttt_retarget_source"] = True
    sky = bpy.data.objects.new("Sky", None)
    sky[tlm_blender.ROOT_PROPERTY] = "Skydome"
    for blender_object in (source, sky):
        bpy.context.scene.collection.objects.link(blender_object)

    check([candidate.name for candidate in link_sync.candidates("Ogi")] == [root.name, "Custom"], "the candidates are %s" % link_sync.candidates("Ogi"))
    check(bpy.ops.ttt.use_for_tt_lab_model(model=target, asset_type="SaveIcon", name="Icon") == {"CANCELLED"}, "a save icon was put in place")

    check(bpy.ops.ttt.use_for_tt_lab_model("EXEC_DEFAULT", True, model=target, asset_type="Ogi", name="Target", root="Custom") == {"FINISHED"}, "nothing was put in place")
    check(custom[tlm_blender.PATH_PROPERTY] == target and link_sync.replacing(custom) == "Target", "the copy isn't the target's")
    # The model it's a copy of is the blend file's still
    check(link_sync.released() == [], "released %s" % link_sync.released())
    check(tick_until(lambda: fake.of("write_model")[1:] and fake.of("blend_saved")[1:], 10.0), "the copy wasn't written in the target's place")
    linked = [header for header, _ in fake.of("link_model") if header["path"] == target][0]
    check("res://Elsewhere/Material/Foreign" in linked["materials"], "the link didn't say what the copy draws: %s" % linked)
    made = [header for header, _ in fake.of("create_material") if header["name"] == "Foreign"]
    check(made and made[0]["owner"] == target_uri, "the other project's material wasn't made the target's own: %s" % made)
    check(foreign.get(tlm_blender.URI_PROPERTY) == "res://%s/Material/Foreign" % PACKAGE, "the material didn't learn its URI")
    received = [header for header, _ in fake.received]
    replacing = [index for index, header in enumerate(received) if header["type"] == "write_model" and header.get("replacing")]
    check(len(replacing) == 1, "the copy was written in the target's place %d times" % len(replacing))
    write = received[replacing[0]]
    check(write["uri"] == target_uri and write["force"] and write["name"] == "Custom" and write["blend"] == bpy.data.filepath, "the copy was written as %s" % write)
    later = received[replacing[0] + 1:]
    check(any(header["type"] == "save" for header in later), "what Blender made wasn't saved after the copy was taken")
    # The blend file's save once it was taken writes the other models like any save: the one it's a copy of, not the copy again
    rewritten = [header["uri"] for header in later if header["type"] == "write_model"]
    check(rewritten == ["res://%s/OGI/Crash" % PACKAGE], "the save after the copy was taken wrote %s" % rewritten)
    check(fake.of("blend_saved")[-1][0]["released"] == [], "the blend file released %s" % fake.of("blend_saved")[-1][0])
    check(custom.get(link_sync.REVISION_PROPERTY) == "r2" and link_sync.replacing(custom) is None, "the copy isn't the target's model now")

    # Putting the first model in the target's place too: the copy stands for no model, the first one's file isn't the blend file's any more
    link_sync.use_for(root, target, "Target")
    check(tlm_blender.PATH_PROPERTY not in custom, "two models write the target's file")
    end = time.time() + 5.0
    while len(fake.of("unlink_model")) < 2 and time.time() < end:
        time.sleep(0.02)

    # The first model stands for no model until it's linked as the target's
    unlinked = [header["uri"] for header, _ in fake.of("unlink_model")]
    check(unlinked == [target_uri, "res://%s/OGI/Crash" % PACKAGE], "unlinked %s" % unlinked)
    check(link_sync.released() == [model], "released %s" % link_sync.released())
    clear_replacements()

    # Two models of the scene standing for one of TT Lab's: the one given another model's file leaves the other linked
    first, second = tlm_blender.import_file(bpy.context, model), tlm_blender.import_file(bpy.context, model)
    crash = "res://%s/OGI/Crash" % PACKAGE
    check(tick_until(lambda: first.get(link_sync.MODEL_URI_PROPERTY) == crash and second.get(link_sync.MODEL_URI_PROPERTY) == crash), "the copies didn't link")
    before = len(fake.of("unlink_model"))
    link_sync.use_for(first, os.path.join(project_root, "assets", PACKAGE, "OGI", "Other.tlm"), "Other")
    link_sync.use_for(second, os.path.join(project_root, "assets", PACKAGE, "OGI", "Third.tlm"), "Third")
    end = time.time() + 5.0
    while len(fake.of("unlink_model")) < before + 1 and time.time() < end:
        time.sleep(0.02)

    time.sleep(0.2)
    unlinked = [header["uri"] for header, _ in fake.of("unlink_model")][before:]
    check(unlinked == [crash], "unlinked %s while another model stood for it" % unlinked)
    clear_replacements()


def undo_and_redo_keep_what_tt_lab_made(fake, root_name):
    """A model's own copy keeps the Blender ID TT Lab made a material of in every undo step having it: undone and redone, or undone to it
    from a copy of it, it's that material again, and no other is made. The picker links the model to the project's material again, which
    the link asks TT Lab for."""
    def skin():
        return next(child for child in tlm_blender._descendants(bpy.data.objects[root_name]) if tlm_blender.role_of(child) == "skin")

    def make_own(name):
        with bpy.context.temp_override(object=skin(), material=bpy.data.materials[name]):
            check(bpy.ops.ttt.material_make_own("EXEC_DEFAULT", True) == {"FINISHED"}, "%s wasn't made the model's own" % name)

        made = "%s %s" % (name, root_name)
        check(tick_until(lambda: bpy.data.materials[made].get(tlm_blender.URI_PROPERTY)), "TT Lab didn't make %s" % made)
        return made

    def drawn():
        return sorted({slot.material.name for slot in skin().material_slots if slot.material})

    bpy.ops.ed.undo_push(message="Linked")
    own = make_own("Crash Fur")
    uri = bpy.data.materials[own][tlm_blender.URI_PROPERTY]
    made = len(fake.of("create_material"))
    bpy.ops.ed.undo()
    check(drawn() == ["Crash Fur"], "undo didn't give the skin the project's material back: %s" % drawn())
    bpy.ops.ed.redo()
    check(tick_until(lambda: bpy.data.materials[own].get(tlm_blender.URI_PROPERTY) == uri), "redo didn't bring back what TT Lab made of the copy")
    tick_until(lambda: False, 0.6)
    check(len(fake.of("create_material")) == made, "redo made another material in TT Lab: %s" % [header["name"] for header, _ in fake.of("create_material")][made:])

    # The copy TT Lab made is the project's, which can be made the model's own too: undone, it's the copy again
    again = make_own(own)
    made = len(fake.of("create_material"))
    bpy.ops.ed.undo()
    check(drawn() == [own] and again not in bpy.data.materials, "undo didn't give the skin the copy back: %s" % drawn())
    check(tick_until(lambda: bpy.data.materials[own].get(tlm_blender.URI_PROPERTY) == uri), "undo lost what TT Lab made of the copy")
    tick_until(lambda: False, 0.6)
    check(len(fake.of("create_material")) == made, "undo made another material in TT Lab: %s" % [header["name"] for header, _ in fake.of("create_material")][made:])

    # Linked to the project's material again, TT Lab is asked what it has of it
    linked = len(fake.of("link_model"))
    with bpy.context.temp_override(object=skin(), material=bpy.data.materials[own]):
        check(bpy.ops.ttt.material_link_project("EXEC_DEFAULT", True, material=FUR) == {"FINISHED"}, "the model wasn't linked to the project's material")

    check(drawn() == ["Crash Fur"], "the skin draws %s" % drawn())
    check(tick_until(lambda: len(fake.of("link_model")) > linked and link_sync.link_of(bpy.data.objects[root_name]) is not None
                     and not link_sync.link_of(bpy.data.objects[root_name]).linking), "the model wasn't linked again")
    check(FUR in fake.of("link_model")[-1][0]["materials"], "linked again with %s" % fake.of("link_model")[-1][0]["materials"])


def undoing_keeps_a_new_materials_id(fake, root_name):
    """A material of Blender's New button has no Blender ID in the undo step making it, it gets one a moment after: undone to that step it
    gets the same one again, which TT Lab made a material of, and no other is made."""
    def body():
        return next(child for child in tlm_blender._descendants(bpy.data.objects[root_name]) if tlm_blender.role_of(child) == "skin")

    slot = body().material_slots[0]
    before = slot.material
    material = bpy.data.materials.new("Button New")
    slot.material = material
    bpy.ops.ed.undo_push(message="New")
    materials.make_drawn_twin_tech(bpy.data.objects[root_name])
    bpy.ops.ed.undo_push(message="Settings")
    given = bpy.data.materials["Button New"][tlm_blender.BLENDER_ID_PROPERTY]
    check(tick_until(lambda: bpy.data.materials["Button New"].get(tlm_blender.URI_PROPERTY)), "TT Lab didn't make the new material")
    uri = bpy.data.materials["Button New"][tlm_blender.URI_PROPERTY]
    made = len(fake.of("create_material"))

    bpy.ops.ed.undo()
    check(not bpy.data.materials["Button New"].get(tlm_blender.BLENDER_ID_PROPERTY), "the undo step had the Blender ID, nothing's tested")
    materials.make_drawn_twin_tech(bpy.data.objects[root_name])
    check(bpy.data.materials["Button New"][tlm_blender.BLENDER_ID_PROPERTY] == given, "undone, the material got another Blender ID")
    check(tick_until(lambda: bpy.data.materials["Button New"].get(tlm_blender.URI_PROPERTY) == uri), "undone, the material isn't what TT Lab made")
    sent = fake.of("create_material")[made:]
    check(all(header["blender_id"] == given for header, _ in sent), "undone, it was sent as %s" % [header["blender_id"] for header, _ in sent])
    body().material_slots[0].material = before


def the_game_name_renames_the_material(fake, root_name):
    """The Twin Tech Material panel's Game Name is the material's name: Blender's material takes it at once and TT Lab's asset follows, in Edit
    Mode too, where nothing of it went to TT Lab until Object Mode. What comes from TT Lab doesn't rename anything."""
    def skin():
        return next(child for child in tlm_blender._descendants(bpy.data.objects[root_name]) if tlm_blender.role_of(child) == "skin")

    def renamed_to(name):
        return any(header.get("name") == name for header, _ in fake.of("rename"))

    def game_name_sent(name):
        return any(isinstance(header.get("data"), dict) and header["data"].get("Name") == name for header, _ in fake.of("update_material"))

    slot = skin().material_slots[0]
    before = slot.material
    material = bpy.data.materials.new("Named")
    slot.material = material
    materials.make_drawn_twin_tech(bpy.data.objects[root_name])
    check(tick_until(lambda: material.get(tlm_blender.URI_PROPERTY)), "TT Lab didn't make the new material")
    settings = material_settings.settings_of(material)

    settings.game_name = "GAME_NAME"
    check(material.name == "GAME_NAME", "the Game Name left the material named %s" % material.name)
    check(tick_until(lambda: renamed_to("GAME_NAME")), "TT Lab wasn't told the new name")
    check(tick_until(lambda: game_name_sent("GAME_NAME")), "TT Lab wasn't sent the Game Name")

    with material_settings.suspended():
        settings.game_name = "FROM_TT_LAB"

    check(material.name == "GAME_NAME", "a Game Name that isn't the user's renamed the material to %s" % material.name)
    settings.game_name = "   "
    check(material.name == "GAME_NAME", "an empty Game Name renamed the material to %s" % material.name)

    bpy.context.view_layer.objects.active = skin()
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        settings.game_name = "IN_EDIT_MODE"
        check(material.name == "IN_EDIT_MODE", "in Edit Mode the Game Name left the material named %s" % material.name)
        check(tick_until(lambda: renamed_to("IN_EDIT_MODE")), "in Edit Mode TT Lab wasn't told the new name")
        check(tick_until(lambda: game_name_sent("IN_EDIT_MODE")), "in Edit Mode TT Lab wasn't sent the Game Name")
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    slot.material = before


def renaming_names_the_game_and_the_file(fake, root_name):
    """A material renamed in Blender gives the game's name its name, and TT Lab names the file of one it made after it while it has none:
    the URI ends in the new name, what's sent of it then goes there. Undone and redone, TT Lab follows; a copy keeps the game's name."""
    def skin():
        return next(child for child in tlm_blender._descendants(bpy.data.objects[root_name]) if tlm_blender.role_of(child) == "skin")

    def uri_of(name):
        return "res://%s/Material/%s" % (PACKAGE, name)

    def renamed(uri, name):
        return any(header["uri"] == uri and header["name"] == name for header, _ in fake.of("rename"))

    slot = skin().material_slots[0]
    before = slot.material
    material = bpy.data.materials.new("Material")
    name = material.name
    slot.material = material
    materials.make_drawn_twin_tech(bpy.data.objects[root_name])
    check(tick_until(lambda: material.get(tlm_blender.URI_PROPERTY) == uri_of(name)), "TT Lab didn't make %s" % name)
    settings = material_settings.settings_of(material)
    check(tick_until(lambda: settings.blender_name == name), "the material's name wasn't looked at")
    bpy.ops.ed.undo_push(message="Made")

    material.name = "another_name"
    bpy.ops.ed.undo_push(message="Renamed")
    check(tick_until(lambda: settings.game_name == "another_name"), "the rename left the Game Name %s" % settings.game_name)
    check(tick_until(lambda: material.get(tlm_blender.URI_PROPERTY) == uri_of("another_name")), "the URI stayed %s" % material.get(tlm_blender.URI_PROPERTY))
    link = link_sync.link_of(bpy.data.objects[root_name])
    check(link.names.get(uri_of("another_name")) == "another_name" and uri_of(name) not in link.names, "the link knows %s" % link.names)
    check(tick_until(lambda: any(header["data"].get("Name") == "another_name" for header, _ in fake.of("update_material"))), "the Game Name wasn't sent")
    asked = [header["type"] for header, _ in fake.received]
    after = [header for header, _ in fake.received[len(asked) - asked[::-1].index("rename"):] if header["type"] == "update_material"]
    check(all(header["uri"] != uri_of(name) for header in after), "what was sent after the rename went to the old URI")

    # Undone, the material has the URI it had before TT Lab's answer: it's the one TT Lab has at the new URI, which follows the old name
    bpy.ops.ed.undo()
    material = bpy.data.materials[name]
    check(tick_until(lambda: renamed(uri_of("another_name"), name)), "undo's name wasn't sent for TT Lab's URI: %s" % [header for header, _ in fake.of("rename")])
    check(tick_until(lambda: material.get(tlm_blender.URI_PROPERTY) == uri_of(name)), "undo left the URI %s" % material.get(tlm_blender.URI_PROPERTY))
    check(material_settings.settings_of(material).game_name == name, "undo left the Game Name %s" % material_settings.settings_of(material).game_name)
    bpy.ops.ed.redo()
    material = bpy.data.materials["another_name"]
    check(tick_until(lambda: material.get(tlm_blender.URI_PROPERTY) == uri_of("another_name")), "redo left the URI %s" % material.get(tlm_blender.URI_PROPERTY))
    check(tick_until(lambda: material_settings.settings_of(material).game_name == "another_name"), "redo left the Game Name %s" % material_settings.settings_of(material).game_name)

    # A copy (Blender's numbers it) isn't a rename: it keeps the game's name
    copy = material.copy()
    check(tick_until(lambda: material_settings.settings_of(copy).blender_name == copy.name), "the copy wasn't looked at")
    check(material_settings.settings_of(copy).game_name == "another_name", "the copy's Game Name is %s" % material_settings.settings_of(copy).game_name)
    bpy.data.materials.remove(copy)
    skin().material_slots[0].material = before


def a_copy_doesnt_rename_what_it_was_copied_from(fake, root_name):
    """A copy has the URI of what it was copied from until the timer splits it off: drawn in its place meanwhile, it was taken for it renamed,
    and the project's material got the copy's name."""
    root = bpy.data.objects[root_name]
    original = next(child for child in tlm_blender._descendants(root) if tlm_blender.role_of(child) == "skin").material_slots[0].material
    # Every part drawing it: the copy takes its place in what the model draws
    slots = [slot for child in tlm_blender._descendants(root) if child.type == "MESH" for slot in child.material_slots if slot.material == original]
    link = link_sync.link_of(root)
    uri = original[tlm_blender.URI_PROPERTY]
    link.names[uri] = original.name
    renames = len(fake.of("rename"))
    copy = original.copy()
    for slot in slots:
        slot.material = copy

    link_sync._send_renames(link, link_sync._linked_materials(link))
    check(tick_until(lambda: not link.client.pending()), "the link didn't settle")
    check(len(fake.of("rename")) == renames, "the copy renamed the project's material: %s" % [header for header, _ in fake.of("rename")][renames:])
    check(link.names[uri] == original.name, "the link took it for %s" % link.names[uri])

    # Renamed for real it's told, with the copy gone
    for slot in slots:
        slot.material = original

    bpy.data.materials.remove(copy)
    name = original.name
    original.name = name + " Renamed"
    link_sync._send_renames(link, link_sync._linked_materials(link))
    check(tick_until(lambda: len(fake.of("rename")) > renames), "the renamed material wasn't told")
    original.name = name
    link_sync._send_renames(link, link_sync._linked_materials(link))
    check(tick_until(lambda: not link.client.pending()), "the link didn't settle")


def syncing_writes_every_animation(fake, root_name):
    """Animations made in Blender and left for another one are the model's: syncing wrote only the one playing (Blender 5 doesn't stash the
    action it switches from, which was taken for deleted)."""
    root = bpy.data.objects[root_name]
    armature = tlm_blender.armature_of(root)
    played = armature.animation_data.action
    made = []
    for name in ("Jump", "Dance"):
        action = bpy.data.actions.new(name)
        bag = tlm_blender._channelbag(action, action.slots.new("OBJECT", armature.name))
        fcurve = bag.fcurves.new('pose.bones["Joint 1"].location', index=0)
        fcurve.keyframe_points.insert(0, 0.0)
        fcurve.keyframe_points.insert(4, 1.0)
        # Played as the Action Editor plays it
        armature.animation_data.action = action
        bpy.context.view_layer.update()
        made.append(name)

    armature.animation_data.action = played
    bpy.context.view_layer.update()
    writes = len(fake.of("write_model"))
    check(save_hook.sync() == [], "the model wasn't synced")
    check(tick_until(lambda: len(fake.of("write_model")) > writes), "syncing didn't write the model")
    written = tlm.TlmFile.from_bytes(fake.of("write_model")[-1][1])
    animations = [animation["name"] for animation in tlm.find_child(written.root, "armature")["animations"]]
    check(set(made + ["Walk", "Wave"]) <= set(animations), "syncing wrote the animations %s" % animations)


def main():
    twin_tech_tools.register()
    # Saving writes the models, as Always on Save does: these checks are of what's written
    save_hook.SYNC_ON_SAVE = "ALWAYS"
    for blender_object in list(bpy.data.objects):
        bpy.data.objects.remove(blender_object)

    directory = tempfile.mkdtemp(prefix="ttt_link_")
    fake = None
    try:
        project_root = os.path.join(directory, "Test")
        model = make_project(project_root)
        fake = FakeTTLab(STATE, project_root, UUID, PACKAGE, tlm_blender.ADDON_VERSION, link_revision="r1",
                         link_materials=[{"uri": FUR, "name": "Crash Fur", "data": gs_material.new_material("CRASH_FUR", skin=True, textured=False)}],
                         write_revision="r2")
        root = tlm_blender.import_file(bpy.context, model)

        check(tick_until(lambda: link_sync.is_linked(root) and fake.of("link_model")), "the model didn't link")
        check(fake.of("hello")[0][0]["token"] == "secret" and fake.of("link_model")[0][0]["path"] == model, "the hello or link isn't the model's")
        check(tick_until(lambda: root.get(link_sync.MODEL_URI_PROPERTY) == "res://%s/OGI/Crash" % PACKAGE), "the model didn't learn its URI")

        # A setting changed in Blender goes once it stayed for a moment
        material = bpy.data.materials["Crash Fur"]
        material_settings.settings_of(material).render_bucket = "BUCKET_6"
        check(tick_until(lambda: fake.of("update_material")), "the changed setting wasn't sent")
        update = fake.of("update_material")[-1][0]
        check(update["uri"] == FUR and update["changed"] == [["DmaChainIndex"]] and update["data"]["DmaChainIndex"] == 6, "the update is %s" % update)

        # What TT Lab changes comes in
        theirs = json.loads(json.dumps(fake.material))
        theirs["DmaChainIndex"] = 6
        theirs["Shaders"][0]["FixedAlphaValue"] = 77
        fake.push({"type": "material_changed", "uri": FUR, "data": theirs})
        check(tick_until(lambda: material_settings.settings_of(material).shaders[0].fixed_alpha == 77), "TT Lab's change didn't come in")
        check(material_settings.settings_of(material).render_bucket == "BUCKET_6", "Blender's change was lost")
        sent_before = len(fake.of("update_material"))
        tick_until(lambda: False, 0.6)
        check(len(fake.of("update_material")) == sent_before, "what came from TT Lab went back to it")

        # Textured, the material keeps drawing the scene's picture of its texture, and one the scene has none of (TT Lab's, not saved yet)
        # is TT Lab's picture
        fur_texture, unseen = "res://%s/Texture/Fur" % PACKAGE, "res://%s/Texture/Unseen" % PACKAGE
        picture = bpy.data.images.new("Fur", 4, 4)
        picture[material_settings.TEXTURE_URI_PROPERTY] = fur_texture
        picture[material_settings.PNG_CONFIRMED_PROPERTY] = tlm_blender_png_hash(picture)
        # A picture of Blender's TT Lab made a texture of keeps its Blender ID
        picture[material_settings.IMAGE_ID_PROPERTY] = "fur-picture"
        textured = json.loads(json.dumps(theirs))
        textured["Shaders"][0]["TextureId"] = {"_uri": fur_texture}
        textured["Shaders"][0]["FixedAlphaValue"] = 78
        fake.push({"type": "material_changed", "uri": FUR, "data": textured})
        check(tick_until(lambda: material_settings.settings_of(material).shaders[0].fixed_alpha == 78), "the textured change didn't come in")
        check(material_settings.settings_of(material).shaders[0].image == picture, "the material lost its picture")
        # The same again is no change of picture: no undo step
        again = link_sync._take(link_sync.link_of(root), {"type": "material_changed", "uri": FUR, "data": json.loads(json.dumps(textured))}, b"")
        check(again is None, "TT Lab's texture of the picture was taken for another picture: %s" % again)
        textured = json.loads(json.dumps(textured))
        textured["Shaders"][0]["TextureId"] = {"_uri": unseen}
        fake.push({"type": "material_changed", "uri": FUR, "data": textured})
        check(tick_until(lambda: material_settings.settings_of(material).shaders[0].image is not None
                         and material_settings.settings_of(material).shaders[0].image.get(material_settings.TEXTURE_URI_PROPERTY) == unseen), "TT Lab's picture wasn't drawn")
        check(any(header["uri"] == unseen for header, _ in fake.of("get_picture")), "TT Lab's picture wasn't asked for")
        # The scene's picture of the texture made of Blender's is TT Lab's texture: relinking takes nothing for a change of picture
        sent_before = len(fake.of("update_material"))
        tick_until(lambda: False, 0.6)
        check(len(fake.of("update_material")) == sent_before, "what came from TT Lab went back to it")

        # A material and picture made in Blender are made in TT Lab, the picture first
        body = next(child for child in tlm_blender._descendants(root) if tlm_blender.role_of(child) == "body")
        made = bpy.data.materials.new("Painted")
        made.use_nodes = True
        texture = made.node_tree.nodes.new("ShaderNodeTexImage")
        picture = bpy.data.images.new("Wood", 4, 4)
        texture.image = picture
        made.node_tree.links.new(texture.outputs["Color"], made.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
        # Every face of the body draws with it
        body.data.materials.clear()
        body.data.materials.append(made)
        from twin_tech_tools import materials
        materials.make_drawn_twin_tech(root)
        check(tick_until(lambda: made.get(tlm_blender.URI_PROPERTY)), "the material made in Blender wasn't made in TT Lab")
        kinds = [header["type"] for header, _ in fake.received if header["type"].startswith("create_")]
        check(kinds == ["create_picture", "create_material"], "made %s" % kinds)
        check(fake.of("create_picture")[0][1].startswith(b"\x89PNG"), "the picture didn't go with its PNG")
        # The node tree was made again of the settings, the picture is the image itself
        check(picture.get(material_settings.TEXTURE_URI_PROPERTY) == "res://%s/Texture/Wood" % PACKAGE, "the picture didn't learn its texture")

        # Saving the blend file writes the model through TT Lab and saves what Blender made and changed, never into the model's file
        with open(model, "rb") as file:
            before = file.read()
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(directory, "scene.blend"))
        check(tick_until(lambda: fake.of("save") and root.get(link_sync.REVISION_PROPERTY) == "r2"), "saving didn't write the model through TT Lab")
        write = fake.of("write_model")[0]
        check(write[0]["uri"] == "res://%s/OGI/Crash" % PACKAGE and tlm.TlmFile.from_bytes(write[1]).asset_type == "Ogi", "the written model isn't the model")
        saved = fake.of("save")[0][0]["uris"]
        check(FUR in saved and "res://%s/Material/Painted" % PACKAGE in saved and "res://%s/Texture/Wood" % PACKAGE in saved, "saved %s" % saved)
        with open(model, "rb") as file:
            check(file.read() == before, "the model's file was written in Blender")

        # Undo makes the scene's blocks again, the root among them
        root_name = root.name
        undo_and_redo_keep_what_tt_lab_made(fake, root_name)
        undoing_keeps_a_new_materials_id(fake, root_name)
        the_game_name_renames_the_material(fake, root_name)
        renaming_names_the_game_and_the_file(fake, root_name)
        a_copy_doesnt_rename_what_it_was_copied_from(fake, root_name)
        syncing_writes_every_animation(fake, root_name)
        root = bpy.data.objects[root_name]
        use_for_another_model(fake, root, model, project_root, directory)
    finally:
        link_sync.drop_all()
        if fake is not None:
            fake.close()

        shutil.rmtree(directory, ignore_errors=True)
        shutil.rmtree(STATE, ignore_errors=True)

    print("LINK OK")


main()
