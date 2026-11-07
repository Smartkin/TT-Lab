# Blender tools to work with TwinTech Lab(TT-Lab) files
# Copyright (C) 2025 Smyshliaev "Smartkin" Vladislav
#
# This program is free software; you can redistribute it and/or
# modify it under the terms of the GNU General Public License
# as published by the Free Software Foundation; either version 2
# of the License, or (at your option) any later version.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License
# along with this program; if not, write to the Free Software
# Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

"""The Twin Tech Animation Retargeting panel: the rig the model's animations go to, the table of the joint each of its bones stands for, which
it keeps, and Retarget (retargeting). Picking a rig fills its tables in, and they follow the skeletons: drawing can't change data, so what
it finds out of date is fitted right after."""

import fnmatch
import os
import textwrap
import typing

import bpy
from bpy_extras.io_utils import ImportHelper

from . import pairing
from . import retargeting
from . import tlm
from . import tlm_blender

# The models whose rigs' tables are about to be fitted
_fitting: typing.Set[str] = set()


class TTT_PairRow(bpy.types.PropertyGroup):
    bone: bpy.props.StringProperty(name="Bone", description="A bone of the rig")
    joint: bpy.props.StringProperty(name="Joint", description="The joint of the model the bone stands for: it plays its animations. None makes "
                                                              "it a new joint, at rest. A bone stands for a child of the joint its parent stands for")


class TTT_ShapeRow(bpy.types.PropertyGroup):
    shape: bpy.props.StringProperty(name="Shape Key", description="A shape key of the rig's blend skin")
    source: bpy.props.StringProperty(name="Model's Shape Key", description="The model's shape key whose facial animations it plays, none for none")


def _is_rig(root_holder: bpy.types.Object, candidate: bpy.types.Object) -> bool:
    if candidate.type != "ARMATURE" or not tlm_blender.in_scene(candidate):
        return False

    root = tlm_blender.find_root(candidate)
    return root != root_holder and not retargeting.is_source(root)


def _model(context: bpy.types.Context) -> typing.Optional[bpy.types.Object]:
    root = tlm_blender.find_root(getattr(context, "object", None))
    return root if root is not None and root.get(tlm_blender.KIND_PROPERTY) == "ogi" and not retargeting.is_source(root) else None


def rig_of(root: bpy.types.Object) -> typing.Optional[bpy.types.Object]:
    """The rig the model's animations go to."""
    rig = root.ttt_retarget_rig
    return rig if rig is not None and rig.name in bpy.data.objects and _is_rig(root, rig) else None


def _rig_picked(root: bpy.types.Object, context: bpy.types.Context) -> None:
    rig = rig_of(root)
    if rig is not None and tlm_blender.armature_of(root) is not None:
        # A table that doesn't work for this model was another's
        retargeting.fit_table(root, rig, anew=bool(retargeting.problems(root, rig)))


def _fit_later(root: bpy.types.Object) -> None:
    if root.name in _fitting:
        return

    name = root.name
    _fitting.add(name)

    def fit() -> None:
        _fitting.discard(name)
        model = bpy.data.objects.get(name)
        rig = rig_of(model) if model is not None else None
        if rig is None or tlm_blender.armature_of(model) is None or retargeting.table_fits(model, rig):
            return

        retargeting.fit_table(model, rig)
        for window in bpy.context.window_manager.windows:
            for area in window.screen.areas:
                area.tag_redraw()

    bpy.app.timers.register(fit, first_interval=0.0, persistent=True)


def _wrapped(layout: typing.Any, text: str, icon: str, width: int = 60) -> None:
    column = layout.column(align=True)
    for index, line in enumerate(textwrap.wrap(text, width)):
        column.label(text=line, icon=icon if index == 0 else "BLANK1")


