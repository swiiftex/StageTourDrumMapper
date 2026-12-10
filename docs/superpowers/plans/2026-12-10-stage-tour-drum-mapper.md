# Stage Tour Drum Mapper Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A standalone WPF app that reads a MIDI e-kit, remaps hits to Stage Tour's 8 pads with multi-mapping, per-mapping thresholds and a per-pad merge window, and plays them out of an app-created "Stage Tour Drums" virtual MIDI port.

**Architecture:** A pure `Core` library (profile model, mapping engine, JSON profile store) with unit tests. The WPF app holds the MIDI layer: WinMM input from the kit, a virtual port made as a Windows MIDI Services 2.0 loopback pair through the app-local `Windows.Devices.Midi2` SDK, and WinMM output into the pair's feed side. A router glues input → engine → output, schedules note-offs and handles learn mode.

**Tech Stack:** .NET 10, WPF, C#/WinRT 2.2.0, Windows.Devices.Midi2 0.99.107-preview.15 (local feed), xUnit.

**Spec:** `docs/design.md`

## Global Constraints

- Target `net10.0-windows10.0.26100.0`, x64, self-contained publish; no installs on the user's PC.
- Game-facing port name `Stage Tour Drums`; feed port name `Stage Tour Drums (mapper feed)` (≤ 31 chars). Fixed loopback unique ids `stdrums-feed` / `stdrums-game`.
- Default pads (channel 10): Kick 36, Snare 38, Hi-Hat 42, Tom 1 48, Tom 2 45, Floor Tom 41, Ride 51, Crash 49.
- Threshold range 1–127, default 1; hit passes when velocity ≥ threshold. Input channel 0 = Any.
- Merge window default 20 ms per pad, 0 = off. Auto note-off ≈ 20 ms after each note-on; input note-offs ignored.
- Unmapped / non-note messages dropped unless `PassThroughUnmapped`.
- Profiles in `%APPDATA%\StageTourDrumMapper\profiles\<name>.json`; `settings.json` holds the last profile.
- Learn mode: the hit is captured and not sent to the game.

## Review Focus

- Kit sends note-on velocity 0 as note-off → must not be treated as a hit (engine test `NoteOnVelocityZero_IsIgnored`).
- Same kit note mapped to two pads → both pads fire (`SameNoteOnTwoPads_FiresBoth`).
- Corrupt or hand-edited profile JSON → app loads defaults and keeps the bad file aside, never crashes (`Load_CorruptFile_ReturnsNull`).
- Profile names with characters invalid in file names → sanitized (`Save_SanitizesFileName`).
- Leftover port pair from a killed run → reused, not duplicated (manual check in Task 6).

---

### Task 1: Core model and mapping engine

**Files:** Create `src/StageTourDrumMapper.Core/{Profile.cs,MappingEngine.cs}`, `tests/StageTourDrumMapper.Tests/MappingEngineTests.cs`

**Interfaces — Produces:**
- `enum PadId { Kick, Snare, HiHat, Tom1, Tom2, FloorTom, Ride, Crash }`
- `class Mapping { int InputNote; int InputChannel /*0=any*/; int Threshold; }`
- `class PadConfig { PadId Id; int OutputNote; int OutputChannel /*1-16*/; int MergeWindowMs; List<Mapping> Mappings; }`
- `class Profile { string Name; string? InputDeviceName; bool PassThroughUnmapped; List<PadConfig> Pads; static Profile CreateDefault(string name); PadConfig Pad(PadId); Profile Clone(); }`
- `readonly record struct OutputHit(PadId Pad, byte Note, byte Channel /*0-15*/, byte Velocity)`
- `enum MappingOutcome { Sent, BelowThreshold, Merged }`
- `readonly record struct MappingResult(PadId Pad, Mapping Mapping, MappingOutcome Outcome)`
- `sealed class ProcessResult { bool IsHit; int Note; int Channel /*1-16*/; int Velocity; List<MappingResult> Results; List<OutputHit> Outputs; bool PassThrough; }`
- `sealed class MappingEngine { MappingEngine(Profile); void Update(Profile); ProcessResult Process(uint shortMsg, long timestampMs); }` — `Update` swaps an immutable compiled lookup (note → (pad, mapping) list) atomically; `Process` is called from the MIDI thread.

