using System.Runtime.InteropServices;
using YtmWindows.Core;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Services;

/// <summary>
/// The audio sessions of this process on all output devices. MediaPlayer does not give access to its own, so they are
/// looked up with the Core Audio API. Windows tells when a new one appears, which is just before the first sound on a device.
/// </summary>
internal sealed class AudioSessions
{
    private const int Render = 0, ActiveDevices = 1, AllContexts = 23;

    private readonly Lock _gate = new();
    private readonly List<Session> _sessions = [];
    // Windows only keeps telling as long as these are alive
    private readonly Dictionary<string, IAudioSessionManager2> _devices = [];
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly Listener _listener;

    /// <summary>A session has appeared. Not on the UI thread; the sound waits only a few milliseconds for the answer.</summary>
    public event Action? Appeared;

    /// <summary>Windows lowers the volume of the app during a call (true) or has begun to put it back (false).</summary>
    public event Action<bool>? Ducked;

    /// <exception cref="COMException">There is no audio service.</exception>
    public AudioSessions()
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        _listener = new Listener(this);
    }

    /// <summary>Not on the UI thread: Windows would then call back on it.</summary>
    public void Start()
    {
        _enumerator.RegisterEndpointNotificationCallback(_listener);
        FindDevices();
    }

    /// <summary>Without those whose device is gone.</summary>
    public IReadOnlyList<IMixerSession> Current
    {
        get
        {
            lock (_gate)
            {
                _sessions.RemoveAll(s => !s.IsAlive);
                return _sessions.ToArray();
            }
        }
    }

    private void FindDevices()
    {
        try
        {
            _enumerator.EnumAudioEndpoints(Render, ActiveDevices, out var devices);
            devices.GetCount(out var deviceCount);
            for (uint d = 0; d < deviceCount; d++)
            {
                devices.Item(d, out var device);
                device.GetId(out var id);
                lock (_gate)
                    if (_devices.ContainsKey(id)) continue;
                var iid = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref iid, AllContexts, IntPtr.Zero, out var instance);
                var manager = (IAudioSessionManager2)instance;
                lock (_gate)
                    if (!_devices.TryAdd(id, manager)) continue;
                manager.RegisterSessionNotification(_listener);
                manager.RegisterDuckNotification(null, _listener);
                // Without having asked for the sessions once, Windows does not tell about new ones
                manager.GetSessionEnumerator(out var sessions);
                sessions.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    sessions.GetSession(i, out var session);
                    Add(session);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error("Could not look for audio sessions", ex); // e.g. a device that was just unplugged
        }
    }

    /// <summary>The device may come back with other sessions.</summary>
    private void ForgetDevice(string id)
    {
        lock (_gate) _devices.Remove(id);
    }

    private void Add(object session)
    {
        var control = (IAudioSessionControl2)session;
        control.GetProcessId(out var processId);
        if (processId != Environment.ProcessId) return;
        control.GetSessionInstanceIdentifier(out var id);
        lock (_gate)
        {
            if (_sessions.Any(s => s.Id == id)) return;
            _sessions.Add(new Session(id, (ISimpleAudioVolume)session));
        }
        Appeared?.Invoke();
    }

    private sealed class Session(string id, ISimpleAudioVolume volume) : IMixerSession
    {
        public string Id => id;
        public bool IsAlive => volume.GetMasterVolume(out _) >= 0;

        public double Volume
        {
            get { Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out var level)); return level; }
            set { var context = Guid.Empty; volume.SetMasterVolume((float)value, ref context); }
        }
    }

    /// <summary>Called by Windows on its own threads. Nothing may be thrown back at it.</summary>
    private sealed class Listener(AudioSessions owner) : IAudioSessionNotification, IAudioVolumeDuckNotification, IMMNotificationClient
    {
        public int OnSessionCreated(object session)
        {
            try { owner.Add(session); }
            catch (Exception ex) { Log.Error("Could not take a new audio session", ex); }
            return 0;
        }

        public int OnVolumeDuckNotification(string sessionId, uint communicationSessions) => Tell(true);
        public int OnVolumeUnduckNotification(string sessionId) => Tell(false);

        private int Tell(bool ducked)
        {
            owner.Ducked?.Invoke(ducked);
            return 0;
        }

        // Windows forbids to register anything from within these
        public int OnDeviceStateChanged(string deviceId, int state)
        {
            if (state != ActiveDevices) owner.ForgetDevice(deviceId);
            else _ = Task.Run(owner.FindDevices);
            return 0;
        }

        public int OnDeviceAdded(string deviceId) => 0; // its state changes as well
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnDefaultDeviceChanged(int dataFlow, int role, string? deviceId) => 0;
        public int OnPropertyValueChanged(string deviceId, IntPtr key) => 0;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // The order of the methods is the one of the vtable, do not change it. Methods after the last one used are left out.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint();
        void GetDevice();
        void RegisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int dataFlow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? deviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr key); // a structure of 20 bytes, handed over by its address
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        void RegisterSessionNotification(IAudioSessionNotification listener);
        void UnregisterSessionNotification();
        void RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string? sessionId, IAudioVolumeDuckNotification listener);
    }

    [ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionNotification
    {
        [PreserveSig] int OnSessionCreated([MarshalAs(UnmanagedType.IUnknown)] object session);
    }

    [ComImport, Guid("C3B284D4-6D39-4359-B3CF-B56DDB3BB39C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioVolumeDuckNotification
    {
        [PreserveSig] int OnVolumeDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, uint communicationSessions);
        [PreserveSig] int OnVolumeUnduckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState();
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetProcessId(out uint processId);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
    }
}
