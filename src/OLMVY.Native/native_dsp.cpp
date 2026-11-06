// C stub for OLMVY.Native.dll — compiled only when native DSP is needed.
// Currently the main engine uses managed C# FFT. This stub provides the C ABI
// so the app loads without a native binary; methods return error codes if the DLL
// is not present.

#include <stdint.h>
#include <stddef.h>
#include <math.h>
#include <string.h>

#ifdef __cplusplus
extern "C" {
#endif

// Compute magnitude spectrum of `sampleCount` real samples.
// Writes up to `magnitudeCapacity` magnitudes; returns 0 on success, -1 on error.
int olmvy_fft_magnitude(const float* samples, int sampleCount,
                        float* magnitude, int magnitudeCapacity,
                        int* magnitudeWritten)
{
    if (!samples || !magnitude || !magnitudeWritten || sampleCount < 2 || magnitudeCapacity <= 0)
        return -1;

    int n = 1;
    while (n < sampleCount) n <<= 1;
    if (n < 2) { *magnitudeWritten = 0; return 0; }

    float* real = (float*)malloc(n * sizeof(float));
    float* imag = (float*)calloc(n, sizeof(float));
    if (!real || !imag) { free(real); free(imag); return -1; }

    for (int i = 0; i < sampleCount; i++) real[i] = samples[i];
    for (int i = sampleCount; i < n; i++) real[i] = 0;

    // Bit reversal
    int j = 0;
    for (int i = 0; i < n; i++)
    {
        if (i < j) { float t=real[i]; real[i]=real[j]; real[j]=t; t=imag[i]; imag[i]=imag[j]; imag[j]=t; }
        int k = n >> 1;
        while (k <= j) { j -= k; k >>= 1; }
        j += k;
    }

    // Cooley-Tukey
    for (int len = 2; len <= n; len <<= 1)
    {
        float angle = -2.0f * (float)M_PI / len;
        float wReal = 1.0f, wImag = 0.0f;
        float sReal = cosf(angle), sImag = sinf(angle);
        int half = len >> 1;
        for (int i = 0; i < n; i += len)
        {
            for (int j = 0; j < half; j++)
            {
                int k = i + j, l = k + half;
                float tr = wReal * real[l] - wImag * imag[l];
                float ti = wReal * imag[l] + wImag * real[l];
                real[l] = real[k] - tr;
                imag[l] = imag[k] - ti;
                real[k] += tr;
                imag[k] += ti;
                float nwr = wReal * sReal - wImag * sImag;
                wImag = wReal * sImag + wImag * sReal;
                wReal = nwr;
            }
        }
    }

    int written = (n >> 1) + 1;
    if (written > magnitudeCapacity) written = magnitudeCapacity;
    for (int i = 0; i < written; i++)
        magnitude[i] = sqrtf(real[i]*real[i] + imag[i]*imag[i]) / (float)n;
    *magnitudeWritten = written;

    free(real);
    free(imag);
    return 0;
}

void olmvy_free(void* ptr) { free(ptr); }

const char* olmvy_version(void) { return "olmvy-native-stub 1.0.0"; }

#ifdef __cplusplus
}
#endif
