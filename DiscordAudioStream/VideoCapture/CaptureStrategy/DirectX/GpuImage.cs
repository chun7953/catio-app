using System.Drawing;
using System.Runtime.InteropServices;

using DiscordAudioStream.Shaders;

using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;

using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;
using Rectangle = System.Drawing.Rectangle;

namespace DiscordAudioStream.VideoCapture.CaptureStrategy;

/// <summary>
/// A captured frame. If it is in the main memory, it is already cropped and scaled.
/// If it is in the video memory, it is the original texture, which is cropped and scaled while drawing it.
/// </summary>
internal sealed class CapturedImage : IDisposable
{
    private readonly IDisposable? frame;

    public CapturedImage(Bitmap bitmap)
    {
        Bitmap = bitmap;
        Size = bitmap.Size;
    }

    // The frame is the owner of the texture. Windows can use the texture again after disposing it
    public CapturedImage(Texture2D texture, Rectangle area, Size size, IDisposable frame)
    {
        Texture = texture;
        TextureArea = area;
        Size = size;
        this.frame = frame;
    }

    public Bitmap? Bitmap { get; }

    public Texture2D? Texture { get; }

    public Rectangle TextureArea { get; }

    /// <summary>Size after scaling.</summary>
    public Size Size { get; }

    public void Dispose()
    {
        Bitmap?.Dispose();
        Texture?.Dispose();
        frame?.Dispose();
    }
}

/// <summary>Draws parts of textures, scaling them if needed. Must be used from a single thread at the same time.</summary>
internal sealed class GpuPainter : IDisposable
{
    private readonly Device device;
    private readonly Buffer vertexBuffer;
    private readonly VertexShader vertexShader;
    private readonly PixelShader pixelShader;
    private readonly InputLayout inputLayout;
    private readonly SamplerState samplerState;
    private readonly RasterizerState rasterizerState;
    private readonly BlendState transparentBlend;

    [StructLayout(LayoutKind.Sequential)]
    private struct Vertex
    {
        public float X;
        public float Y;
        public float Z;
        public float W;
        public float U;
        public float V;

        public Vertex(float x, float y, float u, float v)
        {
            X = x;
            Y = y;
            Z = 0;
            W = 1;
            U = u;
            V = v;
        }
    }

    public GpuPainter(Device device)
    {
        this.device = device;
        vertexBuffer = new(device, 4 * Utilities.SizeOf<Vertex>(), ResourceUsage.Dynamic, BindFlags.VertexBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);

        byte[] vertexShaderBytecode = ShaderCache.GetShader("rescaleVertexShader");
        vertexShader = new(device, vertexShaderBytecode);
        pixelShader = new(device, ShaderCache.GetShader("rescalePixelShader"));
        inputLayout = new(device, vertexShaderBytecode, new[]
        {
            new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
            new InputElement("TEXCOORD", 0, Format.R32G32_Float, 16, 0)
        });
        samplerState = new(device, new SamplerStateDescription()
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            ComparisonFunction = Comparison.Always,
            MaximumLod = float.MaxValue,
        });
        rasterizerState = new(device, new RasterizerStateDescription() { CullMode = CullMode.None, FillMode = FillMode.Solid });

