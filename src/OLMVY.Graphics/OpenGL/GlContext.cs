namespace OLMVY.Graphics.OpenGL;

using OpenTK.Graphics.OpenGL4;
using System;

/// <summary>
/// Manages OpenGL 3.3+ core context information and shader program lifecycle.
///
/// Context Ownership Strategy:
/// The OpenGL context is owned by OpenTK.Wpf's GlWpfControl. GlWpfControl makes the
/// context current automatically on its render thread during the Render event.
/// GlContext.MakeCurrent() is a no-op because the control already handles context
/// currentness. All OpenGL calls (shader compilation, buffer creation, rendering,
/// resource disposal) must occur from within the GlWpfControl.Render event handler
/// or from methods synchronously called from that handler.
///
/// This class does not create or destroy the OpenGL context itself; it only tracks
/// the requested OpenGL version and provides shader program management.
/// </summary>
public sealed class GlContext : IDisposable
{
    private bool _disposed;

    public GlContext(int major = 3, int minor = 3)
    {
        MajorVersion = major;
        MinorVersion = minor;
    }

    public int MajorVersion { get; }
    public int MinorVersion { get; }

    /// <summary>
    /// Makes the OpenGL context current on the calling thread.
    ///
    /// IMPORTANT: With GlWpfControl, the context is already current during Render
    /// events. This method is intentionally a no-op because OpenTK.Wpf manages
    /// context currentness internally. Do not call MakeCurrent() from threads other
    /// than the GlWpfControl render thread.
    /// </summary>
    public void MakeCurrent()
    {
        // With GlWpfControl, the context is current during the Render event handler.
        // OpenTK.Wpf handles wglMakeCurrent internally. No explicit action needed.
        // GL calls are valid only within the control's render context.
    }

    public int CreateShaderProgram(string vertexSource, string fragmentSource)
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
        GL.DetachShader(program, vertex);
        GL.DetachShader(program, fragment);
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

    public void DeleteProgram(int program) => GL.DeleteProgram(program);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
