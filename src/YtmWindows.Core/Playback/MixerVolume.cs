namespace YtmWindows.Core.Playback;

/// <summary>An audio session of the app, which is what the volume mixer of Windows shows as one slider.</summary>
public interface IMixerSession
{
    /// <summary>Different for every session, also for two with the same name.</summary>
    string Id { get; }

    /// <summary>The slider in the volume mixer, 0 to 1.</summary>
    double Volume { get; set; }
}

/// <summary>
/// Keeps the volume the user gave the app in the volume mixer of Windows. Windows remembers it by the ID of the audio
/// session, and MediaPlayer makes up a new one every time the app starts, so it would always be back at 100 %.
/// </summary>
public sealed class MixerVolume(double saved, TimeProvider? time = null)
{
    /// <summary>Volumes are stored as float; anything smaller than this is rounding and not a change.</summary>
    private const double Tolerance = 0.0005;
    /// <summary>Windows does not put the volume back at once after a call, it fades it in.</summary>
    internal static readonly TimeSpan AfterCall = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, double> _known = [];
    private bool _ducked;
    private DateTimeOffset _duckedUntil = DateTimeOffset.MinValue;

    /// <summary>What new sessions get, and what belongs in the settings.</summary>
    public double Volume { get; private set; } = saved;

    /// <summary>
    /// Windows lowers other sounds during a call and moves the slider for it. That is not the volume the user wants to
    /// have the next time. What the slider shows some time after the call counts again.
    /// </summary>
    public void SetDucked(bool ducked)
    {
        lock (_gate)
        {
            if (_ducked && !ducked) _duckedUntil = _time.GetUtcNow() + AfterCall;
            _ducked = ducked;
        }
    }

    /// <summary>
    /// Gives new sessions the volume of the ones before and takes over what the user has changed since the last call.
    /// Each session is compared with its own last volume: after a change of the output device the old one may still be
    /// there, with another volume.
    /// </summary>
    public void Sync(IEnumerable<IMixerSession> sessions)
    {
        lock (_gate)
        {
            var added = new List<IMixerSession>();
            var isDucked = _ducked || _time.GetUtcNow() < _duckedUntil;
            foreach (var session in sessions)
            {
                if (!_known.TryGetValue(session.Id, out var last)) { added.Add(session); continue; }
                if (isDucked) continue;
                var now = session.Volume;
                if (Math.Abs(now - last) < Tolerance) continue;
                _known[session.Id] = now;
                Volume = Math.Round(Math.Clamp(now, 0, 1), 3);
            }
            foreach (var session in added)
            {
                session.Volume = Volume;
                _known[session.Id] = Volume;
            }
        }
    }
}