def _draw_table(layout: typing.Any, rig: bpy.types.Object, list_type: typing.Any, table: str, rows: int) -> None:
    """The table under the titles of its columns, which sort it."""
    column = layout.column(align=True)
    split = column.split(factor=list_type.first_column, align=True)
    sorted_by = getattr(rig.data, table + "_sort")
    for name, title in zip(list_type.columns, ("Target: Rig", "Source: Model")):
        button = split.operator(TTT_OT_SortTable.bl_idname, text=title, icon="SORTALPHA", depress=name == sorted_by)
        button.table = table
        button.column = name

    column.template_list(list_type.__name__, "", rig.data, table, rig.data, table + "_index", rows=rows)


class _NamesTable:
    """A table of two columns of names, in its bones' or shape keys' order until a column's title sorts it. The rows have no name of their
    own, which is all UIList's own search and sorting go by."""

    def filter_items(self, context, data, propname):
        rows = getattr(data, propname)
        sorted_by = getattr(data, propname + "_sort")
        order = pairing.sorted_places([getattr(row, sorted_by) for row in rows]) if sorted_by else []
        if not self.filter_name:
            return [], order

        pattern = "*%s*" % self.filter_name.casefold()
        return [self.bitflag_filter_item if any(fnmatch.fnmatchcase(getattr(row, column).casefold(), pattern) for column in self.columns) else 0 for row in rows], order

    def draw_filter(self, context, layout):
        row = layout.row(align=True)
        row.prop(self, "filter_name", text="")
        row.prop(self, "use_filter_invert", text="", icon="ARROW_LEFTRIGHT", toggle=True)


class TTT_UL_Pairs(_NamesTable, bpy.types.UIList):
    columns = ("bone", "joint")
    # The joints' search fields take most of what they're given for their icons, at the Properties editor's width a joint's name needs this
    first_column = 0.4

    def draw_item(self, context, layout, data, item, icon, active_data, active_property, index=0, flt_flag=0):
        root = _model(context)
        source = tlm_blender.armature_of(root) if root is not None else None
        split = layout.split(factor=self.first_column, align=True)
        split.label(text=item.bone)
        if source is not None:
            split.prop_search(item, "joint", source.data, "bones", text="", icon="GROUP_BONE")
        else:
            split.prop(item, "joint", text="")


class TTT_UL_ShapePairs(_NamesTable, bpy.types.UIList):
    columns = ("shape", "source")
    first_column = 0.5

    def draw_item(self, context, layout, data, item, icon, active_data, active_property, index=0, flt_flag=0):
        root = _model(context)
        shape = tlm_blender.shape_object_of(root) if root is not None else None
        keys = shape.data.shape_keys if shape is not None else None
        split = layout.split(factor=self.first_column, align=True)
        split.label(text=item.shape)
        if keys is not None:
            split.prop_search(item, "source", keys, "key_blocks", text="", icon="SHAPEKEY_DATA")
        else:
            split.prop(item, "source", text="")


class TTT_OT_SortTable(bpy.types.Operator):
    """Sorts the table by the names of this column, Joint 2 before Joint 10 and empty ones last. Clicked again, the table is back in the order of the rig's bones"""

    bl_idname = "ttt.sort_table"
    bl_label = "Sort the Table"
    bl_options = {"INTERNAL"}

    table: bpy.props.StringProperty(options={"HIDDEN"})
    column: bpy.props.StringProperty(options={"HIDDEN"})

    @classmethod
    def poll(cls, context):
        root = _model(context)
        return root is not None and rig_of(root) is not None

    def execute(self, context):
        data = rig_of(_model(context)).data
        setting = self.table + "_sort"
        setattr(data, setting, "" if getattr(data, setting) == self.column else self.column)
        return {"FINISHED"}


