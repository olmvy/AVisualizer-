# ARCHITECTURE.md — OLMVY VISUALIZER

## 1. Overview

OLMVY VISUALIZER is a professional, native Windows desktop audio visualization application. It provides real-time, GPU-accelerated visual effects driven by live audio analysis, supporting both local audio file playback and Windows WASAPI loopback capture of system audio.

**Core philosophy:** Native Performance. Accurate Audio Analysis. Beautiful Real-Time Graphics.

**Target:** Windows 11 x64 | .NET 10 LTS | C# | WPF | OpenTK/OpenGL 3.3+ | NAudio | FFmpeg

---

## 2. Solution Structure

```
OLMVY-Visualizer/
├── OLMVY.sln
├── README.md
├── LICENSE
├── CHANGELOG.md
├── CONTRIBUTING.md
├── PROJECT_STATUS.md
├── .gitignore
├── docs/
│   ├── ARCHITECTURE.md
│   ├── AUDIO_ENGINE.md
│   ├── GRAPHICS_ENGINE.md
│   ├── EXPORT_PIPELINE.md
│   ├── BUILD_WINDOWS.md
│   └── ROADMAP.md
├── src/
│   ├── OLMVY.App/              # WPF shell, views, viewmodels, themes, DI container
│   ├── OLMVY.Core/             # Shared audio frame contract, analysis interfaces, presets, config
│   ├── OLMVY.Audio/            # Capture, playback, decoding, DSP, synchronization
│   ├── OLMVY.Graphics/         # OpenTK/OpenGL renderer, shaders, effects, camera, particles
│   ├── OLMVY.Export/           # FFmpeg integration, MP4/H.264/AAC encoding, timeline
│   ├── OLMVY.Infrastructure/   # Logging, storage, device management
│   └── OLMVY.Native/           # Optional C++ modules (C ABI)
└── tests/
    ├── OLMVY.Core.Tests/
    ├── OLMVY.Audio.Tests/
    ├── OLMVY.Graphics.Tests/
    └── OLMVY.Export.Tests/
```

---

## 3. Module Responsibilities

### OLMVY.App (WPF Shell)
- `App.xaml` / `App.xaml.cs` — application entry, theme resource dictionary, unhandled exception handling
- `Program.cs` — .NET generic host builder, DI registration, logging configuration
- `Views/` — MainWindow, Shell layout, navigation, sidebar, effects inspector, player panel, timeline, export controls
- `ViewModels/` — MVVM view models using CommunityToolkit.Mvvm
- `Controls/` — custom WPF controls
- `Themes/` — premium dark theme resource dictionaries
- `Assets/` — icons, fonts, images

### OLMVY.Core (Shared Contracts)
- `Audio/AudioFrame.cs` — shared, reusable audio data structure (timestamp, bands, RMS, peak, beat, BPM, spectrum, waveform)
- `Analysis/` — FFT, frequency band mapping, RMS, peak, beat/onset detection, BPM estimation, smoothing
- `Visualization/` — `IVisualEffect` plugin interface, effect base classes
- `Presets/` — preset model, JSON serialization, preset manager
- `Configuration/` — app settings, quality profiles
- `Interfaces/` — shared service interfaces

### OLMVY.Audio (Audio Engine)
- `Capture/` — WASAPI loopback capture, device enumeration, device-change handling
- `Playback/` — WASAPI playback, play/pause/stop/seek/volume
- `Decoding/` — FFmpeg-backed audio decoding to PCM float
- `DSP/` — FFT, window functions, ring buffers, filtering
- `Synchronization/` — audio/rendering clock alignment

### OLMVY.Graphics (GPU Engine)
- `Renderer/` — OpenGL render loop, framebuffer management, FPS diagnostics
- `OpenGL/` — OpenGL context, shader program management, GPU resource lifecycle
- `Shaders/` — GLSL vertex/fragment shaders
- `Effects/` — Radial Spectrum, Particles, Fluid Waves, Audio Tunnel, Waveform
- `Camera/` — 3D camera controllers
- `Particles/` — GPU instanced particle system

### OLMVY.Export (Export Engine)
- `FFmpeg/` — FFmpeg process invocation, H.264/AAC encoding, MP4 muxing
- `Encoding/` — video frame encoding, audio encoding, timeline
- `Recording/` — live recording pipeline

### OLMVY.Infrastructure
- `Logging/` — structured logging (Serilog), file + console sinks
- `Storage/` — preset persistence, JSON serialization
- `DeviceManagement/` — audio output device enumeration

### OLMVY.Native (Optional C++)
- C ABI native modules, only introduced after profiling proves a bottleneck

---

## 4. Data Flow

```
Audio Source (File / WASAPI Loopback)
        |
        v
Decoder / Capture  -->  PCM float samples  -->  Ring Buffer
        |                                                   |
        v                                                   v
DSP Pipeline (FFT, bands, RMS, peak, beat, BPM, smoothing)  |
        |                                                   |
        v                                                   v
AudioFrame (shared contract)  ----------------------->  Render Thread
        |                                                   |
        v                                                   v
IVisualEffect.Update(AudioFrame)  --->  OpenGL Render  --->  WPF Canvas (OpenTK hosted)
        |
        v
Export Pipeline (deterministic render @ timestamps) --> FFmpeg --> MP4 (H.264 + AAC)
```

Key invariants:
- The audio capture thread never blocks on the UI or render thread.
- Buffers are reused; no per-frame large allocations.
- GPU resources are disposed deterministically.

---

## 5. AudioFrame Contract

`AudioFrame` contains: timestamp, sub-bass, bass, low-mid, mid, high-mid, treble, RMS, peak, beat state, BPM estimate, frequency spectrum, waveform samples. It is the single shared data contract between the analysis pipeline and every visual effect, plus the export pipeline.

---

## 6. Visual Effect Plugin Interface

`IVisualEffect`:
- `Initialize(object glContext)`
- `Update(AudioFrame, float deltaSeconds)`
- `Render(object glContext, int width, int height)`
- `Resize(int width, int height)`
- `Configure(EffectConfig)`
- `Dispose()`

New effects are added by implementing this interface and registering them in `EffectFactory`.

---

## 7. Threading Model

- **Audio thread:** capture/decode/DSP — never blocked by UI or render.
- **UI thread:** WPF — input, navigation, controls only.
- **Render thread:** OpenGL read of AudioFrame (lock-free snapshot), GPU rendering.
- **Export thread:** background task with CancellationToken, progress reporting.

---

## 8. Quality Profiles

| Profile | Particles | Complexity | Target FPS |
|---------|-----------|------------|------------|
| Low | Reduced | Reduced | 30–60 |
| Medium | Balanced | Balanced | 60 |
| High | Higher | Advanced shaders | 60 |

---

## 9. Known Limitations (Static Audit Only)

- Build has not been executed (no .NET SDK in Linux environment)
- FFmpeg binary not included in source; must be bundled separately
- Application icon (`app.ico`) not included; referenced in csproj was removed
- Export audio/video synchronization not yet tested on real hardware
