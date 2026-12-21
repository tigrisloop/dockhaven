"""Checks every Assets/Lang/*.json against tools/en_keys.json and the language list.
Each file must have every English key (except SKIP), no empty values, the same {0} {1} placeholders as English, and the word Dockhaven wherever English has it.
Plural texts are keys such as "ShelfCount_one" and "ShelfCount_few" next to "ShelfCount_other" (i18next JSON v4 suffixes, see Services/PluralRules.cs):
the language must be allowed to use that category, and every variant keeps the placeholders of English "<name>.other".
Every [Language] line in Models/DockSettings.cs that is not BuiltIn (only English is) needs its Assets/Lang/<code>.json, and every file needs its line.
Turkish and Arabic are written by hand, so they are not held to the "keep the word Dockhaven" rule (a Latin brand name is not always right in their text).
Usage: python tools/check_lang.py        (exit code 1 when something is wrong; "note" lines do not fail)"""
import glob, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Technical values that tools/translate.py never translates (same list as translate.py).
BRAND = "Dockhaven"
SKIP = {"CultureName", "ClockDateFormat", "DeskNumber", "Percent"}
CATEGORIES = ("zero", "one", "two", "few", "many")
HAND_WRITTEN = {"tr", "ar"}

def placeholders(text):
    return sorted(re.findall(r"\{\d+\}", text))

def placeholders_ok(expected, found, code):
    """Same placeholders as English; a hand-written plural variant may leave the count out ("one file" written as "a file")."""
    return found == expected or (base(code) in HAND_WRITTEN and set(found) <= set(expected))

def base(code):
    return code.split("-")[0].lower()

def plural_categories():
    """Reads the categories of each language from Services/PluralRules.cs (the one place that knows them)."""
    source = open(os.path.join(ROOT, "Services", "PluralRules.cs"), encoding="utf-8").read()
    block = source[source.index("internal static string[] Categories"):source.index("internal static string Category(")]
    table = {}
    default = None
    for languages, categories in re.findall(r'^\s*((?:"[a-z]+"(?: or )?)+) => \[([^\]]*)\]', block, re.M):
        for code in re.findall(r'"([a-z]+)"', languages):
            table[code] = re.findall(r'"(\w+)"', categories)
    match = re.search(r'_ => \[([^\]]*)\]', block)
    default = re.findall(r'"(\w+)"', match.group(1))
    return table, default

def language_lines():
    """The [Language("code", "Name", ...)] lines of the AppLanguage enum: code -> built in or not."""
    source = open(os.path.join(ROOT, "Models", "DockSettings.cs"), encoding="utf-8").read()
    return {code: "BuiltIn = true" in rest for code, rest in re.findall(r'\[Language\("([^"]+)",\s*"[^"]*"([^\]]*)\)\]', source)}

def main():
    english = json.load(open(os.path.join(ROOT, "tools", "en_keys.json"), encoding="utf-8"))
    table, default = plural_categories()
    lines = language_lines()
    files = sorted(glob.glob(os.path.join(ROOT, "Assets", "Lang", "*.json")))
    problems, notes = [], []
    families = sorted(k[:-6] for k in english if k.endswith("_other"))

    def plural_of(key):
        """(family, category) when the key is a plural variant of a family that has an English "_other", else None."""
        family, _, category = key.rpartition("_")
        return (family, category) if category in CATEGORIES and family in families else None

    for key in english:
        if plural_of(key) and placeholders(english[key]) != placeholders(english[key.rpartition("_")[0] + "_other"]):
            problems.append(f"en_keys.json: placeholders of {key} differ from its _other text")

    codes = {os.path.splitext(os.path.basename(f))[0] for f in files}
    for code, built_in in lines.items():
        if not built_in and code not in codes:
            problems.append(f"language {code} is in DockSettings.cs but Assets/Lang/{code}.json is missing")
    for code in sorted(codes):
        if lines.get(code, True):
            problems.append(f"Assets/Lang/{code}.json has no [Language(\"{code}\", ...)] line in DockSettings.cs")
    for path in files:
        name = os.path.basename(path)
        code = os.path.splitext(name)[0]
        data = json.load(open(path, encoding="utf-8"))
        allowed = table.get(base(code), default)
        for key, source in english.items():
            if key in SKIP or plural_of(key):
                continue
            if key not in data:
                problems.append(f"{name}: missing key {key}")
            elif not data[key].strip():
                problems.append(f"{name}: empty value for {key}")
            elif placeholders(source) != placeholders(data[key]):
                problems.append(f"{name}: placeholders of {key} are {placeholders(data[key])}, English has {placeholders(source)}")
            elif BRAND in source and BRAND not in data[key] and base(code) not in HAND_WRITTEN:
                problems.append(f"{name}: {key} must keep the word {BRAND}")
        for key, value in data.items():
            family, _, category = key.rpartition("_")
            if category in CATEGORIES:
                if family not in families:
                    problems.append(f"{name}: plural key {key} has no English {family}_other")
                    continue
                if category not in allowed:
                    problems.append(f"{name}: {key} - {code} does not use the plural category '{category}' (it uses {', '.join(allowed)})")
                if not value.strip():
                    problems.append(f"{name}: empty value for {key}")
                elif not placeholders_ok(placeholders(english[family + "_other"]), placeholders(value), code):
                    problems.append(f"{name}: placeholders of {key} are {placeholders(value)}, English has {placeholders(english[family + '_other'])}")
            elif key not in english:
                problems.append(f"{name}: key {key} is not in en_keys.json")
        # "many" in French, Spanish, Italian and Portuguese is only for exact millions ("1 million of files"), so it is not asked for.
        optional = {"many"} if base(code) in ("fr", "es", "it", "pt") else set()
        missing = sorted({f"{family}_{c}" for family in families for c in allowed if c != "other" and c not in optional and f"{family}_{c}" not in data})
        if missing:
            notes.append(f"{name}: {len(missing)} plural texts not written yet (the '_other' text is used), e.g. {missing[0]}")
    for line in notes:
        print("note:", line)
    for line in problems:
        print(line)
    print(f"{len(files)} language files checked, {len(problems)} problem(s), {len(notes)} note(s)")
    return 1 if problems else 0

if __name__ == "__main__":
    sys.exit(main())
