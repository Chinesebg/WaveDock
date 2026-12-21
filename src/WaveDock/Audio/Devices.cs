using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WaveDock.Audio;

internal sealed record Source(string Id, string Name, int Pid = 0)
{
    public override string ToString() => Name;
}

internal static class Devices
{
    public static List<Source> Endpoints(bool microphone)
    {
        int flow = microphone ? 1 : 0;
        var result = new List<Source>();
        var instance = Native.Enumerator();
        try
        {
            string? defaultId = null;
            try
            {
                instance.GetDefaultAudioEndpoint(flow, 1, out var preferred);
                try { preferred.GetId(out defaultId); }
                finally { Native.Release(preferred); }
            }
            catch (COMException) { }
            instance.EnumAudioEndpoints(flow, 1, out var devices);
            try
            {
                devices.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    try
                    {
                        devices.Item(i, out var device);
                        try
                        {
                            device.GetId(out string id);
                            var name = FriendlyName(device);
                            if (id == defaultId) result.Insert(0, new(id, name + "  ·  默认"));
                            else result.Add(new(id, name));
                        }
                        finally { Native.Release(device); }
                    }
                    catch (COMException) { } // Endpoint removed during enumeration.
                }
            }
            finally { Native.Release(devices); }
        }
        finally { Native.Release(instance); }
        return result;
    }

    private static string FriendlyName(IDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        try
        {
            var key = new PropertyKey { Id = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Index = 14 };
            store.GetValue(key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.String) ?? "音频设备" : "音频设备"; }
            finally { Native.PropVariantClear(ref value); }
        }
        finally { Native.Release(store); }
    }

    public static List<Source> Apps()
    {
        var sources = new List<Source>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero) continue;
                    var title = p.MainWindowTitle;
                    if (string.IsNullOrWhiteSpace(title)) continue;
                    sources.Add(new(p.Id.ToString(), $"{p.ProcessName}  ·  {title}", p.Id));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return sources.OrderBy(x => x.Name).ToList();
    }
}
