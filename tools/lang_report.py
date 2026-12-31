"""Translation report, per language: untranslated, placeholder mismatches and texts that may be too long for their place.
"Untranslated" also means "identical to English": a gap in a language file is filled with the English text, so the two are one signal.
Also checks the Arabic written inside the code as T("English", "Arabic") and counts the texts written as Desk.L(turkish, english, arabic).
Usage: python tools/lang_report.py [code ...]   (default tr ar in full, one count line for every other language; "all" lists every language)
Exit code 1 when Turkish or Arabic has an untranslated or broken text."""
import glob, json, os, re, sys

from check_lang import CATEGORIES, HAND_WRITTEN, ROOT, SKIP, base, placeholders, placeholders_ok

# Texts that are rightly the same as English. Product and Windows names, units and words the language borrowed unchanged.
ALLOWED = {
    "*": {"CcWindowsSettings", "ClockDateFormat", "ClaudeSessionsTitle", "AiGeminiOthers", "AboutGitHub", "SetItem_usb",
          "CurrencyRatePerDollar", "BatteryHealthWh", "MarsVoiceItem",
          "SetTab_Mars", "SetPage_Mars", "LiveActivitiesClaude"},
    "tr": {"CalcPlaceholder", "DockSizeNormal", "StartUpdate", "ToolEmoji", "GenieNormal", "SetItem_wifi", "SetItem_ethernet",
           "SetItem_vpn", "SetItem_update", "AiModel", "ClockLookNeon", "ClockLookLcd", "ClockSizeNormal", "ClockFontSerif",
           "WinEffOrigami", "SetPage_PanelMode", "UnitsFahrenheit", "SystemMonitorDisk"},
    "ar": set(),
}

def read(path):
    with open(path, encoding="utf-8-sig") as file:
        return json.load(file)

def has_words(text):
    return re.search(r"[^\W\d_]{2}", re.sub(r"\{[^}]*\}", "", text)) is not None

def language_report(english, data, code, allowed):
    """The keys of one language file that need a look."""
    found = {"untranslated": [], "placeholders": [], "overflow": []}
    for key, source in english.items():
        family, _, category = key.rpartition("_")
        if key in SKIP or (category in CATEGORIES and f"{family}_other" in english):
            continue
        text = data.get(key, "")
        if not text.strip() or (text == source and has_words(source) and key not in allowed):
            found["untranslated"].append(key)
        elif placeholders(text) != placeholders(source):
            found["placeholders"].append(key)
        # Buttons, menu rows and tab names are the short ones; a sentence wraps.
        if len(source) <= 30 and len(text) >= len(source) * 1.5 and len(text) - len(source) >= 8:
            found["overflow"].append(key)
    for key, text in data.items():
        family, _, category = key.rpartition("_")
        other = english.get(f"{family}_other")
        if category in CATEGORIES and other is not None and not placeholders_ok(placeholders(other), placeholders(text), code):
            found["placeholders"].append(key)
    return found

LITERAL = r'\$?"(?:[^"\\\n]|\\.)*"'

def value(literal):
    return json.loads(literal.lstrip("$").replace("\\'", "'"))

def inline_arabic(source, arabic_file):
    """(problem, English, Arabic) for every T("English", "Arabic") of one C# file."""
    for match in re.finditer(rf'(?<![A-Za-z0-9_$])T\(\s*({LITERAL})\s*,\s*({LITERAL})', source):
        english, arabic = value(match[1]), value(match[2])
        if has_words(english) and not re.search(r"[؀-ۿ]", arabic) and english != arabic.strip():
            yield "not Arabic", english, arabic
        elif has_words(english) and english == arabic:
            yield "not Arabic", english, arabic
        elif len(re.findall(r"\{[^}]*\}", english)) != len(re.findall(r"\{[^}]*\}", arabic)):
            yield "placeholders", english, arabic
        elif english in arabic_file and arabic_file[english] != arabic:
            yield "differs from ar.json", english, arabic

def interpolated_calls(source):
    """T($"English {x}", $"Arabic {x}"): no language file can hold such a text, so Turkish and the others see English."""
    return re.findall(r'(?<![A-Za-z0-9_$])T\(\s*\$"((?:[^"\\\n]|\\.)*)"\s*,\s*\$?"', source)

def desk_texts(source):
    """The Desk.L / L / MenuEntry(turkish, english, arabic) calls written with literals: they know three languages only."""
    result = {"calls": 0, "interpolated": 0, "literals": set()}
    for match in re.finditer(rf'(?<![\w])(?:L|MenuEntry)\(\s*{LITERAL}\s*,\s*({LITERAL})\s*,\s*{LITERAL}', source):
        result["calls"] += 1
        if match[1].startswith("$"):
            result["interpolated"] += 1
        else:
            result["literals"].add(value(match[1]))
    return result

def sources():
    for folder, dirs, files in os.walk(ROOT):
        dirs[:] = sorted(d for d in dirs if d not in ("bin", "obj", "tools", "Tests", "Recovery", "lite", "artifacts") and not d.startswith("."))
        for name in sorted(files):
            if name.endswith(".cs"):
                path = os.path.join(folder, name)
                with open(path, encoding="utf-8-sig") as file:
                    yield os.path.relpath(path, ROOT).replace("\\", "/"), file.read()

def main(args):
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    english = read(os.path.join(ROOT, "tools", "en_keys.json"))
    files = {os.path.splitext(os.path.basename(p))[0]: read(p) for p in sorted(glob.glob(os.path.join(ROOT, "Assets", "Lang", "*.json")))}
    detailed = list(files) if args == ["all"] else args or sorted(HAND_WRITTEN)
    failed = False
    for code, data in files.items():
        found = language_report(english, data, code, ALLOWED["*"] | ALLOWED.get(base(code), set()))
        print(f"{code}: " + ", ".join(f"{len(keys)} {name}" for name, keys in found.items()))
        if code in detailed:
            for name, keys in found.items():
                for key in keys:
                    print(f"  {name}: {key} = {data.get(key, '')!r}" + ("" if key == english.get(key, key) else f"  [English {english.get(key)!r}]"))
        failed |= base(code) in HAND_WRITTEN and bool(found["untranslated"] or found["placeholders"])

    print('\nArabic written in the code, T("English", "Arabic"):')
    desk = {"calls": 0, "interpolated": 0, "literals": set()}
    broken = 0
    interpolated = []
    for path, source in sources():
        for problem, text, arabic in inline_arabic(source, files["ar"]):
            print(f"  {path}: {problem}: {text!r} -> {arabic!r}")
            broken += problem != "differs from ar.json"
        interpolated += [f"{path}: {text}" for text in interpolated_calls(source)]
        for name, part in desk_texts(source).items():
            desk[name] = desk[name] | part if name == "literals" else desk[name] + part
    print(f"  {broken} broken")
    print("\nInterpolated T($\"...\") calls, English in every language but Arabic:")
    for line in interpolated:
        print("  " + line)
    print(f"  {len(interpolated)} calls")
    known = desk["literals"] & set(english.values())
    print(f"\nDesk.L texts (Turkish, English, Arabic only): {desk['calls']} calls, {desk['interpolated']} of them interpolated; "
          f"{len(desk['literals'])} different English texts, {len(known)} already in the language files, {len(desk['literals'] - known)} not.")
    return 1 if failed or broken or interpolated else 0

if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
