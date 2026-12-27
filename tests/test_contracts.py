import hashlib
import importlib.util
import json
import re
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import reference_validator as ref

ROOT = Path(__file__).resolve().parents[1]
CONTRACTS = ROOT / "contracts"


class PresetContractTests(unittest.TestCase):
    def test_valid_preset_and_unicode_round_trip(self):
        preset = ref.valid_preset()
        preset["name"] = "暖阳 🌅"
        preset["adjustments"].update(exposure=12.5, rotationSteps=3, grain=18)
        preset["curves"]["red"]["points"][2]["y"] = 0.4
        self.assertIs(ref.validate_preset(preset), preset)
        self.assertEqual(ref.decode_preset(json.dumps(preset, ensure_ascii=False)), preset)

    def test_schema_covers_every_scalar_and_curve(self):
        schema = json.loads((CONTRACTS / "luma.preset.schema.json").read_text(encoding="utf-8"))
        adjustment_schema = schema["properties"]["adjustments"]
        self.assertEqual(set(adjustment_schema["required"]), set(ref.ADJUSTMENTS))
        self.assertEqual(len(ref.ADJUSTMENTS), 29)
        self.assertFalse(adjustment_schema["additionalProperties"])
        self.assertFalse(schema["additionalProperties"])
        self.assertEqual(
            set(schema["properties"]["curves"]["required"]),
            {"master", "red", "green", "blue"},
        )
        curve = schema["definitions"]["curve"]["properties"]["points"]
        self.assertEqual(curve["minItems"], 5)
        self.assertEqual(curve["maxItems"], 5)

    def test_unknown_missing_and_duplicate_fields_are_rejected(self):
        for path in ((), ("adjustments",), ("curves",), ("curves", "master"),
                     ("curves", "master", "points", 0)):
            preset = ref.valid_preset()
            target = preset
            for part in path:
                target = target[part]
            target["unexpected"] = 1
            with self.subTest(path=path), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)

        for path in (("name",), ("adjustments", "exposure"), ("curves", "blue")):
            preset = ref.valid_preset()
            target = preset
            for part in path[:-1]:
                target = target[part]
            del target[path[-1]]
            with self.subTest(path=path), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)

        raw = json.dumps(ref.valid_preset())
        for duplicate in (
            raw[:-1] + ',"name":"duplicate"}',
            raw.replace('"exposure": 0.0', '"exposure": 0.0, "exposure": 1.0'),
        ):
            with self.subTest(duplicate=duplicate[-40:]), self.assertRaises(ref.ContractError):
                ref.decode_preset(duplicate)

    def test_version_kind_id_and_scalar_types_are_strict(self):
        cases = [
            ("schemaVersion", 0), ("schemaVersion", 2), ("schemaVersion", 1.0),
            ("schemaVersion", True), ("schemaVersion", "1"),
            ("kind", "luma.photo"), ("kind", None),
            ("id", ""), ("id", "../../escape"),
            ("id", "00000000-0000-0000-0000-000000000000"),
            ("id", "12345678123442348234123456789abc"),
            ("favorite", 1), ("favorite", "false"), ("favorite", None),
            ("adjustments", []), ("curves", None),
        ]
        for key, value in cases:
            preset = ref.valid_preset()
            preset[key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)

    def test_every_scalar_enforces_type_and_range(self):
        for field, (minimum, maximum, integer) in ref.ADJUSTMENTS.items():
            invalid = [True, "0", None, minimum - 1, maximum + 1]
            if integer:
                invalid.append(0.5)
            for value in invalid:
                preset = ref.valid_preset()
                preset["adjustments"][field] = value
                with self.subTest(field=field, value=value), self.assertRaises(ref.ContractError):
                    ref.validate_preset(preset)

    def test_crop_must_retain_five_percent(self):
        for left, right, top, bottom in (
            (0.5, 0.46, 0, 0), (0, 0, 0.5, 0.46), (0.91, 0, 0, 0)
        ):
            preset = ref.valid_preset()
            preset["adjustments"].update(
                cropLeft=left, cropRight=right, cropTop=top, cropBottom=bottom
            )
            with self.subTest(crop=(left, right, top, bottom)), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)

    def test_curves_require_five_finite_monotonic_fixed_knots(self):
        mutations = []
        preset = ref.valid_preset()
        del preset["curves"]["red"]["points"][-1]
        mutations.append(preset)
        preset = ref.valid_preset()
        preset["curves"]["red"]["points"].append({"x": 1, "y": 1})
        mutations.append(preset)
        for index, value in ((0, -0.1), (4, 1.1), (2, float("nan")), (2, float("inf"))):
            preset = ref.valid_preset()
            preset["curves"]["blue"]["points"][index]["y"] = value
            mutations.append(preset)
        preset = ref.valid_preset()
        preset["curves"]["green"]["points"][1]["x"] = 0
        mutations.append(preset)
        preset = ref.valid_preset()
        preset["curves"]["green"]["points"][2]["x"] = 0.3
        mutations.append(preset)
        preset = ref.valid_preset()
        preset["curves"]["master"]["points"][0]["x"] = "0"
        mutations.append(preset)
        for index, preset in enumerate(mutations):
            with self.subTest(index=index), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)

    def test_malicious_text_and_input_limits(self):
        for field, values in (
            ("name", ["", "   ", "x" * 81, "bad\nname", "C:\\private\\photo.jpg",
                      "/data/user/0/private", "\\\\server\\share", "https://example.com",
                      "Bearer abc", "api_key=secret", "owner@example.com"]),
            ("description", ["x" * 501, "file:///private/photo.jpg", "password=hunter2"]),
        ):
            for value in values:
                preset = ref.valid_preset()
                preset[field] = value
                with self.subTest(field=field, value=value[:30]), self.assertRaises(ref.ContractError):
                    ref.validate_preset(preset)

        for raw in (
            "", "null", "[]", "{}", "{} trailing", '{"schemaVersion":01}',
            '{"x":NaN}', '{"x":Infinity}', '{"x":-Infinity}',
            "[" * 20 + "0" + "]" * 20,
            " " * (ref.MAX_PRESET_BYTES + 1),
            json.dumps(ref.valid_preset()).encode("utf-8") + b"\xff",
        ):
            with self.subTest(raw=repr(raw)[:40]), self.assertRaises(ref.ContractError):
                ref.decode_preset(raw)

    def test_privacy_fields_have_no_place_in_preset(self):
        for key in ("photo", "image", "base64", "path", "file", "account",
                    "accountId", "deviceId", "email", "token", "credential"):
            preset = ref.valid_preset()
            preset[key] = "sensitive"
            with self.subTest(key=key), self.assertRaises(ref.ContractError):
                ref.validate_preset(preset)


