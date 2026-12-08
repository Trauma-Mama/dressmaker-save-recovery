"""Read stock save references from hash-identified Windows builds.

Pass the installed Dressmaker_Data directory to load_vanilla_fabrics(). The
returned names are the Unity asset names written into saves. No game code runs.
"""

from __future__ import annotations

import hashlib
import mmap
import re
import struct
from contextlib import contextmanager
from pathlib import Path
from typing import NamedTuple


class _Build(NamedTuple):
    id: int
    resources: tuple[int, str]
    game_code: tuple[int, str]


# SHA-256 of files whose size and content matched the corresponding official
# Windows depot 4019221 manifest. Keyed by the globalgamemanagers.assets hash.
_BUILDS = {
    # Public release, manifest 1701714557447840860.
    "d9006627e1b03a5f60af4366059e8938859114031fb5680d3146d4d2f54b8429": _Build(
        27172267,
        (333474232, "4addebdd17995c06fb49fbad4b8037136f395429703ed7216923080af8c959e6"),
        (972800, "b32984dd6c4dc8561c6aa18587ba86fe1fa98e4702d442a3c6f34f3bb4a44346"),
    ),
    # Public beta, manifest 1402311941542662610.
    "5bd6979bfb5c7173b85510f1d54b3976a6f2e79a7295b86486a7ca3c3173c94d": _Build(
        27200779,
        (333498168, "18ab6ff3224a003e77090db4a272c3dfe69ab677238715ba70c3295d472b4315"),
        (973312, "7d2eda90fcc7010c2c5daa443cec978193fe0917b6fb5725e2755d6d4b111212"),
    ),
}
_SCRIPT_FILE_SIZE = 7203384
_FRAMEWORK = (372736, "c9739ac0f6d7db58596b80e20f968118f0e83d4e992da8c1ecbf95e2ec031460")
_MONO_BEHAVIOUR = 114
_MONO_SCRIPT = 115
_SCRIPT_CATEGORIES = {
    "Fabric": "Fabric", "AccessoryDefinition": "Accessory", "QuestDefinition": "Quest",
    "BodiceDefinition": "Pattern", "CollarDefinition": "Pattern",
    "SleeveDefinition": "Pattern", "SkirtDefinition": "Pattern",
}
_COUNTS = {"Fabric": 670, "Pattern": 178, "Accessory": 458, "Quest": 97}


@contextmanager
def _mapped_file(path, size):
    with path.open("rb") as file:
        if file.seek(0, 2) != size:
            raise ValueError(f"{path} does not match the verified Windows game files")
        with mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
            yield data


@contextmanager
def _verified_file(path, expected, build):
    size, digest = expected
    with _mapped_file(path, size) as data:
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"{path} does not match the verified Windows build {build.id}")
        yield data


class _Object(NamedTuple):
    class_id: int
    start: int
    end: int


def _cstring(data, offset):
    end = data.find(b"\0", offset)
    if end < 0:
        raise ValueError("Unterminated Unity metadata string")
    return data[offset:end].decode("utf-8"), end + 1


def _string(data, offset, object_end):
    length, = struct.unpack_from("<i", data, offset)
    end = offset + 4 + length
    if length < 0 or end > object_end:
        raise ValueError("Invalid length-prefixed Unity object string")
    return data[offset + 4:end].decode("utf-8"), (end + 3) & ~3


def _index(data):
    """Index MonoBehaviour and MonoScript records in a Unity v22 serialized file."""
    if struct.unpack_from(">I", data, 8)[0] != 22 or data[16] != 0:
        raise ValueError("Expected a little-endian Unity serialized file version 22")
    data_start, = struct.unpack_from(">Q", data, 32)
    _, pos = _cstring(data, 48)  # Unity version
    pos += 4  # target platform
    if data[pos] != 0:
        raise ValueError("Expected a Unity player build with type trees stripped")
    type_count, = struct.unpack_from("<i", data, pos + 1)
    pos += 5
    classes = []
    for _ in range(type_count):
        class_id, = struct.unpack_from("<i", data, pos)
        classes.append(class_id)
        # Class ID, stripped flag, script index, optional script hash, type hash.
        pos += 7 + (16 if class_id == _MONO_BEHAVIOUR else 0) + 16

    count, = struct.unpack_from("<i", data, pos)
    pos += 4
    objects = {}
    for _ in range(count):
        pos = (pos + 3) & ~3
        path_id, start, size, type_index = struct.unpack_from("<qqIi", data, pos)
        pos += 24
        class_id = classes[type_index]
        if class_id in (_MONO_BEHAVIOUR, _MONO_SCRIPT):
            start += data_start
            if start < data_start or start + size > len(data):
                raise ValueError("Unity object lies outside its serialized file")
            objects[path_id] = _Object(class_id, start, start + size)

    script_count, = struct.unpack_from("<i", data, pos)
    pos += 4
    for _ in range(script_count):
        pos = ((pos + 4 + 3) & ~3) + 8  # local file index, aligned path ID
    external_count, = struct.unpack_from("<i", data, pos)
    pos += 4
    externals = []
    for _ in range(external_count):
        _, pos = _cstring(data, pos)
        name, pos = _cstring(data, pos + 20)  # external file GUID and type
        externals.append(name)
    return objects, externals


