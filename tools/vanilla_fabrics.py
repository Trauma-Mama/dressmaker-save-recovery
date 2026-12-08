"""Read the vanilla Fabric GUID/name catalog from Dressmaker's Windows public beta.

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


BUILD_ID = 27200779
# Identified against the installed Steam depot 4019221, manifest 1402311941542662610.
_FILES = {
    "resources.assets": (333498168, "18ab6ff3224a003e77090db4a272c3dfe69ab677238715ba70c3295d472b4315"),
    "globalgamemanagers.assets": (7203384, "5bd6979bfb5c7173b85510f1d54b3976a6f2e79a7295b86486a7ca3c3173c94d"),
}
_MONO_BEHAVIOUR = 114
_MONO_SCRIPT = 115


@contextmanager
def _verified_file(directory, name):
    size, digest = _FILES[name]
    path = directory / name
    error = f"{path} does not match the verified Windows public beta build {BUILD_ID}"
    with path.open("rb") as file:
        if file.seek(0, 2) != size:
            raise ValueError(error)
        with mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
            if hashlib.sha256(data).hexdigest() != digest:
                raise ValueError(error)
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


def _fabric_script_id(data, objects):
    for path_id, obj in objects.items():
        if obj.class_id != _MONO_SCRIPT:
            continue
        name, pos = _string(data, obj.start, obj.end)
        if name == "Fabric":
            # MonoScript stores execution order and a Hash128 before its class.
            class_name, pos = _string(data, pos + 20, obj.end)
            namespace, pos = _string(data, pos, obj.end)
            assembly, _ = _string(data, pos, obj.end)
            if (class_name, namespace, assembly) == ("Fabric", "", "Assembly-CSharp"):
                return path_id
    raise ValueError("Dressmaker's Fabric MonoScript is missing")


def load_vanilla_fabrics(game_data_dir: str | Path) -> dict[str, str]:
    """Map 32-hex GUIDs to exact Fabric asset names from the verified build.

    An unfamiliar file raises ValueError. Missing or unreadable files raise OSError.
    """
    directory = Path(game_data_dir)
    with _verified_file(directory, "globalgamemanagers.assets") as scripts:
        script_objects, _ = _index(scripts)
        fabric_script = _fabric_script_id(scripts, script_objects)
    with _verified_file(directory, "resources.assets") as assets:
        objects, externals = _index(assets)
        script_file = externals.index("globalgamemanagers.assets") + 1
        fabrics = {}
        for obj in objects.values():
            if obj.class_id != _MONO_BEHAVIOUR:
                continue
            # m_GameObject PPtr (12 bytes), m_Enabled (4 aligned), m_Script PPtr.
            if struct.unpack_from("<iq", assets, obj.start + 16) != (script_file, fabric_script):
                continue
            name, pos = _string(assets, obj.start + 28, obj.end)
            guid, _ = _string(assets, pos, obj.end)
            if not re.fullmatch(r"[0-9a-f]{32}", guid) or guid in fabrics or not name:
                raise ValueError(f"Invalid or duplicate Fabric identity for {name!r}")
            fabrics[guid] = name
    if len(fabrics) != 670:
        raise ValueError(f"Expected 670 verified Fabric assets, found {len(fabrics)}")
    return fabrics
