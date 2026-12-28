using System.Runtime.InteropServices;

namespace SystemLens.Windows.Tests;

/// <summary>Hands over real frames through DirectX on a window that is never shown. The software renderer works without a graphics card.</summary>
internal sealed unsafe partial class Presenter : IDisposable
{
    private const uint Popup = 0x8000_0000;
    private const int SoftwareRenderer = 5;
    private readonly nint _window;
    private readonly void* _swapChain;
    private readonly void* _device;
    private readonly void* _context;

    public Presenter()
    {
        _window = CreateWindowEx(0, "STATIC", "SystemLens test", Popup, 0, 0, 320, 200, 0, 0, 0, 0);
        var description = new SwapChainDescription { Width = 320, Height = 200, Format = 28, SampleCount = 1, Usage = 0x20, BufferCount = 2, Window = _window, IsWindowed = 1, SwapEffect = 4 };
        void* swapChain;
        void* device;
        void* context;
        Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(0, SoftwareRenderer, 0, 0, null, 0, 7, &description, &swapChain, &device, null, &context));
        _swapChain = swapChain;
        _device = device;
        _context = context;
    }

    public const uint OnlyTest = 1;

    public nint Window => _window;

    public int Present(uint syncInterval = 0, uint flags = 0) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, int>)(*(void***)_swapChain)[8])(_swapChain, syncInterval, flags);

    public void Dispose()
    {
        foreach (nint part in new[] { (nint)_swapChain, (nint)_context, (nint)_device })
        {
            Marshal.Release(part);
        }

        DestroyWindow(_window);
    }

    [LibraryImport("d3d11")]
    private static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driver, nint software, uint flags, int* levels, uint levelCount, uint sdk, SwapChainDescription* description, void** swapChain, void** device, int* level, void** context);

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowEx(uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDescription
    {
        public uint Width;
        public uint Height;
        public uint RefreshTop;
        public uint RefreshBottom;
        public uint Format;
        public uint Scanlines;
        public uint Scaling;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BufferCount;
        public nint Window;
        public int IsWindowed;
        public uint SwapEffect;
        public uint Flags;
    }
}
