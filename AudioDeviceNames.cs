using System.Runtime.InteropServices;

namespace GrawlixUtility;

internal sealed record AudioDeviceInfo(string Id, string Name);

public static partial class AudioDeviceNames
{
    private static readonly Guid DeviceEnumeratorClassId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid DeviceEnumeratorInterfaceId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid DeviceInterfaceId = new("D666063F-1587-4E43-81F1-B948E807363F");
    private static readonly Guid PropertyStoreInterfaceId = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly PropertyKey DeviceFriendlyNameKey = new(
        new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    internal static AudioDeviceInfo? GetDefaultCaptureDevice(AudioDeviceRole role)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IPropertyStore? propertyStore = null;

        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(DeviceEnumeratorClassId, throwOnError: true)!;
            enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumeratorType)!;
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, role, out device));

            Marshal.ThrowExceptionForHR(device.GetId(out var id));
            Marshal.ThrowExceptionForHR(device.OpenPropertyStore(0, out propertyStore));
            var key = DeviceFriendlyNameKey;
            Marshal.ThrowExceptionForHR(propertyStore.GetValue(ref key, out var value));
            try
            {
                if (value.Type != VariantType.String || value.Pointer == IntPtr.Zero) return null;
                var name = Marshal.PtrToStringUni(value.Pointer);
                return string.IsNullOrWhiteSpace(name) ? null : new AudioDeviceInfo(id, name);
            }
            finally { PropVariantClear(ref value); }
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            return null;
        }
        finally
        {
            if (propertyStore is not null && Marshal.IsComObject(propertyStore)) Marshal.ReleaseComObject(propertyStore);
            if (device is not null && Marshal.IsComObject(device)) Marshal.ReleaseComObject(device);
            if (enumerator is not null && Marshal.IsComObject(enumerator)) Marshal.ReleaseComObject(enumerator);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    private enum DataFlow { Render = 0, Capture = 1, All = 2 }
    internal enum AudioDeviceRole { Console = 0, Multimedia = 1, Communications = 2 }
    private enum VariantType : ushort { String = 31 }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public VariantType Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    public static IDisposable? Subscribe(Action changed)
    {
        try { return new Subscription(changed); }
        catch (Exception ex) { Diagnostics.Log(ex); return null; }
    }

    [ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface INotifications
    {
        [PreserveSig] int StateChanged(IntPtr id, uint state);
        [PreserveSig] int Added(IntPtr id);
        [PreserveSig] int Removed(IntPtr id);
        [PreserveSig] int DefaultChanged(int flow, int role, IntPtr id);
        [PreserveSig] int PropertyChanged(IntPtr id, PropertyKey key);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Subscription : INotifications, IDisposable
    {
        private readonly IMMDeviceEnumerator _source;
        private readonly Action _changed;

        public Subscription(Action changed)
        {
            _changed = changed;
            _source = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            try { Marshal.ThrowExceptionForHR(_source.RegisterEndpointNotificationCallback(this)); }
            catch { Marshal.ReleaseComObject(_source); throw; }
        }

        public int StateChanged(IntPtr id, uint state) { _changed(); return 0; }
        public int Added(IntPtr id) { _changed(); return 0; }
        public int Removed(IntPtr id) { _changed(); return 0; }
        public int DefaultChanged(int flow, int role, IntPtr id)
        {
            if (flow == (int)DataFlow.Capture) _changed();
            return 0;
        }
        public int PropertyChanged(IntPtr id, PropertyKey key)
        {
            if (key.FormatId == DeviceFriendlyNameKey.FormatId && key.PropertyId == DeviceFriendlyNameKey.PropertyId) _changed();
            return 0;
        }

        public void Dispose()
        {
            try { Marshal.ThrowExceptionForHR(_source.UnregisterEndpointNotificationCallback(this)); }
            catch (Exception ex) { Diagnostics.Log(ex); }
            finally { Marshal.ReleaseComObject(_source); }
        }
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(DataFlow dataFlow, uint stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(DataFlow dataFlow, AudioDeviceRole role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback([MarshalAs(UnmanagedType.Interface)] INotifications callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback([MarshalAs(UnmanagedType.Interface)] INotifications callback);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid interfaceId, uint classContext, IntPtr activationParameters, [MarshalAs(UnmanagedType.Interface)] out IEndpointVolume instance);
        [PreserveSig] int OpenPropertyStore(uint accessMode, out IPropertyStore propertyStore);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }
}
