"""Checks every Assets/Lang/*.json against tools/en_keys.json.
Each file must have every English key (except SKIP), no empty values, and the same {0} {1} placeholders as English.
Usage: python tools/check_lang.py        (exit code 1 when something is wrong)"""
import glob, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Technical values that tools/translate.py never translates (same list as translate.py).
SKIP = {"CultureName", "ClockDateFormat", "DeskNumber", "Percent"}

def placeholders(text):
    return sorted(re.findall(r"\{\d+\}", text))

def main():
    english = json.load(open(os.path.join(ROOT, "tools", "en_keys.json"), encoding="utf-8"))
    files = sorted(glob.glob(os.path.join(ROOT, "Assets", "Lang", "*.json")))
    problems = []
    for path in files:
        name = os.path.basename(path)
        data = json.load(open(path, encoding="utf-8"))
        for key, source in english.items():
            if key in SKIP:
                continue
            if key not in data:
                problems.append(f"{name}: missing key {key}")
            elif not data[key].strip():
                problems.append(f"{name}: empty value for {key}")
            elif placeholders(source) != placeholders(data[key]):
                problems.append(f"{name}: placeholders of {key} are {placeholders(data[key])}, English has {placeholders(source)}")
        for key in data:
            if key not in english:
                problems.append(f"{name}: key {key} is not in en_keys.json")
    for line in problems:
        print(line)
    print(f"{len(files)} language files checked, {len(problems)} problem(s)")
    return 1 if problems else 0

if __name__ == "__main__":
    sys.exit(main())
