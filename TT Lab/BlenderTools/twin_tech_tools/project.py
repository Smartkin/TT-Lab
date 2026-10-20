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

"""The TT Lab project a model file belongs to, and its material and texture assets.

A project is the folder holding a `.tson` file. Every asset has a `<name>.json` with its URI next to its data: a material's
`.data` is JSON with its shaders, a texture's data is a `.png`. Nothing here needs Blender.
"""

import json
import os
import typing

PROJECT_EXTENSION = ".tson"
# The project's override of one of the game's assets, next to the data file that takes the place of the game's (TT Lab's OverrideFile)
OVERRIDE_EXTENSION = ".override"
# The game's packages, named the same in every project (TT Lab's RetailPackages), with the version of the game they're of
RETAIL_PACKAGES = {"res://Global PS2": "PS2", "res://PS2": "PS2", "res://Global XBOX": "XBOX", "res://XBOX": "XBOX"}
_GLOBAL_PACKAGES = ("res://Global PS2", "res://Global XBOX")
_MATERIAL_TYPE = "TT_Lab.Assets.Graphics.Material"
_TEXTURE_TYPE = "TT_Lab.Assets.Graphics.Texture"
_ASSET_FOLDERS = ("Material", "Texture")


class ProjectMaterial:
    def __init__(self, uri: str, name: str, package: str, data_path: str):
        self.uri = uri
        self.name = name
        self.package = package
        self.data_path = data_path
        self._shaders: typing.Optional[typing.List[typing.Dict[str, typing.Any]]] = None
        self.material_name = name

    @property
    def shaders(self) -> typing.List[typing.Dict[str, typing.Any]]:
        """The material's shaders as TT Lab saved them, read when first needed."""
        if self._shaders is None:
            data = self.read()
            self._shaders = [shader for shader in data.get("Shaders", []) if isinstance(shader, dict)] if data is not None else []

        return self._shaders

    def read(self) -> typing.Optional[typing.Dict[str, typing.Any]]:
        """The material's data as TT Lab has it saved now, None when it can't be read."""
        data = _load_json(self.data_path)
        if not isinstance(data, dict):
            return None

        self.material_name = str(data.get("Name", self.name))
        return data

    def texture_uris(self) -> typing.List[str]:
        return [uri for uri in (uri_of(shader.get("TextureId")) for shader in self.shaders) if uri]

    @property
    def location(self) -> str:
        """Where in its package the material is, a scenery's chunk or a PSM's image. Empty for the package's own materials."""
        return _location(self.uri)

    @property
    def label(self) -> str:
        """The name with where the material is, many chunks have materials of the same name."""
        return "%s (%s)" % (self.name, self.location) if self.location else self.name


class ProjectTexture:
    def __init__(self, uri: str, name: str, png_path: str, package: str = ""):
        self.uri = uri
        self.name = name
        self.png_path = png_path
        self.package = package

    @property
    def label(self) -> str:
        """The name with where the texture is, chunks and skies have textures of the same name."""
        location = _location(self.uri)
        return "%s (%s)" % (self.name, location) if location else self.name


def _location(uri: str) -> str:
    path = uri.split("://", 1)[-1].split("/")
    return "/".join(path[1:-2]) if len(path) > 3 else ""


