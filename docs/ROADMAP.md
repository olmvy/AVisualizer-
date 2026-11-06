# ROADMAP — OLMVY VISUALIZER

## Phase Tracking

| Phase | Title | Status |
|-------|-------|--------|
| PHASE 1 | Project Foundation | Complete |
| PHASE 2 | Desktop UI | Complete |
| PHASE 3 | Audio File Engine | Complete |
| PHASE 4 | Live Audio Capture | Complete |
| PHASE 5 | Audio Analysis | Complete |
| PHASE 6 | GPU Rendering Foundation | Complete |
| PHASE 7 | Visual Effects | Complete |
| PHASE 8 | Presets & Customization | Complete |
| PHASE 9 | Recording & Export | **Deferred to V1.1** |
| PHASE 10 | Optimization & QA | Pending (needs Windows hardware) |
| PHASE 11 | Release & Distribution | Pending (needs Windows build) |

## Phase Details

### PHASE 1 — Project Foundation
- Solution structure, GUIDs, SDK items, Directory.Build.props
- All 7 projects: Core, Audio, Graphics, Export, Infrastructure, Native, App

### PHASE 2 — Desktop UI
- WPF MainWindow with dark theme
- Sidebar navigation, Effects Inspector, Audio Player
- VisualizerView with GlWpfControl OpenGL surface

### PHASE 3 — Audio File Engine
- WASAPI playback via NAudio
- FFmpeg decoding to temp PCM
- Tee architecture (playback + analysis streams)

### PHASE 4 — Live Audio Capture
- WASAPI system audio loopback capture
- Device enumeration and selection
- Real-time PCM event pipeline

### PHASE 5 — Audio Analysis
- FFT magnitude spectrum
- Frequency band analysis (sub-bass through treble)
- RMS and peak amplitude
- Beat detection with BPM estimation
- AudioFrame data model

### PHASE 6 — GPU Rendering Foundation
- OpenGL 3.3 Core context via OpenTK.Wpf
- GlRenderer with MakeCurrent/Viewport/Clear lifecycle
- Shader compilation with error checking

### PHASE 7 — Visual Effects
- Radial Spectrum (2D circular spectrum)
- 3D Particles (GPU instanced)
- Fluid Waves (fullscreen procedural)
- 3D Audio Tunnel (procedural tunnel with beat pulses)
- Waveform (actual waveform line strip)

### PHASE 8 — Presets & Customization
- JSON preset storage (save, load, duplicate, delete)
- Effect configuration (sensitivity, bass/treble, color, camera)

### PHASE 9 — Recording & Export (Deferred to V1.1)
- LiveRecorder recording lifecycle (deferred)
- Video export pipeline (deferred)
- Recording UI controls (deferred)
- Source preserved under `deferred/OLMVY.Recording/`

### PHASE 10 — Optimization & QA
- Profiling on Windows hardware
- QA and bug fixing
- Performance tuning

### PHASE 11 — Release & Distribution
- Windows installer generation
- GitHub Actions CI/CD workflow
- Release publishing
- Self-contained win-x64 publish

## Notes

- Source code for Phases 1–8 is implemented and has passed static code audit.
- PHASE 9 (Recording & Export) is deferred to Version 1.1. All recording source files are preserved under `deferred/OLMVY.Recording/`.
- Build verification (`dotnet build`) requires a Windows 11 machine with .NET 10 SDK (not available in this Linux sandbox).
- PHASE 10–11 require actual Windows hardware for profiling, installer generation, and release publishing.

## Next Steps

1. Copy all files to a Windows 11 machine with .NET 10 SDK.
2. Run `dotnet restore`, `dotnet build -c Release`, `dotnet test -c Release`.
3. Fix any build errors discovered during the first real build.
4. Complete PHASE 10 (profiling/QA) and PHASE 11 (installer, GitHub Actions, release).
