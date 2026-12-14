# cnp-review report

**Pass:** no blocking findings.

Confirmed: 0 critical, 0 high, 1 medium, 0 low, 0 info. Needs validation: 61. Unclear: 0. Known from baseline: 0.

## Confirmed

### Fix: After the schedule was unavailable (offline, fetch failing) the reminder widens its look-back window to the moment it became unavailable, so when the fetch fina

`Services/PrayerReminder.cs:151` (medium, confidence 75, review, introduced, fix: manual)

**What goes wrong:** After the schedule was unavailable (offline, fetch failing) the reminder widens its look-back window to the moment it became unavailable, so when the fetch finally succeeds every 'before' and 'at' reminder that fell in the outage is announced at once (with azan sound if enabled), hours late. The old code only looked back to the previous 15 s tick. PC boots or wakes with no network at 05:00, network returns at 16:00: Dhuhr and Asr (before + at) reminders all fire together at 16:00

**Evidence:**

- `Services/PrayerReminder.cs:151`: `last = _unavailableSince ?? last;`

**Fix:** See reviewer note: Due() returns every moment in (lower, now]; _unavailableSince is set to the first tick without a cache and only cleared after the announce loop

## Needs validation

### Question: An uninstall key that exists but has no usable InstallLocation (missing, empty, unexpanded %VAR% read with DoNotExpandEnvironmentNames, relative) marks the whol

`Services/ReleaseUpdate.cs:53` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** An uninstall key that exists but has no usable InstallLocation (missing, empty, unexpanded %VAR% read with DoNotExpandEnvironmentNames, relative) marks the whole hive unreadable. ResolveInstallScope then returns null even when the other hive matches the running exe, so the About page shows 'scope unknown', the Check button is disabled and background updates stop silently. A leftover or partial _is1 key in the other hive (e.g. HKLM entry left by an interrupted all-users uninstall, or written as REG_EXPAND_SZ) next to a healthy per-user install

**Evidence:**

- `Services/ReleaseUpdate.cs:53`: `return value is string directory && Path.IsPathFullyQualified(directory)
                ? (directory, true)
                : (null, false);`
- `Services/ReleaseUpdate.cs:55`: `: (null, false);`
- `Services/ReleaseUpdate.cs:53`: `return value is string directory && Path.IsPathFullyQualified(directory)
                ? (directory, true)
                : (null, false);`

**Fix:** See reviewer note: the readable flag conflates 'key present but value odd' with 'access denied'; one stale key disables updates for a valid install

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: After commit the dock must be fully gone within 30 s.

`Services/DeElevatedLauncher.cs:319` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** After commit the dock must be fully gone within 30 s. Otherwise setup is canceled, the helper waits forever for the parent, and RecoverUpdate writes failed-update.flag. Because CanPrepare then requires offer > failed, a short delay in shutdown permanently stops automatic updates for that release. DeferAutomaticUpdate checks only file transfers and full-screen apps, not other modal UI or slow shutdown work. Auto-update commits while a modal dialog (MessageBox, file picker) is open or OnExit is slow (WebView2 wallpaper teardown, taskbar restore)

**Evidence:**

- `Services/DeElevatedLauncher.cs:319`: `parentExited = await Task.Run(() => WaitForSingleObject(parent, 30000) == 0);`
- `Services/DeElevatedLauncher.cs:319`: `parentExited = await Task.Run(() => WaitForSingleObject(parent, 30000) == 0);`

**Fix:** See reviewer note: ObserveSetupAsync finally path plus CanPrepare(background) gating on ReadFailedVersion

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Completion is counted by exact string match between the caller's source paths (only TrimEndingDirectorySeparator applied) and the shell's SIGDN_FILESYSPATH for 