class Project:
    def __init__(self, root: str):
        self.root = root
        # Made once with the project, a project copied or moved keeps it
        self.uuid = _project_value(root, "UUID")
        self.materials: typing.Dict[str, ProjectMaterial] = {}
        self.textures: typing.Dict[str, ProjectTexture] = {}
        self._first_dependencies: typing.Dict[str, str] = {}
        self._index()

    @property
    def assets_path(self) -> str:
        return os.path.join(self.root, "assets")

    def version_of(self, package: typing.Optional[str]) -> str:
        """The version of the game a package's assets are for, "PS2" or "XBOX": the version of the package it was made on, its first
        dependency, followed to one of the game's packages like TT Lab's Project.GetPlatform, PS2 when it gets to none."""
        visited = set()
        current = package or ""
        while current and current not in visited:
            if current in RETAIL_PACKAGES:
                return RETAIL_PACKAGES[current]

            visited.add(current)
            current = self._first_dependency(current)

        return "PS2"

    def _first_dependency(self, package: str) -> str:
        """A package's first dependency, its file is in a folder of its name under the assets."""
        if package not in self._first_dependencies:
            dependencies = self._dependencies(package)
            self._first_dependencies[package] = dependencies[0] if dependencies else ""

        return self._first_dependencies[package]

    def _dependencies(self, package: str) -> typing.List[str]:
        name = package.split("://", 1)[-1]
        metadata = _load_json(os.path.join(self.assets_path, name, name + ".json"))
        dependencies = metadata.get("Dependencies") if isinstance(metadata, dict) else None
        return [uri for uri in (uri_of(dependency) for dependency in dependencies) if uri] if isinstance(dependencies, list) else []

    def packages_used_by(self, package: str) -> typing.List[str]:
        """The package and every package it depends on, theirs too, whose assets its assets use without TT Lab asking for a dependency.
        Packages may depend on each other in a circle."""
        found = [package]
        for current in found:
            for dependency in self._dependencies(current):
                if dependency not in found:
                    found.append(dependency)

        return found

    def _index(self) -> None:
        for directory, directories, files in os.walk(self.assets_path):
            directories.sort()
            if os.path.basename(directory) not in _ASSET_FOLDERS:
                continue

            for file in sorted(files):
                if not file.endswith(".json"):
                    continue

                path = os.path.join(directory, file)
                metadata = _load_json(path)
                if not isinstance(metadata, dict):
                    continue

                uri = uri_of(metadata.get("URI"))
                asset_type = type_key_of(metadata.get("Type"))
                name = str(metadata.get("Alias") or metadata.get("InvariantName") or os.path.splitext(file)[0])
                base = os.path.splitext(path)[0]
                if asset_type == _MATERIAL_TYPE:
                    self.materials[uri] = ProjectMaterial(uri, name, uri_of(metadata.get("Package")), base + ".data")
                elif asset_type == _TEXTURE_TYPE:
                    self.textures[uri] = ProjectTexture(uri, name, base + ".png", uri_of(metadata.get("Package")))

    def texture_of(self, material: ProjectMaterial) -> typing.Optional[ProjectTexture]:
        """The texture the material is drawn with, its first shader's that has one."""
        for uri in material.texture_uris():
            texture = self.textures.get(uri)
            if texture is not None and os.path.exists(texture.png_path):
                return texture

        return None


def find_root(path: str) -> typing.Optional[str]:
    """The folder of the project the file is in, None when it isn't in one. A path that isn't one of this computer (another system's, like
    a Windows path on Linux) is in none: made absolute it'd be taken from the working directory."""
    if not path or not os.path.isabs(path):
        return None

    directory = os.path.dirname(os.path.abspath(path))
    while True:
        try:
            if any(name.endswith(PROJECT_EXTENSION) for name in os.listdir(directory)):
                return directory
        except OSError:
            pass

        parent = os.path.dirname(directory)
        if parent == directory:
            return None

        directory = parent


def _project_file(root: str) -> typing.Optional[str]:
    try:
        files = sorted(name for name in os.listdir(root) if name.endswith(PROJECT_EXTENSION))
    except OSError:
        files = []

    return os.path.join(root, files[0]) if files else None


def _project_value(root: str, key: str) -> str:
    path = _project_file(root)
    data = _load_json(path) if path is not None else None
    value = data.get(key) if isinstance(data, dict) else None
    return str(value) if value else ""


def uuid_of(root: str) -> str:
    """The project's UUID, the same in its copies."""
    return _project_value(root, "UUID")


def version_of_file(path: str) -> str:
    """The version of the game a file of a project's assets is for, "PS2" or "XBOX". TT Lab takes a package it can't tell for PS2,
    and so is a file outside of a project."""
    project = open_project(path) if path else None
    package = home_package_of(project.root, path) if project is not None else None
    return project.version_of(package) if project is not None and package is not None else "PS2"


def package_of(root: str, path: str) -> typing.Optional[str]:
    """The URI of the package the file is in, packages are the folders right under the project's assets."""
    parts = _parts_in_assets(root, path)
    return "res://" + parts[0] if len(parts) > 1 and parts[0] != ".." else None


def home_package_of(root: str, path: str) -> typing.Optional[str]:
    """The package whose asset the file is of, like TT Lab's HomePackage: a package keeps what it has of the game's packages (its overrides
    of the game's assets and their data files, what it added to the game's chunks) in a folder named after the game's package, a file
    there is of the game's package."""
    package = package_of(root, path)
    if package is None or package in RETAIL_PACKAGES:
        return package

    parts = _parts_in_assets(root, path)
    mirrored = "res://" + parts[1] if len(parts) > 2 else ""
    return mirrored if mirrored in RETAIL_PACKAGES else package


def _parts_in_assets(root: str, path: str) -> typing.List[str]:
    return os.path.relpath(os.path.abspath(path), os.path.join(root, "assets")).split(os.sep)


