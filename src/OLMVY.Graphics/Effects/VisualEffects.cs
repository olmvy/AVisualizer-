namespace OLMVY.Graphics.Effects;

using OLMVY.Core.Audio;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Visualization;
using OLMVY.Graphics.Camera;
using OLMVY.Graphics.Particles;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using System;

/// <summary>
/// Effect 01: Radial Spectrum — circular frequency spectrum driven by audio bands.
/// </summary>
public sealed class RadialSpectrumEffect : IVisualEffect
{
    private readonly ILoggerAdapter _logger;
    private int _program;
    private int _vao;
    private int _vbo;
    private int _locResolution;
    private int _locTime;
    private int _locBass;
    private int _locTreble;
    private EffectConfig _config = new();
    private bool _initialized;
    private bool _disposed;
    private double _time;
    private AudioFrame _currentFrame = AudioFrame.Empty;

    public RadialSpectrumEffect(ILoggerAdapter logger) => _logger = logger;

    public void Initialize(object glContext)
    {
        if (_initialized) return;

        string vertexSource = @"
#version 330 core
layout(location = 0) in vec2 position;
uniform vec2 resolution;
uniform float time;
uniform float bass;
uniform float treble;
out vec2 vUv;
void main(){
    vUv = position * 0.5 + 0.5;
    float angle = atan(vUv.y - 0.5, vUv.x - 0.5);
    float radius = length(vUv - 0.5) * 2.0;
    float bassMod = sin(angle * 8.0 + time) * bass * 0.3;
    float trebleMod = sin(angle * 16.0 + time * 2.0) * treble * 0.1;
    float r = radius + bassMod + trebleMod;
    gl_Position = vec4(vUv.x * 2.0 - 1.0, vUv.y * 2.0 - 1.0, 0.0, 1.0);
}";

        string fragmentSource = @"
#version 330 core
in vec2 vUv;
uniform vec2 resolution;
uniform float time;
uniform vec3 color;
out vec4 fragColor;
void main(){
    float dist = length(vUv - 0.5);
    float ring = smoothstep(0.45, 0.55, dist);
    float pulse = sin(time * 5.0) * 0.5 + 0.5;
    vec3 col = mix(color, color * 0.3, ring);
    fragColor = vec4(col * (0.5 + pulse * 0.5), 1.0);
}";

        _program = CompileProgram(vertexSource, fragmentSource);

        float[] vertices = new float[] { -1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f };
        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), 0);
        GL.BindVertexArray(0);

        _locResolution = GL.GetUniformLocation(_program, "resolution");
        _locTime = GL.GetUniformLocation(_program, "time");
        _locBass = GL.GetUniformLocation(_program, "bass");
        _locTreble = GL.GetUniformLocation(_program, "treble");

        _initialized = true;
    }

    public void Update(AudioFrame audioFrame, float deltaSeconds)
    {
        _currentFrame = audioFrame;
        _time += deltaSeconds;
    }

    public void Render(object glContext, int width, int height)
    {
        if (!_initialized) return;
        GL.UseProgram(_program);
        GL.Uniform2(_locResolution, width, height);
        GL.Uniform1(_locTime, (float)_time);
        GL.Uniform1(_locBass, _currentFrame.Bass * _config.Sensitivity);
        GL.Uniform1(_locTreble, _currentFrame.Treble * _config.Sensitivity);
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        GL.BindVertexArray(0);
    }

    public void Resize(int width, int height)
    {
        GL.Viewport(0, 0, width, height);
    }

    public void Configure(EffectConfig config) => _config = config;

    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteBuffer(_vbo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_program);
        _disposed = true;
    }

    private static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetProgramInfoLog(program);
            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {info}");
        }
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Shader compile failed ({type}): {info}");
        }
        return shader;
    }
}

/// <summary>
/// Effect 02: 3D Particle System — GPU instanced particles reacting to audio.
/// </summary>
public sealed class ParticleEffect : IVisualEffect
{
    private readonly ILoggerAdapter _logger;
    private ParticleBuffer? _particleBuffer;
    private int _program;
    private int _locMvp;
    private int _locTime;
    private int _locBass;
    private int _locTreble;
    private EffectConfig _config = new();
    private bool _initialized;
    private bool _disposed;
    private Particle[] _particles = Array.Empty<Particle>();
    private readonly Random _random = new();
    private double _time;
    private AudioFrame _currentFrame = AudioFrame.Empty;

    public ParticleEffect(ILoggerAdapter logger) => _logger = logger;

