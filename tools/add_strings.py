"""Adds new UI texts in one step: python tools/add_strings.py strings.json
strings.json: {"Key": {"tr": "...", "en": "...", "ar": "..."}, ...}
Writes the key into Services/UiText.cs (tr, en), Services/UiText.Arabic.cs (ar) and tools/en_keys.json (en).
Then run: python tools/translate.py --missing tools/en_keys.json <the other language codes>  (see tools/translate_all.ps1 note in CONTRIBUTING)."""
import json, os, re, sys
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
def cs(text): return json.dumps(text, ensure_ascii=False)
new = json.load(open(sys.argv[1], encoding="utf-8"))
keys_path = os.path.join(ROOT, "tools", "en_keys.json")
keys = json.load(open(keys_path, encoding="utf-8"))
ui = open(os.path.join(ROOT, "Services", "UiText.cs"), encoding="utf-8").read()
ar = open(os.path.join(ROOT, "Services", "UiText.Arabic.cs"), encoding="utf-8").read()
add_ui, add_ar = [], []
for key, t in new.items():
    if key in keys or f'["{key}"]' in ui or f'["{key}"]' in ar:
        print("skip (exists):", key); continue
    add_ui.append(f'            ["{key}"] = ({cs(t["tr"])}, {cs(t["en"])})')
    add_ar.append(f'        ["{key}"] = {cs(t["ar"])},')
    keys[key] = t["en"]
if add_ui:
    # the last Entries line has no trailing comma; the block ends with "\n        };" before ErrorTranslations
    marker = "\n        };\n\n    private static readonly IReadOnlyDictionary<string, (string English, string Arabic)> ErrorTranslations"
    i = ui.index(marker)
    ui = ui[:i] + ",\n" + ",\n".join(add_ui) + ui[i:]
    open(os.path.join(ROOT, "Services", "UiText.cs"), "w", encoding="utf-8").write(ui)
    marker = "\n    };\n"
    i = ar.index(marker, ar.index("Dictionary<string, string> Arabic"))
    ar = ar[:i] + "\n" + "\n".join(add_ar) + ar[i:]
    open(os.path.join(ROOT, "Services", "UiText.Arabic.cs"), "w", encoding="utf-8").write(ar)
    json.dump(keys, open(keys_path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("added", len(add_ui))