class PhotoContractTests(unittest.TestCase):
    def test_valid_photo_and_optional_preset(self):
        photo = ref.valid_photo()
        self.assertIs(ref.validate_photo(photo), photo)
        del photo["preset"]
        self.assertIs(ref.validate_photo(photo), photo)
        schema = json.loads((CONTRACTS / "luma.photo.schema.json").read_text(encoding="utf-8"))
        self.assertFalse(schema["additionalProperties"])
        self.assertEqual(schema["properties"]["kind"]["const"], "luma.photo")

    def test_photo_rejects_private_urls_and_identity_fields(self):
        urls = [
            "http://example.com/a.jpg", "file:///private/a.jpg", "data:image/jpeg;base64,AA",
            "/private/a.jpg", "C:\\private\\a.jpg", "https://user:pass@example.com/a.jpg",
            "https://localhost/a.jpg", "https://127.0.0.1/a.jpg",
            "https://10.0.0.8/a.jpg", "https://169.254.1.1/a.jpg", "https://[::1]/a.jpg",
            "https://example.com/a b.jpg", "https:///missing-host.jpg",
            "https://example.com/a.jpg?access_token=secret",
            "https://example.com/a.jpg?X-Amz-Signature=secret",
        ]
        for key in ("previewUrl", "fullUrl"):
            for url in urls:
                photo = ref.valid_photo()
                photo[key] = url
                with self.subTest(key=key, url=url), self.assertRaises(ref.ContractError):
                    ref.validate_photo(photo)
        for key in ("image", "imageBytes", "base64", "path", "filePath", "accountId",
                    "account", "deviceId", "email", "token"):
            photo = ref.valid_photo()
            photo[key] = "forbidden"
            with self.subTest(key=key), self.assertRaises(ref.ContractError):
                ref.validate_photo(photo)

    def test_photo_types_dimensions_and_deeplink(self):
        cases = [
            ("schemaVersion", 2), ("kind", "luma.preset"), ("sourceApp", "other"),
            ("width", 0), ("height", 1.5), ("width", True),
            ("deepLink", "https://example.com/photo/abc"),
            ("deepLink", "luma://photo/../private"), ("deepLink", "file:///private"),
            ("title", ""), ("description", "C:\\private\\photo.jpg"),
        ]
        for key, value in cases:
            photo = ref.valid_photo()
            photo[key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ref.ContractError):
                ref.validate_photo(photo)


