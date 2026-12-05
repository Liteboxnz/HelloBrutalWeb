using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using Brutal.Numerics;
using Brutal.WebGpuApi;

static class CubeRenderer
{
    const int UniformBytes = 128;

    static Instance? _instance;
    static Surface? _surface;
    static Adapter? _adapter;
    static Device? _device;
    static Queue? _queue;
    static string? _error;
    static bool _ready;
    static bool _failed;
    static bool _announced;
    static WGPUTextureFormat _format;
    static int _width = 1;
    static int _height = 1;
    static int _configuredWidth;
    static int _configuredHeight;
    static float _angle;

    static GpuBuffer? _uniforms;
    static GpuBuffer? _vertices;
    static GpuBuffer? _indices;
    static ulong _vertexBytes;
    static ulong _indexBytes;
    static uint _indexCount;
    static BindGroupLayout? _layout;
    static PipelineLayout? _pipelineLayout;
    static BindGroup? _group;
    static RenderPipeline? _pipeline;
    static readonly float[] Uniforms = new float[32];

    static CommandEncoder? _encoder;
    static RenderPassEncoder? _pass;
    static Texture? _color;
    static TextureView? _colorView;
    static Texture? _depth;
    static TextureView? _depthView;

    public static void Start()
    {
        if (_instance is not null || _failed)
            return;

        _instance = Instance.Create();
        _surface = Surface.FromCanvas(_instance, "#canvas");
        var options = new WGPURequestAdapterOptions { CompatibleSurface = _surface.Handle };
        _instance.RequestAdapter(
            adapter =>
            {
                if (adapter is null)
                {
                    _error ??= "No WebGPU adapter.";
                    return;
                }

                _adapter = adapter;
                adapter.RequestDevice(_instance, device => _device = device, message => _error ??= message);
            },
            onError: message => _error ??= message,
            options: options);
    }

    public static void Frame(int width, int height, float dt)
    {
        if (_failed)
            return;

        _instance?.ProcessEvents();
        if (_error is not null)
        {
            Fail(_error);
            return;
        }

        if (_device is not null && !_ready)
        {
            try
            {
                CreateResources();
                _ready = true;
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
                return;
            }
        }

        var deviceError = _device?.LastError;
        if (!string.IsNullOrEmpty(deviceError))
        {
            Fail(deviceError);
            return;
        }

        if (!_ready)
            return;

        _angle += dt;
        Draw(width, height);
    }

    static void Draw(int width, int height)
    {
        EndPass();
        if (_device is null || _queue is null || _surface is null || _pipeline is null || _group is null)
            return;

        _width = Math.Max(width, 1);
        _height = Math.Max(height, 1);

        try
        {
            EnsureDepth();
            if (_configuredWidth != _width || _configuredHeight != _height)
            {
                _surface.Configure(_device, _format, (uint)_width, (uint)_height);
                _configuredWidth = _width;
                _configuredHeight = _height;
            }

            _color = _surface.Acquire();
            _colorView = _color.CreateView();
            _encoder = _device.CreateCommandEncoder();
            var color = new WGPURenderPassColorAttachment
            {
                View = _colorView.Handle,
                LoadOp = WGPULoadOp.Clear,
                StoreOp = WGPUStoreOp.Store,
                ClearValue = new WGPUColor { R = 0.07, G = 0.08, B = 0.1, A = 1 },
            };
            var depth = new WGPURenderPassDepthStencilAttachment
            {
                View = _depthView!.Handle,
                DepthLoadOp = WGPULoadOp.Clear,
                DepthStoreOp = WGPUStoreOp.Store,
                DepthClearValue = 1f,
            };
            _pass = BeginPass(_encoder, color, depth);
            WebGpu.PInvoke.wgpuRenderPassEncoderSetViewport(_pass.Handle, 0, 0, _width, _height, 0, 1);

            WriteUniforms();
            _pass.SetPipeline(_pipeline);
            _pass.SetBindGroup(0, _group);
            _pass.SetVertexBuffer(0, _vertices!, 0, _vertexBytes);
            WebGpu.PInvoke.wgpuRenderPassEncoderSetIndexBuffer(_pass.Handle, _indices!.Handle, WGPUIndexFormat.Uint32, 0, _indexBytes);
            WebGpu.PInvoke.wgpuRenderPassEncoderDrawIndexed(_pass.Handle, _indexCount, 1, 0, 0, 0);
            EndFrame();
        }
        catch (Exception ex)
        {
            EndPass();
            Fail(ex.Message);
        }
    }

