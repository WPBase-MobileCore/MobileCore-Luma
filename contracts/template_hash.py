#!/usr/bin/env python3
"""MegaApp SDK DynamicCardProtocol.ComputeTemplateHash (SHA-256 first 8 bytes).

Default hashes the template file's exact UTF-8 bytes, matching SDK
TryValidateTemplate(rawTemplateJson). --compact emits the builder-equivalent
compact JSON (insertion order preserved) before hashing. No canonical sort.
"""

import argparse
import hashlib
import json
from pathlib import Path

MAX_TEMPLATE_BYTES = 32768


class ContractError(ValueError):
    pass


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ContractError("duplicate JSON field: " + key)
        result[key] = value
    return result


def _reject_constant(value):
    raise ContractError("non-finite JSON number: " + value)


def load_json(path):
    raw = Path(path).read_bytes()
    if len(raw) > MAX_TEMPLATE_BYTES:
        raise ContractError("template exceeds 32 KiB")
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError as exc:
        raise ContractError("template must be UTF-8") from exc
    return json.loads(
        text,
        object_pairs_hook=_unique_object,
        parse_constant=_reject_constant,
    )


def compact_json(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


def sdk_hash(raw):
    if isinstance(raw, str):
        raw = raw.encode("utf-8")
    if not raw:
        return ""
    return hashlib.sha256(raw).hexdigest()[:16]


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("template", type=Path)
    parser.add_argument("--check", type=Path, metavar="HASH_FILE")
    parser.add_argument("--compact", action="store_true", help="hash compact builder-equivalent JSON")
    args = parser.parse_args(argv)
    try:
        value = load_json(args.template)
        payload = compact_json(value).encode("utf-8") if args.compact else args.template.read_bytes()
        digest = sdk_hash(payload)
        if args.check:
            expected = args.check.read_text(encoding="utf-8").strip()
            if digest != expected:
                raise ContractError("SDK template hash mismatch")
        print(digest)
        return 0
    except (ContractError, OSError, json.JSONDecodeError) as exc:
        parser.exit(1, "error: " + str(exc) + "\n")


if __name__ == "__main__":
    raise SystemExit(main())
