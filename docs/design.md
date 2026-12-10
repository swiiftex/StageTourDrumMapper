# Stage Tour Drum Mapper — Design

## Intent

A standalone Windows app that sits between a MIDI e-drum kit and the game **Stage Tour**.
The game reads MIDI devices on PC, but the notes a kit sends don't necessarily match what the
game expects, and kits send extra zones (rims, bells, edges, double pedals) that need to fold into
the game's pads. The app reads the real kit, remaps each hit, and plays it out of a **virtual MIDI
drum kit** ("Stage Tour Drums") that the game selects as its input.

## Audience and distribution

- For the user's own desktop PC and laptop. Source goes in a public GitHub repo.
- No code signing or auto-updater. Windows SmartScreen may warn on first run; the README says how
  to get past it.
- The repo includes an MIT license, a README (what it does, requirements, how to pick the port in
  Stage Tour, how to build), and a build script that produces the release zip. The Microsoft SDK
  package is MIT-licensed; its DLL ships in the release zip with Microsoft's license notice. The
  ~100 MB `.nupkg` is not committed: the build script downloads the pinned version from Microsoft's
  GitHub release.
- The laptop may run a different Windows build. On start the app checks for the MIDI service and the
  loopback transport and says plainly what's missing, rather than failing silently.

## Goals

- **Virtual kit, no installs.** The app creates the "Stage Tour Drums" MIDI port itself while it
  runs. Nothing else needs installing: no loopMIDI, no Microsoft MIDI runtime.
- **Visual editor.** A drawn drum kit showing the game's pads. Click a pad to see and edit
  everything mapped to it. Pads light up when they fire.
- **Quick setup.** Click a pad on screen, hit a drum on the real kit, and it's mapped.
- **Multi-mapping.** Any number of kit notes can feed one game pad (e.g. snare head + snare rim →
  Snare; both kick pedals → Kick).
- **Per-mapping threshold.** Each kit-note → pad mapping has its own minimum velocity (1–127).
  Hits below it are ignored, which removes ghost triggers and crosstalk.

## Non-goals

- Virtual gamepad output (the game reads MIDI, confirmed by the user).
- Audio / drum sounds. The app only routes MIDI.
- Support for Windows without the new Windows MIDI Service (see Constraints).

## Anti-goals (a failure even if it "works")

- Noticeable added latency. Target: the app's own processing adds well under 1 ms per hit; the
  whole path through the virtual port stays around 1–2 ms (spike measured 0.93 ms for
  app → virtual port → listener), far below the ~10 ms a player can feel. *(My call.)*
- Requiring the user to install anything or set up ports by hand.
- Stuck notes or lost hits during fast playing.

## Constraints and findings

- **Virtual port mechanism (proven by spike, 2026-12-10).** Windows 11's in-box MIDI service
  (midisrv) is running on the target PC. Microsoft's MIT-licensed Windows MIDI Services SDK
  (`Windows.Devices.Midi2` 0.99.107-preview.15, from github.com/microsoft/MIDI releases) can be
  **carried app-locally**: its `Windows.Devices.Midi2.dll` sits next to the exe and is activated
  through C#/WinRT with no runtime installer. The SDK's *basic* (MIDI 1.0) loopback transport is
  not present on this Windows build, but the **MIDI 2.0 loopback pair** transport is. A transient
  pair shows up to classic WinMM apps as two MIDI 1.0 ports; data sent into one comes out of the
  other. Spike round trip: 0.93 ms.
- **Consequence:** the game's MIDI list will show two new ports, **"Stage Tour Drums"** (pick this
  one in the game) and the app's internal feed port. The feed port is named so it's obviously not
  the one to pick: **"Stage Tour Drums (mapper feed)"**.
- Transient ports disappear when the app removes them on exit. If the app is killed, the ports
  linger until the MIDI service restarts. *(My call:)* the app uses a **fixed** unique id, so there
  is never more than one "Stage Tour Drums" port. If creation fails because a leftover pair already
  exists, the app simply reuses it (the leftover feed port still works as a WinMM output), so the
  game never ends up on a dead duplicate. The builder verifies this reuse path on the real service.
- Requires Windows 11 with the new Windows MIDI Services. On older Windows the app shows a clear
  message instead of failing silently.
- Stage Tour's expected note numbers are not published. Every game pad's output note is editable;
  defaults are General MIDI drum notes.
- The SDK is a preview package; pin the exact version and ship its DLL with the app.

## Approaches considered

1. **App-created port via loopMIDI's driver** — most proven, but needs loopMIDI installed.
   Rejected: user wants standalone.
2. **Require Microsoft's MIDI runtime installer** — supported path, but an install step.
   Rejected once the spike showed the SDK runs app-locally.
3. **Bundle Microsoft's MIDI SDK in the app and create a loopback pair in Windows' own MIDI
   service** — standalone, proven on the target PC. **Chosen.**
   (A single-port "virtual device" from the same SDK might avoid the second visible port; it is
   more complex (MIDI 2.0 function blocks, group-suffixed port names) and was not tested. Left as a
   possible later improvement.)
4. Own kernel driver, or hooking the game's MIDI calls — ruled out (driver signing; fragility and
   anti-cheat risk).

## The design

