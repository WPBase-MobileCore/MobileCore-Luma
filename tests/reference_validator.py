"""Executable, stdlib-only reference for Luma preset/photo/card contracts.

This validates the wire contract; it does not pretend to execute C# or replace
the C# decoder. The production decoder is src/LumiaLightroom/Services/PresetCodec.cs.
"""

import copy
import ipaddress
import json
import math
import re
import uuid
from pathlib import Path
from urllib.parse import parse_qsl, urlsplit

ROOT = Path(__file__).resolve().parents[1]
MAX_PRESET_BYTES = 256 * 1024
GUID_RE = re.compile(r"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")
KNOTS = (0, 0.25, 0.5, 0.75, 1)

# field: (minimum, maximum, integer-only)
ADJUSTMENTS = {
    "exposure": (-100, 100, False),
    "contrast": (-100, 100, False),
    "highlights": (-100, 100, False),
    "shadows": (-100, 100, False),
    "whites": (-100, 100, False),
    "blacks": (-100, 100, False),
    "temperature": (-100, 100, False),
    "tint": (-100, 100, False),
    "saturation": (-100, 100, False),
    "vibrance": (-100, 100, False),
    "hue": (-100, 100, False),
    "splitHighlights": (-100, 100, False),
    "splitShadows": (-100, 100, False),
    "clarity": (-100, 100, False),
    "sharpness": (-100, 100, False),
    "grain": (0, 100, False),
    "fade": (0, 100, False),
    "rotationSteps": (0, 3, True),
    "cropLeft": (0, 0.9, False),
    "cropTop": (0, 0.9, False),
    "cropRight": (0, 0.9, False),
    "cropBottom": (0, 0.9, False),
    "blurMode": (0, 3, True),
    "blurStrength": (0, 100, False),
    "focusRadius": (5, 90, False),
    "focusX": (0, 1, False),
    "focusY": (0, 1, False),
    "mosaic": (0, 100, False),
    "vignette": (0, 100, False),
}

SENSITIVE_MARKERS = (
    "://", "file:", "data:", "ms-appx:", "ms-appdata:", "bearer ",
    "password=", "passwd=", "api_key=", "apikey=", "access_token=",
    "refresh_token=", "secret=", "client_secret=",
)


class ContractError(ValueError):
    def __init__(self, path, message):
        super().__init__(path + ": " + message)
        self.path = path


def fail(path, message):
    raise ContractError(path, message)


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            fail("document", "duplicate field: " + key)
        result[key] = value
    return result


def _reject_constant(value):
    fail("document", "non-finite number: " + value)


def strict_loads(text):
    if isinstance(text, bytes):
        if len(text) > MAX_PRESET_BYTES:
            fail("document", "input exceeds 256 KiB")
        try:
            text = text.decode("utf-8")
        except UnicodeDecodeError:
            fail("document", "input must be UTF-8")
    if not isinstance(text, str):
        fail("document", "input must be JSON text")
    if len(text.encode("utf-8")) > MAX_PRESET_BYTES:
        fail("document", "input exceeds 256 KiB")
    try:
        return json.loads(
            text, object_pairs_hook=_unique_object, parse_constant=_reject_constant
        )
    except json.JSONDecodeError as exc:
        fail("document", "invalid JSON: " + exc.msg)
    except (RecursionError, ValueError) as exc:
        if isinstance(exc, ContractError):
            raise
        fail("document", "invalid or excessively nested JSON")


def _object(value, path, required, optional=()):
    if not isinstance(value, dict):
        fail(path, "must be an object")
    required = set(required)
    allowed = required | set(optional)
    missing = required - value.keys()
    unknown = value.keys() - allowed
    if missing:
        fail(path, "missing fields: " + ", ".join(sorted(missing)))
    if unknown:
        fail(path, "unknown fields: " + ", ".join(sorted(unknown)))


