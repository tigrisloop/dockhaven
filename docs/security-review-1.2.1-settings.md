# Security review 1.2.1: start, settings, search and widgets

An independent review of the release found ten faults in this part. Each was checked in the code, fixed, and covered by a test
that failed before the fix.

| # | Severity | Location | Risk | Fix and test |
| --- | --- | --- | --- | --- |
| 1 | High | `Services/SettingsBackup.cs` | A restore checked only the JSON syntax, so a wrong field type reached the disk and the whole file then loaded as defaults | Each file, as it would be written, is read by its own loader before any file is replaced; one that cannot be loaded refuses the backup and nothing changes. A field a newer version added is no reason to refuse. A value only this PC's own file holds, and that cannot be loaded, does not block a good backup. The field named in the review (`FileSearch.OwnIndex`) is dropped by a restore before it can do harm; other fields had the fault (`RestoreLoadsFirstTests`) |
| 2 | Medium | `Services/Widgets/CalendarFeedService.cs` | The calendar feed was read without a size limit, over plain http too | 16 MiB and 20 seconds for the answer (`CalendarFeedFetchTests`). Plain http stays allowed, accepted: the person types the address, and feeds that work today must not stop |
| 3 | Medium | `Overlays.cs` | Opening a Quick Search result on a mapped drive asked the drive on the window's thread before the preview's own question; building the preview's buttons asked again | A drive elsewhere is not asked: the preview opens and asks first. "Open" looks when it is pressed, so a folder there is opened from the preview. A cloud folder on this PC still opens directly (`QuickSearchWindowTests`) |
| 4 | Medium | `Services/SettingsBackup.cs` | A backup held the custom Mars address; a restore could bring another PC's excluded folders and hide files from search | The address is left out of backups and this PC keeps its own; a restore never takes excluded folders (`RestoreLoadsFirstTests`) |
| 5 | Medium | `App.Reset.cs` | A reset could report success and leave the list of file names on disk | The list is removed before the restart is started; if it cannot be removed, the reset fails and the settings stay (`QuickSearchHistoryTests`) |
| 6 | Medium | `SettingsWindow.Features.cs`, `SettingsWindow.FileSearch.cs` | After a failed save a switch showed what was not saved, and "Delete index" stopped the index | A failed save puts the controls back to what is saved; the index and its list stay (`FailedFeatureSaveTests`) |
| 7 | Medium | `App.Exit.cs`, `App.xaml.cs`, `Services/VoiceRecorder.cs` | At sign-out the display going back and then the memo save could take longer than Windows gives | The memo's save starts first and runs beside the rest, inside one limit of 3 seconds (`SessionEndMemoTests`) |
| 8 | Medium | `Services/Widgets/CalendarFeedService.cs` | After the address changed the old events stayed when the new one failed; a slow answer of the old address could replace the new one | The old events go with the old address, and only the answer for the address asked last counts (`CalendarFeedFetchTests`) |
| 9 | Medium | `Services/Widgets/CalendarFeedService.cs` | A cancelled date of a series without `DTSTART` still showed | `RECURRENCE-ID` is enough (`CalendarFeedTests`) |
| 10 | Low | `StartMenuWindow.xaml.cs` | Usage counts that arrived late could change what Enter opens after the person came back to the first row | Rows do not move once the selection has moved (`UsageRankingTests`) |

**Checked and right** (the reviewer's lines): a refused restart rolls a restore back; restored files are safe from the closing
dock's saves. New records keep the reviewed defaults for an update (recent searches, own file index, island, holidays off;
order by use on). Holidays and currency have time and size limits; the updater checks release data, size and digest before it
applies an update. Quick Search gives its clipboard subscription back; the island its card, notification and media ones.
Settings search opens the right tab and focuses the feature.

**Not checked** (the reviewer's lines): live updater and shutdown, real network drives, Narrator, Arabic and long Turkish texts
on screen. The reported spontaneous exit is not explained.

**Seen while fixing, not changed:** the Settings places for hot corners, the lens, the MCP server and dock profiles still ignore
a failed save; a backup still holds the Ask AI address (a restore drops it).

## Third check

| Severity | Location | Risk | Result |
| --- | --- | --- | --- |
| Low | `Services/VoiceRecorder.cs` | A `.wav` memo (the fallback recorder) is saved on the window's thread before the call returns, so at sign-out it came before the display and window clean-up, against fix 7 | A `.wav` is saved after the clean-up; an `.m4a` still beside it (`VoiceMemoExitTests`) |

Not tested: a real `.wav` recording at a real sign-out.