class TTT_OT_ImportRig(bpy.types.Operator, ImportHelper):
    """Imports a TT Lab model file as the rig the model's animations go to"""

    bl_idname = "ttt.import_rig"
    bl_label = "Import a Rig"
    bl_options = {"REGISTER", "UNDO"}

    filename_ext = ".tlm"
    filter_glob: bpy.props.StringProperty(default="*.tlm", options={"HIDDEN"})

    def execute(self, context):
        root = _model(context)
        if root is None:
            self.report({"ERROR"}, "Select an object of an OGI model")
            return {"CANCELLED"}

        try:
            imported = tlm_blender.import_file(context, self.filepath)
        except (OSError, tlm.TlmError, ValueError) as error:
            self.report({"ERROR"}, "Couldn't import %s: %s" % (self.filepath, error))
            return {"CANCELLED"}

        rig = tlm_blender.armature_of(imported)
        if imported.get(tlm_blender.KIND_PROPERTY) != "ogi" or rig is None:
            tlm_blender.remove_model(imported)
            self.report({"ERROR"}, "%s isn't an OGI with an armature" % os.path.basename(self.filepath))
            return {"CANCELLED"}

        # The file's own animations go, the model's are the ones it plays from now on
        for action in tlm_blender.animations_of(imported):
            bpy.data.actions.remove(action)

        root.ttt_retarget_rig = rig
        # The panel is the model's
        for selected in context.selected_objects:
            selected.select_set(False)

        root.select_set(True)
        context.view_layer.objects.active = root
        return {"FINISHED"}


class TTT_OT_GuessPairs(bpy.types.Operator):
    """Fills the table in again: bones of the joints' indexes or names stand for them, the rest are guessed by which way they and what's under
    them rest from their parents, the rig's bones of no joint new joints"""

    bl_idname = "ttt.guess_pairs"
    bl_label = "Guess the Pairs"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        root = _model(context)
        return root is not None and rig_of(root) is not None

    def execute(self, context):
        root = _model(context)
        pairs = retargeting.guess(tlm_blender.armature_of(root), rig_of(root))
        self.report({"INFO"}, "%d of %d bones stand for joints" % (sum(1 for joint in pairs.values() if joint), len(pairs)))
        return {"FINISHED"}


class TTT_OT_Retarget(bpy.types.Operator):
    """Gives the rig the model's animations: its bones become the joints the table pairs them with (the rest new joints), it plays a copy of
    every animation of the model under its name and ID, and the model's exit points and hulls follow their joints' bones. The model's
    animations are deleted, nothing else of it changes"""

    bl_idname = "ttt.retarget"
    bl_label = "Retarget"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        root = _model(context)
        rig = rig_of(root) if root is not None else None
        if rig is None:
            cls.poll_message_set("Pick the rig the model's animations go to")
            return False

        if not tlm_blender.animations_of(root):
            cls.poll_message_set("%s has no animations to retarget" % root.name)
            return False

        found = retargeting.problems(root, rig)
        if found:
            cls.poll_message_set(found[0])
            return False

        return True

    def execute(self, context):
        root = _model(context)
        rig = rig_of(root)
        if context.object is not None and context.object.mode != "OBJECT":
            bpy.ops.object.mode_set(mode="OBJECT")

        shapes = {row.shape: (row.source or None) for row in rig.data.ttt_shape_pairs} or None
        try:
            model, count, notes = retargeting.retarget(context, root, rig, shapes)
        except ValueError as error:
            self.report({"ERROR"}, "Nothing was retargeted: %s" % error)
            return {"CANCELLED"}

        for selected in context.selected_objects:
            selected.select_set(False)

        model.select_set(True)
        context.view_layer.objects.active = model
        for note in notes:
            self.report({"WARNING"}, note)

        self.report({"INFO"}, "%s plays %d retargeted animations" % (model.name, count))
        return {"FINISHED"}


class TTT_OT_PairShapes(bpy.types.Operator):
    """Fills the shape keys' table in again: of the same name, then in their order"""

    bl_idname = "ttt.pair_shapes"
    bl_label = "Pair the Shape Keys"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        root = _model(context)
        return root is not None and rig_of(root) is not None

    def execute(self, context):
        root = _model(context)
        rig = rig_of(root)
        rig_root = tlm_blender.find_root(rig)
        retargeting.set_shape_table(rig, pairing.pair_shapes(retargeting.shape_names(root), retargeting.shape_names(rig_root)))
        return {"FINISHED"}


