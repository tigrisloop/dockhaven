# ADR 0003: Phone bridge (notifications and calls, clipboard, Edge Beam)

Status: decided for 1.1.9: **not built**. Features 3, 4 and 18 are left out of this release.

**The three options.**

| | What it is | For | Against |
|---|---|---|---|
| (a) Open protocol (KDE Connect compatible) | Write our own Windows side of the documented KDE Connect protocol and use the ready Android app | No phone app to write or publish; covers notifications, clipboard, file send, calls | The Android app is GPL, so no code can be copied from it or from the desktop clients; the protocol (UDP discovery, TLS with certificate pairing, JSON packets) must be written from its public description and tested against the real app; needs a Windows Firewall rule |
| (b) Our own phone app | Android app plus the PC side | Full control of pairing, wording and permissions | A second product to build, sign, publish and keep safe; the notification-access permission needs a store review; cannot be tested without a real phone |
| (c) Only Phone Link | Show what Windows Phone Link already exposes | No listener, no pairing | No public API for its notifications or calls, so nothing reliable to show |

**Decision.** Build none of them in 1.1.9. Reasons: every option needs a real Android phone to test pairing, encryption, replay and flooding, and no phone was available in this job; a network listener that is not tested against real traffic breaks the rule "paired, encrypted, local only, visible in the tray"; features 4 and 18 share the same bridge, so they wait for it.

**When it is built (1.2).** Option (a), written from the protocol description, never from GPL source: a listener that is off by default, bound to the local network only, pairing with a code shown on both screens, TLS with pinned certificates, unpair in Settings, a tray indicator while it listens, size caps on every packet, notification text never written to disk or logged, a firewall explanation before the first prompt, the receiver always asking before a file is accepted, names sanitised and saved to Downloads only.

**What stays in 1.1.9.** The battery hub shows this PC's batteries and Bluetooth devices only; the phone entry waits for the bridge. The threat model (`docs/THREAT_MODEL_1.1.9.md`) lists the bridge as not built.
