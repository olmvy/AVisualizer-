namespace OLMVY.Graphics.Particles;

using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using System;

/// <summary>
/// GPU-instanced particle data. Particle positions/colors are uploaded in a single
/// vertex buffer and drawn with instanced rendering.
/// </summary>
public sealed class ParticleBuffer : IDisposable
{
    private readonly int _vertexBuffer;
    private readonly int _vertexArray;
    private int _instanceCount;
    private bool _disposed;

    public ParticleBuffer(int maxParticles)
    {
        MaxParticles = maxParticles;
        _vertexArray = GL.GenVertexArray();
        _vertexBuffer = GL.GenBuffer();

        GL.BindVertexArray(_vertexArray);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vertexBuffer);
        GL.BufferData(BufferTarget.ArrayBuffer, maxParticles * Particle.Stride, IntPtr.Zero, BufferUsageHint.StreamDraw);

        // position (3 floats), color (3 floats), size (1 float)
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, Particle.Stride, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, Particle.Stride, 12);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 1, VertexAttribPointerType.Float, false, Particle.Stride, 24);

        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    public int MaxParticles { get; }

    public void Update(Particle[] particles, int count)
    {
        _instanceCount = Math.Min(count, MaxParticles);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vertexBuffer);
        unsafe
        {
            fixed (Particle* p = particles)
            {
                GL.BufferData(BufferTarget.ArrayBuffer, _instanceCount * Particle.Stride, (IntPtr)p, BufferUsageHint.StreamDraw);
            }
        }
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    public void Draw()
    {
        if (_instanceCount == 0) return;
        GL.BindVertexArray(_vertexArray);
        GL.DrawArraysInstanced(PrimitiveType.Points, 0, 1, _instanceCount);
        GL.BindVertexArray(0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        GL.DeleteBuffer(_vertexBuffer);
        GL.DeleteVertexArray(_vertexArray);
        _disposed = true;
    }
}

/// <summary>
/// Single particle instance data layout.
/// </summary>
public struct Particle
{
    public const int Stride = 28; // 3+3+1 floats = 7 * 4 bytes
    public Vector3 Position;
    public Vector3 Color;
    public float Size;
}