### Platform
- C# / .NET 10, WPF, unpackaged, x64. Published self-contained so the user needs no .NET install.
- Ship as a single exe if the WinRT DLL still activates from a single-file bundle; otherwise as a
  small folder (exe + `Windows.Devices.Midi2.dll`) in a zip. *(Builder verifies and picks.)*

### MIDI path
- **Input:** read the chosen kit input device through WinMM (`midiInOpen`). A device dropdown
  lists all MIDI inputs except the app's own ports; the choice is remembered and re-opened
  automatically when the kit is reconnected.
- **Output:** at startup the app creates the loopback pair and opens the feed port for output.
  Remapped hits go into the feed port and come out of "Stage Tour Drums" for the game.
- **Processing per incoming message:**
  - Note-on with velocity > 0: look up every mapping whose input note (and channel, if the mapping
    pins one) matches. For each match whose threshold ≤ velocity, send a note-on for that mapping's
    game pad: the pad's output note, the pad's output channel, **velocity passed through**.
  - **Merge window** *(my call)*: when several mapped kit notes hit the same pad within a short
    window (rimshot = head + rim, or double-triggering), the game gets one hit, not two. The first
    hit is sent immediately; further hits on that pad inside the window are dropped. Default
    20 ms per pad (faster than any human repeat), editable per pad, 0 turns it off.
  - The app sends its own note-off for each output note it played, about 20 ms later, and ignores
    input note-offs. Kits are inconsistent about note-offs; this prevents stuck notes.
  - Everything else (note-offs, CC such as hi-hat pedal position, aftertouch, clock) is dropped by
    default. A setting "Pass unmapped messages through" forwards unmapped messages unchanged.
  - Processing runs on the MIDI callback thread; UI updates are posted asynchronously so the UI
    never delays a hit.

### Game pads
Eight output pads, matching Stage Tour's four pads + kick, with Pro Drums cymbals:

| Pad | Default output note |
|---|---|
| Kick | 36 |
| Snare | 38 |
| Hi-Hat (yellow cymbal) | 42 |
| Tom 1 (yellow tom) | 48 |
| Tom 2 (blue tom) | 45 |
| Floor Tom (green tom) | 41 |
| Ride (blue cymbal) | 51 |
| Crash (green cymbal) | 49 |

All on channel 10 by default. Each pad's output note and channel are editable.

### Mappings
- A mapping = input note (0–127), input channel (Any, or 1–16), threshold (1–127, default 1),
  target pad.
- Multi-mapping: a pad holds any number of mappings. The same input note can also feed more than
  one pad (allowed, shown with a small warning badge since it's usually a mistake).

### Visual editor (main window)
```
┌──────────────────────────────────────────────────────────────────────┐
│ Kit: [Roland TD-17      ▼]   ● Stage Tour Drums: ready   [Setup all] │
├───────────────────────────────────────────┬──────────────────────────┤
│        (Hi-Hat)   (Crash)        (Ride)   │ SNARE  → out note [38]   │
│                                           │          channel  [10]   │
│     (Tom 1)   (Tom 2)                     │ ─ Mapped kit notes ───── │
│  (Snare)                (Floor Tom)       │ 38 Any  ▮▮▮▮▯▯ thr [ 12] ✕│
│              [ KICK ]                     │ 40 Any  ▮▮▯▯▯▯ thr [ 30] ✕│
│                                           │ [+ Learn]  [+ Add manually]│
├───────────────────────────────────────────┴──────────────────────────┤
│ Last hit: note 40 vel 87 → Snare      (live monitor of recent hits)  │
└──────────────────────────────────────────────────────────────────────┘
```
- Top-down drawn kit; each pad shows its name and the count of mapped notes. Pads flash when they
  fire to the game, brightness by velocity.
- Selecting a pad opens its panel on the right: output note/channel, and the list of mappings.
  Each mapping row has a live velocity meter showing the last hit on that note against its
  threshold line, so thresholds can be tuned by playing.
- A monitor strip shows recent incoming hits: note, velocity, and which pad (or "unmapped" /
  "below threshold") they went to.

### Quick setup
- **Learn:** click a pad (or its "+ Learn" button), the pad pulses "Hit a drum…", the next incoming
  note-on adds a mapping for that note to the pad. Esc or clicking elsewhere cancels. Learning
  again adds more notes (multi-mapping); hitting a note already on that pad does nothing.
- **Setup all:** walks through the eight pads in order ("Hit your Snare", "Hit your Kick", …) with
  Skip/Back buttons, so a whole kit can be mapped in under a minute.
- While learning, hits are not sent to the game.

### Profiles
- Settings and mappings autosave to `%APPDATA%\StageTourDrumMapper\profiles\<name>.json`.
- Multiple named profiles (for different kits); switch, rename, duplicate, delete; import/export a
  profile file.
- The last-used profile and input device load on start.

### Errors and status
- Status light: ready / no kit connected / MIDI service unavailable / port creation failed, with a
  one-line explanation and a Retry button.
- Kit unplugged mid-session: status changes, the app keeps the virtual port and re-opens the kit
  when it reappears.
- On exit (including window close and Windows shutdown) the app removes its ports.

## Left to the builder
- Single exe vs zipped folder (whichever works with the WinRT DLL).
- Exact visuals: colours, pad shapes, layout proportions (follow the sketch above).
- Device hot-plug detection mechanism (polling WinMM vs SDK watcher).
- Test approach: unit tests for the mapping engine; manual check with a real kit + a MIDI monitor.
