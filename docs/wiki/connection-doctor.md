# Connection doctor

Step-by-step connection check (adapter, router, DNS, internet, sign-in page), opened from the Internet widget's popup.

## Files
- `Services/ConnectionDoctor.cs`: the steps, pure over `IConnectionProbe`, and `SystemConnectionProbe` (the real answers, reads only).
- `ConnectionDoctorWindow.cs`: the window and the two fixes.
- `Tests/ConnectionDoctorTests.cs`, `Tests/ConnectionDoctorWindowTests.cs`: made-up answers only.

## Invariants
- Nothing is asked before Start, and closing the window ends the check. No timer, hook or listener of its own.
- The only outside address is `http://www.msftconnecttest.com/connecttest.txt` (no redirects, no cookies, 8 s, first 64 bytes). The router is pinged; a routing table lookup picks the adapter and sends nothing.
- Each fix asks first. Flush DNS is `ipconfig /flushdns` without elevation. The restart is one command, `pnputil /restart-device <id>` through `ElevatedTool` ([elevated-tool.md](elevated-tool.md)): never disable and enable in two steps.
- No restart is offered for a sign-in page, a proxy that wants a password, a VPN adapter, a silent test address on a connection without IPv4, or a device id the elevated tool would refuse.
- Stop and closing the window end the check or the waiting; a restart already started finishes by itself.

## Traps
- Windows lists filter drivers as interfaces that are up with no address at all: `Pick` skips them, and virtual or VPN adapters with neither route nor router.
- With DNS down and no proxy the test address is not asked, so the internet line says "not tested".
- A ping the router ignores is a note when anything answered through it.
- `pnputil` needs Windows 10 2004 or later.

## Open (by hand)
A real Wi-Fi and cable adapter restart, a hotel or café portal, a VPN, a proxy, an IPv6-only network.
