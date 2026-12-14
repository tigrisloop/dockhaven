# Live wallpaper library: import walkthrough

How to bring your own videos into Dockhaven and put them on your displays. The pictures are drawn illustrations in the Harbor D colors, not screenshots, and use no real footage.

Dockhaven never downloads wallpapers. **Browse MotionBGS** only opens [motionbgs.com](https://motionbgs.com/) in your browser. If you save a video from any site, check its license first, then import the file as below.

## 1. Open the page and import

Open **Settings → Live wallpaper**. Press **Import video…** and pick one or more files, or drag video files from File Explorer onto the page. Supported files: `.mp4`, `.m4v`, `.mov`, `.wmv`, `.avi`, `.webm`.

![Settings, Live wallpaper: Import video and Browse MotionBGS buttons above a box that accepts dropped files](images/wallpaper-walkthrough-1-open.png)

## 2. Check what was read

Dockhaven asks Windows for the video's real size, length, frame rate and file size and makes a small preview picture. It points at your file and does not copy it. If Windows cannot read some detail, that detail is left out. The star adds a video to **Favorites**; **Recently used** lists what you used last. **Remove from library** (the x button) only removes the entry and its preview picture: your video file is never deleted.

![Two videos in the library, each with a preview, its size, length, frame rate and file size, a star and a Use button](images/wallpaper-walkthrough-2-import.png)

## 3. Choose a display and a fit

Pick the display, pick **Fill** (covers the display), **Fit** (shows the whole picture) or **Span all displays** (one video across every display), then press **Use**. Each display is remembered by its Windows monitor ID (or by the monitor's manufacturer, product and serial when Windows gives no ID), never by its number. A display you unplug is kept under **Remembered displays** and its video comes back when you plug it in again. **Restore previous** undoes the last change.

![Choosing a display and Fill, then Use; Restore previous; a remembered display that is not connected](images/wallpaper-walkthrough-3-display.png)

## 4. Playlists, and a file that moved

Press **New playlist**, add videos with the **+** button on a video, then choose how often to change (1 minute to 24 hours), whether to shuffle, and what several displays show: the same video, a different video on each, or one video across all. A playlist needs at least two videos to rotate. Press **Play**; picking a video by hand ends the playlist.

If a video's file is moved or cannot be read, the entry says **File not found**, the last playable background stays on, and **Locate…** lets you point the entry at the new place. A video that this PC drops many frames on (for example a 4K file on a low-power laptop) gets a note suggesting a lighter file, such as 1080p.

![A playlist with interval, shuffle and layout options, and a video whose file was not found with a Locate button](images/wallpaper-walkthrough-4-playlist.png)

## Good to know

- The wallpaper pauses on battery, in battery saver, when the screen is locked and while a full-screen app is in front.
- Clicks go through to the desktop: right-click and selecting icons still work.
- Everything is stored in `wallpaper-library.json` in Dockhaven's data folder, next to your settings.