    public void Initialize(object glContext)
    {
        if (_initialized) return;

        string vertexSource = @"
#version 330 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec3 color;
layout(location = 2) in float size;
uniform mat4 mvp;
uniform float time;
uniform float bass;
uniform float treble;
out vec3 vColor;
out float vSize;
void main(){
    float z = position.z + time * 0.5;
    float bassPulse = sin(time * 3.0 + position.x) * bass * 0.5;
    vec3 pos = position + vec3(0, 0, bassPulse);
    gl_Position = mvp * vec4(pos, 1.0);
    vColor = color;
    vSize = size * (1.0 + treble);
}";

        string fragmentSource = @"
#version 330 core
in vec3 vColor;
in float vSize;
out vec4 fragColor;
void main(){
    float dist = length(gl_PointCoord - 0.5);
    float alpha = smoothstep(0.5, 0.0, dist);
    fragColor = vec4(vColor, alpha * 0.8);
}";

        _program = CompileProgram(vertexSource, fragmentSource);

        int maxParticles = Math.Max(100, (int)(5000 * _config.ParticleDensity));
        _particleBuffer = new ParticleBuffer(maxParticles);
        _particles = new Particle[maxParticles];
        for (int i = 0; i < maxParticles; i++)
            _particles[i] = RandomParticle();

        _locMvp = GL.GetUniformLocation(_program, "mvp");
        _locTime = GL.GetUniformLocation(_program, "time");
        _locBass = GL.GetUniformLocation(_program, "bass");
        _locTreble = GL.GetUniformLocation(_program, "treble");

        _initialized = true;
    }

    public void Update(AudioFrame audioFrame, float deltaSeconds)
    {
        if (_particleBuffer == null) return;
        _currentFrame = audioFrame;
        _time += deltaSeconds;
        float bass = _currentFrame.Bass * _config.BassResponse;
        float treble = _currentFrame.Treble * _config.TrebleResponse;
        bool beat = _currentFrame.IsBeat;

        for (int i = 0; i < _particles.Length; i++)
        {
            var p = _particles[i];
            p.Position.X += (float)(_random.NextDouble() - 0.5) * 0.01f * _config.Speed;
            p.Position.Y += (float)(_random.NextDouble() - 0.5) * 0.01f * _config.Speed;
            if (beat) p.Position.Z += bass * 0.3f;
            p.Position.Z -= 0.02f * _config.Speed;
            if (p.Position.Z < -15) p.Position = RandomParticle().Position;
            _particles[i] = p;
        }
        _particleBuffer.Update(_particles, _particles.Length);
    }

    public void Render(object glContext, int width, int height)
    {
        if (_particleBuffer == null || !_initialized) return;
        GL.UseProgram(_program);

        var camera = new Camera3D();
        float aspect = width / (float)Math.Max(1, height);
        Matrix4 mvp = camera.GetProjectionMatrix(aspect) * camera.GetViewMatrix();

        GL.UniformMatrix4(_locMvp, false, ref mvp);
        GL.Uniform1(_locTime, (float)_time);
        GL.Uniform1(_locBass, _currentFrame.Bass * _config.BassResponse);
        GL.Uniform1(_locTreble, _currentFrame.Treble * _config.TrebleResponse);

        GL.PointSize(_config.ParticleDensity * 2f);
        GL.Enable(EnableCap.Blend);
        _particleBuffer.Draw();
    }

    public void Resize(int width, int height) { }

    public void Configure(EffectConfig config) => _config = config;

    public void Dispose()
    {
        if (_disposed) return;
        _particleBuffer?.Dispose();
        GL.DeleteProgram(_program);
        _disposed = true;
    }

    private Particle RandomParticle()
    {
        return new Particle
        {
            Position = new Vector3(
                (float)(_random.NextDouble() * 2 - 1),
                (float)(_random.NextDouble() * 2 - 1),
                (float)(_random.NextDouble() * 20 - 10)),
            Color = new Vector3(0.5f, 0.5f, 1f),
            Size = 2f,
        };
    }

    private static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetProgramInfoLog(program);
            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {info}");
        }
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Shader compile failed ({type}): {info}");
        }
        return shader;
    }
}

/// <summary>
/// Effect 03: Fluid Waves — fullscreen procedural GLSL fluid distortion.
/// </summary>
public sealed class FluidWavesEffect : IVisualEffect
{
    private int _program;
    private int _vao;
    private int _vbo;
    private int _locResolution;
    private int _locTime;
    private int _locBass;
    private EffectConfig _config = new();
    private bool _initialized;
    private bool _disposed;
    private double _time;
    private AudioFrame _currentFrame = AudioFrame.Empty;

