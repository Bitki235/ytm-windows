using System.Net;

namespace YtmWindows.Core.Remote;

/// <summary>
/// Keeps declined phones out. YouTube puts all phones into one room, lets everyone back in who has been there, and does not say which
/// phone a command is from. So a declined phone stays outside only if the others move to a new room, and if it cannot pair with that
/// one: in the network the phone has an address, and pairing starts there. Safe to use from several threads.
/// </summary>
public sealed class PhoneDoor(Func<DateTime>? now = null)
{
    /// <summary>A phone that still gets in after that many moves would only keep throwing out the allowed ones.</summary>
    internal const int MaxMoves = 3;
    /// <summary>From the pairing until YouTube names the phone it took up to three seconds.</summary>
    internal static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);
    /// <summary>Not for ever: the network may give the address to another phone.</summary>
    internal static readonly TimeSpan ClosedFor = TimeSpan.FromHours(1);

    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);
    private readonly Lock _gate = new();
    private readonly List<(IPAddress Address, DateTime At)> _pairings = [];
    private readonly Dictionary<string, IPAddress> _addresses = [];
    private readonly Dictionary<string, (IPAddress Address, DateTime Until)> _closed = [];
    private readonly Dictionary<string, int> _moves = [];
    private readonly HashSet<string> _present = [], _dealtWith = [];

    /// <summary>A declined phone was at this address a short time ago.</summary>
    public bool IsClosedTo(IPAddress address)
    {
        address = Plain(address);
        lock (_gate) return _closed.Values.Any(c => c.Address.Equals(address) && c.Until > _now());
    }

    /// <summary>Somebody at this address pairs. The next new phone is most likely the one.</summary>
    public void Pairing(IPAddress address)
    {
        lock (_gate) _pairings.Add((Plain(address), _now()));
    }

    public void PairingFailed(IPAddress address)
    {
        address = Plain(address);
        lock (_gate) _pairings.RemoveAll(p => p.Address.Equals(address));
    }

    /// <summary>Call when a phone has come or gone and when the user has decided about one.</summary>
    /// <param name="present">IDs of all connected phones.</param>
    /// <returns>True if a declined phone is there and the others should move to a new room.</returns>
    public bool ShouldMove(IReadOnlyCollection<string> present, Func<string, PhoneAccess> access)
    {
        lock (_gate)
        {
            // The user has changed their mind
            foreach (var id in _closed.Keys.Concat(_moves.Keys).Concat(_dealtWith).Distinct().Where(id => access(id) != PhoneAccess.Blocked).ToList())
            {
                _closed.Remove(id);
                _moves.Remove(id);
                _dealtWith.Remove(id);
            }

            LearnAddress(present.Where(id => !_present.Contains(id)).ToList());
            _present.Clear();
            _present.UnionWith(present);
            _dealtWith.IntersectWith(present);

            var move = false;
            foreach (var id in present.Where(id => access(id) == PhoneAccess.Blocked && _dealtWith.Add(id)))
            {
                // Two programs on one computer share the address: the allowed one has to get in
                if (_addresses.TryGetValue(id, out var address)
                    && !_addresses.Any(a => a.Key != id && a.Value.Equals(address) && access(a.Key) == PhoneAccess.Allowed))
                    _closed[id] = (address, _now() + ClosedFor);
                var moves = _moves[id] = _moves.GetValueOrDefault(id) + 1;
                if (moves <= MaxMoves) move = true;
                else Log.Info("A declined phone keeps coming back, so it stays and is ignored");
            }
            return move;
        }
    }

    private void LearnAddress(List<string> arrived)
    {
        if (arrived.Count == 0) return;
        _pairings.RemoveAll(p => _now() - p.At > Fresh);
        // With several at once nobody can tell which is which
        if (arrived.Count == 1 && _pairings.Select(p => p.Address).Distinct().ToList() is [var only]) _addresses[arrived[0]] = only;
        _pairings.Clear();
    }

    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
