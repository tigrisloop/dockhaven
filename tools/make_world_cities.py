"""Builds Assets/Data/world-cities.tsv.gz (the offline city list for the World clock) from GeoNames cities15000.

    curl -O https://download.geonames.org/export/dump/cities15000.zip
    curl -O https://download.geonames.org/export/dump/admin1CodesASCII.txt
    curl -O https://download.geonames.org/export/dump/alternateNamesV2.zip     (200 MB, only needed here)
    python tools/make_world_cities.py cities15000.zip admin1CodesASCII.txt alternateNamesV2.zip Assets/Data/world-cities.tsv.gz

GeoNames data is licensed CC BY 4.0 (https://www.geonames.org); the credit is in THIRD_PARTY_NOTICES.md.
Columns written: id, name, ASCII name, country code, IANA time zone, population, Arabic name, region name, Arabic region name
(the last three may be empty). Highest population first. Only places with a time zone and at least 15000 people (and capitals)
are in the source file.
"""
import gzip, io, sys, zipfile

PERSIAN_URDU_ONLY = set("یکگپچژڈٹڑںےہھۃۀڤۆۇۈۉۋېۍێڵڕ")
def arabic_name(alternates):
    for name in alternates:
        letters = [c for c in name if c not in " -'.ʼ’"]
        if letters and all("\u0621" <= c <= "\u064A" or c in "ةىئؤءآأإ" for c in letters) and not (set(name) & PERSIAN_URDU_ONLY):
            return name
    return ""

def arabic_from_table(source, wanted):
    """geonameid -> the name tagged "ar": a preferred one first, never a historic or colloquial one."""
    best = {}
    with zipfile.ZipFile(source) as archive, archive.open("alternateNamesV2.txt") as raw:
        for line in io.TextIOWrapper(raw, encoding="utf-8", newline="\n"):
            f = line.rstrip("\r\n").split("\t")
            if len(f) < 8 or f[2] != "ar" or f[1] not in wanted or f[6] == "1" or f[7] == "1": continue
            rank = 0 if f[4] == "1" else 1
            if f[1] not in best or rank < best[f[1]][0]: best[f[1]] = (rank, f[3].replace("\u200e", "").replace("\u200f", "").strip())
    return {key: value[1] for key, value in best.items()}

def main(source, regions_source, names_source, target):
    regions = {}   # "IQ.14" -> (name, geonameid)
    with open(regions_source, encoding="utf-8") as table:
        for line in table:
            f = line.rstrip("\n").split("\t")
            if len(f) >= 4: regions[f[0]] = (f[1], f[3])
    with zipfile.ZipFile(source) as archive:
        cities = [line.split("\t") for line in archive.read("cities15000.txt").decode("utf-8").splitlines()]
    cities = [f for f in cities if len(f) >= 18 and f[17] and f[0].isdigit() and "\t" not in f[1]]
    arabic = arabic_from_table(names_source, {f[0] for f in cities} | {region[1] for region in regions.values()})
    rows = []
    for f in cities:
        geoid, name, ascii_name, alternates, country, population, zone = f[0], f[1], f[2], f[3].split(","), f[8], int(f[14] or 0), f[17]
        region, region_id = regions.get(country + "." + f[10], ("", ""))
        rows.append((population, "\t".join([geoid, name, ascii_name, country, zone, str(population),
            arabic.get(geoid) or arabic_name(alternates), region, arabic.get(region_id, "")])))
    rows.sort(key=lambda r: -r[0])
    with gzip.GzipFile(target, "wb", compresslevel=9, mtime=0) as out:
        out.write(("\n".join(r[1] for r in rows) + "\n").encode("utf-8"))
    print(len(rows), "cities")

if __name__ == "__main__":
    main(*sys.argv[1:5])
