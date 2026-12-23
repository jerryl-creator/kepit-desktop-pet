# Kepit, the desktop crab

![How Kepit came to be: from a rejected first crab to a mango mochi](promo/kepit-promo.gif)

A small, squishy mochi crab that lives on your Windows desktop and reacts to Claude Code and Claude chat.
![Every Kepit pose and outfit](preview.png)

## Get it

Unzip `Kepit-windows.zip` from the Releases page and double-click `Kepit.exe`. Nothing to install.
The app is unsigned, so Windows SmartScreen may warn you the first time.

Or build it yourself on 64-bit Windows 10 or 11: download the source and run `build.cmd`,
which uses the C# compiler that comes with Windows.

Kepit is an unofficial fan project, not made or endorsed by Anthropic.

## What it does

| What Claude Code is doing | What Kepit does |
|---|---|
| Thinking or writing a reply | Thought bubble |
| Editing files | Types on a laptop |
| Running commands or other tools | Hammers |
| Reading or searching | Magnifying glass |
| Asking you something | Waves with a "!" |
| Finished | Jumps with confetti (10 seconds) |
| Quiet for 5 minutes | Sleeps |

- Drag to move, click to poke, double-click to open Claude, right-click for the menu.
- Lost it off-screen? Tray icon > Bring Kepit back.
- With several sessions open, "needs you" wins, then whichever is working.

## How it knows

It reads the end of the session logs in `%USERPROFILE%\.claude\projects` once a second.
It uses only the event type, tool name and time, never sends anything, and never writes there.
That log format is internal to Claude Code, so an update could change it; the place to fix is `Monitor.cs`.

Claude chat leaves no log, so for that Kepit looks for the Stop button that shows while Claude replies,
using Windows accessibility. It checks the Claude app, and Chrome, Edge or Brave windows titled "Claude".
It looks at button names and the page address, never your messages. Turn it off with right-click > React to Claude chat.

Limits: for chat, Kepit only knows "replying" and "finished", the chat has to be the one showing,
and it expects the English interface.
Approval prompts are not logged either: a file edit pending over 25 seconds is guessed to be one,
but a command waiting for approval looks the same as a command running.

## Changing it

Art and festival dates are in `Crab.cs` (lunar dates listed through 2028; Raya can shift by a day).
Quit Kepit, run `build.cmd`, start it again. `Kepit.exe --sheet out.png` draws every pose.

## Licence

[MIT](LICENSE)
