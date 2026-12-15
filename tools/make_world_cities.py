"""Builds Assets/Data/world-cities.tsv.gz (the offline city list for the World clock) from GeoNames cities15000.

    curl -O https://download.geonames.org/export/dump/cities15000.zip
    python tools/make_world_cities.py cities15000.zip Assets/Data/world-cities.tsv.gz

GeoNames data is licensed CC BY 4.0 (https://www.geonames.org); the credit is in THIRD_PARTY_NOTICES.md.
Columns written: id, name, ASCII name, country code, IANA time zone, population, one Arabic-script name (may be empty).
Highest population first. Only places with a time zone and at least 15000 people are in the source file.
"""
import gzip, sys, zipfile

PERSIAN_URDU_ONLY = set("یکگپچژڈٹڑںےہھۃۀڤۆۇۈۉۋېۍێڵڕ")
def arabic_name(alternates):
    for name in alternates:
        letters = [c for c in name if c not in " -'.ʼ’"]
        if letters and all("\u0621" <= c <= "\u064A" or c in "ةىئؤءآأإ" for c in letters) and not (set(name) & PERSIAN_URDU_ONLY):
            return name
    return ""

def main(source, target):
    rows = []
    with zipfile.ZipFile(source) as archive:
        for line in archive.read("cities15000.txt").decode("utf-8").splitlines():
            f = line.split("\t")
            if len(f) < 18 or not f[17]: continue
            geoid, name, ascii_name, alternates, country, population, zone = f[0], f[1], f[2], f[3].split(","), f[8], int(f[14] or 0), f[17]
            if not geoid.isdigit() or "\t" in name: continue
            rows.append((population, "\t".join([geoid, name, ascii_name, country, zone, str(population), arabic_name(alternates)])))
    rows.sort(key=lambda r: -r[0])
    with gzip.GzipFile(target, "wb", compresslevel=9, mtime=0) as out:
        out.write(("\n".join(r[1] for r in rows) + "\n").encode("utf-8"))
    print(len(rows), "cities")

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