def _string(value, path, maximum, required=False):
    if not isinstance(value, str):
        fail(path, "must be a string")
    if required and not value.strip():
        fail(path, "must not be blank")
    if len(value) > maximum:
        fail(path, "exceeds maximum length")
    if any(ord(c) < 32 or ord(c) == 127 for c in value):
        fail(path, "contains control characters")
    if any(0xD800 <= ord(c) <= 0xDFFF for c in value):
        fail(path, "contains lone surrogates")
    lower = value.lower()
    if any(marker in lower for marker in SENSITIVE_MARKERS):
        fail(path, "must not contain URLs, paths, or credentials")
    if "\\" in value:
        fail(path, "must not contain a path")
    stripped = value.lstrip()
    if stripped.startswith(("/", "~/")):
        fail(path, "must not contain an absolute path")
    if len(stripped) >= 3 and stripped[0].isalpha() and stripped[1:3] == ":/":
        fail(path, "must not contain a drive path")
    at = value.find("@")
    if at > 0 and value.find(".", at) > at:
        fail(path, "must not contain an email/account identifier")
    return value


def _number(value, path, minimum, maximum, integer=False):
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        fail(path, "must be a number")
    if integer and type(value) is not int:
        fail(path, "must be a JSON integer")
    if not math.isfinite(value):
        fail(path, "must be finite")
    if value < minimum or value > maximum:
        fail(path, "outside allowed range")
    return value


def _guid(value, path="id"):
    value = _string(value, path, 36, required=True)
    if not GUID_RE.fullmatch(value):
        fail(path, "must be a canonical GUID")
    try:
        parsed = uuid.UUID(value)
    except ValueError:
        fail(path, "must be a GUID")
    if parsed.int == 0:
        fail(path, "must not be the empty GUID")
    return value


def valid_preset():
    adjustments = {
        name: (0 if integer else 0.0)
        for name, (_, _, integer) in ADJUSTMENTS.items()
    }
    adjustments.update(blurStrength=50.0, focusRadius=35.0, focusX=0.5, focusY=0.5)
    return {
        "schemaVersion": 1,
        "kind": "luma.preset",
        "id": "12345678-1234-4234-8234-123456789abc",
        "name": "暖阳",
        "description": "柔和暖色预设",
        "favorite": False,
        "adjustments": adjustments,
        "curves": {
            channel: {"points": [{"x": x, "y": x} for x in KNOTS]}
            for channel in ("master", "red", "green", "blue")
        },
    }


def validate_preset(value):
    _object(value, "document", (
        "schemaVersion", "kind", "id", "name", "description", "favorite",
        "adjustments", "curves",
    ))
    if type(value["schemaVersion"]) is not int or value["schemaVersion"] != 1:
        fail("schemaVersion", "must be integer 1")
    if value["kind"] != "luma.preset":
        fail("kind", "must be luma.preset")
    _guid(value["id"])
    _string(value["name"], "name", 80, required=True)
    _string(value["description"], "description", 500)
    if type(value["favorite"]) is not bool:
        fail("favorite", "must be a boolean")

    adjustments = value["adjustments"]
    _object(adjustments, "adjustments", ADJUSTMENTS)
    for name, (minimum, maximum, integer) in ADJUSTMENTS.items():
        _number(adjustments[name], "adjustments." + name, minimum, maximum, integer)
    if adjustments["cropLeft"] + adjustments["cropRight"] > 0.95:
        fail("adjustments.crop", "must retain at least 5% width")
    if adjustments["cropTop"] + adjustments["cropBottom"] > 0.95:
        fail("adjustments.crop", "must retain at least 5% height")

    curves = value["curves"]
    _object(curves, "curves", ("master", "red", "green", "blue"))
    for channel in ("master", "red", "green", "blue"):
        path = "curves." + channel
        curve = curves[channel]
        _object(curve, path, ("points",))
        points = curve["points"]
        if not isinstance(points, list) or len(points) != 5:
            fail(path + ".points", "must be an array of exactly five knots")
        previous_x = -1
        for index, point in enumerate(points):
            point_path = f"{path}.points[{index}]"
            _object(point, point_path, ("x", "y"))
            x = _number(point["x"], point_path + ".x", 0, 1)
            y = _number(point["y"], point_path + ".y", 0, 1)
            if x <= previous_x:
                fail(point_path + ".x", "must be strictly increasing")
            if x != KNOTS[index]:
                fail(point_path + ".x", "must use fixed Luma knot positions")
            previous_x = x
    return value


def decode_preset(text):
    return validate_preset(strict_loads(text))