def model_asset_of(path: str) -> typing.Optional[typing.Dict[str, str]]:
    """The URI and name of the project's asset whose data file the file is, by the asset's `<name>.json` next to it, or for a data file of
    the project's override of one of the game's assets by the `<name>.override` naming it. None for a file that isn't the data file of one
    of a project's assets (a prefab's model, a file of no project)."""
    root = find_root(path)
    if root is None or package_of(root, path) is None:
        return None

    base = os.path.splitext(os.path.abspath(path))[0]
    metadata = _load_json(base + ".json")
    if not isinstance(metadata, dict):
        return _overridden_asset_of(root, path, base)

    uri = uri_of(metadata.get("URI"))
    if not uri.startswith("res://"):
        return None

    return {"uri": uri, "name": str(metadata.get("Alias") or metadata.get("InvariantName") or os.path.splitext(os.path.basename(path))[0])}


def _overridden_asset_of(root: str, path: str, base: str) -> typing.Optional[typing.Dict[str, str]]:
    """The game's asset whose data file the file is in the project's override of it: the override names the asset and its data file, the
    name is the override's own or the game's asset's."""
    override = _load_json(base + OVERRIDE_EXTENSION)
    if not isinstance(override, dict):
        return None

    uri = uri_of(override.get("Asset"))
    data = override.get("Data")
    if not uri.startswith("res://") or not isinstance(data, dict) or os.path.normcase(str(data.get("File", ""))) != os.path.normcase(os.path.basename(path)):
        return None

    values = override.get("Set")
    name = values.get("Alias") if isinstance(values, dict) else None
    if not name:
        retail = _load_json(os.path.join(root, "assets", *uri.split("://", 1)[-1].split("/")) + ".json")
        name = (retail.get("Alias") or retail.get("InvariantName")) if isinstance(retail, dict) else None

    return {"uri": uri, "name": str(name or uri.rsplit("/", 1)[-1])}


def is_global_package_file(path: str) -> bool:
    """Whether a file of a project's assets is of one of the global packages (the startup's and the default chunk's assets), whose
    materials the game draws in other render buckets: in their folders, or in a package's folders of what it keeps of them."""
    root = find_root(path)
    return root is not None and home_package_of(root, path) in _GLOBAL_PACKAGES


def is_legacy(root: str) -> bool:
    """Whether the project writes the game's packages in place (its legacy mode): a project's file without it was written before TT Lab
    kept them as the game has them."""
    path = _project_file(root)
    data = _load_json(path) if path is not None else None
    return not isinstance(data, dict) or bool(data.get("LegacyMode", True))


def read_only_reason(path: str) -> typing.Optional[str]:
    """Why the file can't be written past TT Lab, None when it can: a file of one of the game's packages, which TT Lab keeps as the game
    has them while the project isn't in legacy mode. TT Lab writes what changes of them into the project's overrides."""
    root = find_root(path) if path else None
    package = package_of(root, path) if root is not None else None
    if package not in RETAIL_PACKAGES or is_legacy(root):
        return None

    return ("%s is a file of the game's package %s, which TT Lab keeps as the game has it: edit the model with TT Lab's Edit in Blender, which "
            "keeps what changes in the project's override of it, or switch the project's legacy mode on" % (os.path.basename(path), package.split("://", 1)[-1]))


def platform_of(package: str) -> typing.Optional[str]:
    """The version of the game whose package it is, None for the project's own packages."""
    return RETAIL_PACKAGES.get(package)


_projects: typing.Dict[str, Project] = {}


def open_project(path: str, refresh: bool = False) -> typing.Optional[Project]:
    """The project the file is in, read-only: indexed once and reused, again when asked to (importing a model reads what TT Lab made since)."""
    return open_project_at(find_root(path) or "", refresh)


def open_project_at(root: str, refresh: bool = False) -> typing.Optional[Project]:
    """The project of the folder, like open_project. A path in it isn't the folder: its search starts at the path's own folder."""
    if not root or _project_file(root) is None:
        return None

    if refresh or root not in _projects:
        _projects[root] = Project(root)

    return _projects[root]


def type_key_of(value: typing.Any) -> str:
    """An asset's type as TT Lab names it: its full name, which TT Lab before 2.0.0 wrote with its assembly after a comma."""
    return str(value or "").split(",", 1)[0].strip()


def uri_of(value: typing.Any) -> str:
    """A URI as TT Lab writes them, {"_uri": ...} or the text itself."""
    if isinstance(value, dict):
        value = value.get("_uri")

    return str(value) if value else ""


def _load_json(path: str) -> typing.Any:
    try:
        with open(path, encoding="utf-8-sig") as file:
            return json.load(file)
    except (OSError, ValueError):
        return None
