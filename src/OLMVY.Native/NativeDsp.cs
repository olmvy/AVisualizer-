namespace OLMVY.Native;

using System;
using System.Runtime.InteropServices;

/// <summary>
/// Stable C ABI boundary for optional native DSP modules.
/// Only used after profiling identifies a bottleneck. All memory ownership is explicit:
/// the caller allocates input buffers and receives output via out-parameters; native code
/// never allocates memory the caller must free unless documented via NativeFree.
/// </summary>
public static class NativeDsp
{
    /// <summary>Compute FFT magnitude spectrum (native). Output buffer must hold at least n/2+1 floats.</summary>
    [DllImport("OLMVY.Native.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "olmvy_fft_magnitude")]
    public static extern int FftMagnitude(
        IntPtr samples, int sampleCount,
        IntPtr magnitude, int magnitudeCapacity,
        out int magnitudeWritten);

    /// <summary>Release a buffer previously allocated by native code.</summary>
    [DllImport("OLMVY.Native.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "olmvy_free")]
    public static extern void NativeFree(IntPtr ptr);

    /// <summary>Returns the native module version string (caller must free via NativeFree).</summary>
    [DllImport("OLMVY.Native.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "olmvy_version")]
    public static extern IntPtr Version();
}
