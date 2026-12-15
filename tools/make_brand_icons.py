"""Builds Assets/Data/brand-icons.json from a folder of Simple Icons files (CC0 1.0, https://github.com/simple-icons/simple-icons).

Usage: python -I tools/make_brand_icons.py <folder with data.json and icons/<slug>.svg> <version>
The matching rules (which program, Windows app id or web address gets which logo) are written here, by Dockhaven.
"""
import json, re, sys, os

# slug -> exe file names, Windows app-id fragments, web hosts (a host matches itself and its sub-domains)
RULES = {
 "youtube": ([], ["youtube"], ["youtube.com", "youtu.be"]),
 "instagram": ([], ["instagram"], ["instagram.com"]),
 "whatsapp": (["whatsapp.exe"], ["whatsappdesktop", "whatsapp"], ["whatsapp.com"]),
 "facebook": ([], ["facebook"], ["facebook.com", "fb.com"]),
 "messenger": (["messenger.exe"], [], ["messenger.com"]),
 "tiktok": ([], ["tiktok"], ["tiktok.com"]),
 "x": ([], [], ["x.com", "twitter.com"]),
 "telegram": (["telegram.exe"], ["telegram"], ["telegram.org", "t.me"]),
 "spotify": (["spotify.exe"], ["spotifyab.spotifymusic", "spotify"], ["spotify.com"]),
 "netflix": ([], ["netflix"], ["netflix.com"]),
 "googlechrome": (["chrome.exe"], [], []),
 "firefox": (["firefox.exe"], [], []),
 "brave": (["brave.exe"], [], ["brave.com"]),
 "opera": (["opera.exe"], [], []),
 "discord": (["discord.exe"], ["discord"], ["discord.com", "discordapp.com"]),
 "steam": (["steam.exe"], [], ["steampowered.com"]),
 "github": (["githubdesktop.exe"], [], ["github.com"]),
 "gmail": ([], [], ["mail.google.com", "gmail.com"]),
 "googlemaps": ([], [], ["maps.google.com"]),
 "googledrive": ([], [], ["drive.google.com"]),
 "googlecalendar": ([], [], ["calendar.google.com"]),
 "googlemeet": ([], [], ["meet.google.com"]),
 "reddit": ([], [], ["reddit.com"]),
 "twitch": ([], [], ["twitch.tv"]),
 "snapchat": ([], [], ["snapchat.com"]),
 "zoom": (["zoom.exe"], [], ["zoom.us"]),
 "notion": (["notion.exe"], [], ["notion.so", "notion.com"]),
 "figma": (["figma.exe"], [], ["figma.com"]),
 "signal": (["signal.exe"], [], ["signal.org"]),
 "obsstudio": (["obs64.exe", "obs32.exe"], [], ["obsproject.com"]),
 "pinterest": ([], [], ["pinterest.com"]),
 "threads": ([], [], ["threads.net", "threads.com"]),
 "bluesky": ([], [], ["bsky.app"]),
 "epicgames": (["epicgameslauncher.exe"], [], ["epicgames.com"]),
}

ARITY = {"m": 2, "l": 2, "h": 1, "v": 1, "c": 6, "s": 4, "q": 4, "t": 2, "a": 7, "z": 0}
NUMBER = re.compile(r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")

def normalise(d):
    """Rewrites an SVG path so every number and arc flag is separated by a space (WPF cannot read the packed arc flags)."""
    out, i, n = [], 0, len(d)
    def skip():
        nonlocal i
        while i < n and d[i] in " ,\t\r\n": i += 1
    while True:
        skip()
        if i >= n: break
        command = d[i]; i += 1
        assert command.lower() in ARITY, command
        out.append(command)
        arity = ARITY[command.lower()]
        while arity:
            skip()
            if i >= n or d[i].isalpha(): break
            for k in range(arity):
                skip()
                if command.lower() == "a" and k in (3, 4):
                    assert d[i] in "01", d[i:i+6]
                    out.append(d[i]); i += 1
                else:
                    m = NUMBER.match(d, i); assert m, d[i:i+10]
                    out.append(m.group()); i += m.end() - i
    return " ".join(out)

def main(folder, version):
    data = {e["slug"]: e for e in json.load(open(os.path.join(folder, "data.json"), encoding="utf-8"))}
    icons = []
    for slug, (exe, aumid, hosts) in RULES.items():
        svg = open(os.path.join(folder, "icons", slug + ".svg"), encoding="utf-8").read()
        paths = re.findall(r'<path d="([^"]+)"', svg)
        assert len(paths) == 1, slug
        icons.append({"id": slug, "name": data[slug]["title"], "hex": data[slug]["hex"], "path": normalise(paths[0]),
                      "exe": exe, "app": aumid, "hosts": hosts})
    out = {"source": "Simple Icons " + version, "license": "CC0-1.0", "icons": icons}
    target = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Data", "brand-icons.json")
    json.dump(out, open(target, "w", encoding="utf-8", newline="\n"), ensure_ascii=False, separators=(",", ":"))
    print(len(icons), "icons,", os.path.getsize(target), "bytes")

main(sys.argv[1], sys.argv[2])
