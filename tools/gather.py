"""Adds the English texts written inline as T("English", "Arabic") in the C# code to tools/en_keys.json.
Same rule as Tests/EnglishKeysTests.cs, which fails when en_keys.json misses one of them or keeps a text nothing uses any more."""
import re, json, os

d = json.load(open('tools/en_keys.json', encoding='utf-8'))
pat = re.compile(r'(?<![A-Za-z0-9_$])T\(\s*"([^"\\\r\n]*)"\s*,\s*\$?"')
n = 0
for r, ds, fs in os.walk('.'):
    ds[:] = [x for x in ds if x not in ('bin', 'obj', 'tools', 'Tests', 'Recovery', 'lite', 'artifacts') and not x.startswith('.')]
    for f in fs:
        if f.endswith('.cs'):
            s = open(os.path.join(r, f), encoding='utf-8-sig').read()
            for m in pat.finditer(s):
                t = m.group(1)
                if t not in d:
                    d[t] = t
                    n += 1
print(n, len(d))
open('tools/en_keys.json', 'w', encoding='utf-8', newline='').write(json.dumps(d, ensure_ascii=False, indent=1).replace('\n', '\r\n') + '\r\n')
