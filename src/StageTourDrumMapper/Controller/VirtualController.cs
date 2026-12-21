using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Controller;

/// <summary>
/// A virtual Xbox 360 controller on the ViGEmBus driver. Its buttons are the drum hits (from the router thread)
/// plus the held keyboard buttons (from the UI thread). Safe to call from both.
/// </summary>
internal sealed class VirtualController : IDisposable
{
    public const string DriverUrl = "https://github.com/nefarius/ViGEmBus/releases";

    static readonly (PadButtons Bit, Xbox360Button Button)[] Map =
    {
        (PadButtons.Up, Xbox360Button.Up), (PadButtons.Down, Xbox360Button.Down),
        (PadButtons.Left, Xbox360Button.Left), (PadButtons.Right, Xbox360Button.Right),
        (PadButtons.Start, Xbox360Button.Start), (PadButtons.Back, Xbox360Button.Back),
        (PadButtons.LeftShoulder, Xbox360Button.LeftShoulder), (PadButtons.RightShoulder, Xbox360Button.RightShoulder),
        (PadButtons.A, Xbox360Button.A), (PadButtons.B, Xbox360Button.B),
        (PadButtons.X, Xbox360Button.X), (PadButtons.Y, Xbox360Button.Y),
    };

    readonly object _lock = new();
    ViGEmClient? _client;
    IXbox360Controller? _pad;
    PadButtons _keys, _hits, _sent;

    public bool IsConnected { get { lock (_lock) return _pad != null; } }

    /// <summary>Why the controller isn't connected, when it isn't.</summary>
    public string? Error { get; private set; }

    /// <summary>True if the ViGEmBus driver wasn't found.</summary>
    public bool DriverMissing { get; private set; }

    public bool Start()
    {
        lock (_lock)
        {
            if (_pad != null) return true;
            Error = null;
            DriverMissing = false;
            try
            {
                _client = new ViGEmClient();
                _pad = _client.CreateXbox360Controller();
                _pad.AutoSubmitReport = false;
                _pad.Connect();
                _sent = PadButtons.None;
                Submit();
                return true;
            }
            catch (Exception ex)
            {
                DriverMissing = ex.GetType().Name == "VigemBusNotFoundException";
                Error = DriverMissing ? "The ViGEmBus driver isn't installed." : "Couldn't create the controller: " + ex.Message;
                StopLocked();
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_lock) StopLocked();
    }

    void StopLocked()
    {
        try { _pad?.Disconnect(); } catch (Exception) { }
        try { _client?.Dispose(); } catch (Exception) { }
        _pad = null;
        _client = null;
        _sent = PadButtons.None;
    }

    /// <summary>The keyboard buttons held right now.</summary>
    public void SetKeys(PadButtons keys)
    {
        lock (_lock)
        {
            _keys = keys;
            Submit();
        }
    }

    /// <summary>The buttons held by drum hits right now.</summary>
    public void SetHits(PadButtons hits)
    {
        lock (_lock)
        {
            _hits = hits;
            Submit();
        }
    }

    void Submit()
    {
        var all = _keys | _hits;
        if (_pad == null || all == _sent) return;
        try
        {
            foreach (var (bit, button) in Map) _pad.SetButtonState(button, (all & bit) != 0);
            _pad.SubmitReport();
            _sent = all;
        }
        catch (Exception ex)
        {
            Error = "The controller stopped working: " + ex.Message;
            StopLocked();
        }
    }

    public void Dispose() => Stop();
}