    public void Initialize(object glContext)
    {
        if (_initialized) return;

        string vertexSource = @"
#version 330 core
layout(location = 0) in vec2 position;
void main(){
    gl_Position = vec4(position, 0.0, 1.0);
}";

        string fragmentSource = @"
#version 330 core
uniform vec2 resolution;
uniform float time;
uniform float bass;
out vec4 fragColor;
void main(){
    vec2 uv = gl_FragCoord.xy / resolution;
    float wave1 = sin(uv.x * 8.0 + time * 2.0 + sin(uv.y * 4.0 + time)) * 0.5;
    float wave2 = cos(uv.y * 6.0 + time * 1.5 + cos(uv.x * 5.0 + time)) * 0.5;
    float bassMod = sin(time * 4.0 + uv.x * 10.0) * bass * 0.3;
    float color = (wave1 + wave2 + bassMod + 1.5) / 3.0;
    vec3 col = vec3(0.2 + color * 0.3, 0.4 + color * 0.4, 0.8 + color * 0.2);
    fragColor = vec4(col, 1.0);
}";

        _program = CompileProgram(vertexSource, fragmentSource);

        float[] vertices = new float[] { -1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f };
        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), 0);
        GL.BindVertexArray(0);

        _locResolution = GL.GetUniformLocation(_program, "resolution");
        _locTime = GL.GetUniformLocation(_program, "time");
        _locBass = GL.GetUniformLocation(_program, "bass");

        _initialized = true;
    }

    public void Update(AudioFrame audioFrame, float deltaSeconds)
    {
        _currentFrame = audioFrame;
        _time += deltaSeconds;
    }

    public void Render(object glContext, int width, int height)
    {
        if (!_initialized) return;
        GL.UseProgram(_program);
        GL.Uniform2(_locResolution, width, height);
        GL.Uniform1(_locTime, (float)_time);
        GL.Uniform1(_locBass, _currentFrame.Bass * _config.Sensitivity);
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        GL.BindVertexArray(0);
    }

    public void Resize(int width, int height) => GL.Viewport(0, 0, width, height);

    public void Configure(EffectConfig config) => _config = config;

    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteBuffer(_vbo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_program);
        _disposed = true;
    }

    private static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetProgramInfoLog(program);
            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {info}");
        }
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Shader compile failed ({type}): {info}");
        }
        return shader;
    }
}

/// <summary>
/// Effect 04: 3D Audio Tunnel — procedural tunnel with beat pulses.
/// </summary>
public sealed class TunnelEffect : IVisualEffect
{
    private int _program;
    private int _vao;
    private int _vbo;
    private int _locMvp;
    private int _locTime;
    private int _locBass;
    private int _locTunnelOffset;
    private EffectConfig _config = new();
    private bool _initialized;
    private bool _disposed;
    private double _time;
    private float _tunnelOffset;
    private AudioFrame _currentFrame = AudioFrame.Empty;

    public void Initialize(object glContext)
    {
        if (_initialized) return;

        string vertexSource = @"
#version 330 core
layout(location = 0) in vec2 position;
uniform mat4 mvp;
uniform float time;
uniform float bass;
uniform float tunnelOffset;
void main(){
    float seg = floor(position.x * 4.0 + 4.0);
    float angle = seg * 1.5708 + time * 0.5;
    float r = 1.0 + sin(time * 3.0 + seg) * bass * 0.5;
    vec3 pos = vec3(cos(angle) * r, sin(angle) * r, position.y * 10.0 - 5.0 + tunnelOffset);
    gl_Position = mvp * vec4(pos, 1.0);
}";

        string fragmentSource = @"
#version 330 core
uniform float time;
uniform float bass;
out vec4 fragColor;
void main(){
    float c = cos(time * 2.0) * 0.5 + 0.5;
    vec3 col = vec3(c * bass, 0.2, 0.8 + c * 0.2);
    fragColor = vec4(col, 1.0);
}";

        _program = CompileProgram(vertexSource, fragmentSource);

        float[] vertices = new float[] { -1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f };
        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), 0);
        GL.BindVertexArray(0);

        _locMvp = GL.GetUniformLocation(_program, "mvp");
        _locTime = GL.GetUniformLocation(_program, "time");
        _locBass = GL.GetUniformLocation(_program, "bass");
        _locTunnelOffset = GL.GetUniformLocation(_program, "tunnelOffset");

        _initialized = true;
    }

    public void Update(AudioFrame audioFrame, float deltaSeconds)
    {
        _currentFrame = audioFrame;
        _time += deltaSeconds;
        _tunnelOffset += (float)(deltaSeconds * _config.Speed);
        if (_currentFrame.IsBeat) _tunnelOffset += _currentFrame.Bass * 0.5f;
        if (_tunnelOffset > 20f) _tunnelOffset -= 20f;
    }

    public void Render(object glContext, int width, int height)
    {
        if (!_initialized) return;
        GL.UseProgram(_program);

        var camera = new Camera3D { Position = new Vector3(0, 0, 5), Target = Vector3.Zero };
        float aspect = width / (float)Math.Max(1, height);
        Matrix4 mvp = camera.GetProjectionMatrix(aspect) * camera.GetViewMatrix();

        GL.UniformMatrix4(_locMvp, false, ref mvp);
        GL.Uniform1(_locTime, (float)_time);
        GL.Uniform1(_locBass, _currentFrame.Bass);
        GL.Uniform1(_locTunnelOffset, _tunnelOffset);

        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        GL.BindVertexArray(0);
    }

    public void Resize(int width, int height) => GL.Viewport(0, 0, width, height);

    public void Configure(EffectConfig config) => _config = config;

    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteBuffer(_vbo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_program);
        _disposed = true;
    }

    private static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetProgramInfoLog(program);
            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {info}");
        }
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Shader compile failed ({type}): {info}");
        }
        return shader;
    }
}

