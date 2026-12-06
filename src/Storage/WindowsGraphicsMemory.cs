using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Blueprint.Storage;

[SupportedOSPlatform("windows")]
static class WindowsGraphicsMemory
{
    // DXGI 1.1 native interface order. Only the adapter name, software flag
    // and explicitly dedicated video memory from DXGI_ADAPTER_DESC1 are used.
    [ComImport, Guid("770AAE78-F26F-4DBA-A829-253C83D1B387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IAdapter adapter);
    }

    [ComImport, Guid("29038F61-3839-4626-91FD-086879011A05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        void GetDesc1(out Description description);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Model;
        public uint Vendor, Device, Subsystem, Revision;
        public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    static extern int CreateDXGIFactory1(in Guid iid, out IFactory factory);

    public static (string Model, long? Dedicated) Read()
    {
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(typeof(IFactory).GUID, out var factory));
        try
        {
            (string Model, long? Dedicated)? only = null;
            for (uint index = 0; index < 32; index++)
            {
                int hr = factory.EnumAdapters1(index, out var adapter);
                if (hr == unchecked((int)0x887A0002)) return only ?? ("hardware adapter unavailable", null);
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    adapter.GetDesc1(out var info);
                    if ((info.Flags & 2) != 0) continue;
                    if (only.HasValue) return ("multiple hardware adapters; game adapter unknown", null);
                    only = (info.Model, info.DedicatedVideo > 0 ? checked((long)info.DedicatedVideo) : null);
                }
                finally { Marshal.ReleaseComObject(adapter); }
            }
            return ("adapter enumeration incomplete", null);
        }
        finally { Marshal.ReleaseComObject(factory); }
    }
}
