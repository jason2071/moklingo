using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace MokLingo.App.Capture;

public sealed class FrameData
{
    public int Width;
    public int Height;
    public byte[] Bgra = Array.Empty<byte>();
    public long TimestampMs;
    public long Index;
}

/// <summary>Stable snapshot of one captured frame (owned byte buffer, safe to hand to another thread).</summary>
public sealed class FrameSnapshot
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Bgra { get; init; } = Array.Empty<byte>();
    public long TimestampMs { get; init; }
    public long FrameIndex { get; init; }

    public FrameSnapshot Clone() => new()
    {
        Width = Width,
        Height = Height,
        Bgra = Bgra,
        TimestampMs = TimestampMs,
        FrameIndex = FrameIndex,
    };
}

/// <summary>
/// Windows Graphics Capture (WGC) window capture: D3D11 device, free-threaded frame pool, CPU readback through a
/// staging texture. FrameArrived is raised on the WGC worker thread; <see cref="FrameData.Bgra"/> is a reused buffer
/// valid only during the callback (copy it when you need to keep it). Ported from the P0 spike.
/// </summary>
public sealed class WgcCapture : IDisposable
{
    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr hstring, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr item);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig] int GetInterface(ref Guid iid, out IntPtr obj);
    }

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDirect3DDevice _winrtDevice;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;

    private ID3D11Texture2D? _staging;
    private byte[] _buffer = Array.Empty<byte>();
    private int _width, _height;
    private long _frameCount;
    private int _recreateCount;
    private volatile bool _disposed;

    public event Action<FrameData>? FrameArrived;
    public event Action<string>? CaptureClosed;

    public IntPtr Hwnd { get; }
    public string InitInfo { get; private set; } = "";
    public int Width => _width;
    public int Height => _height;
    public long FrameCount => Interlocked.Read(ref _frameCount);
    public int RecreateCount => _recreateCount;

    public WgcCapture(IntPtr hwnd)
    {
        Hwnd = hwnd;

        D3D11.D3D11CreateDevice(
            IntPtr.Zero,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
            out _device!,
            out _context!).CheckError();

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var graphicsDevice));
            try
            {
                _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(graphicsDevice);
            }
            finally
            {
                Marshal.Release(graphicsDevice);
            }
        }

        _item = CreateItemForWindow(hwnd);
        var size = _item.Size;
        _width = size.Width;
        _height = size.Height;

        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            size);
        _pool.FrameArrived += OnFrameArrived;

        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = false;
        _item.Closed += OnItemClosed;
        _session.StartCapture();

        InitInfo = $"item='{_item.DisplayName}' size={_width}x{_height}";
    }

    private static GraphicsCaptureItem CreateItemForWindow(IntPtr hwnd)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out var hstr));
        try
        {
            var iid = typeof(IGraphicsCaptureItemInterop).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hstr, ref iid, out var factory));
            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
                // IGraphicsCaptureItem (the projected class's Guid is not the interface IID)
                var itemIid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                Marshal.ThrowExceptionForHR(interop.CreateForWindow(hwnd, ref itemIid, out var itemPtr));
                return GraphicsCaptureItem.FromAbi(itemPtr);
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        if (!_disposed) CaptureClosed?.Invoke("item closed");
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        if (_disposed) return;
        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null) return;

            var size = frame.ContentSize;
            if (size.Width <= 0 || size.Height <= 0) return;

            if (size.Width != _width || size.Height != _height)
            {
                _width = size.Width;
                _height = size.Height;
                Interlocked.Increment(ref _recreateCount);
                sender.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            }

            using var surface = frame.Surface;
            var access = WinRT.CastExtensions.As<IDirect3DDxgiInterfaceAccess>(surface);
            var texIid = typeof(ID3D11Texture2D).GUID;
            Marshal.ThrowExceptionForHR(access.GetInterface(ref texIid, out var texPtr));

            using var tex = new ID3D11Texture2D(texPtr);
            var desc = tex.Description;
            int w = (int)desc.Width;
            int h = (int)desc.Height;
            var staging = EnsureStaging(w, h);

            _context.CopyResource(staging, tex);
            var mapped = _context.Map(staging, 0, Vortice.Direct3D11.MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                int rowBytes = w * 4;
                if (_buffer.Length != rowBytes * h) _buffer = new byte[rowBytes * h];
                unsafe
                {
                    byte* src = (byte*)mapped.DataPointer;
                    fixed (byte* dst = _buffer)
                    {
                        for (int y = 0; y < h; y++)
                            Buffer.MemoryCopy(src + (long)y * mapped.RowPitch, dst + (long)y * rowBytes, rowBytes, rowBytes);
                    }
                }
            }
            finally
            {
                _context.Unmap(staging, 0);
            }

            var data = new FrameData
            {
                Width = w,
                Height = h,
                Bgra = _buffer,
                TimestampMs = Environment.TickCount64,
                Index = Interlocked.Increment(ref _frameCount),
            };
            FrameArrived?.Invoke(data);
        }
        catch (Exception ex)
        {
            if (!_disposed) CaptureClosed?.Invoke("frame error: " + ex.Message);
        }
    }

    private ID3D11Texture2D EnsureStaging(int w, int h)
    {
        if (_staging is not null && _staging.Description.Width == (uint)w && _staging.Description.Height == (uint)h)
            return _staging;

        _staging?.Dispose();
        _staging = _device.CreateTexture2D(new Texture2DDescription(
            Format.B8G8R8A8_UNorm,
            (uint)w,
            (uint)h,
            1,
            1,
            BindFlags.None,
            ResourceUsage.Staging,
            CpuAccessFlags.Read,
            1,
            0,
            ResourceOptionFlags.None));
        return _staging;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _item.Closed -= OnItemClosed; } catch { /* ignore */ }
        try { _pool.FrameArrived -= OnFrameArrived; } catch { /* ignore */ }
        try { _session.Dispose(); } catch { /* ignore */ }
        try { _pool.Dispose(); } catch { /* ignore */ }
        try { _staging?.Dispose(); } catch { /* ignore */ }
        try { _context.Dispose(); } catch { /* ignore */ }
        try { _device.Dispose(); } catch { /* ignore */ }
        try { _winrtDevice.Dispose(); } catch { /* ignore */ }
    }
}