/// <summary>
/// Effect 05: Waveform Visualizer — renders actual waveform data.
/// </summary>
public sealed class WaveformEffect : IVisualEffect
{
    private int _program;
    private int _vao;
    private int _vbo;
    private int _locColor;
    private EffectConfig _config = new();
    private bool _initialized;
    private bool _disposed;
    private float[] _waveform = Array.Empty<float>();

    public void Initialize(object glContext)
    {
        if (_initialized) return;

        string vertexSource = @"
#version 330 core
layout(location = 0) in vec2 position;
uniform vec3 color;
void main(){
    gl_Position = vec4(position, 0.0, 1.0);
}";

        string fragmentSource = @"
#version 330 core
uniform vec3 color;
out vec4 fragColor;
void main(){
    fragColor = vec4(color, 1.0);
}";

        _program = CompileProgram(vertexSource, fragmentSource);

        _vao = GL.GenVertexArray();
        _vbo = GL.GenBuffer();
        GL.BindVertexArray(_vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), 0);
        GL.BindVertexArray(0);

        _locColor = GL.GetUniformLocation(_program, "color");

        _initialized = true;
    }

    public void Update(AudioFrame audioFrame, float deltaSeconds)
    {
        _waveform = audioFrame.Waveform.Length > 0 ? audioFrame.Waveform : Array.Empty<float>();
        if (_waveform.Length == 0) return;
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        float[] verts = new float[_waveform.Length * 2];
        for (int i = 0; i < _waveform.Length; i++)
        {
            verts[i * 2] = -1f + 2f * i / MathF.Max(1, _waveform.Length - 1);
            verts[i * 2 + 1] = _waveform[i] * _config.Sensitivity;
        }
        GL.BufferData(BufferTarget.ArrayBuffer, verts.Length * sizeof(float), verts, BufferUsageHint.StreamDraw);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    public void Render(object glContext, int width, int height)
    {
        if (!_initialized || _waveform.Length == 0) return;
        GL.UseProgram(_program);
        GL.Uniform3(
            _locColor,
            _config.Color.X,
            _config.Color.Y,
            _config.Color.Z
        );
        GL.BindVertexArray(_vao);
        GL.DrawArrays(PrimitiveType.LineStrip, 0, _waveform.Length);
        GL.BindVertexArray(0);
    }

    public void Resize(int width, int height) => GL.Viewport(0, 0, width, height);

    public void Configure(EffectConfig config) => _config = config;

    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteBuffer(_vbo);
        GL.DeleteVertexArray(_vao);
        GL.DeleteProgram(_program);
        _disposed = true;
    }

    private static int CompileProgram(string vertexSource, string fragmentSource)
    {
        int vertex = CompileShader(ShaderType.VertexShader, vertexSource);
        int fragment = CompileShader(ShaderType.FragmentShader, fragmentSource);
        int program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetProgramInfoLog(program);
            GL.DeleteShader(vertex);
            GL.DeleteShader(fragment);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {info}");
        }
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        return program;
    }

    private static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
        {
            string info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Shader compile failed ({type}): {info}");
        }
        return shader;
    }
}