def valid_photo():
    return {
        "schemaVersion": 1,
        "kind": "luma.photo",
        "title": "海岸暮色",
        "description": "一张展示 Luma 预设效果的内容照片",
        "width": 1600,
        "height": 1200,
        "previewUrl": "https://cdn.example.com/photo/preview.jpg",
        "fullUrl": "https://example.com/photo/full.jpg",
        "sourceApp": "luma",
        "deepLink": "luma://photo/abc123",
        "preset": valid_preset(),
    }


def validate_https_url(value, path):
    if not isinstance(value, str) or not value or len(value) > 2048:
        fail(path, "must be an HTTPS URL of at most 2048 characters")
    if any(c.isspace() or ord(c) < 32 or ord(c) == 127 for c in value) or "\\" in value:
        fail(path, "contains whitespace, controls, or a local path separator")
    try:
        parsed = urlsplit(value)
        port = parsed.port
    except ValueError:
        fail(path, "malformed URL")
    if parsed.scheme.lower() != "https" or not parsed.hostname:
        fail(path, "must use HTTPS and include a host")
    if parsed.username is not None or parsed.password is not None:
        fail(path, "must not contain credentials")
    credential_keys = {
        "token", "access_token", "refresh_token", "api_key", "apikey", "key",
        "password", "passwd", "secret", "client_secret", "auth", "authorization",
        "credential", "signature", "sig",
    }
    for name, _ in parse_qsl(parsed.query):
        normalized = name.lower().replace("-", "_")
        if normalized in credential_keys or normalized.endswith((
            "_token", "_secret", "_credential", "_password", "_api_key", "_signature",
        )):
            fail(path, "must not contain credentials in query parameters")
    if port is not None and not (1 <= port <= 65535):
        fail(path, "invalid port")
    host = parsed.hostname.rstrip(".").lower()
    if host == "localhost" or host.endswith(".localhost") or host.endswith(".local"):
        fail(path, "must not target a local host")
    try:
        address = ipaddress.ip_address(host)
    except ValueError:
        address = None
    if address is not None and (
        address.is_private or address.is_loopback or address.is_link_local
        or address.is_reserved or address.is_unspecified
    ):
        fail(path, "must not target a private, loopback, or reserved address")
    return value


def validate_photo(value):
    _object(value, "photo", (
        "schemaVersion", "kind", "title", "description", "width", "height",
        "previewUrl", "fullUrl", "sourceApp", "deepLink",
    ), optional=("preset",))
    if type(value["schemaVersion"]) is not int or value["schemaVersion"] != 1:
        fail("schemaVersion", "must be integer 1")
    if value["kind"] != "luma.photo":
        fail("kind", "must be luma.photo")
    _string(value["title"], "title", 120, required=True)
    _string(value["description"], "description", 1000)
    _number(value["width"], "width", 1, 200000, integer=True)
    _number(value["height"], "height", 1, 200000, integer=True)
    validate_https_url(value["previewUrl"], "previewUrl")
    validate_https_url(value["fullUrl"], "fullUrl")
    if value["sourceApp"] != "luma":
        fail("sourceApp", "must be luma")
    deep_link = value["deepLink"]
    if not isinstance(deep_link, str) or not re.fullmatch(
        r"luma://photo/[A-Za-z0-9_-]{1,128}", deep_link
    ):
        fail("deepLink", "must be a canonical luma://photo/<id> route")
    if "preset" in value:
        validate_preset(value["preset"])
    return value


CARD_NODE_TYPES = {
    "text", "image", "badge", "progress", "divider", "spacer", "action",
    "stack", "grid", "key_value", "image_gallery", "metric", "icon", "avatar",
}
SAFE_ICONS = {
    "open", "link", "play", "music", "book", "map", "route", "share", "copy",
    "store", "star", "info", "download", "chat", "external", "clock",
    "person", "location", "tag", "check", "warning",
}


def _binding(value, path):
    if not isinstance(value, str) or not re.fullmatch(r"[a-zA-Z][a-zA-Z0-9_.-]{0,127}", value):
        fail(path, "invalid payload field binding")


