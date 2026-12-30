# Third-Party Notices

Dockhaven includes material from the projects below. Their licenses require these notices to travel with the software.

## Lucide icons

Most outline icons in `Design/Theme.xaml` and `Design/Widgets.xaml` are path data from [Lucide](https://lucide.dev) (some redrawn or adapted for the 24×24 box used here).

```
ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

---

The following Lucide icons are derived from the Feather project:

airplay, alert-circle, alert-octagon, alert-triangle, aperture, arrow-down-circle, arrow-down-left, arrow-down-right, arrow-down, arrow-left-circle, arrow-left, arrow-right-circle, arrow-right, arrow-up-circle, arrow-up-left, arrow-up-right, arrow-up, at-sign, calendar, cast, check, chevron-down, chevron-left, chevron-right, chevron-up, chevrons-down, chevrons-left, chevrons-right, chevrons-up, circle, clipboard, clock, code, columns, command, compass, corner-down-left, corner-down-right, corner-left-down, corner-left-up, corner-right-down, corner-right-up, corner-up-left, corner-up-right, crosshair, database, divide-circle, divide-square, dollar-sign, download, external-link, feather, frown, hash, headphones, help-circle, info, italic, key, layout, life-buoy, link-2, link, loader, lock, log-in, log-out, maximize, meh, minimize, minimize-2, minus-circle, minus-square, minus, monitor, moon, more-horizontal, more-vertical, move, music, navigation-2, navigation, octagon, pause-circle, percent, plus-circle, plus-square, plus, power, radio, rss, search, server, share, shopping-bag, sidebar, smartphone, smile, square, table-2, tablet, target, terminal, trash-2, trash, triangle, tv, type, upload, x-circle, x-octagon, x-square, x, zoom-in, zoom-out

The MIT License (MIT) (for the icons listed above)

Copyright (c) 2013-present Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Fonts

Inter and Noto Sans Arabic are in `Assets/Fonts` under the SIL Open Font License 1.1. The license texts are next to the fonts (`Inter-OFL.txt`, `NotoSansArabic-OFL.txt`).

## Azan recording

`Assets/Audio/azan-sunni.mp3` is a conversion of "Beautiful adhan.ogg" by Adam-synagda from [Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Beautiful_adhan.ogg), released under CC0 1.0 (public domain dedication).

## Rust core library

`dockhaven_native.dll` (built from `native/`) is linked with Rust's core library: MIT or Apache License 2.0, copyright The Rust Project Developers. It uses no other crate.

## Libraries (NuGet)

- [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) (live wallpaper): Microsoft software license terms.
- [QRCoder](https://github.com/codebude/QRCoder) (phone link QR code): MIT License.
- [System.Management](https://www.nuget.org/packages/System.Management): MIT License.
- [Velopack](https://github.com/velopack/velopack) (installer and updates, 1.2.161): MIT License.

## Online services

Open-Meteo (weather and place search, CC BY 4.0 data, free for non-commercial use), MET Norway (backup weather, CC BY 4.0), Aladhan (prayer times) and Nager.Date (public holidays, nagerholidays.com; its service is free for private and non-profit projects only). Frankfurter (exchange rates: a daily table of central bank reference rates, frankfurter.dev). LRCLIB (synced lyrics, lrclib.net: looked up by song title and artist). whisper.cpp (ggml-org/whisper.cpp) and its Whisper model from Hugging Face: downloaded only when you turn on Local Whisper, each with a pinned SHA-256. Please follow their terms if you redistribute Dockhaven.

## GeoNames city list

The World clock's offline city search uses `Assets/Data/world-cities.tsv.gz`, built by `tools/make_world_cities.py` from the GeoNames
"cities15000" dump (capitals and places with 15,000 people or more: name, country, time zone, population), with Arabic names from
"alternateNamesV2" and region names from "admin1CodesASCII".

Data from [GeoNames](https://www.geonames.org), licensed under the
[Creative Commons Attribution 4.0 License](https://creativecommons.org/licenses/by/4.0/). Changes: only the columns listed above were kept.

## Simple Icons (modern app icons)

`Assets/Data/brand-icons.json` holds 34 logo outlines from [Simple Icons](https://simpleicons.org) 16.41.0, released under
[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) (copy of the licence: `docs/SIMPLE_ICONS_LICENSE.md`). The file is built by `tools/make_brand_icons.py`
(the outlines are unchanged; the rules that match a logo to an app are Dockhaven's own). The logos are used only for the matching app or site
when "Modern app icons" is on: YouTube, Instagram, WhatsApp, Facebook, Messenger, TikTok, X, Telegram, Spotify, Netflix, Google Chrome, Firefox, Brave, Opera, Discord, Steam, GitHub, Gmail, Google Maps, Google Drive, Google Calendar, Google Meet, Reddit, Twitch, Snapchat, Zoom, Notion, Figma, Signal, OBS Studio, Pinterest, Threads, Bluesky, Epic Games.

**The logos are trademarks of their owners.** Dockhaven is not affiliated with or endorsed by them; a logo is shown only to identify its own app or site.

## Wallpaper scenes

The ten 3D wallpaper scenes (`Assets/Scenes/*.frag`, page template `engine.html`) are written for Dockhaven. They use no outside code, libraries, textures or network.

## GoldenGate and GoldenGateDark icon packs

The GoldenGate icon renditions (`Assets/IconPacks/GoldenGate/<app>-<size>.png`, sizes 32, 48, 64, 128 and 256 px) are resized copies of icons from the "GoldenGate" icon theme by pvzl (KDE/Plasma icon theme; MacTahoe icon theme by Vince Liuice / WhiteSur based). The pack's `AUTHORS` and `index.theme` name those authors. Licensed under the GNU General Public License version 3; the full licence text is in `docs/GOLDENGATE-LICENSE.txt` (copied from the pack's `COPYING`). The icons were resized (LANCZOS) from 1024 px originals; the app logos in them are trademarks of their owners. This is a source-available copyleft licence: check its obligations before redistributing Dockhaven.

## macOS Big Sur icon pack (Assets/IconPacks/BigSur)

27 icons of well-known programs in the macOS Big Sur look, taken from the "macOS BigSur" collection on https://icon-icons.com (community artists; the artist is named on each icon's page there). The program logos in them are trademarks of their owners. The licence of each icon was not verified before this release: check it before publishing Dockhaven's installer or source, and remove `Assets/IconPacks/BigSur` and `Services/MacIconPack.cs` (the dock then shows each program's own icon) if an icon's terms do not allow it.

The light and dark archives supplied for this build also provide the full-color application artwork in `Assets/IconPacks/GoldenGateThemes`. The importer in `tools/import_goldengate.py` resolves the theme aliases and produces transparent, resized, deduplicated PNG resources. See `docs/GOLDENGATE-LICENSE.txt` for the GPLv3 license.

## Mars: adapted from Orbit

The built-in actions of Mars, their tasks and the system message of its chat (`Services/Ai/MarsActions.cs`) and the rule that places its box beside the pointer
(`Services/Ai/MarsLayout.cs`) are adapted from [Orbit](https://github.com/Yasine8710/orbit) by Yasine8710 (read at commit 7f37de1), under the MIT License:

```
MIT License

Copyright (c) 2026 Yasine8710

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