- [ ] Tests: `DefaultProfile_HasEightPadsWithGmNotes`, `MappedNote_AboveThreshold_SendsPadNoteWithInputVelocity`, `BelowThreshold_NotSent`, `VelocityEqualToThreshold_Sent`, `TwoNotesOnePad_WithinMergeWindow_SendsOnce`, `MergeWindowZero_SendsBoth`, `AfterMergeWindow_SendsAgain`, `SameNoteOnTwoPads_FiresBoth`, `ChannelPinnedMapping_IgnoresOtherChannels`, `NoteOnVelocityZero_IsIgnored`, `NoteOff_IsIgnored`, `Unmapped_PassThroughOff_Dropped`, `Unmapped_PassThroughOn_PassesThrough`, `ControlChange_PassThroughOn_PassesThrough`, `Update_TakesEffect`.
- [ ] Run `dotnet test` → fail; implement; run → pass.

### Task 2: Profile store

**Files:** Create `src/StageTourDrumMapper.Core/ProfileStore.cs`, `tests/StageTourDrumMapper.Tests/ProfileStoreTests.cs`

**Interfaces — Produces:** `sealed class ProfileStore { ProfileStore(string rootDir); IReadOnlyList<string> ListNames(); Profile? Load(string name); void Save(Profile); void Delete(string name); void Rename(string oldName, string newName); Profile Import(string path); void Export(Profile, string path); string? LastProfile {get;set;} static string DefaultRoot; }` — System.Text.Json, enums as strings, indented. Corrupt file → `Load` returns null and renames file to `*.bad`.

- [ ] Tests: `SaveThenLoad_RoundTrips`, `ListNames_ReturnsSaved`, `Load_CorruptFile_ReturnsNull`, `Save_SanitizesFileName`, `Rename_MovesFile`, `LastProfile_Persists`, `Import_AssignsUniqueName`.
- [ ] Run → fail; implement; run → pass.

### Task 3: MIDI layer (app project)

**Files:** Create `src/StageTourDrumMapper/Midi/{WinMm.cs,KitInput.cs,FeedOutput.cs,VirtualPort.cs,MidiRouter.cs}`, project file with CsWinRT + SDK package and `nuget.config` pointing at `packages-local/`.

**Interfaces — Produces:**
- `static class WinMm` — P/Invoke + `List<string> InputNames()`, `List<string> OutputNames()`.
- `sealed class KitInput : IDisposable { bool Open(string deviceName); void Close(); string? OpenDevice; event Action<uint,long>? ShortMessage; }` (timestamp = `Environment.TickCount64`)
- `sealed class FeedOutput : IDisposable { bool Open(string name); void Send(uint msg); }`
- `sealed class VirtualPort : IDisposable { const string GameName, FeedName; PortStatus Start(); /* creates pair or reuses leftover */ string? Error; }` with `enum PortStatus { Ready, ServiceUnavailable, TransportUnavailable, Failed }`
- `sealed class MidiRouter : IDisposable { MidiRouter(MappingEngine, FeedOutput); void OnMessage(uint, long); Action<int,int,int>? LearnHandler /*note,channel,velocity*/; event Action<ProcessResult>? Processed; }` — sends outputs, schedules note-off 20 ms later on a dedicated timer thread; if a note-on arrives for an output note with a pending note-off, sends that note-off first.

- [ ] Manual check: app starts, `Stage Tour Drums` appears in WinMM inputs; leftover reuse after kill.

### Task 4: UI

**Files:** `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `Ui/{KitView.cs,PadPanel.xaml(.cs),SetupWizard.xaml(.cs),TextPrompt.xaml(.cs),Theme.xaml}`

- Kit canvas (fixed 900×520 space in a Viewbox) with 8 pads; pad shows name + mapped count; flashes on `Outputs` by velocity; learning pad pulses.
- Pad panel: output note/channel/merge window; mapping rows (note, channel, threshold slider + number, live velocity meter with threshold line, delete); `+ Learn`, `+ Add manually`.
- Top bar: profile combo + New/Duplicate/Rename/Delete/Import/Export, kit device combo (excludes own ports, polled every 2 s, auto-reopen), port status light + Retry, `Setup all`, pass-through checkbox.
- Monitor strip: last ~8 hits with outcome text.
- Autosave on change (debounced 500 ms); engine `Update` on change.

### Task 5: Packaging & docs

**Files:** `build/publish.ps1` (downloads pinned nupkg to `packages-local/` if missing, `dotnet publish -c Release -r win-x64 --self-contained`, zips to `artifacts/`), `README.md`, `LICENSE` (MIT), `THIRD-PARTY-NOTICES.md`, `.gitignore`.

- [ ] Verify single-file vs folder: publish single-file, launch, confirm the port appears; fall back to folder if activation fails.

### Task 6: End-to-end verification

- [ ] Run unit tests; launch published app; confirm port visible to WinMM, simulate kit by sending to a test loopback, check a listener on `Stage Tour Drums` receives remapped notes; kill app and relaunch to confirm reuse.