def _validate_card_node(node, path, depth=1, counter=None):
    if counter is None:
        counter = [0]
    counter[0] += 1
    if counter[0] > 200:
        fail(path, "card exceeds 200 nodes")
    if depth > 8:
        fail(path, "card nesting exceeds 8 levels")
    if not isinstance(node, dict):
        fail(path, "must be an object")
    kind = node.get("type")
    if kind not in CARD_NODE_TYPES:
        fail(path, "unsupported node type")
    optional = {
        "text": {"field", "text", "style", "max_lines", "weight", "tone", "align", "prefix", "suffix"},
        "image": {"field", "url", "style", "aspect", "fit", "radius", "alt", "alt_field"},
        "badge": {"field", "text", "style", "tone"},
        "progress": {"field", "value_field", "min", "max", "label", "label_field", "style", "tone"},
        "divider": {"style", "spacing"},
        "spacer": {"size"},
        "action": {"action_id", "label", "label_field", "style", "icon"},
        "key_value": {"label", "label_field", "field", "value", "tone", "max_lines"},
        "metric": {"label", "label_field", "field", "value", "unit", "tone"},
        "icon": {"name", "size", "tone"},
        "avatar": {"field", "url", "name", "name_field", "size"},
        "image_gallery": {"field", "columns", "aspect", "max_items"},
        "stack": {"direction", "style", "spacing", "align", "padding", "children"},
        "grid": {"columns", "spacing", "children"},
    }[kind]
    unknown = node.keys() - optional - {"type"}
    if unknown:
        fail(path, "unknown node fields: " + ", ".join(sorted(unknown)))

    if kind in {"text", "image", "badge", "progress", "key_value", "metric",
                "avatar", "image_gallery", "action"}:
        for key in ("field", "value_field", "label_field", "name_field", "alt_field"):
            if key in node:
                _binding(node[key], path + "." + key)
    if kind in {"text", "badge"} and "field" not in node and "text" not in node:
        fail(path, "requires field or text")
    if kind == "image":
        if "field" not in node and "url" not in node:
            fail(path, "requires field or safe HTTPS url")
        if "url" in node:
            validate_https_url(node["url"], path + ".url")
    if kind == "progress":
        if "field" not in node and "value_field" not in node:
            fail(path, "requires field or value_field")
        for key in ("min", "max"):
            if key in node:
                _number(node[key], path + "." + key, -1e100, 1e100)
    if kind == "action":
        action_id = node.get("action_id")
        if not isinstance(action_id, str) or not re.fullmatch(r"[a-z][a-z0-9._-]{0,63}", action_id):
            fail(path + ".action_id", "invalid action id")
        if "icon" in node and node["icon"] not in SAFE_ICONS:
            fail(path + ".icon", "unsupported icon")
    if kind == "key_value":
        if "label" not in node and "label_field" not in node:
            fail(path, "requires label or label_field")
        if "field" not in node and "value" not in node:
            fail(path, "requires field or value")
    if kind == "metric":
        if "label" not in node and "label_field" not in node:
            fail(path, "requires label or label_field")
        if "field" not in node and "value" not in node:
            fail(path, "requires field or value")
    if kind == "icon" and node.get("name") not in SAFE_ICONS:
        fail(path + ".name", "unsupported icon")
    if kind == "avatar" and "url" in node:
        validate_https_url(node["url"], path + ".url")
    if kind == "image_gallery" and "field" not in node:
        fail(path, "requires field")
    if kind in ("stack", "grid"):
        children = node.get("children")
        maximum = 20 if kind == "stack" else 8
        if not isinstance(children, list) or not 1 <= len(children) <= maximum:
            fail(path + ".children", "invalid children count")
        for index, child in enumerate(children):
            _validate_card_node(child, f"{path}.children[{index}]", depth + 1, counter)


def validate_card(value):
    _object(value, "template", ("template_id", "version", "protocol_version", "nodes"))
    template_id = value["template_id"]
    if not isinstance(template_id, str) or not re.fullmatch(r"[a-z][a-z0-9._-]{0,95}", template_id):
        fail("template_id", "invalid template id")
    version = value["version"]
    if not isinstance(version, str) or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        fail("version", "must be semantic numeric version x.y.z")
    if type(value["protocol_version"]) is not int or value["protocol_version"] != 2:
        fail("protocol_version", "must be integer 2")
    nodes = value["nodes"]
    if not isinstance(nodes, list) or not 1 <= len(nodes) <= 20:
        fail("nodes", "must contain one to twenty root nodes")
    counter = [0]
    for index, node in enumerate(nodes):
        _validate_card_node(node, f"nodes[{index}]", counter=counter)
    return value


def clone(value):
    return copy.deepcopy(value)