class CardProtocolTests(unittest.TestCase):
    def test_preset_template_has_no_fabricated_media_or_web_url(self):
        template = json.loads((CONTRACTS / "luma.preset.card.v2.json").read_text(encoding="utf-8"))
        self.assertIs(ref.validate_card(template), template)
        self.assertEqual(template["template_id"], "luma.preset.card")
        self.assertEqual(
            [node["type"] for node in template["nodes"]],
            ["text", "text", "key_value", "key_value", "action", "action"],
        )
        self.assertEqual(template["nodes"][2]["field"], "author")
        self.assertEqual(template["nodes"][3]["field"], "parameter_summary")
        self.assertEqual([node["action_id"] for node in template["nodes"][-2:]], ["open", "import"])

    def test_template_uses_sdk_v2_fields_and_payload_bindings(self):
        template = json.loads((CONTRACTS / "luma.photo.card.v2.json").read_text(encoding="utf-8"))
        self.assertIs(ref.validate_card(template), template)
        self.assertEqual(list(template), ["template_id", "version", "protocol_version", "nodes"])
        self.assertEqual(template["template_id"], "luma.photo.card")
        self.assertEqual(template["version"], "1.0.0")
        self.assertEqual(template["protocol_version"], 2)
        self.assertEqual(template["nodes"][0], {
            "type": "image", "field": "preview_image_url", "aspect": "wide",
            "fit": "cover", "radius": "md", "alt": "照片预览",
        })
        self.assertEqual(
            [(node["type"], node.get("field")) for node in template["nodes"][1:3]],
            [("text", "title"), ("text", "description")],
        )
        metadata = template["nodes"][3]
        self.assertEqual(metadata["type"], "grid")
        self.assertEqual(metadata["children"][0], {
            "type": "key_value", "label": "分辨率", "field": "resolution"
        })
        self.assertEqual(metadata["children"][1]["text"], "来源：Luma")
        grid = template["nodes"][4]
        self.assertEqual((grid["type"], grid["columns"]), ("grid", 2))
        self.assertEqual(
            [node["action_id"] for node in grid["children"]], ["open", "web"]
        )
        schema = json.loads((CONTRACTS / "luma.card.v2.schema.json").read_text(encoding="utf-8"))
        self.assertEqual(set(schema["required"]), {"template_id", "version", "protocol_version", "nodes"})
        self.assertFalse(schema["additionalProperties"])
        self.assertEqual({item["$ref"] for item in schema["definitions"]["node"]["oneOf"]}, {
            "#/definitions/" + name for name in (
                "text", "image", "badge", "progress", "divider", "spacer", "action",
                "keyValue", "metric", "icon", "avatar", "imageGallery", "stack", "grid",
            )
        })

    def test_sdk_protocol_rejects_wrong_versions_fields_and_actions(self):
        template = json.loads((CONTRACTS / "luma.photo.card.v2.json").read_text(encoding="utf-8"))
        mutations = []
        for key, value in (("protocol_version", 1), ("protocol_version", 2.0),
                           ("version", "1.0"), ("version", 1),
                           ("template_id", "Luma.Photo"), ("variables", [])):
            changed = ref.clone(template)
            changed[key] = value
            mutations.append(changed)
        changed = ref.clone(template)
        changed["nodes"][0]["url"] = "file:///private/preview.jpg"
        mutations.append(changed)
        changed = ref.clone(template)
        changed["nodes"][0]["src"] = "{{previewUrl}}"
        mutations.append(changed)
        changed = ref.clone(template)
        changed["nodes"][4]["children"][0]["action"] = {
            "type": "open_app", "url": "https://example.com"
        }
        mutations.append(changed)
        changed = ref.clone(template)
        changed["nodes"][4]["children"][0]["icon"] = "unsafe"
        mutations.append(changed)
        changed = ref.clone(template)
        changed["nodes"] = []
        mutations.append(changed)
        changed = ref.clone(template)
        node = changed["nodes"][0]
        for _ in range(9):
            node["children"] = [{"type": "stack", "children": [ref.clone(node)]}]
            node = node["children"][0]
        mutations.append(changed)
        for index, changed in enumerate(mutations):
            with self.subTest(index=index), self.assertRaises(ref.ContractError):
                ref.validate_card(changed)