def _content_scripts(data, objects):
    scripts = {}
    found = set()
    for path_id, obj in objects.items():
        if obj.class_id != _MONO_SCRIPT:
            continue
        name, pos = _string(data, obj.start, obj.end)
        if name in _SCRIPT_CATEGORIES:
            # MonoScript stores execution order and a Hash128 before its class.
            class_name, pos = _string(data, pos + 20, obj.end)
            namespace, pos = _string(data, pos, obj.end)
            assembly, _ = _string(data, pos, obj.end)
            if (class_name, namespace, assembly) == (name, "", "Assembly-CSharp"):
                if name in found:
                    raise ValueError(f"Duplicate Dressmaker MonoScript: {name}")
                found.add(name)
                scripts[path_id] = _SCRIPT_CATEGORIES[name]
    if found != _SCRIPT_CATEGORIES.keys():
        raise ValueError("Missing Dressmaker MonoScripts: " + ", ".join(sorted(_SCRIPT_CATEGORIES.keys() - found)))
    return scripts


class VerifiedCatalog(NamedTuple):
    build_id: int
    fabrics: dict[str, str]


class ContentCatalog(NamedTuple):
    build: _Build
    script_hash: str
    names: dict[str, dict[str, str]]
    offsets: dict[str, list[int]]


def load_content_catalog(game_data_dir: str | Path) -> ContentCatalog:
    """Identify the build and verify its assembly/asset combination before extraction.
    An unfamiliar file raises ValueError. Missing or unreadable files raise OSError.
    """
    directory = Path(game_data_dir)
    script_path = directory / "globalgamemanagers.assets"
    with _mapped_file(script_path, _SCRIPT_FILE_SIZE) as scripts:
        script_hash = hashlib.sha256(scripts).hexdigest()
        build = _BUILDS.get(script_hash)
        if build is None:
            raise ValueError(f"{script_path} does not match the verified Windows game files")
        script_objects, _ = _index(scripts)
        categories = _content_scripts(scripts, script_objects)
    for name, expected in (("Assembly-CSharp.dll", build.game_code), ("Framework.dll", _FRAMEWORK)):
        with _verified_file(directory / "Managed" / name, expected, build):
            pass
    with _verified_file(directory / "resources.assets", build.resources, build) as assets:
        objects, externals = _index(assets)
        script_file = externals.index("globalgamemanagers.assets") + 1
        names = {category: {} for category in _COUNTS}
        offsets = {category: [] for category in _COUNTS}
        for obj in objects.values():
            if obj.class_id != _MONO_BEHAVIOUR:
                continue
            # m_GameObject PPtr (12 bytes), m_Enabled (4 aligned), m_Script PPtr.
            file_id, script_id = struct.unpack_from("<iq", assets, obj.start + 16)
            if file_id != script_file or script_id not in categories:
                continue
            category = categories[script_id]
            offset = obj.start + 28
            name, pos = _string(assets, offset, obj.end)
            guid, _ = _string(assets, pos, obj.end)
            if not re.fullmatch(r"[0-9a-f]{32}", guid) or guid in names[category] or not name:
                raise ValueError(f"Invalid or duplicate {category} identity for {name!r}")
            names[category][guid] = name
            offsets[category].append(offset)
    for category, expected in _COUNTS.items():
        if len(names[category]) != expected:
            raise ValueError(f"Expected {expected} verified {category} assets, found {len(names[category])}")
    return ContentCatalog(build, script_hash, names, offsets)


def load_verified_catalog(game_data_dir: str | Path) -> VerifiedCatalog:
    catalog = load_content_catalog(game_data_dir)
    return VerifiedCatalog(catalog.build.id, catalog.names["Fabric"])


def load_vanilla_fabrics(game_data_dir: str | Path) -> dict[str, str]:
    """Map 32-hex Fabric GUIDs to exact save names from the verified installation."""
    return load_verified_catalog(game_data_dir).fabrics
