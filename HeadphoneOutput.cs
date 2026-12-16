using System.Runtime.InteropServices;

namespace GrawlixUtility;

public static partial class AudioDeviceNames
{
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient { }

    // Undocumented Windows IPolicyConfig. Preserve the ten slots preceding SetDefaultEndpoint.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, AudioDeviceRole role);
    }

    private enum FormFactor : uint { Unknown = 0, Speakers = 1, Headphones = 3, Headset = 5 }

    private static FormFactor GetFormFactor(IMMDevice device)
    {
        Marshal.ThrowExceptionForHR(device.OpenPropertyStore(0, out var store));
        try
        {
            // PKEY_AudioEndpoint_FormFactor
            var key = new PropertyKey(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);
            Marshal.ThrowExceptionForHR(store.GetValue(ref key, out var value));
            try { return value.Type == VariantType.UInt32 ? (FormFactor)value.Number : FormFactor.Unknown; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static List<T> ActiveDevices<T>(IMMDeviceEnumerator source, DataFlow flow, Func<IMMDevice, T?> read) where T : class
    {
        List<T> devices = [];
        Marshal.ThrowExceptionForHR(source.EnumAudioEndpoints(flow, 1, out var collection));
        try
        {
            Marshal.ThrowExceptionForHR(collection.GetCount(out var count));
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) < 0) continue;
                try
                {
                    if (read(device) is { } item) devices.Add(item);
                }
                catch (COMException ex) { Diagnostics.Log(ex); }
                finally { Marshal.ReleaseComObject(device); }
            }
        }
        finally { Marshal.ReleaseComObject(collection); }
        return devices;
    }

    private static string? DefaultId(IMMDeviceEnumerator source, DataFlow flow, AudioDeviceRole role)
    {
        var hr = source.GetDefaultAudioEndpoint(flow, role, out var device);
        if (hr == unchecked((int)0x80070490)) return null;
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            Marshal.ThrowExceptionForHR(device.GetId(out var id));
            return id;
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    internal static (List<AudioDeviceInfo> Devices, string? Selected) GetDevices(DataFlow flow)
    {
        var source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            return (ActiveDevices<AudioDeviceInfo>(source, flow, ReadDevice),
                DefaultId(source, flow, AudioDeviceRole.Multimedia));
        }
        finally { Marshal.ReleaseComObject(source); }
    }

    internal static void SetDefaultDevice(DataFlow flow, string id)
    {
        var source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                foreach (var role in Enum.GetValues<AudioDeviceRole>())
                    if (!string.Equals(DefaultId(source, flow, role), id, StringComparison.OrdinalIgnoreCase))
                        Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            }
            finally { Marshal.ReleaseComObject(policy); }
        }
        finally { Marshal.ReleaseComObject(source); }
    }

    internal static AudioDeviceInfo? FindSpeakers()
    {
        var source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            var speakers = ActiveDevices<AudioDeviceInfo>(source, DataFlow.Render, device =>
                GetFormFactor(device) == FormFactor.Speakers ? ReadDevice(device) : null);
            return ChooseSpeakers(speakers, DefaultId(source, DataFlow.Render, AudioDeviceRole.Multimedia));
        }
        finally { Marshal.ReleaseComObject(source); }
    }

    internal static AudioDeviceInfo? ChooseSpeakers(IEnumerable<AudioDeviceInfo> devices, string? current)
    {
        // Virtual cables can also advertise the Windows Speakers form factor.
        return devices.Where(d => !d.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) &&
                                  !d.Name.Contains("Virtual Cable", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => string.Equals(d.Id, current, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
    }

    internal static AudioDeviceInfo? SwitchToSpeakers()
    {
        var target = FindSpeakers();
        if (target == null) return null;
        SetDefaultDevice(DataFlow.Render, target.Id);
        var source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try
        {
            foreach (var role in Enum.GetValues<AudioDeviceRole>())
                if (!string.Equals(DefaultId(source, DataFlow.Render, role), target.Id, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Windows did not confirm the speaker output.");
            return target;
        }
        finally { Marshal.ReleaseComObject(source); }
    }

    internal static Dictionary<AudioDeviceRole, string> OutputChanges(List<string> headphones,
        Dictionary<AudioDeviceRole, string?> defaults)
    {
        Dictionary<AudioDeviceRole, string> changes = [];
        if (headphones.Count == 0) return changes;
        bool IsSelected(string? id) => id != null && headphones.Contains(id, StringComparer.OrdinalIgnoreCase);
        var target = defaults.Values.FirstOrDefault(IsSelected) ?? headphones[0];
        foreach (var (role, current) in defaults)
            if (!IsSelected(current)) changes[role] = target;
        return changes;
    }

    internal static string? EnsureHeadphones()
    {
        IMMDeviceEnumerator? source = null;
        IPolicyConfig? policy = null;
        try
        {
            source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            var headphones = ActiveDevices<string>(source, DataFlow.Render, device =>
                GetFormFactor(device) is FormFactor.Headphones or FormFactor.Headset && device.GetId(out var id) >= 0 ? id : null);
            if (headphones.Count == 0)
                return Ui.Text("No active headphones found. Audio output unchanged.",
                    "Nenašli sa aktívne slúchadlá. Zvukový výstup zostal nezmenený.");

            AudioDeviceRole[] roles = [AudioDeviceRole.Multimedia, AudioDeviceRole.Console, AudioDeviceRole.Communications];
            var defaults = roles.ToDictionary(role => role, role => DefaultId(source, DataFlow.Render, role));
            foreach (var (role, id) in OutputChanges(headphones, defaults))
            {
                policy ??= (IPolicyConfig)new PolicyConfigClient();
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            }
            return null;
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            return Ui.Text("Could not switch audio to headphones. Check Sound settings.",
                "Nepodarilo sa prepnúť zvuk na slúchadlá. Skontrolujte nastavenia zvuku.");
        }
        finally
        {
            if (policy != null) Marshal.ReleaseComObject(policy);
            if (source != null) Marshal.ReleaseComObject(source);
        }
    }
}
