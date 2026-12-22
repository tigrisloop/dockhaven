"""Add UI texts from {"Key": {"tr": "...", "en": "...", "ar": "..."}}."""

import argparse
import json
from pathlib import Path
import re

from check_lang import CATEGORIES, SKIP, base, placeholders, placeholders_ok, plural_categories

ROOT = Path(__file__).resolve().parents[1]
UI_PATH = ROOT / "Services/UiText.cs"
ENGLISH_PATH = ROOT / "tools/en_keys.json"
LANG_DIR = ROOT / "Assets/Lang"
PLURAL_SUFFIX = re.compile(r"^(\w+)\.(zero|one|two|few|many|other)$")
CS_STRING = r'"(?:[^"\\\n]|\\.)*"'
ENTRY = re.compile(rf'^( +)\[({CS_STRING})\] = ({CS_STRING})(,?)$', re.M)


def normalize_key(key):
    if key == "BtKind_other":
        return "BtKind_device"
    return PLURAL_SUFFIX.sub(r"\1_\2", key)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_text(path, content):
    original = path.read_bytes()
    data = content.encode("utf-8")
    if b"\r\n" in original:
        data = data.replace(b"\n", b"\r\n")
    if data != original:
        path.write_bytes(data)


def write_json(path, data):
    own = re.match(rb"\{\r?\n( +)", path.read_bytes())  # keep the file's own indent (tr and ar use 2, the rest 1)
    content = json.dumps(data, ensure_ascii=False, indent=len(own[1]) if own else 1)
    if path.read_bytes().endswith(b"\n"):
        content += "\n"
    write_text(path, content)


def cs(text):
    literal = json.dumps(text, ensure_ascii=False)
    for line_break in ("\u0085", "\u2028", "\u2029"):
        literal = literal.replace(line_break, f"\\u{ord(line_break):04x}")
    return literal


def update_entries(source, updates):
    start = source.index("private static readonly IReadOnlyDictionary<string, string> Entries =")
    end = source.index("\n        };", start)
    block = source[start:end]
    adds = updates.copy()
    def replace(match):
        indent, literal, old_text, comma = match.groups()
        key = json.loads(literal)
        adds.pop(key, None)
        text = cs(updates[key]) if key in updates else old_text
        return f"{indent}[{literal}] = {text}{comma}"

    block = ENTRY.sub(replace, block)
    if adds:
        block = block.rstrip().removesuffix(",") + ",\n" + ",\n".join(
            f"            [{cs(key)}] = {cs(value)}" for key, value in adds.items()
        )
    return source[:start] + block + source[end:]


def required_key(key):
    return key not in SKIP and key.rpartition("_")[2] not in CATEGORIES


def add_strings(new):
    english = read_json(ENGLISH_PATH)
    updates = {}
    if not isinstance(new, dict):
        raise ValueError("Expected an object mapping keys to translations")
    for original, values in new.items():
        key = normalize_key(original)
        if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*", key):
            raise ValueError(f"Invalid UI key: {original}")
        if key in english:
            print("skip (exists):", key)
            continue
        if key in updates:
            raise ValueError(f"Duplicate normalized UI key: {key}")
        if not isinstance(values, dict) or any(
            not isinstance(values.get(code), str) or not values[code].strip()
            for code in ("en", "tr", "ar")
        ):
            raise ValueError(f"{key} needs nonempty en, tr and ar strings")
        updates[key] = values

    if not updates:
        return 0
    english_updates = {key: values["en"] for key, values in updates.items()}
    english.update(english_updates)
    categories, default = plural_categories()
    for key, values in updates.items():
        family, _, category = key.rpartition("_")
        if category in CATEGORIES:
            other = english.get(family + "_other")
            if other is None or placeholders(other) != placeholders(values["en"]):
                raise ValueError(f"{key} needs {family}_other with matching placeholders")
        for code in ("tr", "ar"):
            if category in CATEGORIES and category not in categories.get(code, default):
                continue
            expected, found = placeholders(values["en"]), placeholders(values[code])
            if expected != found and (category not in CATEGORIES or not placeholders_ok(expected, found, code)):
                raise ValueError(f"{key} has invalid {code} placeholders")

    source = update_entries(UI_PATH.read_text(encoding="utf-8"), english_updates)
    files = {path: read_json(path) for path in sorted(LANG_DIR.glob("*.json"))}
    for path, translations in files.items():
        code = path.stem
        for key, values in updates.items():
            if code in ("tr", "ar"):
                category = key.rpartition("_")[2]
                if category not in CATEGORIES or category in categories.get(base(code), default):
                    translations[key] = values[code]
            elif required_key(key):
                translations.setdefault(key, values["en"])

    write_text(UI_PATH, source)
    write_json(ENGLISH_PATH, english)
    for path, translations in files.items():
        write_json(path, translations)
    return len(updates)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("strings", type=Path)
    args = parser.parse_args()
    try:
        print("added", add_strings(read_json(args.strings)))
    except ValueError as error:
        parser.exit(1, f"{error}\n")
