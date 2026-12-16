using System.Runtime.InteropServices;

namespace GrawlixUtility;

public static partial class AudioDeviceNames
{
    // Core Audio vtable through GetMute. The intervening methods are unused.
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [ComVisible(true), Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notification);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class VolumeCallback(Action changed) : IVolumeCallback
    {
        public int OnNotify(IntPtr notification)
        {
            changed();
            return 0;
        }
    }

    internal interface IInput
    {
        string Id { get; }
        float? Level { get; }
        bool Muted { get; set; }
    }

    internal sealed class Inputs(Action changed) : IDisposable
    {
        private readonly VolumeCallback _callback = new(changed);
        private readonly Dictionary<string, Endpoint> _devices = new(StringComparer.OrdinalIgnoreCase);
        public IEnumerable<IInput> Devices => _devices.Values;
        public bool NotificationsAvailable => _devices.Values.All(d => d.Subscribed);

        private sealed class Endpoint(string id, IEndpointVolume volume, bool subscribed) : IInput
        {
            public string Id => id;
            public bool Subscribed => subscribed;
            public IEndpointVolume Volume => volume;
            public float? Level => volume.GetMasterVolumeLevelScalar(out var level) >= 0 ? level : null;
            public bool Muted
            {
                get
                {
                    Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
                    return muted;
                }
                set => Marshal.ThrowExceptionForHR(volume.SetMute(value, IntPtr.Zero));
            }
        }

        public void Reconnect()
        {
            Dispose();
            var source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try
            {
                foreach (var role in new[] { AudioDeviceRole.Multimedia, AudioDeviceRole.Communications })
                {
                    var hr = source.GetDefaultAudioEndpoint(DataFlow.Capture, role, out var device);
                    if (hr == unchecked((int)0x80070490)) continue; // No endpoint for this role
                    Marshal.ThrowExceptionForHR(hr);
                    try
                    {
                        Marshal.ThrowExceptionForHR(device.GetId(out var id));
                        if (_devices.ContainsKey(id)) continue;
                        var iid = typeof(IEndpointVolume).GUID;
                        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23, IntPtr.Zero, out var volume));
                        try
                        {
                            // Notification failure must not prevent a direct mute or read.
                            var result = volume.RegisterControlChangeNotify(_callback);
                            if (result < 0) Diagnostics.Log(new COMException("Volume notifications unavailable", result));
                            _devices.Add(id, new(id, volume, result >= 0));
                        }
                        catch { Marshal.ReleaseComObject(volume); throw; }
                    }
                    finally { Marshal.ReleaseComObject(device); }
                }
            }
            catch { Dispose(); throw; }
            finally { Marshal.ReleaseComObject(source); }
        }

        public void Dispose()
        {
            foreach (var endpoint in _devices.Values)
            {
                try { if (endpoint.Subscribed) Marshal.ThrowExceptionForHR(endpoint.Volume.UnregisterControlChangeNotify(_callback)); }
                catch (Exception ex) { Diagnostics.Log(ex); }
                finally { Marshal.ReleaseComObject(endpoint.Volume); }
            }
            _devices.Clear();
        }
    }

    internal enum MicState { Unavailable, Muted, Active, Mixed, Warning }

    internal static MicState ReadState(IEnumerable<IInput> devices)
    {
        bool muted = false, active = false;
        foreach (var device in devices)
        {
            if (device.Muted) muted = true;
            else active = true;
        }
        return (muted, active) switch
        {
            (true, true) => MicState.Mixed,
            (true, false) => MicState.Muted,
            (false, true) => MicState.Active,
            _ => MicState.Unavailable
        };
    }

    internal sealed record Request(bool Mute, HashSet<string> Ids)
    {
        public static Request Create(IReadOnlyList<IInput> inputs, bool? desiredMute = null, HashSet<string>? displayed = null)
        {
            if (inputs.Count == 0) throw new InvalidOperationException(Ui.Text("No default microphone is connected.", "Nie je pripojený predvolený mikrofón."));
            var ids = inputs.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool mute = desiredMute ?? (ReadState(inputs) != MicState.Muted);
            if (!mute && displayed is not null && !displayed.SetEquals(ids))
                throw new InvalidOperationException(Ui.Text("The selected input changed. Check the microphone before unmuting.", "Vybraný vstup sa zmenil. Pred zrušením stlmenia skontrolujte mikrofón."));
            return new(mute, ids);
        }

        public void Apply(IReadOnlyList<IInput> inputs)
        {
            if (!Ids.SetEquals(inputs.Select(d => d.Id)))
                throw new InvalidOperationException(Ui.Text("Default microphone changed before the request.", "Predvolený mikrofón sa pred požiadavkou zmenil."));
            List<Exception> failures = [];
            foreach (var device in inputs)
            {
                try { device.Muted = Mute; }
                catch (Exception ex) { failures.Add(ex); }
            }
            if (failures.Count > 0) throw new AggregateException(Ui.Text("Some microphones could not be changed.", "Stav niektorých mikrofónov sa nepodarilo zmeniť."), failures);
        }

        public string? Verify(IReadOnlyList<IInput> inputs)
        {
            if (!Ids.SetEquals(inputs.Select(d => d.Id)))
                return Ui.Text("The default microphone changed. Check the selected input before toggling again.", "Predvolený mikrofón sa zmenil. Pred ďalším prepnutím skontrolujte vybraný vstup.");
            if (ReadState(inputs) != (Mute ? MicState.Muted : MicState.Active))
                return Mute ? Ui.Text("Mute not confirmed. A microphone may still be live.", "Stlmenie sa nepotvrdilo. Mikrofón môže byť stále zapnutý.") :
                    Ui.Text("Unmute did not hold. Check the microphone switch and other audio apps.", "Mikrofón sa znova stlmil. Skontrolujte prepínač mikrofónu a ostatné zvukové aplikácie.");
            if (!Mute && inputs.Any(d => d.Level == 0))
                return Ui.Text("Windows reports unmuted, but a default input level is zero. Check Sound settings.", "Windows hlási zapnutý mikrofón, ale úroveň predvoleného vstupu je nulová. Skontrolujte nastavenia zvuku.");
            return null;
        }
    }
}
