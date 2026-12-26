# Tester sheet: issue 7, more than one display

For people with two or more displays. The unit tests cover the rules and the numbers; only a real set of displays shows
whether the dock behaves. Takes about 10 minutes.

**Before you start**

1. Install Dockhaven 1.2.1 or newer and let it start.
2. In Settings set Auto-hide to **When a window overlaps**.
3. Note your displays for the report: how many, which one has the dock, where the others stand (left, right, above, below),
   any portrait display, and the scaling of each (Windows Settings, System, Display, Scale).

**Steps** ("dock display" is the display with the main dock, "other display" any other one)

| # | Do this | Expected |
|---|---|---|
| 1 | Maximize a window on the dock display. | The dock hides. |
| 2 | Click a window on the other display. Wait three seconds. | The dock stays hidden. |
| 3 | Minimize the maximized window with its minimize button. | The dock comes back, if nothing else reaches it. |
| 4 | Restore it, then click the other display again. | The dock hides again and stays hidden. |
| 5 | Close the maximized window. | The dock comes back. |
| 6 | Open a small window on the dock display, away from the dock. | The dock stays. |
| 7 | With the pointer on the other display, drag a window over the dock's place and back. | The dock hides while the window reaches it, then comes back. |
| 8 | Put a maximized window behind a small one on the dock display, the small one clicked last. | The dock stays (only the window on top is tested). |
| 9 | Full screen (F11 in a browser) on the dock display, click the other display, leave full screen with its own button. | No dock over the full-screen page; afterwards the dock matches what is on the display. |
| 10 | If you have an always-on-top tool (a picture-in-picture video, a sticky note), put it away from the dock, over a maximized window. | The dock stays hidden. |
| 11 | With Glass look on: repeat steps 2 and 3 with Auto-hide **Off**. | The dock's glass is plain grey while the window is behind it, also after the click on the other display, and takes the wallpaper's colours again after step 3. |

Repeat steps 1 to 3 once with the dock on another screen edge (top, left or right), and once with the dock on a second
display if it can stand there.

**Report** the step number, what you saw, your display setup, the app on each display and the Windows version. A dock that
stays hidden with an empty display is worth a report too: name every program running, also overlays and screen tools.

The docks on the other displays only hide when the pointer leaves them; they never test for windows.

## Windows back after a display change

In Settings, Windows, switch on **Put windows back when the displays change** (off at first). Takes about 10 minutes.
Open three programs: a small window, a maximized one and a minimized one, spread over your displays. Leave them for five
seconds before a step that changes the displays; after it, wait up to ten seconds.

| # | Do this | Expected |
|---|---|---|
| W1 | Unplug the other display (or undock), wait, plug it in again. | All three are where they were: the small one in the same spot and size, the maximized one maximized on the same display, the minimized one still minimized and back in its spot when you open it. Each moves once, without jumping to and fro. |
| W2 | While unplugged, move the small window somewhere else. Plug in, then unplug again. | Each time the window returns to where it was on that set of displays. |
| W3 | Put the PC to sleep for a minute and wake it. | Everything as before. |
| W4 | Press Win+P and choose **PC screen only**, wait, then **Extend**. With a projector, do the same with it. | Everything as before. |
| W5 | Switch the other monitor off with its button for a minute, then on. | Everything as before. Some monitors do not tell Windows that they are off: then nothing moves at all. |
| W6 | Pull the cable and put it back within a second or two. | Everything as before. |
| W7 | Plug in, and at once drag one window yourself. Repeat with a window command of Dockhaven or a saved workspace. | It stays where you put it; the others return. Win+arrow and a window's maximize button are not noticed in those first seconds: such a window may still be put back. |
| W8 | Change the scaling or the resolution of a display (Windows Settings, System, Display), then change it back. | Everything as before. |
| W9 | Turn a monitor to portrait (Display orientation), then back. | Everything as before. |
| W10 | Repeat W1 with a window on a second virtual desktop, then switch to that desktop. | The window returns when you switch to its desktop. |
| W11 | Open a saved workspace, wait, then repeat W1. | The workspace's windows return to their places. |
| W12 | Repeat W1, then close Dockhaven from its menu. | The windows stay where they are. |
| W14 | Close a program to the tray while the other display is unplugged, plug it in, then open the program from the tray. | Its window returns to where it was with both displays. |
| W13 | Switch the setting off and repeat W1. | As before this feature: windows are not arranged per set of displays. |

Also report: two monitors of the same model, any window that moved twice or ended on the wrong display, programs that
run as administrator (they are not moved), and snapped windows (they return to their spot, not to the snapped state).