class HashScriptTests(unittest.TestCase):
    def test_hash_is_canonical_and_rejects_duplicates(self):
        spec = importlib.util.spec_from_file_location("template_hash", CONTRACTS / "template_hash.py")
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        raw = (CONTRACTS / "luma.photo.card.v2.json").read_bytes()
        value = json.loads(raw)
        digest = module.sdk_hash(raw)
        self.assertEqual(len(digest), 16)
        self.assertEqual(digest, hashlib.sha256(raw).hexdigest()[:16])
        compact = module.compact_json(value).encode("utf-8")
        self.assertEqual(module.sdk_hash(compact), hashlib.sha256(compact).hexdigest()[:16])
        reordered = json.loads(json.dumps(value, sort_keys=True, indent=4))
        self.assertNotEqual(digest, module.sdk_hash(json.dumps(reordered).encode("utf-8")))
        with tempfile.TemporaryDirectory() as directory:
            duplicate = Path(directory) / "duplicate.json"
            duplicate.write_text('{"protocolVersion":2,"protocolVersion":2}', encoding="utf-8")
            with self.assertRaises(module.ContractError):
                module.load_json(duplicate)
            sidecar = Path(directory) / "digest.sha256"
            sidecar.write_text(digest + "\n", encoding="utf-8")
            result = subprocess.run(
                [sys.executable, str(CONTRACTS / "template_hash.py"),
                 str(CONTRACTS / "luma.photo.card.v2.json"), "--check", str(sidecar)],
                capture_output=True, text=True, check=False,
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(result.stdout.strip(), digest)
            compact_result = subprocess.run(
                [sys.executable, str(CONTRACTS / "template_hash.py"),
                 str(CONTRACTS / "luma.photo.card.v2.json"), "--compact"],
                capture_output=True, text=True, check=False,
            )
            self.assertEqual(compact_result.returncode, 0, compact_result.stderr)
            self.assertEqual(compact_result.stdout.strip(), module.sdk_hash(compact))
            for name in ("luma.photo.card.v2", "luma.preset.card.v2"):
                compact_path = CONTRACTS / (name + ".compact.json")
                hash_path = CONTRACTS / (name + ".compact.hash")
                self.assertEqual(compact_path.read_text(encoding="utf-8").rstrip("\n"),
                                 module.compact_json(module.load_json(compact_path)))
                checked = subprocess.run(
                    [sys.executable, str(CONTRACTS / "template_hash.py"),
                     str(compact_path), "--compact", "--check", str(hash_path)],
                    capture_output=True, text=True, check=False,
                )
                self.assertEqual(checked.returncode, 0, checked.stderr)


class SharedSourceTests(unittest.TestCase):
    def test_preset_model_mirrors_every_adjustment_scalar(self):
        source = (ROOT / "src/LumiaLightroom/Models/AdjustmentSettings.cs").read_text(encoding="utf-8")
        model = (ROOT / "src/LumiaLightroom/Models/PresetDocument.cs").read_text(encoding="utf-8")
        source_names = set(re.findall(r"public (?:double|int) (\w+)\s*\{", source))
        preset_body = model.split("public sealed class PresetAdjustmentSettings", 1)[1]
        preset_body = preset_body.split("public sealed class PresetCurve", 1)[0]
        preset_names = set(re.findall(r"public (?:double|int) (\w+)\s*\{", preset_body))
        self.assertEqual(preset_names, source_names)
        json_names = {name[0].lower() + name[1:] for name in preset_names}
        self.assertEqual(json_names, set(ref.ADJUSTMENTS))

    def test_shared_files_are_in_both_project_trees(self):
        projitems = (ROOT / "src/LumiaLightroom.Core/LumiaLightroom.Core.projitems").read_text(encoding="utf-8")
        for name in ("PresetDocument.cs", "PresetCodec.cs", "PresetStore.cs"):
            self.assertIn(name, projitems)
        codec = (ROOT / "src/LumiaLightroom/Services/PresetCodec.cs").read_text(encoding="utf-8")
        self.assertNotIn("Windows.Data.Json", codec)
        self.assertNotIn("Newtonsoft", codec)
        self.assertIn("double.IsNaN", codec)
        self.assertIn("double.IsInfinity", codec)
        for name in ref.ADJUSTMENTS:
            # Source-level completeness only; this is not a C# execution test.
            self.assertIn('"' + name + '"', codec)
        store = (ROOT / "src/LumiaLightroom/Services/PresetStore.cs").read_text(encoding="utf-8")
        self.assertIn("ApplicationData.Current.LocalFolder", store)
        self.assertIn("MoveAndReplaceAsync", store)
        self.assertIn("NameCollisionOption.ReplaceExisting", store)


if __name__ == "__main__":
    unittest.main()
