# AUDIO ENGINE — OLMVY VISUALIZER

## Overview

The audio engine handles capture, playback, decoding, analysis, and synchronization. It is built around a shared `AudioFrame` contract and runs entirely off the UI thread.

## Architecture

```
Audio Source (File / WASAPI Loopback)
        |
        v
Decoder / Capture --> Ring Buffer --> DSP Pipeline --> AudioFrame
                                          |
                                          v
                                  Visual Effects / Export Pipeline
```

## Components

### OLMVY.Audio.Decoding
- `FfmpegDecoder` — FFmpeg-backed decoder that converts MP3, WAV, FLAC, OGG, M4A, AAC to IEEE float PCM at 44.1 kHz stereo.
- `RawPcmWaveStream` — reads decoded raw PCM into a `WaveStream` for NAudio playback.
- Decoded PCM is shared by playback and analysis without re-decoding.

### OLMVY.Audio.Playback
- `WasapiPlaybackEngine` — WASAPI shared-mode playback with play/pause/stop/seek/volume.
- Pulls audio frames for analysis during playback.

### OLMVY.Audio.Capture
- `WasapiLoopbackCapture` — Windows WASAPI loopback capture of system output.
- `AudioDeviceService` — enumerates output devices and selects a loopback device.
- Runs on a dedicated capture thread; never blocks UI or render threads.
- Handles device disconnection and silence gracefully.

### OLMVY.Audio.DSP
- `Fft` — radix-2 FFT magnitude spectrum.
- `WindowFunctions.ApplyHann` — Hann window.
- `FrequencyBandAnalyzer` — maps FFT bins to 6 configurable bands (sub-bass to treble).
- `AmplitudeAnalyzer` — RMS and peak.
- `BeatDetector` — energy-threshold beat detection with BPM estimation.
- `Smoother` — attack/release smoothing.
- `AudioRingBuffer` — reusable circular buffer (no per-frame allocation).

### OLMVY.Audio.Synchronization
- `AudioRenderClock` — aligns audio time with render time; reports latency.

## Data Contract

`AudioFrame` (OLMVY.Core.Audio): timestamp, sub-bass, bass, low-mid, mid, high-mid, treble, RMS, peak, beat state, BPM estimate, spectrum, waveform.

## Threading

- Capture/decode thread: produces `AudioFrame` snapshots.
- Analysis thread: runs DSP, publishes via `IAudioAnalysisService.FrameReady`.
- Render thread: reads latest `AudioFrame` (lock-free snapshot), never blocks audio.
- UI thread: input and controls only.

## Device Handling

- Device disconnection raises `DeviceDisconnected`; playback stops gracefully.
- Silence is captured as zero-energy frames; no crash.
- Default device change can be handled via `IDeviceManager.DefaultDeviceChanged`.
