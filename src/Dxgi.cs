using System;
using System.Runtime.InteropServices;

namespace SdrBrightness
{
    // The few DXGI and Direct3D 11 methods screenshots need, as ordinary COM interop interfaces. Each
    // interface lists its methods in vtable order; the ones never called are placeholders named after
    // their slot, there only to keep the order.
    static class Dxgi
    {
        public static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");

        public const int FORMAT_R16G16B16A16_FLOAT = 10, FORMAT_B8G8R8A8_UNORM = 87, FORMAT_B8G8R8A8_UNORM_SRGB = 91;
        public const int WAIT_TIMEOUT = unchecked((int)0x887A0027);

        [DllImport("dxgi.dll")]
        public static extern int CreateDXGIFactory1(ref Guid riid, out IDXGIFactory1 factory);

        [DllImport("d3d11.dll")]
        public static extern int D3D11CreateDevice(IDXGIAdapter1 adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels,
            uint featureLevelCount, uint sdkVersion, out ID3D11Device device, out int featureLevel, out ID3D11DeviceContext context);

        public static void Release(object com)
        {
            if (com != null)
                Marshal.ReleaseComObject(com);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct OUTPUT_DESC
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            public int Left, Top, Right, Bottom;
            public int AttachedToDesktop;
            public int Rotation; // 0 unspecified, 1 identity
            public IntPtr Monitor;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ADAPTER_DESC1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FRAME_INFO
        {
            public long LastPresentTime;
            public long LastMouseUpdateTime;
            public uint AccumulatedFrames;
            public int RectsCoalesced;
            public int ProtectedContentMaskedOut;
            public int PointerX, PointerY, PointerVisible;
            public uint TotalMetadataBufferSize;
            public uint PointerShapeBufferSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct TEXTURE2D_DESC
        {
            public uint Width, Height, MipLevels, ArraySize;
            public int Format;
            public uint SampleCount, SampleQuality;
            public int Usage;
            public uint BindFlags, CPUAccessFlags, MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BOX
        {
            public uint Left, Top, Front, Right, Bottom, Back;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MAPPED
        {
            public IntPtr Data;
            public uint RowPitch;
            public uint DepthPitch;
        }
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1 adapter);
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter1
    {
        void _3(); void _4(); void _5(); void _6();
        [PreserveSig] int EnumOutputs(uint index, out IDXGIOutput output);
        void _8(); void _9();
        [PreserveSig] int GetDesc1(out Dxgi.ADAPTER_DESC1 desc);
    }

    [ComImport, Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput
    {
        void _3(); void _4(); void _5(); void _6();
        [PreserveSig] int GetDesc(out Dxgi.OUTPUT_DESC desc);
    }

    [ComImport, Guid("00cddea8-939b-4b83-a340-a685226666cc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput1
    {
        void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
        void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20(); void _21();
        [PreserveSig] int DuplicateOutput(ID3D11Device device, out IDXGIOutputDuplication duplication);
    }

    // Windows 10 1703 and later: can hand over the desktop in the format it's composed in.
    [ComImport, Guid("80a07424-ab52-42eb-833c-0c42fd282d98"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput5
    {
        void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
        void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20(); void _21(); void _22();
        void _23(); void _24(); void _25();
        [PreserveSig] int DuplicateOutput1(ID3D11Device device, uint flags, uint formatCount,
            [MarshalAs(UnmanagedType.LPArray)] int[] formats, out IDXGIOutputDuplication duplication);
    }

    [ComImport, Guid("191cfac3-a341-470d-b26e-a864f428319c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutputDuplication
    {
        void _3(); void _4(); void _5(); void _6(); void _7();
        [PreserveSig] int AcquireNextFrame(uint timeoutMs, out Dxgi.FRAME_INFO info, [MarshalAs(UnmanagedType.IUnknown)] out object resource);
        void _9(); void _10(); void _11(); void _12(); void _13();
        [PreserveSig] int ReleaseFrame();
    }

    [ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Device
    {
        void _3(); void _4();
        [PreserveSig] int CreateTexture2D(ref Dxgi.TEXTURE2D_DESC desc, IntPtr initialData, out ID3D11Texture2D texture);
    }

    [ComImport, Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11Texture2D
    {
        void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
        [PreserveSig] void GetDesc(out Dxgi.TEXTURE2D_DESC desc);
    }

    [ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ID3D11DeviceContext
    {
        void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13();
        [PreserveSig] int Map(ID3D11Texture2D resource, uint subresource, int mapType, uint flags, out Dxgi.MAPPED mapped);
        [PreserveSig] void Unmap(ID3D11Texture2D resource, uint subresource);
        void _16(); void _17(); void _18(); void _19(); void _20(); void _21(); void _22(); void _23(); void _24(); void _25();
        void _26(); void _27(); void _28(); void _29(); void _30(); void _31(); void _32(); void _33(); void _34(); void _35();
        void _36(); void _37(); void _38(); void _39(); void _40(); void _41(); void _42(); void _43(); void _44(); void _45();
        [PreserveSig] void CopySubresourceRegion(ID3D11Texture2D destination, uint destinationSubresource, uint x, uint y, uint z,
            ID3D11Texture2D source, uint sourceSubresource, ref Dxgi.BOX box);
    }
}
