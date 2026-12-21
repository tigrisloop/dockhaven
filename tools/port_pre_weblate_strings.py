"""Replay the pre-Weblate 1.2.0 text changes onto the Weblate merge checkout."""

import json
import re
import subprocess

from add_strings import (
    CS_STRING, ENGLISH_PATH, LANG_DIR, ROOT, UI_PATH, normalize_key, read_json,
    required_key, update_entries, write_json, write_text,
)
from gather import inline_texts

BASE = "504ca346"
RELEASE = "1617a6f9c83fed7c385e3b871e1e4325a962cf2e"
WEBLATE = "d6f036a"
ASSIGNMENT = rf"\[({CS_STRING})\]\s*=\s*"
TUPLE = re.compile(ASSIGNMENT + rf"\(({CS_STRING}),\s*({CS_STRING})\)")
TEXT = re.compile(ASSIGNMENT + rf"({CS_STRING})")
ARABIC_PATH = "Services/UiText.Arabic.cs"


def git_text(revision, path):
    return subprocess.check_output(
        ["git", "show", f"{revision}:{path}"], cwd=ROOT
    ).decode("utf-8-sig")


def changed(before, after):
    return {key: value for key, value in after.items() if before.get(key) != value}


def legacy_texts(revision):
    source = git_text(revision, "Services/UiText.cs").split(" ErrorTranslations", 1)[0]
    en, tr = {}, {}
    for key_literal, turkish, english in TUPLE.findall(source):
        key = json.loads(key_literal)
        en[key], tr[key] = json.loads(english), json.loads(turkish)
    assert en.keys() == set(map(json.loads, re.findall(ASSIGNMENT, source)))
    arabic = git_text(revision, ARABIC_PATH)
    ar = {json.loads(key): json.loads(value) for key, value in TEXT.findall(arabic)}
    assert ar.keys() == set(map(json.loads, re.findall(ASSIGNMENT, arabic)))
    return en, tr, ar


def main():
    old_en, old_tr, old_ar = legacy_texts(BASE)
    release_en, release_tr, release_ar = legacy_texts(RELEASE)
    en_changes = changed(old_en, release_en)

    old_catalog = json.loads(git_text(BASE, "tools/en_keys.json"))
    release_catalog = json.loads(git_text(RELEASE, "tools/en_keys.json"))
    catalog_changes = changed(old_catalog, release_catalog)
    assert all(release_en.get(key, value) == value for key, value in catalog_changes.items())
    catalog_changes.update(en_changes)

    english = read_json(ENGLISH_PATH)
    weblate_catalog = json.loads(git_text(WEBLATE, "tools/en_keys.json"))
    english.update({normalize_key(key): value for key, value in catalog_changes.items()})
    source = update_entries(
        UI_PATH.read_text(encoding="utf-8"),
        {normalize_key(key): value for key, value in en_changes.items()},
    )

    inline_ar = {}
    active_inline = set()
    decoder = json.JSONDecoder()
    for text, cs_source, start in inline_texts():
        active_inline.add(text)
        english.setdefault(text, text)
        if text not in weblate_catalog:
            arabic, _ = decoder.raw_decode(cs_source, start)
            assert inline_ar.setdefault(text, arabic) == arabic, text

    # Release replaced these inline call sites. Keep their Weblate keys and translations.
    entries, errors = source.split(" ErrorTranslations =", 1)
    active_keys = {json.loads(key) for key, _ in TEXT.findall(entries)}
    active_keys.update(json.loads(value) for _, value in TEXT.findall(errors))
    retired = {
        key: value for key, value in weblate_catalog.items()
        if key not in active_keys and key not in active_inline
    }
    assert all(key == value for key, value in retired.items())
    source = update_entries(source, retired)

    deltas = {
        "tr": changed(old_tr, release_tr),
        "ar": changed(old_ar, release_ar) | inline_ar,
    }
    files = {}
    for path in sorted(LANG_DIR.glob("*.json")):
        translations = read_json(path)
        if path.stem in deltas:
            delta = deltas[path.stem]
        else:
            relative = path.relative_to(ROOT).as_posix()
            before = json.loads(git_text(BASE, relative))
            after = json.loads(git_text(RELEASE, relative))
            delta = changed(before, after)
            # A removed translation for changed English falls back to the new wording.
            translations.update({
                normalize_key(key): en_changes[key]
                for key in before.keys() - after.keys() if key in en_changes
            })

        normalized = {normalize_key(key): value for key, value in delta.items()}
        assert len(normalized) == len(delta), path
        assert all(
            key in english or key.rpartition("_")[0] + "_other" in english
            for key in normalized
        ), path
        translations.update(normalized)
        for key, value in english.items():
            if required_key(key):
                translations.setdefault(key, value)
        assert all(translations[key] == value for key, value in normalized.items())
        files[path] = translations
        print(f"{path.stem}: {len(delta)} release translations ported, {len(translations)} keys")

    write_text(UI_PATH, source)
    write_json(ENGLISH_PATH, english)
    for path, translations in files.items():
        write_json(path, translations)
    print(f"{len(en_changes)} English entries, {len(inline_ar)} inline texts, {len(files)} language files")


if __name__ == "__main__":
    main()
