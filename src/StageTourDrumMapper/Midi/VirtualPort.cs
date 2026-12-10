using Windows.Devices.Midi2;
using Windows.Devices.Midi2.Transports.Loopback;

namespace StageTourDrumMapper.Midi;

public enum PortStatus { NotStarted, Ready, ServiceUnavailable, TransportUnavailable, Failed }

/// <summary>
/// The virtual drum kit. Creates a transient MIDI 2.0 loopback pair in Windows MIDI Services:
/// the game listens on <see cref="GameName"/>, the app writes into <see cref="FeedName"/>.
/// Both appear to classic (WinMM) apps as MIDI 1.0 ports.
/// </summary>
internal sealed class VirtualPort : IDisposable
{
    public const string GameName = "Stage Tour Drums";
    public const string FeedName = "Stage Tour Drums (mapper feed)"; // MIDI 1.0 names max 31 chars

    // Fixed ids, so a leftover pair from a killed run is reused rather than duplicated.
    const string FeedUniqueId = "stdrums-feed";
    const string GameUniqueId = "stdrums-game";

    Guid? _association;

    public PortStatus Status { get; private set; } = PortStatus.NotStarted;
    public string? Error { get; private set; }
    public bool ReusedLeftover { get; private set; }

    public static bool IsOwnPort(string name) =>
        name.StartsWith(GameName, StringComparison.OrdinalIgnoreCase);

    public PortStatus Start()
    {
        Error = null;
        ReusedLeftover = false;
        if (_association != null) return Status = PortStatus.Ready;
        try
        {
            if (!MidiApi.EnsureServiceAvailable())
            {
                Error = "The Windows MIDI Service could not be started. This app needs Windows 11 with Windows MIDI Services.";
                return Status = PortStatus.ServiceUnavailable;
            }
            if (!MidiLoopbackManager.IsTransportAvailable)
            {
                Error = "Windows MIDI Services on this PC has no loopback support, so the virtual kit can't be created.";
                return Status = PortStatus.TransportUnavailable;
            }

            // A pair left behind by a run that was killed: remove it so we start clean.
            Guid? leftover = RemoveLeftovers();

            var feed = new MidiLoopbackEndpointDefinition
            {
                Name = FeedName, UniqueId = FeedUniqueId,
                Description = "Internal: Stage Tour Drum Mapper writes here. Don't select this in games.",
            };
            var game = new MidiLoopbackEndpointDefinition
            {
                Name = GameName, UniqueId = GameUniqueId,
                Description = "Virtual drum kit from Stage Tour Drum Mapper. Select this in Stage Tour.",
            };
            // Creation can briefly fail right after a removal (e.g. Retry), so try a few times.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(250);
                var response = MidiLoopbackManager.CreateTransientLoopback(new MidiLoopbackCreationConfig(feed, game));
                if (response.Success)
                {
                    _association = response.CreatedLoopbackEntry.AssociationId;
                    return Status = PortStatus.Ready;
                }
            }

            // A leftover pair we couldn't remove: reuse it, since it still works.
            if (leftover != null && WaitForWinMmPorts(TimeSpan.FromMilliseconds(500)))
            {
                ReusedLeftover = true;
                _association = leftover; // so we still try to remove it on exit
                return Status = PortStatus.Ready;
            }
            Error = "Windows refused to create the virtual MIDI port.";
            return Status = PortStatus.Failed;
        }
        catch (Exception ex)
        {
            Error = "Couldn't use Windows MIDI Services: " + ex.Message;
            return Status = PortStatus.ServiceUnavailable;
        }
    }

    /// <summary>Removes any active loopback pair that is ours. Returns the id of one that couldn't be removed, if any.</summary>
    static Guid? RemoveLeftovers()
    {
        Guid? stuck = null;
        IReadOnlyList<MidiLoopbackEntry> entries;
        try { entries = MidiLoopbackManager.GetActiveLoopbackEntries(); }
        catch (Exception) { return null; }
        foreach (var e in entries)
        {
            bool ours = e.EndpointA?.Name == FeedName || e.EndpointB?.Name == GameName ||
                        (e.EndpointA?.EndpointDeviceId?.Contains(FeedUniqueId, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!ours) continue;
            try
            {
                if (!MidiLoopbackManager.RemoveTransientLoopback(new MidiLoopbackRemovalConfig(e.AssociationId)).Success) stuck = e.AssociationId;
            }
            catch (Exception) { stuck = e.AssociationId; }
        }
        if (entries.Count > 0) Thread.Sleep(150); // let the port lists catch up
        return stuck;
    }

    /// <summary>Waits for both ports to show up in the classic MIDI port lists.</summary>
    public static bool WaitForWinMmPorts(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        do
        {
            if (WinMm.OutputNames().Contains(FeedName) && WinMm.InputNames().Contains(GameName)) return true;
            Thread.Sleep(50);
        } while (DateTime.UtcNow < deadline);
        return false;
    }

    public void Stop()
    {
        if (_association is Guid id)
        {
            _association = null;
            try { MidiLoopbackManager.RemoveTransientLoopback(new MidiLoopbackRemovalConfig(id)); }
            catch (Exception) { /* service gone; nothing to clean up */ }
        }
        Status = PortStatus.NotStarted;
    }

    public void Dispose() => Stop();
}
