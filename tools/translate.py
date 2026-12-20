"""Builds Assets/Lang/<code>.json by machine translation (Google Translate web endpoint).
Usage: python tools/translate.py tools/en_keys.json es fr de ...      (full draft of a language)
       python tools/translate.py --missing tools/en_keys.json es fr ...  (only translates keys the file does not have yet)
       python tools/translate.py --plurals tools/en_keys.json ru ...  (only adds missing plural variants to an existing file)
Placeholders ({0}, {1}) and the word Dockhaven survive. Translations are a starting point: review and correct them (pull requests welcome).
Plural variants are keys "<name>_one", "<name>_few"... next to "<name>_other" (i18next JSON v4). Turkish and Arabic are written by hand and refused here."""
import json, re, sys, time, urllib.parse, urllib.request, os

SEP = "\n@@\n"
BRAND = "Dockhaven"
BRAND_TOKEN = 99  # written as [[99]] while the text is away

def protect(t):
    # {0} placeholders, newlines and Dockhaven must survive
    t = re.sub(r"\{(\d+)\}", lambda m: f"[[{m.group(1)}]]", t)
    t = t.replace(BRAND, f"[[{BRAND_TOKEN}]]")
    return t.replace("\n", " ¶ ")

def restore(t):
    t = re.sub(r"\[\[\s*(\d+)\s*\]\]", lambda m: BRAND if int(m.group(1)) == BRAND_TOKEN else "{" + m.group(1) + "}", t)
    return t.replace(" ¶ ", "\n").replace("¶", "\n")

# Language codes the web endpoint spells differently.
GOOGLE = {"nb": "no", "he": "iw", "sr-Latn": "sr"}

def call(text, lang):
    url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=%s&dt=t&q=%s" % (GOOGLE.get(lang, lang), urllib.parse.quote(text))
    for attempt in range(5):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"}), timeout=30) as r:
                data = json.load(r)
            return "".join(part[0] for part in data[0])
        except Exception:
            time.sleep(2 + attempt * 3)
    raise RuntimeError("translate failed")

SERBIAN = dict(zip("абвгдђежзијклљмнњопрстћуфхцчџш", ["a","b","v","g","d","đ","e","ž","z","i","j","k","l","lj","m","n","nj","o","p","r","s","t","ć","u","f","h","c","č","dž","š"]))

def to_latin(text):
    """The web endpoint only writes Serbian in Cyrillic; the two scripts map letter for letter."""
    out = []
    for ch in text:
        low = ch.lower()
        if low in SERBIAN:
            latin = SERBIAN[low]
            out.append(latin.capitalize() if ch != low else latin)
        else:
            out.append(ch)
    return "".join(out)

def finish(text, lang):
    return to_latin(text) if lang == "sr-Latn" else text

SKIP = {"CultureName", "ClockDateFormat", "DeskNumber", "Percent"}  # technical values, never translated
HAND_WRITTEN = {"tr", "ar"}  # written by hand, never machine translated

# A whole number for each plural category (CLDR rules, Services/PluralRules.cs), used to ask for the word in that form.
EXAMPLES = {
    "default": {"one": 1},
    "ru": {"one": 1, "few": 2, "many": 5}, "uk": {"one": 1, "few": 2, "many": 5}, "pl": {"one": 1, "few": 2, "many": 5},
    "cs": {"one": 1, "few": 2}, "sk": {"one": 1, "few": 2}, "lt": {"one": 1, "few": 2}, "ro": {"one": 1, "few": 2},
    "hr": {"one": 1, "few": 2}, "sr": {"one": 1, "few": 2}, "sl": {"one": 1, "two": 2, "few": 3},
    "he": {"one": 1, "two": 2}, "ar": {"zero": 0, "one": 1, "two": 2, "few": 3, "many": 11},
    "ja": {}, "ko": {}, "zh": {}, "th": {}, "id": {}, "ms": {},
}

def translate_all(items, lang):
    keys = [k for k in items if k not in SKIP]
    out = {}
    batch, size = [], 0
    def flush():
        nonlocal batch, size
        if not batch: return
        joined = SEP.join(protect(items[k]) for k in batch)
        parts = [p.strip() for p in re.split(r"\s*@@\s*", call(joined, lang))]
        if len(parts) == len(batch):
            for k, p in zip(batch, parts): out[k] = finish(restore(p), lang)
        else:  # lost alignment: one by one
            for k in batch: out[k] = finish(restore(call(protect(items[k]), lang).strip()), lang)
        batch, size = [], 0
    for k in keys:
        if size + len(items[k]) > 3000 or len(batch) >= 40: flush()
        batch.append(k); size += len(items[k]) + 6
    flush()
    return out

def plural_variants(items, lang):
    """For every "<name>.other" text, asks for the other plural categories by translating the sentence with a real number
    ("3 files") and putting {0} back where the number stands. A category whose number does not come back exactly once is skipped
    (the language then uses its ".other" text)."""
    examples = EXAMPLES.get(lang.split("-")[0], EXAMPLES["default"])
    out = {}
    for key, text in items.items():
        if not key.endswith("_other") or "{0}" not in text: continue
        for category, number in examples.items():
            sample = text.replace("{0}", str(number))
            result = restore(call(protect(sample), lang).strip())
            result = finish(result, lang)
            if len(re.findall(r"(?<!\d)%d(?!\d)" % number, result)) == 1:
                out[key[:-6] + "_" + category] = re.sub(r"(?<!\d)%d(?!\d)" % number, "{0}", result)
        time.sleep(0.2)
    return out

def mismatches(src, res):
    return [k for k, v in res.items() if re.findall(r"\{\d+\}", src.get(k.rpartition("_")[0] + "_other" if k.rpartition("_")[2] in ("zero","one","two","few","many") else k, "")) != re.findall(r"\{\d+\}", v)
            or (BRAND in src.get(k, "") and BRAND not in v)]

if __name__ == "__main__":
    args = sys.argv[1:]
    only_plurals = args and args[0] == "--plurals"
    only_missing = args and args[0] == "--missing"
    if only_plurals or only_missing: args = args[1:]
    src = json.load(open(args[0], encoding="utf-8"))
    for lang in args[1:]:
        if lang in HAND_WRITTEN:
            print(lang, "is written by hand: skipped"); continue
        path = f"Assets/Lang/{lang}.json"
        if only_missing:
            res = json.load(open(path, encoding="utf-8"))
            todo = {k: v for k, v in src.items() if k not in res and k not in SKIP and k.rpartition("_")[2] not in ("zero", "one", "two", "few", "many")}
            if todo:
                added = translate_all(todo, lang)
                for k in mismatches(src, added): added[k] = src[k]
                res.update(added)
            print(lang, "texts added:", len(todo), flush=True)
        elif only_plurals:
            res = json.load(open(path, encoding="utf-8"))
            added = {k: v for k, v in plural_variants(src, lang).items() if k not in res}
            bad = mismatches(src, added)
            for k in bad: del added[k]
            res.update(added)
            print(lang, "plural texts added:", len(added), "dropped:", len(bad), flush=True)
        else:
            res = translate_all(src, lang)
            res.update(plural_variants(src, lang))
            bad = mismatches(src, res)
            for k in bad:   # placeholder or brand mismatch: keep the English text (a plural variant is simply left out)
                if k in src: res[k] = src[k]
                else: del res[k]
            print(lang, len(res), "placeholder/brand mismatches:", len(bad), flush=True)
        os.makedirs("Assets/Lang", exist_ok=True)
        json.dump(res, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
