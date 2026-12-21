"""Adds the English texts written inline as T("English", "Arabic") in the C# code to tools/en_keys.json.
Same rule as Tests/EnglishKeysTests.cs, which fails when en_keys.json misses one of them or keeps a text nothing uses any more."""
import os
import re
from pathlib import Path
from add_strings import ENGLISH_PATH, ROOT, read_json, write_json

pat = re.compile(r'(?<![A-Za-z0-9_$])T\(\s*"([^"\\\r\n]*)"\s*,\s*\$?"')


def inline_texts():
    for folder, dirs, files in os.walk(ROOT):
        dirs[:] = sorted(
            name for name in dirs
            if name not in ('bin', 'obj', 'tools', 'Tests', 'Recovery', 'lite', 'artifacts') and not name.startswith('.')
        )
        for name in sorted(files):
            if name.endswith('.cs'):
                source = (Path(folder) / name).read_text(encoding='utf-8-sig')
                for match in pat.finditer(source):
                    yield match.group(1), source, match.end() - 1


if __name__ == '__main__':
    english = read_json(ENGLISH_PATH)
    previous_count = len(english)
    for text, _, _ in inline_texts():
        english.setdefault(text, text)
    print(len(english) - previous_count, len(english))
    write_json(ENGLISH_PATH, english)