class TTT_PT_Retargeting(bpy.types.Panel):
    """Plays the model's animations on another rig, they leave the model"""

    bl_label = "Twin Tech Animation Retargeting"
    bl_space_type = "PROPERTIES"
    bl_region_type = "WINDOW"
    bl_context = "object"
    bl_options = {"DEFAULT_CLOSED"}

    @classmethod
    def poll(cls, context):
        return _model(context) is not None

    def draw(self, context):
        layout = self.layout
        root = _model(context)
        if tlm_blender.armature_of(root) is None:
            layout.label(text="%s has no armature to retarget from" % root.name, icon="ERROR")
            return

        layout.label(text="%d animations of %s" % (len(tlm_blender.animations_of(root)), root.name), icon="ACTION")
        row = layout.row(align=True)
        row.prop(root, "ttt_retarget_rig", text="Rig")
        row.operator(TTT_OT_ImportRig.bl_idname, text="", icon="FILE_3D")
        rig = rig_of(root)
        if rig is None:
            layout.label(text="Pick the armature the model's animations go to, or import a model file's", icon="INFO")
            return

        if not retargeting.table_fits(root, rig):
            _fit_later(root)

        _draw_table(layout, rig, TTT_UL_Pairs, "ttt_pairs", 8)
        layout.operator(TTT_OT_GuessPairs.bl_idname, icon="AUTO")
        for problem in retargeting.problems(root, rig):
            _wrapped(layout, problem, "ERROR")

        if retargeting.shape_names(root) and retargeting.shape_names(tlm_blender.find_root(rig)):
            layout.label(text="Shape Keys", icon="SHAPEKEY_DATA")
            _draw_table(layout, rig, TTT_UL_ShapePairs, "ttt_shape_pairs", 3)
            layout.operator(TTT_OT_PairShapes.bl_idname, icon="AUTO")

        # What a retarget couldn't carry over to the rig's model
        rig_root = tlm_blender.find_root(rig)
        for note in retargeting.notes_of(rig_root) if rig_root is not None else []:
            _wrapped(layout, note, "INFO")

        layout.operator(TTT_OT_Retarget.bl_idname, icon="ARMATURE_DATA")


def register():
    bpy.types.Armature.ttt_pairs = bpy.props.CollectionProperty(type=TTT_PairRow)
    bpy.types.Armature.ttt_pairs_index = bpy.props.IntProperty(options={"HIDDEN"})
    bpy.types.Armature.ttt_shape_pairs = bpy.props.CollectionProperty(type=TTT_ShapeRow)
    bpy.types.Armature.ttt_shape_pairs_index = bpy.props.IntProperty(options={"HIDDEN"})
    # The columns the tables are sorted by, none for the order of the bones and shape keys
    bpy.types.Armature.ttt_pairs_sort = bpy.props.StringProperty(options={"HIDDEN"})
    bpy.types.Armature.ttt_shape_pairs_sort = bpy.props.StringProperty(options={"HIDDEN"})
    bpy.types.Object.ttt_retarget_rig = bpy.props.PointerProperty(type=bpy.types.Object, name="Rig", poll=_is_rig, update=_rig_picked,
                                                                  description="The armature the model's animations go to")


def unregister():
    for owner, name in ((bpy.types.Armature, "ttt_pairs"), (bpy.types.Armature, "ttt_pairs_index"), (bpy.types.Armature, "ttt_pairs_sort"),
                        (bpy.types.Armature, "ttt_shape_pairs"), (bpy.types.Armature, "ttt_shape_pairs_index"), (bpy.types.Armature, "ttt_shape_pairs_sort"),
                        (bpy.types.Object, "ttt_retarget_rig")):
        if hasattr(owner, name):
            delattr(owner, name)
