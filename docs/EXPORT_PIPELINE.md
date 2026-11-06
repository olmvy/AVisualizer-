# EXPORT PIPELINE — OLMVY VISUALIZER

## Overview

The export engine produces synchronized 1920×1080 MP4 files (H.264 video + AAC audio) at 30 or 60 FPS. It renders frames deterministically at exact timestamps and muxes them with audio from the source file via FFmpeg.

**Status:** Deferred to Version 1.1. Architecture implemented and static audit passed; build validation and real media testing pending.

## Architecture

```
Source Audio File
    |
    v
FFprobe (duration probe)
    |
    v
ExportPipeline (frame loop @ exact timestamps)
    |
    v
ExportTimeline.RenderFrameAt(timestamp)
    |
    v
GlRenderer.Render() -> FrameCapture.CaptureRgb24() (glReadPixels + vflip)
    |
    v
FfmpegEncoder (pipe:0 rgb24 rawvideo)
    |
    v
FFmpeg: libx264 + AAC -> MP4 container (-shortest for A/V sync)
```

## Components

### OLMVY.Export.FFmpeg
- `FfmpegEncoder` — drives FFmpeg with video via `pipe:0` stdin and audio via `-i <audioFilePath>`. Avoids the Windows pipe:0/pipe:1 stdin conflict.
- `FrameCapture.CaptureRgb24` — reads OpenGL framebuffer via `glReadPixels`, flips vertically for video.
- `AudioProbe.GetDurationSeconds` — probes audio duration via FFprobe.

### OLMVY.Export.Encoding
- `ExportTimeline` — renders a frame at a given timestamp; `SeekAnalysis(timestamp)` hook for deterministic analysis.
- `ExportPipeline` — orchestrates frame-by-frame render + encode, progress reporting (0–1), real duration from FFprobe, cancellation.

### OLMVY.Export.Recording (Deferred to V1.1)
- `LiveRecorder` — records live loopback audio + visualization. Writes `IAudioAnalysisService.CurrentFrame.Waveform` samples to a temp raw PCM file in a background task; FFmpeg reads it as audio input.
- Source preserved under `deferred/OLMVY.Recording/LiveRecorder.cs`.

### OLMVY.Export
- `ExportService` — implements `IExportService`; default 1080p60 H.264/AAC MP4.

## Sync Strategy

- Video frames rendered at exact timestamps (`timestamp = frameIndex / fps`).
- FFmpeg `-shortest` ensures container ends when shorter stream ends.
- Audio from the same source file used for playback, guaranteeing sample alignment.
- `AudioProbe` provides real duration for accurate frame count.

## Known Limitations

- Build not executed; FFmpeg/FFprobe binaries must be bundled separately.
- `glReadPixels` readback may be a bottleneck at 1080p60 (documented performance consideration).
- Export A/V synchronization not yet validated with real media on Windows.
- `ExportTimeline.SeekAnalysis` is a hook; full timestamp-based analysis seeking requires integration with a seekable audio source.
- Recording functionality (`LiveRecorder`) is deferred to Version 1.1 and is not part of the Version 1.0 runtime.
