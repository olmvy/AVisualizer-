namespace OLMVY.Graphics.OpenGL;

using OLMVY.Core.Infrastructure;
using OpenTK.Graphics.OpenGL4;
using System;
using System.IO;

/// <summary>
/// Loads and caches GLSL shaders from embedded resources.
/// </summary>
public sealed class ShaderManager : IDisposable
{
    private readonly GlContext _gl;
    private readonly Dictionary<string, int> _programs = new();
    private bool _disposed;

    public ShaderManager(GlContext gl) => _gl = gl;

    public int LoadProgram(string vertexResourceName, string fragmentResourceName)
    {
        string key = $"{vertexResourceName}|{fragmentResourceName}";
        if (_programs.TryGetValue(key, out int existing)) return existing;

        string vertexSrc = LoadResource(vertexResourceName);
        string fragmentSrc = LoadResource(fragmentResourceName);
        int program = _gl.CreateShaderProgram(vertexSrc, fragmentSrc);
        _programs[key] = program;
        return program;
    }

    private static string LoadResource(string resourceName)
    {
        // Embedded shaders are read from the assembly manifest.
        var assembly = typeof(ShaderManager).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
            throw new FileNotFoundException($"Shader resource not found: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Use(int program) => GL.UseProgram(program);

    public void SetUniform(int program, string name, float value)
    {
        int loc = GL.GetUniformLocation(program, name);
        if (loc >= 0) GL.Uniform1(loc, value);
    }

    public void SetUniform(int program, string name, OpenTK.Mathematics.Vector3 value)
    {
        int loc = GL.GetUniformLocation(program, name);
        if (loc >= 0) GL.Uniform3(loc, value);
    }

    public void SetUniform(int program, string name, OpenTK.Mathematics.Matrix4 value)
    {
        int loc = GL.GetUniformLocation(program, name);
        if (loc >= 0) GL.UniformMatrix4(loc, false, ref value);
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var program in _programs.Values) GL.DeleteProgram(program);
        _programs.Clear();
        _disposed = true;
    }
}
