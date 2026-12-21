# Stage Tour Drum Mapper

Play **Stage Tour** with any MIDI e-drum kit, mapped exactly the way you want.

The app reads your kit, remaps every hit, and plays it out of a **virtual MIDI drum kit** called
**“Stage Tour Drums”**. You select that as the drum input in the game. Nothing else needs installing:
no loopMIDI, no drivers.

> Unofficial fan-made tool. Not affiliated with or endorsed by the makers of Stage Tour.

## Features

- **Visual editor.** A drawn kit with the game's 8 pads: Kick, Snare, Hi-Hat, Tom 1, Tom 2,
  Floor Tom, Ride and Crash. Pads light up as hits go to the game.
- **Quick setup.** Click a pad, hit a drum, done. Or use **Setup all pads** to be walked through the
  whole kit in under a minute.
- **Multi-mapping.** Feed any number of kit notes into one pad: snare head + rim → Snare,
  both kick pedals → Kick, hi-hat open + closed + edge → Hi-Hat.
- **Per-mapping threshold.** Every kit note gets its own minimum velocity, so ghost triggers and
  crosstalk never reach the game. A live meter shows each hit against its threshold while you tune.
- **Rimshot merge.** Hits on the same pad within 20 ms count once (adjustable per pad, 0 = off).
- **Profiles.** Several named setups (one per kit), saved automatically, with import and export.
- **Fast.** The app adds about 0.1 ms per hit. The whole trip from kit to game is well under 1 ms.
- **Xbox controller for other games.** Optionally play the same mapped kit as a virtual Xbox 360
  Rock Band drum kit (for Rock Band, Guitar Hero and the like), with keyboard keys for Start, Select,
  the D-pad and the coloured buttons so you can get around the menus.

## Requirements

- Windows 11 with **Windows MIDI Services** (the new MIDI system built into Windows 11). If it's
  missing, the app says so when it starts.
- A MIDI e-drum kit connected over USB (or any MIDI interface).

## Using it

1. Download `StageTourDrumMapper-<version>-win-x64.zip` from Releases, unzip, and run
   `StageTourDrumMapper.exe`. If Windows SmartScreen warns about an unknown app, choose
   **More info → Run anyway**. The app isn't code-signed.
2. Pick your kit in **Drum kit** at the top. The light at the top right should say
   *Virtual kit “Stage Tour Drums” is ready*.
3. Map your pads: click **Setup all pads** and hit each drum when asked, or click any pad and hit a drum.
   To add more zones to a pad (rim, bell, edge), click the pad again and hit the zone.
4. Play a little and watch the meters. If a pad picks up ghost hits, raise that mapping's threshold
   until those hits show grey.
5. In **Stage Tour**, select **Stage Tour Drums** as the MIDI drum input.
   Ignore *Stage Tour Drums (mapper feed)*: that's the app's internal side.

Keep the app running while you play. Closing it removes the virtual kit.

### What each pad sends

Each pad sends one note on channel 10. Defaults are standard General MIDI drum notes:

| Pad | Stage Tour lane | Note |
|---|---|---|
| Kick | kick | 36 |
| Snare | red pad | 38 |
| Hi-Hat | yellow cymbal | 42 |
| Tom 1 | yellow pad | 48 |
| Tom 2 | blue pad | 45 |
| Floor Tom | green pad | 41 |
| Ride | blue cymbal | 51 |
| Crash | green cymbal | 49 |

If Stage Tour expects different notes, or you bind drums inside the game, change a pad's note under
**Sends to the game**.

### Xbox controller (Rock Band, Guitar Hero and other games)

Tick **Xbox controller** (bottom right) and the app also plays your kit on a virtual Xbox 360
controller, laid out like an Xbox 360 Rock Band drum kit. This needs the free
[ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases), installed once. The MIDI kit
doesn't need it. The setting is saved per profile, so you can keep one profile for Stage Tour and one
for other games.

| Pad | Button |
|---|---|
| Kick | LB |
| Snare | B (red) |
| Hi-Hat, Tom 1 | Y (yellow) |
| Tom 2, Ride | X (blue) |
| Floor Tom, Crash | A (green) |

Each hit presses its button for 30 ms, long enough for a game that checks once a frame. Fast hits on
one pad come out as separate presses.

Tick **Keyboard buttons** as well to use the keyboard for the buttons a kit doesn't have:

| Key | Button |
|---|---|
| Enter | Start |
| A S D F G | green, red, yellow, blue, orange (A, B, Y, X, LB) |
| Backspace or Esc | Select (Back) |
| Arrow keys | D-pad |

The keys work while the game is in front, and they still reach the game too. They do nothing while
the mapper's own window is in front. In the game, set this controller to play the drums. For example,
in a game that asks which instrument a controller plays, choose Drums.

### Tips

- **Pass unmapped messages through** (bottom right) forwards everything you haven't mapped unchanged.
  It's off by default so only clean, mapped hits reach the game.
- Profiles live in `%APPDATA%\StageTourDrumMapper\profiles` (**•••** → *Open profiles folder*).
- Only one copy of the app runs at a time.

## Troubleshooting

| Problem | Fix |
|---|---|
| Red light: “Windows MIDI Service could not be started” | This PC doesn't have Windows MIDI Services yet. Update Windows 11. |
| Kit shows “couldn't open (in use by another app?)” | Close other apps using the kit (DAWs, drum software), then pick it again. |
| Kit shows “not connected” | Plug it in. The app finds it again automatically within a couple of seconds. |
| Game doesn't react | Check Stage Tour's input is **Stage Tour Drums**, and that the pads' notes match what the game expects. |
| “The ViGEmBus driver isn't installed” | Click **Get ViGEmBus**, install it, then untick and tick **Xbox controller**. |
| Menu keys act twice in a game | The game also reads the keyboard itself. Turn off its own keyboard controls, or untick **Keyboard buttons**. |

## Building from source

Needs the .NET 10 SDK.

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

The script downloads Microsoft's Windows MIDI Services SDK package (pinned version, from
[microsoft/MIDI releases](https://github.com/microsoft/MIDI/releases)) into `packages-local\`, runs the
tests and produces `artifacts\StageTourDrumMapper-<version>-win-x64.zip`. That zip holds a single
self-contained exe.

For day-to-day work, `dotnet build` and `dotnet test` work once the package has been downloaded
(run the script once first).

Clone into a short path, such as `C:\src\stage-tour-drum-mapper`. The C#/WinRT code generator fails
on paths longer than Windows' 260-character limit.

### How it works

- **Kit input:** classic Windows MIDI (WinMM), from the device you pick.
- **Mapping engine** (`src/StageTourDrumMapper.Core`): pure C#, unit tested. It matches each note-on
  against the pad mappings, applies thresholds and the merge window, and sends velocity through
  unchanged. The app sends its own note-off 20 ms after each hit; the kit's note-offs are ignored.
- **Virtual kit:** the app uses Microsoft's open-source Windows MIDI Services SDK, carried inside the
  exe, to create a temporary loopback pair in Windows' own MIDI service. The app writes into
  *Stage Tour Drums (mapper feed)*, and games read *Stage Tour Drums*. The pair is removed on exit;
  if the app crashes, it's cleaned up the next time the app starts.

## License

MIT, see [LICENSE](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