`Files/FileOperationInterop.cs:102` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Completion is counted by exact string match between the caller's source paths (only TrimEndingDirectorySeparator applied) and the shell's SIGDN_FILESYSPATH for the processed item. If the dropped/pasted path is in another form (forward slashes, '\\?\' prefix, 8.3 short name, '.' or '..' segments), ItemsDone stays 0 and FileOperations.Work reports Failed for a copy or move that succeeded, so the caller skips AfterChange and, for cut, keeps the clipboard. Drag files from an app that supplies 'C:/Users/x/file.txt' or short-name paths onto a Files window with the Auto engine

**Evidence:**

- `Files/FileOperationInterop.cs:102`: `if (landed && _sources.Contains(path)) _completed.Add(path);`
- `Files/FileOperationInterop.cs:102`: `if (landed && _sources.Contains(path)) _completed.Add(path);`

**Fix:** See reviewer note: Explorer supplies canonical paths; other drop sources may not

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A sample started on the previous CpuSampler can finish after the popup was closed and reopened, because TogglePopup replaces _cpuSampler and clears _topApps.

`Widgets/SystemWidget.cs:146` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A sample started on the previous CpuSampler can finish after the popup was closed and reopened, because TogglePopup replaces _cpuSampler and clears _topApps. The late result from the old sampler then overwrites the cleared list, showing stale top apps measured over a different window. Close and reopen the System popup while a background sample is running

**Evidence:**

- `Widgets/SystemWidget.cs:146`: `_topApps = done.Result.Apps;`
- `Widgets/SystemWidget.cs:240`: `_cpuSampler = new CpuSampler();`

**Fix:** See reviewer note: The continuation does not check that the sampler is still the current one

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: CitySearch.Parse (line 70) produces places with Country "" when the geocoder result has no 'country' field, and Prayer.cs:92 / PrayerWidget.cs:250 save that pla

`Services/CitySearch.cs:23` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** CitySearch.Parse (line 70) produces places with Country "" when the geocoder result has no 'country' field, and Prayer.cs:92 / PrayerWidget.cs:250 save that place as PrayerLocation. It works for the session, but on the next start Preferences.Parse -> CityResult.Clean drops it, so the prayer schedule falls back to geocoding the bare name (possibly a different place or 'Place not found'), the cache key changes, and the Qibla compass disappears. Pick a search result whose Open-Meteo entry lacks 'country' (remote islands, Antarctic stations, some disputed territories), then restart Dockhaven

**Evidence:**

- `Services/CitySearch.cs:23`: `if (saved is null || string.IsNullOrWhiteSpace(saved.Name) || string.IsNullOrWhiteSpace(saved.Country)) return null;`

**Fix:** See reviewer note: producer explicitly defaults Country to "" while the new consumer rejects empty Country; the result is a different schedule after restart

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The parent resolves the scope with Environment.ProcessPath (App.Updates.cs:68) but the helper uses the path from QueryFullProcessImageNameW; ReleaseUpdate.Resol

`Services/DeElevatedLauncher.cs:238` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The parent resolves the scope with Environment.ProcessPath (App.Updates.cs:68) but the helper uses the path from QueryFullProcessImageNameW; ReleaseUpdate.ResolveInstallScope compares both to the registry string with a plain OrdinalIgnoreCase compare and no canonicalization. When the forms differ the parent proceeds and the helper throws 'not a registered Dockhaven installation', so every update fails. Dockhaven installed into a folder reached through a SUBST drive, junction/symlink or an 8.3 short name typed on the folder page (the installer itself canonicalizes with CanonicalDirectory, the app does not)

**Evidence:**

- `Services/DeElevatedLauncher.cs:238`: `var scope = ReleaseUpdate.GetInstallScope(executable, out _, out _)`

**Fix:** See reviewer note: depends on how GetModuleFileName vs QueryFullProcessImageName report such paths; the asymmetry is real

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Install-scope detection is a raw string compare: an install directory stored with an 8.3 segment, a junction or a mapped/subst drive never matches the running e

`Services/ReleaseUpdate.cs:75` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Install-scope detection is a raw string compare: an install directory stored with an 8.3 segment, a junction or a mapped/subst drive never matches the running exe path, so an installed copy is treated as portable (no in-app updates, About says Portable). InstallLocation 'C:\PROGRA~1\Dockhaven\' or a junctioned folder, exe started via its long/real path

**Evidence:**

- `Services/ReleaseUpdate.cs:75`: `return string.Equals(Path.GetFullPath(Path.Combine(directory, "Dockhaven.exe")),
                    executable, StringComparison.OrdinalIgnoreCase);`

**Fix:** See reviewer note: Inno stores {app} as entered; mismatching forms are uncommon but possible

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Aladhan returns clock times in the chosen place's own time zone, but they are added to the PC's local date and compared with DateTime.Now.

`Services/PrayerReminder.cs:79` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Aladhan returns clock times in the chosen place's own time zone, but they are added to the PC's local date and compared with DateTime.Now. Choosing a city in another time zone fires reminders (and the dock countdown in PrayerWidget.cs:178 'var at = now.Date + schedule.Times[name];') hours early or late. The new cache keys include TimeZoneInfo.Local.Id but the times are never converted. PC in Baghdad (UTC+3) with prayer city London, or a traveller keeping the home city

**Evidence:**

- `Services/PrayerReminder.cs:79`: `var at = day.Date + span;`

**Fix:** See reviewer note: Aladhan timings are location-local; logic is carried over from the old reminder into the new shared schedule

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Import and drag-drop accept .wmv and .avi (and .mov with non-H.264 codecs).

`Services/WallpaperProbe.cs:20` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Import and drag-drop accept .wmv and .avi (and .mov with non-H.264 codecs). Windows' property handler reads their facts, so they are imported and shown as normal, but playback is in WebView2/Chromium, which cannot play WMV/AVI; every use ends in the 'error' message and the file is marked failed. Import a .wmv or .avi file and assign it to a display or playlist

**Evidence:**

- `Services/WallpaperProbe.cs:20`: `internal static readonly string[] Extensions = [".mp4", ".m4v", ".mov", ".wmv", ".avi", ".webm"];`

**Fix:** See reviewer note: Chromium has no WMV/AVI demuxer; the extension list was kept from the old WPF player

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: PlaylistChangedUtc read from wallpaper-library.json is trusted.

`Services/WallpaperPlaylist.cs:52` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** PlaylistChangedUtc read from wallpaper-library.json is trusted. A timestamp in the future (clock was ahead when saved and then corrected, file copied from another PC) gives a negative difference, so the playlist never rotates until the clock passes the saved time. A hand-edited value with an offset deserializes as Local kind and shifts the deadline by the offset. Windows clock set a day ahead, playlist started, clock corrected

**Evidence:**

- `Services/WallpaperPlaylist.cs:52`: `return nowUtc - changed >= TimeSpan.FromMinutes(minutes);`

**Fix:** See reviewer note: needs a clock correction or a moved file, but the stall is unbounded

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Data.Version is never checked.

`Services/WallpaperLibrary.cs:111` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Data.Version is never checked. A file written by a newer Dockhaven loads, unknown fields are dropped, and the next Save writes it back as version 1, losing the newer data. The installer and portable editions share %LOCALAPPDATA%\Dockhaven (App.DataDirectory), so running an older edition next to a newer one rewrites the library. Run a newer installed build, then an older portable build (same profile), change anything in the wallpaper page

**Evidence:**

- `Services/WallpaperLibrary.cs:111`: `library.Data = JsonSerializer.Deserialize<WallpaperLibraryData>(File.ReadAllText(file), Json) ?? new();`

**Fix:** See reviewer note: only bites when a later schema adds fields, but nothing guards it

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A relative library path (Clean only checks non-whitespace) gives GetDirectoryName ""; WebView2 rejects the folder with ArgumentException (E_INVALIDARG), which i

`Services/LiveWallpaper.cs:277` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A relative library path (Clean only checks non-whitespace) gives GetDirectoryName ""; WebView2 rejects the folder with ArgumentException (E_INVALIDARG), which is not in the catch list at line 296. The fire-and-forget Load task faults unobserved, the surface window stays open and black, and it is never marked failed or closed. A folder WebView2 will not map (some network paths) may hit the same path. wallpaper-library.json entry with "Path": "clip.mp4" that exists relative to the working directory, or a video on a share WebView2 refuses

**Evidence:**

- `Services/LiveWallpaper.cs:277`: `core.SetVirtualHostNameToFolderMapping(Host, System.IO.Path.GetDirectoryName(path)!, CoreWebView2HostResourceAccessKind.Allow);`

**Fix:** See reviewer note: needs a hand-edited file or an unusual folder; exception type mapping from E_INVALIDARG assumed

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: For a drive-root source ('D:\') TrimEndingDirectorySeparator keeps the root, GetFileName returns "", so the expected landing spot is the target folder itself.

`Files/FileOperations.cs:121` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** For a drive-root source ('D:\') TrimEndingDirectorySeparator keeps the root, GetFileName returns "", so the expected landing spot is the target folder itself. CopyLanded then returns true because the target directory exists, and the classic engine counts the item as arrived even when it was skipped or failed. Copy or drag a whole drive (D:\) into a folder with the Classic engine (or after COM activation fails)

**Evidence:**

- `Files/FileOperations.cs:121`: `.Select(path => Path.Combine(target, Path.GetFileName(Path.TrimEndingDirectorySeparator(path))))`

**Fix:** See reviewer note: rare input, but the count logic has no root guard

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The EDID registry lookup needs the device path, but the EDID key is only used when the device path is empty (Build prefers the path).

`Services/WallpaperDisplayKey.cs:42` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The EDID registry lookup needs the device path, but the EDID key is only used when the device path is empty (Build prefers the path). DisplayIdentity.Connected calls ReadEdid(path) with that empty path, so the registry serial is never read and the fallback key always has serial 00000000. Two identical monitors without a device path then both collide and become unidentifiable (WithUniqueKeys nulls them). Two monitors of the same model on a driver where QueryDisplayConfig gives no monitorDevicePath and EnumDisplayDevices gives no interface name

**Evidence:**

- `Services/WallpaperDisplayKey.cs:42`: `var parts = (devicePath ?? "").Split('#');`

**Fix:** See reviewer note: fallback path is rare, but by construction the documented serial lookup can never contribute

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: AboutWindow.Version strips only '+metadata'; a prerelease suffix ('1.2.0-beta1') makes Version.Parse throw FormatException in the helper.

`Services/DeElevatedLauncher.cs:247` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** AboutWindow.Version strips only '+metadata'; a prerelease suffix ('1.2.0-beta1') makes Version.Parse throw FormatException in the helper. The helper exits, the parent reads a null line and reports 'could not check or prepare the update'. FinishUpdateRestartAsync uses TryParse for the same value. Build with <Version>1.2.0-beta1</Version> (InformationalVersion '1.2.0-beta1+sha')

**Evidence:**

- `Services/DeElevatedLauncher.cs:247`: `var running = Version.Parse(AboutWindow.Version);`

**Fix:** See reviewer note: release workflow currently ties tags to a plain x.y.z version

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: GeocodeAsync splits the saved 'Name, Country' on the last comma and matches the country text against results fetched in a language chosen from the name's script

`Services/Widgets/WeatherService.cs:173` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** GeocodeAsync splits the saved 'Name, Country' on the last comma and matches the country text against results fetched in a language chosen from the name's script or the UI culture. A city saved from an Arabic search with a Latin name and Arabic country ('Kut, العراق') is searched in English, no country matches, and results[0] (possibly a same-named place elsewhere) is used. The new _places cache then keeps that wrong place for the whole session. Arabic UI, search a city whose name has no Arabic form, then let the weather widget refresh

**Evidence:**

- `Services/Widgets/WeatherService.cs:173`: `if (country.Length > 0)`

**Fix:** See reviewer note: matching logic is older, but the new per-city cache makes a wrong match sticky

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The backup provider returns times in the PC's zone while Open-Meteo (timezone=auto) returns the place's zone.

`Services/Widgets/MetNorwayClient.cs:28` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The backup provider returns times in the PC's zone while Open-Meteo (timezone=auto) returns the place's zone. Since IsProviderFailure now routes more failures (JSON, format, invalid operation) to the backup, the same city's hours and 'today' min/max switch zone basis depending on which provider answered. Weather city in a different time zone from the PC while Open-Meteo returns a malformed or failing response

**Evidence:**

- `Services/Widgets/MetNorwayClient.cs:28`: `return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime();`

**Fix:** See reviewer note: documented as intended for the backup, but the two producers disagree on the unit (zone) of the same fields

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Clean dedupes ids ordinally (GroupBy) but SafeLeaf lowercases hex ids, so two entries whose ids differ only by case share one thumbnail file; removing one delet

`Services/WallpaperLibrary.cs:201` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Clean dedupes ids ordinally (GroupBy) but SafeLeaf lowercases hex ids, so two entries whose ids differ only by case share one thumbnail file; removing one deletes the other's preview, and the second shows the first's picture. Hand-edited or merged wallpaper-library.json with ids 'ABC…' and 'abc…'

**Evidence:**

- `Services/WallpaperLibrary.cs:201`: `if (id.Length == 32 && id.All(Uri.IsHexDigit)) return id.ToLowerInvariant();`

**Fix:** See reviewer note: Dockhaven only generates lowercase ids; needs an edited file

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The place read back from prayer-cache.json is used without CityResult.Clean or a coordinate check (unlike settings.json).

`Services/PrayerSchedule.cs:86` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The place read back from prayer-cache.json is used without CityResult.Clean or a coordinate check (unlike settings.json). A null coordinate there becomes NaN via CoordinateConverter, giving 'latitude=NaN' requests on a retry and a NaN Qibla bearing in PrayerWidget (ScheduleFor(...).Place). Corrupted or hand-edited prayer-cache.json with "Latitude": null for today's key

**Evidence:**

- `Services/PrayerSchedule.cs:86`: `var place = entry.Place ?? entry.Cache?.Place;`

**Fix:** See reviewer note: file is app-written; needs corruption

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The app always reads %LOCALAPPDATA%\Dockhaven\settings.json (Preferences.PathOnDisk uses AppName), but the installer writes to {localappdata}\{#DockhavenGroup},

`installer/Dockhaven.iss:76` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The app always reads %LOCALAPPDATA%\Dockhaven\settings.json (Preferences.PathOnDisk uses AppName), but the installer writes to {localappdata}\{#DockhavenGroup}, which is 'Dockhaven QA <id>' for QA builds; HasNoDockhavenSettings (line 305) checks the same wrong folder. In QA builds the replace-taskbar choice is never seen and the task is offered even when settings exist. Build with /DDockhavenAppId=<test id> and tick 'Replace the Windows taskbar'

**Evidence:**

- `installer/Dockhaven.iss:76`: `Source: "taskbar-defaults.json"; DestDir: "{localappdata}\{#DockhavenGroup}"; DestName: "settings.json"; Flags: onlyifdoesntexist uninsneveruninstall; Tasks: replacetaskbar`

**Fix:** See reviewer note: only QA builds; release builds use 'Dockhaven' for both

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Substring match on English words removes real apps whose names contain them (e.g.

`Services/AppCatalog.cs:174` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Substring match on English words removes real apps whose names contain them (e.g. 'Documentation Builder', 'Readme Editor') and keeps localized document shortcuts ('Lisez-moi', 'Liesmich', Turkish 'Beni oku'), so filtering depends on the app's language. Start menu entry named 'XYZ Documentation Viewer' or a German 'Liesmich' shortcut

**Evidence:**

- `Services/AppCatalog.cs:174`: `if (DocumentNames.Any(word => app.Name.Contains(word, StringComparison.OrdinalIgnoreCase))) continue;`

**Fix:** See reviewer note: heuristic by design; edge names exist

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: For a target on a UNC share of an offline server, File.Exists and Directory.Exists("\\\\server\\share") each wait for the SMB timeout, per app, on the catalog t

`Services/AppCatalog.cs:161` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** For a target on a UNC share of an offline server, File.Exists and Directory.Exists("\\\\server\\share") each wait for the SMB timeout, per app, on the catalog thread, so the All Apps list can take tens of seconds to load; offline shares are then kept (root missing) after the wait. Start menu shortcuts pointing to \\nas\tools\app.exe while the NAS is off

**Evidence:**

- `Services/AppCatalog.cs:161`: `return Filter(list, path => File.Exists(path) || Path.GetPathRoot(path) is not { Length: > 0 } root || !Directory.Exists(root));`

**Fix:** See reviewer note: UNC targets are uncommon in Start menu, but the check is per app and synchronous

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Names and icons are cached by process name only, so two different programs with the same image name (e.g.

`Services/Widgets/CpuTop.cs:124` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Names and icons are cached by process name only, so two different programs with the same image name (e.g. 'python', 'node', 'Update') show the first one's description and icon path for the lifetime of the sampler. Two different 'Update.exe' (Discord, Teams) or two Python installs running

**Evidence:**

- `Services/Widgets/CpuTop.cs:124`: `if (Names.TryGetValue(processName, out var known)) return known;`

**Fix:** See reviewer note: cosmetic, but a real lookup-key collision

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A stored interval not in the fixed list (Clean allows 1..1440, e.g.

`WallpaperLibraryPanel.cs:547` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A stored interval not in the fixed list (Clean allows 1..1440, e.g. 7 or 45) is shown as the next larger option while rotation keeps using the stored value, so the page shows '10 min' while it rotates every 7. wallpaper-library.json with "IntervalMinutes": 7 (or a value from a future build)

**Evidence:**

- `WallpaperLibraryPanel.cs:547`: `every.SelectedIndex = Math.Max(0, Array.FindIndex(IntervalMinutes, m => m >= playlist.IntervalMinutes));`

**Fix:** See reviewer note: only off-list values; display and behaviour disagree

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The standard-user helper opens the token of its parent.

`Services/DeElevatedLauncher.cs:230` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The standard-user helper opens the token of its parent. When the parent Dockhaven runs elevated, a medium-integrity process usually cannot open an elevated process's token (the elevated token's DACL grants Administrators/SYSTEM, not the filtered user token), so OpenProcessToken fails with access denied, the helper exits, ReadOfferAsync gets end-of-stream and every update check from an elevated Dockhaven reports 'could not hand off the update'. The whole elevated path this change was written for would never work. Dockhaven started with Run as administrator (or an all-users install launched elevated) and the user clicks Check for updates, or the 6-hour background check runs

**Evidence:**

- `Services/DeElevatedLauncher.cs:230`: `using var parentToken = ProcessToken(parent, TokenQuery);`

**Fix:** See reviewer note: Cross-integrity OpenProcessToken on an elevated process is normally denied, and docs/test-report-1.1.6.md says the real elevated update was never run

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Every check now copies the full self-contained Dockhaven.exe into %LOCALAPPDATA%\Dockhaven\updates and launches it as a second WPF process, even for a plain non

`App.Updates.cs:95` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Every check now copies the full self-contained Dockhaven.exe into %LOCALAPPDATA%\Dockhaven\updates and launches it as a second WPF process, even for a plain non-elevated per-user check and even when the result is 'current'. Before, it was one in-process HTTP request. This costs a large disk copy kept indefinitely (the observer is deleted only after a successful update), a full process start every 6 hours, and depends on running an exe from LocalAppData. Any background or manual update check on an installed copy

**Evidence:**

- `App.Updates.cs:95`: `helper = await DeElevatedLauncher.ConnectAsync(elevated);`

**Fix:** See reviewer note: CopyObserver runs unconditionally in ConnectAsync and CleanStagedUpdateAsync deletes the observer only when updated=true

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Update checks now require executing a copied EXE from %LOCALAPPDATA%\Dockhaven\updates.

`Services/DeElevatedLauncher.cs:119` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Update checks now require executing a copied EXE from %LOCALAPPDATA%\Dockhaven\updates. On machines with AppLocker/WDAC default rules (only Program Files and Windows allowed), common for all-users installs, the launch is blocked, so even the 'is there an update' check fails, whereas 1.1.5 checked in process. All-users install in Program Files on a PC with AppLocker or Smart App Control/WDAC path rules

**Evidence:**

- `Services/DeElevatedLauncher.cs:119`: `: CreateProcessW(observer, command, 0, 0, false, 0, 0, staging, ref startup, out child);`

**Fix:** See reviewer note: Environment-dependent; the old in-process check had no such dependency

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: CreateProcessWithTokenW is implemented by the Secondary Logon (seclogon) service.

`Services/DeElevatedLauncher.cs:118` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** CreateProcessWithTokenW is implemented by the Secondary Logon (seclogon) service. Where that service is disabled (a common hardening setting), elevated updates fail with a Win32 error. Elevated Dockhaven on a PC with the Secondary Logon service disabled

**Evidence:**

- `Services/DeElevatedLauncher.cs:118`: `? CreateProcessWithTokenW(primary, 0, observer, command, 0, 0, staging, ref startup, out var child)`

**Fix:** See reviewer note: Documented API dependency on seclogon; no fallback

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Any shell or explorer state where GetShellWindow returns 0, or the shell token is not a medium/non-admin token, now makes update checks fail.

`App.Updates.cs:68` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Any shell or explorer state where GetShellWindow returns 0, or the shell token is not a medium/non-admin token, now makes update checks fail. ConnectAsync requires the shell process for every check, including the non-elevated one (RequireSameStandardLogon on the shell token). Previously a non-elevated user could check and update with no shell dependency. Explorer crashed or restarting at check time, a third-party shell, or a user with UAC disabled whose explorer runs with a full admin token

**Evidence:**

- `App.Updates.cs:68`: `var scope = ReleaseUpdate.GetInstallScope(Environment.ProcessPath, out bool uncertain, out bool ambiguous);`

**Fix:** See reviewer note: ShellPid()=0 makes OpenProcess fail; IsSameStandardLogon rejects an admin/high-IL shell token

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The update guard only sees FilesWindow copy/move jobs.

`App.Updates.cs:53` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The update guard only sees FilesWindow copy/move jobs. Recycle Bin/permanent deletes (FileOperations.DeleteAsync), ZipAsync and the image conversion in FilesWindow.Tools run on background threads without a TransferList job. An automatic update can shut the process down in the middle of them, and background threads are killed at exit. A long delete-to-Recycle-Bin or Compress to ZIP in Files when the scheduled auto-update fires

**Evidence:**

- `App.Updates.cs:53`: `if (Files.TransferList.HasActiveJobs)`

**Fix:** See reviewer note: Only FilesWindow.Operations lines 84/322 call TransferList.Begin; DeleteAsync at line 116 and ZipAsync do not

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The return value of CopyAsync/MoveAsync changed for existing callers.

`Files/FileOperations.cs:154` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The return value of CopyAsync/MoveAsync changed for existing callers. A classic-engine run where the user skipped every conflict used to return true and now returns false (Canceled). A partial run now returns false. FilesWindow's drop handler and paste use the boolean to call AfterChange and to clear a cut clipboard, so after a partial move the folder view is not refreshed and the cut clipboard stays even though some files moved. Paste or drop where some items fail or conflicts are partly skipped

**Evidence:**

- `Files/FileOperations.cs:154`: `var skippedAll = result == 0 && !aborted && arrived == 0;`

**Fix:** See reviewer note: Callers at FilesWindow.Operations.cs:85-89 and :326 gate on 'done'

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: GlassQuality.Effective now depends on PowerSaver.Active, but Save applies the theme before raising Changed.

`Services/ApplicationPreferences.cs:27` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** GlassQuality.Effective now depends on PowerSaver.Active, but Save applies the theme before raising Changed. MainWindow.Preferences_Changed (MainWindow.xaml.cs:1864) then calls PowerSaver.Configure, which updates _last without raising PowerSaver.Changed. Switching Battery saver on or off in Settings therefore rebuilds materials with the old power state: the Solid fallback (opaque menus, popups, settings) is not applied, or not removed, until some other change. Toggle the Battery saver setting (or its auto option) in Settings and Apply

**Evidence:**

- `Services/ApplicationPreferences.cs:27`: `ThemeManager.Apply(settings.Theme, settings.SurfaceOpacity, settings.Style);`

**Fix:** See reviewer note: Ordering verified: Apply runs before Changed, and Configure sets _last = Active silently

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The compact dock menu offers Pause/Resume live wallpaper based on the full-dock setting.

`DockWindow.Actions.cs:42` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The compact dock menu offers Pause/Resume live wallpaper based on the full-dock setting. In compact-only mode, MainWindow is closed and LiveWallpaper.Stop() has run. 'Resume' calls SetUserPaused(false) and Apply(true, path), which starts the WebView2 wallpaper where nothing manages it: no full-screen pause from MainWindow, no Stop when settings change, and no compact Settings control to switch it off. Live wallpaper enabled earlier in the full dock, user switches to the compact dock, opens its menu and clicks Pause then Resume

**Evidence:**

- `DockWindow.Actions.cs:42`: `if (_app.FeaturePreferences.Current.LiveWallpaper)`

**Fix:** See reviewer note: Only MainWindow calls Apply/Stop/SetFullScreenPaused; DockWindow is the compact path

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: SyncUsbToasts runs from every App.ApplyOptions and MainWindow notification update and starts two WMI polling queries (WITHIN 5) whenever notification banners ar

`Services/UsbDeviceWatcher.cs:57` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** SyncUsbToasts runs from every App.ApplyOptions and MainWindow notification update and starts two WMI polling queries (WITHIN 5) whenever notification banners are on. Polling Win32_PnPEntity and Win32_DiskDrive every 5 s makes WmiPrvSE enumerate all PnP devices continuously. That is a steady background cost for every user with banners on, despite the 'costs nothing' claim in App.SyncUsbToasts. NotificationBanners enabled (an existing setting), idle PC

**Evidence:**

- `Services/UsbDeviceWatcher.cs:57`: `Add(generation, "SELECT * FROM __InstanceCreationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_PnPEntity' AND TargetInstance.DeviceID LIKE 'USB%' " +`

**Fix:** See reviewer note: WQL WITHIN polling of intrinsic events is known to be costly; the existing docs/baseline idle CSVs may not include WmiPrvSE

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The new filter applies to every AppCatalog.LoadAsync caller (Start menu search in Overlays, AppGroupWidget, All Apps).

`Services/AppCatalog.cs:161` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The new filter applies to every AppCatalog.LoadAsync caller (Start menu search in Overlays, AppGroupWidget, All Apps). Entries whose Target is a folder (File.Exists is false for directories) are now dropped. For an unreachable UNC target, Directory.Exists(root) blocks for the SMB timeout once per such app, serially, which delays the Start menu list. Names containing 'readme', 'documentation' or 'user guide' are removed even when they are real apps. Start-menu shortcuts that point to folders, or apps on an offline network share

**Evidence:**

- `Services/AppCatalog.cs:161`: `return Filter(list, path => File.Exists(path) || Path.GetPathRoot(path) is not { Length: > 0 } root || !Directory.Exists(root));`

**Fix:** See reviewer note: Filter runs on all callers, not only the All Apps grid the change describes

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The installer now builds its uninstall key from a DockhavenAppId preprocessor value that QA builds override.

`Services/ReleaseUpdate.cs:18` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The installer now builds its uninstall key from a DockhavenAppId preprocessor value that QA builds override. The app still hard-codes the production GUID, so a QA build installed with a test AppId always resolves as portable, and the F03 update-test kit cannot exercise the installed updater path. Installer compiled with /DDockhavenAppId=<test guid>, as the isolation notes describe

**Evidence:**

- `Services/ReleaseUpdate.cs:18`: `private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10}_is1";`

**Fix:** See reviewer note: Mismatch between the installer #ifndef DockhavenAppId branch and the app constant

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: With the full dock running, the reminder now takes city and country from the widget settings (line 103), but the precise location still comes from the compact P

`Services/PrayerReminder.cs:112` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** With the full dock running, the reminder now takes city and country from the widget settings (line 103), but the precise location still comes from the compact Prefs.PrayerLocation. When the two disagree, for example a location picked for one city and the widget city changed later, the schedule key and fetch combine one city with another's coordinates. The reminder and widget can disagree or refetch, depending on what PrayerSchedule.MatchesPlace accepts. Full dock user changes the prayer city in widget settings after choosing a precise location in compact settings

**Evidence:**

- `Services/PrayerReminder.cs:112`: `PrayerSchedule.LocationKey(_app.Prefs.PrayerLocation));`

**Fix:** See reviewer note: Old code used Prefs for all three fields; the new code mixes two sources

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The release workflow no longer uploads Dockhaven-Portable-<version>.zip.

`README.md:20` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The release workflow no longer uploads Dockhaven-Portable-<version>.zip. Downstream consumers that download that asset by name (winget or scoop manifests, scripts, users following 1.1.5 instructions for 'latest') get 404 from 1.1.6 on. The README hard-codes 1.1.5 links that will go stale when 1.1.6 ships. Publishing v1.1.6 with the changed release.yml

**Evidence:**

- `README.md:20`: `Published Dockhaven 1.1.5 · **[Windows installer](https://github.com/tigrisloop/dockhaven/releases/download/v1.1.5/Dockhaven-Setup-1.1.5.exe)** · **[Portable ZIP](...)**`

**Fix:** See reviewer note: Asset removal is a contract change for external callers of the release feed

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: With the new default COM engine a conflict the user chooses to Skip records COPYENGINE_S_USER_IGNORED as FirstError, which becomes the nonzero result code; Reso

`Files/FileOperationInterop.cs:94` (medium, confidence 50, review, introduced, fix: manual)

**What goes wrong:** With the new default COM engine a conflict the user chooses to Skip records COPYENGINE_S_USER_IGNORED as FirstError, which becomes the nonzero result code; ResolveFinalState then reports the transfer as Failed (error 0x00270005) and the task returns false, while the classic engine reports the same choice as Canceled ('a choice, not a failure'). Copy one file into a folder that already has it, choose 'Skip this file' in the Windows conflict dialog

**Evidence:**

- `Files/FileOperationInterop.cs:94`: `var failed = hr < 0 || hr == UserIgnored;`

**Fix:** See reviewer note: Run() sets result = sink.FirstError when PerformOperations returns S_OK; Work maps nonzero code with itemsDone 0 to Failed

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Other success codes the copy engine reports for a top-level item (e.g.

`Files/FileOperationInterop.cs:95` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Other success codes the copy engine reports for a top-level item (e.g. COPYENGINE_S_MERGE when a folder is merged into an existing folder of the same name, COPYENGINE_S_KEEP_BOTH, COPYENGINE_S_ALREADY_DONE) are neither 'failed' nor 'landed', so the item is not counted; the job ends Partial/Failed and AfterChange/Clipboard.Clear are skipped although everything arrived. Copy or move folder 'Photos' into a target that already contains 'Photos' and accept the merge; or choose Keep both

**Evidence:**

- `Files/FileOperationInterop.cs:95`: `var landed = (hr is 0 or DontProcessChildren or CollisionResolved) && created != 0;`

**Fix:** See reviewer note: depends on which HRESULT the shell passes to PostCopyItem/PostMoveItem for merges and keep-both, not verified at runtime

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Classic-engine move counts a source as arrived whenever it is absent afterwards, including sources that never existed or were deleted by another program; such a

`Files/FileOperations.cs:145` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Classic-engine move counts a source as arrived whenever it is absent afterwards, including sources that never existed or were deleted by another program; such a request is reported Done/Partial instead of Failed. Paste a cut item whose source was already removed (stale clipboard), classic engine

**Evidence:**

- `Files/FileOperations.cs:145`: `Move => paths.Count(path => !File.Exists(path) && !Directory.Exists(path)),`

**Fix:** See reviewer note: no check that the item exists in the target

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The app now gives the helper only 30 s to start, query GitHub and reply.

`Services/DeElevatedLauncher.cs:162` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The app now gives the helper only 30 s to start, query GitHub and reply. The old in-process check had only the HttpClient timeout. A slow network or a cold start of the self-contained helper EXE makes every check fail with OperationCanceledException, shown as 'could not check or prepare the update' for manual checks. Manual 'Check now' on a slow or captive network where the GitHub API call takes longer than about 30 s

**Evidence:**

- `Services/DeElevatedLauncher.cs:162`: `var response = await ReadResponseAsync(PipeTimeout);`

**Fix:** See reviewer note: timeout includes process start and the HTTP call; no retry

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The observer copy is overwritten in place; if an earlier helper process is still running from that file (for example the recovery helper whose modal UpdateRecov

`Services/DeElevatedLauncher.cs:91` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The observer copy is overwritten in place; if an earlier helper process is still running from that file (for example the recovery helper whose modal UpdateRecovery MessageBox is still open, or one waiting on the parent), the copy fails with IOException and every update check fails until that process ends. Failed update: recovery message box left open while the restarted dock runs its 20 s background check after setup replaced Dockhaven.exe

**Evidence:**

- `Services/DeElevatedLauncher.cs:91`: `File.Copy(executable, observer, overwrite: true);`

**Fix:** See reviewer note: copy only happens when size/time differ, i.e. after the installed EXE changed

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Staged files are only cleaned with legacyOnly unless a marker was consumed; when the update succeeded but the marker could not be written or was older than 10 m

`App.Updates.cs:193` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Staged files are only cleaned with legacyOnly unless a marker was consumed; when the update succeeded but the marker could not be written or was older than 10 minutes, or after any failed-update restart, standard-user/Dockhaven-Setup.exe and the copied Dockhaven.UpdateHelper.exe (a full app-sized EXE) stay in the updates folder indefinitely. Successful update where TryWriteMarker failed, or setup taking more than 10 minutes, or a --failed-update restart

**Evidence:**

- `App.Updates.cs:193`: `if (updated || _failedUpdateOnRestart is null)`

**Fix:** See reviewer note: CleanStagedUpdateAsync with legacyOnly returns right after deleting the 1.1.5 file

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Uninstall now skips removing the HKCU Run entry whenever the shell user differs from the uninstaller user; the program files are still removed, so the signed-in

`installer/Dockhaven.iss:461` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Uninstall now skips removing the HKCU Run entry whenever the shell user differs from the uninstaller user; the program files are still removed, so the signed-in user keeps a startup entry pointing at a deleted Dockhaven.exe. All-users install removed from Apps & features by a different administrator account (over-the-shoulder UAC) or by a management tool

**Evidence:**

- `installer/Dockhaven.iss:461`: `if not CanUseSignedInProfile then exit;`

**Fix:** See reviewer note: the per-user cleanup is skipped entirely instead of targeting HKU\<shell SID>

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Outgoing windows close only when every wanted window has reported a frame.

`Services/LiveWallpaper.cs:191` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Outgoing windows close only when every wanted window has reported a frame. If one wanted window never becomes Good (its browser engine failed to start so Load closed it without adding the file to _failed, or its video never fires loadeddata), the old layout's windows (e.g. a span window or a window for an unplugged display) are never closed until some later Reconcile succeeds. Switch from Span to per-display while WebView2 fails for one new window; or unplug a display while another display's new video is still loading

**Evidence:**

- `Services/LiveWallpaper.cs:191`: `var shown = _wanted.All(w => _surfaces.Any(s => s.Key == w.Key && s.Good && !s.Pending));`

**Fix:** See reviewer note: Load's catch only closes the surface; _wanted still lists it

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Any error message from the page blacklists the file for the rest of the session, including transient errors (a network share briefly unavailable, a GPU/decoder 

`Services/LiveWallpaper.cs:330` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Any error message from the page blacklists the file for the rest of the session, including transient errors (a network share briefly unavailable, a GPU/decoder reset after sleep). The display then falls back to the normal desktop and the file is not retried until the user re-picks it. Video on a network share; the share drops for a moment or the PC resumes from sleep with a decoder error

**Evidence:**

- `Services/LiveWallpaper.cs:330`: `_failed.Add(surface.Path);`

**Fix:** See reviewer note: documented as intended, but the failure is treated as permanent regardless of cause

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Attached only checks the main display's window; secondary wallpaper windows lifted above the desktop window (Explorer restart, desktop click on that display) ar

`Services/LiveWallpaper.cs:96` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Attached only checks the main display's window; secondary wallpaper windows lifted above the desktop window (Explorer restart, desktop click on that display) are not re-placed because PlaceAll runs only when the main one is detached. Two displays with per-display videos; Explorer restarts or the user clicks the desktop on the second display

**Evidence:**

- `Services/LiveWallpaper.cs:96`: `var handle = Handle;`

**Fix:** See reviewer note: Update calls PlaceAll only when !Attached

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Every window creation marks the video used and rewrites wallpaper-library.json, including re-creations caused by display changes, failures and Reconcile retries

`Services/LiveWallpaper.cs:221` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Every window creation marks the video used and rewrites wallpaper-library.json, including re-creations caused by display changes, failures and Reconcile retries, so Recent order changes and the file is written repeatedly without any user action. Display hot-plug or a failing playlist item causing repeated Reconcile

**Evidence:**

- `Services/LiveWallpaper.cs:221`: `WallpaperLibrary.Shared.Save();`

**Fix:** See reviewer note: side effect inside Show for every Create

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Remove (and Assign) take the Restore-previous snapshot unconditionally, so removing an unrelated video from the library, or re-assigning the same choice, overwr

`Services/WallpaperLibrary.cs:259` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Remove (and Assign) take the Restore-previous snapshot unconditionally, so removing an unrelated video from the library, or re-assigning the same choice, overwrites the earlier undo point; 'Restore previous' then does nothing. Assign video A to display 1, then remove unused video B; Restore previous no longer brings back the choice before A

**Evidence:**

- `Services/WallpaperLibrary.cs:259`: `Snapshot();`

**Fix:** See reviewer note: Snapshot copies Displays into Previous before any check that the change touches Displays

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: For a non-primary display without a usable key nothing is assigned, but the commit still succeeds and the panel says the video is in use on that display.

`WallpaperLibraryPanel.cs:324` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** For a non-primary display without a usable key nothing is assigned, but the commit still succeeds and the panel says the video is in use on that display. Two identical monitors without device paths (WithUniqueKeys nulls both keys); pick a video for the secondary one

**Evidence:**

- `WallpaperLibraryPanel.cs:324`: `if (target.Key is not null) Library.Assign(target.Key, target.Name, video.Id, fit);`

**Fix:** See reviewer note: success message shown whenever CommitChange returns null

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A thumbnail write that fails part-way (CopyToAsync IOException) leaves a truncated .thumb file; later calls return it because it exists, so a broken preview is 

`Services/WallpaperProbe.cs:126` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A thumbnail write that fails part-way (CopyToAsync IOException) leaves a truncated .thumb file; later calls return it because it exists, so a broken preview is shown permanently. Disk full or file lock during the first thumbnail write

**Evidence:**

- `Services/WallpaperProbe.cs:126`: `if (File.Exists(target)) return target;`

**Fix:** See reviewer note: no temporary file or delete on failure

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The dock weather widget and the desktop WeatherHub now share one refresh object and one city.

`Services/Widgets/WeatherRefresh.cs:13` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The dock weather widget and the desktop WeatherHub now share one refresh object and one city. Each SetCity cancels the other's load and clears the report, so if their cities ever differ (dock widget settings vs Desk.Settings, another profile, a city edit applied to one surface first) both surfaces show the same city and they keep resetting each other. Desktop weather widget and dock weather widget configured with different cities, or one updated before the other

**Evidence:**

- `Services/Widgets/WeatherRefresh.cs:13`: `internal static WeatherRefresh Shared => _shared ??= new WeatherRefresh();`

**Fix:** See reviewer note: two writers of one _city; SetCity sets Report = null and restarts

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A language change no longer refetches; together with the new per-city geocode cache the city name stays in the old language until restart (the report keeps the 

`Widgets/WeatherWidget.cs:89` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A language change no longer refetches; together with the new per-city geocode cache the city name stays in the old language until restart (the report keeps the geocoder name of the first language). Switch the interface from English to Arabic with the weather widget visible

**Evidence:**

- `Widgets/WeatherWidget.cs:89`: `private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RenderForecast();`

**Fix:** See reviewer note: old code called RefreshAsync on language change; _places caches the localized name forever

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A phone or headset that exposes both a WPD and a MEDIA interface gets two toasts (Phone and Audio) for one plug-in, because the dedupe key and the open-toast ch

`Services/UsbDeviceWatcher.cs:58` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A phone or headset that exposes both a WPD and a MEDIA interface gets two toasts (Phone and Audio) for one plug-in, because the dedupe key and the open-toast check both include the kind. Plug in an Android phone in a mode that also exposes USB audio, or a headset with a WPD interface

**Evidence:**

- `Services/UsbDeviceWatcher.cs:58`: `"AND (TargetInstance.PNPClass = 'WPD' OR TargetInstance.PNPClass = 'MEDIA')");`

**Fix:** See reviewer note: DedupeKey is $"{kind}:{container}"

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: A multi-slot card reader creates one Win32_DiskDrive per slot (each 'Removable Media' with its own PNPDeviceID), so plugging it in raises several storage toasts

`Services/UsbDeviceWatcher.cs:55` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** A multi-slot card reader creates one Win32_DiskDrive per slot (each 'Removable Media' with its own PNPDeviceID), so plugging it in raises several storage toasts; only two show at once and the empty-slot ones end as name-only cards after 10 s. Plug in a 4-slot USB card reader

**Evidence:**

- `Services/UsbDeviceWatcher.cs:55`: `Add(generation, "SELECT * FROM __InstanceOperationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_DiskDrive' AND (TargetInstance.InterfaceType = 'USB' OR " +`

**Fix:** See reviewer note: dedupe is per PNPDeviceID

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The loop relies on Dismiss synchronously removing the toast from Open via Closed.

`UsbToast.cs:55` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The loop relies on Dismiss synchronously removing the toast from Open via Closed. If Open[0] is already marked _closed (Dismiss returns at once) but its Closed handler has not run, or Close throws/does not raise Closed, the loop never ends and freezes the UI thread. A third arrival while the oldest toast is mid-close (Close called during its own Closing, or window never fully shown)

**Evidence:**

- `UsbToast.cs:55`: `while (Open.Count >= 2) Open[0].Dismiss();`

**Fix:** See reviewer note: no progress guard in the while loop

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: _touch is cleared only in PreviewTouchUp for that device; if the touch-up is lost (capture taken elsewhere, touch leaves the window, menu steals input), _touch 

`AppGrid.cs:1144` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** _touch is cleared only in PreviewTouchUp for that device; if the touch-up is lost (capture taken elsewhere, touch leaves the window, menu steals input), _touch stays set and every later touch-and-hold is ignored for the life of the window. Press and hold an icon, slide the finger off the window or let another element capture the touch before lifting

**Evidence:**

- `AppGrid.cs:1144`: `if (_touch is not null) { _hold.Stop(); return; }`

**Fix:** See reviewer note: no LostTouchCapture/TouchLeave reset

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: Reserved widths are measured with Segoe UI while the tile renders with the theme's InterfaceFont (and Arabic digits for Arabic), so the reserved width can be to

`Widgets/ClockWidget.cs:89` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** Reserved widths are measured with Segoe UI while the tile renders with the theme's InterfaceFont (and Arabic digits for Arabic), so the reserved width can be too small (time jitters/clips) or too large under another font. Arabic interface or a theme/style whose InterfaceFont is not Segoe UI

**Evidence:**

- `Widgets/ClockWidget.cs:89`: `new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size,`

**Fix:** See reviewer note: measurement font differs from render font

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: CreateFetch throws KeyNotFoundException if the time zone id changed between Watch and CreateFetch or if Watch has not created the entry; callers call it right a

`Services/PrayerSchedule.cs:82` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** CreateFetch throws KeyNotFoundException if the time zone id changed between Watch and CreateFetch or if Watch has not created the entry; callers call it right after Watch, but PrayerReminder's constructor/Check path is wrapped and the widget's Tick is not, so a zone change at the wrong moment crashes the widget tick. Time zone changes (TimeChanged/ClearCachedData) between PrayerSchedule.Watch and CreateFetch in PrayerWidget.Tick

**Evidence:**

- `Services/PrayerSchedule.cs:82`: `var entry = Entries[(key, TimeZoneInfo.Local.Id)];`

**Fix:** See reviewer note: TimeZoneInfo.Local.Id is read again instead of using the entry Watch returned

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.

### Question: The new enum was inserted between FileOperations' existing doc comment and the class, so the old class summary now attaches to TransferEngine (two summary block

`Files/FileOperations.cs:15` (low, confidence 50, review, introduced, fix: manual)

**What goes wrong:** The new enum was inserted between FileOperations' existing doc comment and the class, so the old class summary now attaches to TransferEngine (two summary blocks) and FileOperations loses its doc; also the default engine for every copy/move silently changes from SHFileOperation to IFileOperation for all users. Any copy or move after upgrading (Preferences.DefaultTransferEngine = Auto)

**Evidence:**

- `Files/FileOperations.cs:15`: `/// <summary>The Windows engine behind copy and move: Auto = IFileOperation (COM, richer progress), Classic = the older SHFileOperation.</summary>`

**Fix:** See reviewer note: behavior change of the default engine is broad; doc misplacement is cosmetic

**Blocked on:** Reviewers read the code only: a targeted test or a run on a real PC would settle it.
