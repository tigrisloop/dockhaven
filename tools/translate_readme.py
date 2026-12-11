"""Builds docs/readme/README.<code>.md from docs/readme/source.md by machine translation (same endpoint as translate.py).
Usage: python tools/translate_readme.py            (all languages)
       python tools/translate_readme.py es fr      (only these)
Links, inline code and the word Dockhaven survive; a line whose markers do not come back intact stays in English."""
import os, re, sys, time
sys.path.insert(0, os.path.dirname(__file__))
import translate as T

ROOT = os.path.join(os.path.dirname(__file__), "..", "docs", "readme")
NAMES = {"tr": "Türkçe", "ar": "العربية", "es": "Español", "fr": "Français", "de": "Deutsch", "ru": "Русский", "fa": "فارسی", "ur": "اردو",
         "hi": "हिन्दी", "id": "Bahasa Indonesia", "zh": "中文", "pt": "Português", "ja": "日本語", "ko": "한국어", "zh-TW": "繁體中文",
         "it": "Italiano", "nl": "Nederlands", "pl": "Polski", "uk": "Українська", "vi": "Tiếng Việt", "th": "ไทย", "he": "עברית",
         "ms": "Bahasa Melayu", "bn": "বাংলা", "ta": "தமிழ்", "sv": "Svenska", "da": "Dansk", "nb": "Norsk bokmål", "fi": "Suomi",
         "cs": "Čeština", "sk": "Slovenčina", "ro": "Română", "hu": "Magyar", "el": "Ελληνικά", "bg": "Български", "hr": "Hrvatski",
         "sr-Latn": "Srpski", "sl": "Slovenščina", "lt": "Lietuvių"}
NOTE = "This page is machine translated. Corrections are welcome."

def tokenize(body):
    marks = []
    def keep(m):
        marks.append(m.group(0)); return "[[%d]]" % (1000 + len(marks) - 1)
    body = re.sub(r"\]\(https?://[^)]*\)|`[^`]*`", lambda m: keep(m), body)
    return T.protect(body), marks

def detokenize(text, marks):
    text = re.sub(r"\s*\[\[\s*(\d+)\s*\]\]", lambda m: marks[int(m.group(1)) - 1000] if int(m.group(1)) >= 1000 and marks[int(m.group(1)) - 1000].startswith("](") else m.group(0), text)
    text = re.sub(r"\[\[\s*(\d+)\s*\]\]", lambda m: marks[int(m.group(1)) - 1000] if int(m.group(1)) >= 1000 else m.group(0), text)
    return T.restore(text)

def ok(src, out):
    return re.findall(r"\]\(https?://[^)]*\)|`[^`]*`", src) == re.findall(r"\]\(https?://[^)]*\)|`[^`]*`", out) and ("Dockhaven" in src) <= ("Dockhaven" in out)

def build(lang, lines):
    jobs = []  # (index, prefix, body)
    for i, line in enumerate(lines):
        m = re.match(r"^((?:#+ |- |> )?)(.*)$", line)
        if line.strip() and not line.startswith("MIT.") : jobs.append((i, m.group(1), m.group(2)))
        elif line.startswith("MIT."): jobs.append((i, "", line))
    toks = [tokenize(b) for _, _, b in jobs]
    result = {}
    for start in range(0, len(jobs), 15):
        chunk = list(range(start, min(start + 15, len(jobs))))
        text = T.SEP.join(toks[k][0] for k in chunk)
        parts = [p.strip() for p in re.split(r"\s*@@\s*", T.call(text, lang))]
        if len(parts) != len(chunk):
            parts = [T.call(toks[k][0], lang).strip() for k in chunk]
        for k, p in zip(chunk, parts):
            out = T.finish(detokenize(p, toks[k][1]), lang)
            result[k] = out if ok(jobs[k][2], out) else jobs[k][2]
    out_lines = list(lines)
    for k, (i, prefix, body) in enumerate(jobs):
        out_lines[i] = prefix + result[k].replace("\n", " ")
    return out_lines

def main():
    lines = open(os.path.join(ROOT, "source.md"), encoding="utf-8").read().replace("\r\n", "\n").split("\n")
    langs = sys.argv[1:] or list(NAMES)
    bar = " · ".join(["[English](../../README.md)"] + ["[%s](README.%s.md)" % (n, c) for c, n in NAMES.items()])
    for lang in langs:
        body = build(lang, lines)
        note = T.finish(T.restore(T.call(T.protect(NOTE), lang).strip()), lang)
        text = bar + "\n\n> " + note + "\n\n" + "\n".join(body).rstrip() + "\n"
        with open(os.path.join(ROOT, "README.%s.md" % lang), "w", encoding="utf-8", newline="\n") as f: f.write(text)
        print(lang, "ok", flush=True)
        time.sleep(0.3)

main()