        // Windows.Graphics.Capture uses premultiplied alpha
        BlendStateDescription blend = new();
        blend.RenderTarget[0] = new RenderTargetBlendDescription(
            true,
            BlendOption.One,
            BlendOption.InverseSourceAlpha,
            BlendOperation.Add,
            BlendOption.One,
            BlendOption.InverseSourceAlpha,
            BlendOperation.Add,
            ColorWriteMaskFlags.All
        );
        transparentBlend = new(device, blend);
    }

    public void Draw(Texture2D source, Rectangle sourceArea, RenderTargetView target, Size targetSize, Rectangle targetArea, bool transparent)
    {
        DeviceContext context = device.ImmediateContext;
        float left = targetArea.Left * 2f / targetSize.Width - 1;
        float right = targetArea.Right * 2f / targetSize.Width - 1;
        float top = 1 - targetArea.Top * 2f / targetSize.Height;
        float bottom = 1 - targetArea.Bottom * 2f / targetSize.Height;
        float width = source.Description.Width;
        float height = source.Description.Height;

        _ = context.MapSubresource(vertexBuffer, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None, out DataStream vertices);
        using (vertices)
        {
            vertices.Write(new Vertex(left, top, sourceArea.Left / width, sourceArea.Top / height));
            vertices.Write(new Vertex(right, top, sourceArea.Right / width, sourceArea.Top / height));
            vertices.Write(new Vertex(left, bottom, sourceArea.Left / width, sourceArea.Bottom / height));
            vertices.Write(new Vertex(right, bottom, sourceArea.Right / width, sourceArea.Bottom / height));
        }
        context.UnmapSubresource(vertexBuffer, 0);

        context.OutputMerger.SetRenderTargets(target);
        context.OutputMerger.SetBlendState(transparent ? transparentBlend : null);
        context.Rasterizer.SetViewport(0, 0, targetSize.Width, targetSize.Height);
        context.Rasterizer.State = rasterizerState;
        context.VertexShader.Set(vertexShader);
        context.PixelShader.Set(pixelShader);
        context.InputAssembler.InputLayout = inputLayout;
        context.InputAssembler.SetVertexBuffers(0, new VertexBufferBinding(vertexBuffer, Utilities.SizeOf<Vertex>(), 0));
        context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleStrip;
        using ShaderResourceView view = new(device, source);
        context.PixelShader.SetShaderResource(0, view);
        context.PixelShader.SetSampler(0, samplerState);
        context.Draw(4, 0);

        // The same texture can be the target of the next operation. Rescaler expects the default blending
        context.PixelShader.SetShaderResource(0, null);
        context.OutputMerger.SetRenderTargets((RenderTargetView?)null);
        context.OutputMerger.SetBlendState(null);
    }

    public void Dispose()
    {
        vertexBuffer.Dispose();
        vertexShader.Dispose();
        pixelShader.Dispose();
        inputLayout.Dispose();
        samplerState.Dispose();
        rasterizerState.Dispose();
        transparentBlend.Dispose();
    }
}

/// <summary>Window where the frames are displayed.</summary>
/// <param name="Window">
/// Handle of the window. It doesn't use the flip model, because then it would be black for the programs that capture it
/// with the old functions of Windows (BitBlt). OBS and Discord can use them.
/// </param>
internal sealed record GpuTarget(IntPtr Window);

/// <summary>Displays frames in a window without moving them out of the video memory.</summary>
internal sealed class GpuWindowOutput : IDisposable
{
    private readonly Device device;
    private readonly SwapChain1 swapChain;
    private RenderTargetView? target;
    private Size size;

    public GpuTarget Target { get; }

    public GpuWindowOutput(Device device, GpuTarget outputTarget, Size size)
    {
        IntPtr window = outputTarget.Window;
        Target = outputTarget;
        this.device = device;
        this.size = size;
        using SharpDX.DXGI.Device2 dxgiDevice = device.QueryInterface<SharpDX.DXGI.Device2>();
        using Adapter adapter = dxgiDevice.Adapter;
        using Factory2 factory = adapter.GetParent<Factory2>();
        SwapChainDescription1 description = new()
        {
            Width = size.Width,
            Height = size.Height,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new(1, 0),
            Usage = Usage.RenderTargetOutput,
            BufferCount = 1,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.Discard,
            AlphaMode = AlphaMode.Unspecified,
        };
        swapChain = new(factory, device, window, ref description);
        factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAll);
    }

    /// <summary>The previous contents are lost, so the entire target must be painted.</summary>
    public RenderTargetView Begin(Size newSize)
    {
        if (newSize != size)
        {
            target?.Dispose();
            target = null;
            device.ImmediateContext.Flush();
            swapChain.ResizeBuffers(1, newSize.Width, newSize.Height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
            size = newSize;
        }
        if (target == null)
        {
            using Texture2D buffer = swapChain.GetBackBuffer<Texture2D>(0);
            target = new(device, buffer);
        }
        return target;
    }

    public void Show()
    {
        // Don't wait for the monitor, the capture thread already controls the framerate
        _ = swapChain.Present(0, PresentFlags.None, default);
    }

    public void Dispose()
    {
        target?.Dispose();
        swapChain.Dispose();
        // The window can't be used again until the old swap chain is really destroyed
        device.ImmediateContext.ClearState();
        device.ImmediateContext.Flush();
    }
}
