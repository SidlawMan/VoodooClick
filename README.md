# VoodooClick v1.0.1

A lightweight Windows 10/11 mouse auto-clicker. No installer or administrator access is needed for normal desktop applications. Requires Windows .NET Framework 4.x (normally already part of Windows). Source included.

## Why "Voodoo" Click? as a name? 

I used to work for Voodoo PC (Bought out by HP in 2006) and I couldn't think of a name for this.

## Why make this when so many are available?

I wanted it just for personal use and wasn't that trustful other autoclickers and what may be hidden in them.
I was never planning on making it public, but figured that maybe others would want one they could be confident is safe.

## Getting started

1. Extract the ZIP and run VoodooClick.exe. It is an unsigned local build; Windows may display a download warning.
2. Choose the rate (1–100 actions per second), button and single/double mode.
3. Choose **Unlimited**, **Time limit** (minutes and seconds), or **Click limit** (actions).
4. Select follow-cursor mode or fixed position. To set a fixed screen point, move the mouse to the desired point and press F7. Alternatively select fixed position, click Capture in 3s and move the mouse to the target.
5. Set the start delay (0–10 seconds; default 3). Press F6 or Start and move the mouse to the desired location.
6. Press F6 again or F8 to stop. The app also stops when closed or when notified of a session lock/disconnect.

F6 = Start/stop. F7 = Capture position. F8 = Emergency stop.
If either F6 or F8 is already registered by another app, clicking is disabled until the conflict is resolved and VoodooClick restarted.

## Notes

- One action is one click in Single mode, or one double-click (two clicks) in Double mode. Rate and count refer to actions, not individual mouse-down events.
- The rate is a target, not a hard real-time guarantee. Busy machines and Windows input/scheduling can affect delivery. Missed intervals are not replayed in bursts.
- Fixed position moves the pointer before each action; recapture after moving windows or changing display resolution. Fixed coordinates are intentionally not restored after restart.
- Preferences are stored in %LOCALAPPDATA%\VoodooClick\settings.txt.
- Windows may prevent injection into elevated or protected apps. The app stops on a reported SendInput failure; it does not bypass Windows security.
- Test with an ordinary desktop app and a low finite click count before enabling Unlimited. Avoid targeting controls that could make irreversible changes.

## Version 1.0.1

The statistics and footer panels now paint their own backgrounds. The buttons also clear their corners on every redraw. Run --ui-test for simulated redraw and restore checks.

## Version 1.0

The VoodooPC-inspired design uses the original wordmark and custom mask, with Click rendered in Voodoo Doll. The banner and icon are embedded. Only VoodooClick.exe is needed to run the utility.

For a ten-minute run, select Time limit and enter 10 min and 00 sec. Timed runs accept 1 second through 1,440 minutes (24 hours). The initial delay is separate. Existing saved durations load automatically.

## Rebuild and test

Run Build.cmd from a regular Windows command prompt.
For headless tests: start /wait VoodooClick.exe --self-test
See self-test.txt beside the executable. Tests inject no real mouse input.

C# / WinForms / Windows SendInput. No external packages or network access.


Run start /wait VoodooClick.exe --ui-test from Command Prompt for a simulated run through the window controls. This creates ui-preview.png and ui-test.txt in the executable directory. Both test modes require a writable folder. They do not send real clicks. Check F6, F7 and F8 in your own Windows session before using Unlimited.