    static void WriteUniforms()
    {
        var aspect = _width / (float)_height;
        var world = float4x4.CreateRotationX(0.45f) * float4x4.CreateRotationY(_angle);
        var view = float4x4.CreateLookAt(new float3(1.8f, 1.35f, 2.6f), default, new float3(0f, 1f, 0f));
        var projection = float4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, aspect, 0.1f, 100f);
        WriteMatrix(Uniforms.AsSpan(0), view * projection);
        WriteMatrix(Uniforms.AsSpan(16), world);
        _queue!.WriteBuffer(_uniforms!, 0, MemoryMarshal.AsBytes(Uniforms.AsSpan()));
    }

    static void WriteMatrix(Span<float> destination, float4x4 matrix)
    {
        WriteRow(destination, 0, matrix.X);
        WriteRow(destination, 4, matrix.Y);
        WriteRow(destination, 8, matrix.Z);
        WriteRow(destination, 12, matrix.W);
    }

    static void WriteRow(Span<float> destination, int offset, float4 row)
    {
        destination[offset] = row.X;
        destination[offset + 1] = row.Y;
        destination[offset + 2] = row.Z;
        destination[offset + 3] = row.W;
    }

    static void CreateResources()
    {
        var device = _device ?? throw new InvalidOperationException("WebGPU device is not ready.");
        var surface = _surface ?? throw new InvalidOperationException("WebGPU surface is not ready.");
        var adapter = _adapter ?? throw new InvalidOperationException("WebGPU adapter is not ready.");
        _queue = device.Queue;
        _format = PreferredFormat(surface, adapter);

        _uniforms = device.CreateBuffer(WGPUBufferUsage.CopyDst | WGPUBufferUsage.Uniform, 256);
        UploadCube(device);
        CreatePipeline(device);
    }

    static unsafe void CreatePipeline(Device device)
    {
        var entry = new WGPUBindGroupLayoutEntry
        {
            Binding = 0,
            Visibility = WGPUShaderStage.Vertex | WGPUShaderStage.Fragment,
            Buffer = new WGPUBufferBindingLayout
            {
                Type = WGPUBufferBindingType.Uniform,
                MinBindingSize = UniformBytes,
            },
        };
        _layout = device.CreateBindGroupLayout(new WGPUBindGroupLayoutDescriptor
        {
            EntryCount = 1,
            Entries = &entry,
        });

        var layout = _layout.Handle;
        _pipelineLayout = device.CreatePipelineLayout(new WGPUPipelineLayoutDescriptor
        {
            BindGroupLayoutCount = 1,
            BindGroupLayouts = &layout,
        });

        var binding = new WGPUBindGroupEntry
        {
            Binding = 0,
            Buffer = _uniforms!.Handle,
            Size = UniformBytes,
        };
        _group = device.CreateBindGroup(new WGPUBindGroupDescriptor
        {
            Layout = _layout.Handle,
            EntryCount = 1,
            Entries = &binding,
        });

        using var shader = device.CreateShaderModule(Shader());
        var attributes = stackalloc WGPUVertexAttribute[3];
        attributes[0] = new WGPUVertexAttribute { Format = WGPUVertexFormat.Float32x3, Offset = 0, ShaderLocation = 0 };
        attributes[1] = new WGPUVertexAttribute { Format = WGPUVertexFormat.Float32x3, Offset = 12, ShaderLocation = 1 };
        attributes[2] = new WGPUVertexAttribute { Format = WGPUVertexFormat.Float32x3, Offset = 24, ShaderLocation = 2 };
        var vertices = new WGPUVertexBufferLayout
        {
            ArrayStride = 36,
            StepMode = WGPUVertexStepMode.Vertex,
            AttributeCount = 3,
            Attributes = attributes,
        };
        using var vs = new Utf8("vs");
        using var fs = new Utf8("fs");
        var target = new WGPUColorTargetState { Format = _format, WriteMask = WGPUColorWriteMask.All };
        var fragment = new WGPUFragmentState
        {
            Module = shader.Handle,
            EntryPoint = fs.View,
            TargetCount = 1,
            Targets = &target,
        };
        var depth = new WGPUDepthStencilState
        {
            Format = WGPUTextureFormat.Depth24Plus,
            DepthWriteEnabled = WGPUOptionalBool.True,
            DepthCompare = WGPUCompareFunction.Less,
        };
        _pipeline = device.CreateRenderPipeline(new WGPURenderPipelineDescriptor
        {
            Layout = _pipelineLayout.Handle,
            Vertex = new WGPUVertexState
            {
                Module = shader.Handle,
                EntryPoint = vs.View,
                BufferCount = 1,
                Buffers = &vertices,
            },
            Primitive = new WGPUPrimitiveState
            {
                Topology = WGPUPrimitiveTopology.TriangleList,
                FrontFace = WGPUFrontFace.CCW,
                CullMode = WGPUCullMode.Back,
            },
            DepthStencil = &depth,
            Multisample = new WGPUMultisampleState(),
            Fragment = &fragment,
        });
    }

    static void UploadCube(Device device)
    {
        var vertices = new List<float>();
        var indices = new List<uint>();
        AddFace(vertices, indices, new float3(1, 0, 0), new float3(0, 0, -1), new float3(0, 1, 0), new float3(0.86f, 0.27f, 0.22f));
        AddFace(vertices, indices, new float3(-1, 0, 0), new float3(0, 0, 1), new float3(0, 1, 0), new float3(0.93f, 0.55f, 0.24f));
        AddFace(vertices, indices, new float3(0, 1, 0), new float3(1, 0, 0), new float3(0, 0, -1), new float3(0.93f, 0.9f, 0.82f));
        AddFace(vertices, indices, new float3(0, -1, 0), new float3(1, 0, 0), new float3(0, 0, 1), new float3(0.45f, 0.42f, 0.38f));
        AddFace(vertices, indices, new float3(0, 0, 1), new float3(1, 0, 0), new float3(0, 1, 0), new float3(0.29f, 0.56f, 0.85f));
        AddFace(vertices, indices, new float3(0, 0, -1), new float3(-1, 0, 0), new float3(0, 1, 0), new float3(0.24f, 0.62f, 0.45f));

        var vertexBytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(vertices)).ToArray();
        var indexBytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(indices)).ToArray();
        _vertexBytes = (ulong)vertexBytes.Length;
        _indexBytes = (ulong)indexBytes.Length;
        _indexCount = (uint)indices.Count;
        _vertices = device.CreateBuffer(WGPUBufferUsage.CopyDst | WGPUBufferUsage.Vertex, _vertexBytes);
        _indices = device.CreateBuffer(WGPUBufferUsage.CopyDst | WGPUBufferUsage.Index, _indexBytes);
        _queue!.WriteBuffer(_vertices, 0, vertexBytes);
        _queue.WriteBuffer(_indices, 0, indexBytes);
    }

    static void AddFace(List<float> vertices, List<uint> indices, float3 normal, float3 tangent, float3 bitangent, float3 color)
    {
        var start = (uint)(vertices.Count / 9);
        var center = normal * 0.5f;
        AddVertex(vertices, center + (-tangent - bitangent) * 0.5f, normal, color);
        AddVertex(vertices, center + (tangent - bitangent) * 0.5f, normal, color);
        AddVertex(vertices, center + (tangent + bitangent) * 0.5f, normal, color);
        AddVertex(vertices, center + (-tangent + bitangent) * 0.5f, normal, color);
        indices.Add(start);
        indices.Add(start + 1);
        indices.Add(start + 2);
        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 3);
    }

    static void AddVertex(List<float> vertices, float3 position, float3 normal, float3 color)
    {
        vertices.Add(position.X);
        vertices.Add(position.Y);
        vertices.Add(position.Z);
        vertices.Add(normal.X);
        vertices.Add(normal.Y);
        vertices.Add(normal.Z);
        vertices.Add(color.X);
        vertices.Add(color.Y);
        vertices.Add(color.Z);
    }

    static void EnsureDepth()
    {
        if (_depth is not null && _configuredWidth == _width && _configuredHeight == _height)
            return;

        _depthView?.Dispose();
        _depth?.Dispose();
        _depth = _device!.CreateTexture(new WGPUTextureDescriptor
        {
            Usage = WGPUTextureUsage.RenderAttachment,
            Dimension = WGPUTextureDimension._2D,
            Size = new WGPUExtent3D { Width = (uint)_width, Height = (uint)_height, DepthOrArrayLayers = 1 },
            Format = WGPUTextureFormat.Depth24Plus,
            MipLevelCount = 1,
            SampleCount = 1,
        });
        _depthView = _depth.CreateView(new WGPUTextureViewDescriptor { Aspect = WGPUTextureAspect.DepthOnly });
    }

    static unsafe WGPUTextureFormat PreferredFormat(Surface surface, Adapter adapter)
    {
        var capabilities = new WGPUSurfaceCapabilities();
        var status = WebGpu.PInvoke.wgpuSurfaceGetCapabilities(surface.Handle, adapter.Handle, &capabilities);
        try
        {
            WebGpuException.ThrowIfError(status, "wgpuSurfaceGetCapabilities");
            return capabilities.FormatCount > 0 ? capabilities.Formats[0] : WGPUTextureFormat.BGRA8Unorm;
        }
        finally
        {
            WebGpu.PInvoke.wgpuSurfaceCapabilitiesFreeMembers(capabilities);
        }
    }

    static unsafe RenderPassEncoder BeginPass(CommandEncoder encoder, WGPURenderPassColorAttachment color, WGPURenderPassDepthStencilAttachment depth)
    {
        var descriptor = new WGPURenderPassDescriptor
        {
            ColorAttachmentCount = 1,
            ColorAttachments = &color,
            DepthStencilAttachment = &depth,
        };
        return encoder.BeginRenderPass(descriptor);
    }

    static void EndFrame()
    {
        if (_pass is null || _encoder is null || _queue is null || _surface is null)
        {
            EndPass();
            return;
        }

        _pass.End();
        _pass.Dispose();
        _pass = null;
        var encoder = _encoder;
        _encoder = null;
        var commands = encoder.Finish();
        encoder.Dispose();
        _queue.Submit([commands.Handle]);
        _surface.Present();
        commands.Dispose();
        _colorView?.Dispose();
        _color?.Dispose();
        _colorView = null;
        _color = null;

        if (_announced)
            return;

        _announced = true;
        WebHost.Ready();
    }

    static void EndPass()
    {
        _pass?.Dispose();
        _pass = null;
        _encoder?.Dispose();
        _encoder = null;
        _colorView?.Dispose();
        _color?.Dispose();
        _colorView = null;
        _color = null;
    }

    static void Fail(string message)
    {
        if (_failed && _error == message)
            return;

        _failed = true;
        _error = message;
        _ready = false;
        Console.WriteLine(message);
        WebHost.Status(message);
    }

    static string Shader()
    {
        using var stream = typeof(CubeRenderer).Assembly.GetManifestResourceStream("Cube.wgsl")
            ?? throw new InvalidOperationException("Cube.wgsl is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

static partial class WebHost
{
    [JSImport("host.ready", "main.js")]
    public static partial void Ready();

    [JSImport("host.status", "main.js")]
    public static partial void Status(string text);
}
