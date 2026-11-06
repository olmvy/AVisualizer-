# PROJECT STATUS — OLMVY VISUALIZER

**Product:** OLMVY VISUALIZER — Professional Native Windows Audio Visualization Software  
**Platform:** Windows 11 x64 | .NET 10 LTS | C# | WPF | OpenTK (OpenGL)  
**Status:** VERSION 1.0 — RECORDING DEFERRED TO VERSION 1.1  
**Version:** 1.0.0

---

## Version 1.0 Scope (Active Runtime)

The following features are active in Version 1.0:

| Feature | Status | Notes |
|---------|--------|-------|
| WPF Desktop Application | Active | MainWindow, dark UI, sidebar, inspector, player |
| Audio File Loading | Active | FFmpeg decode to temp PCM file |
| Audio Playback (play/pause/stop/seek/volume) | Active | WASAPI output via NAudio |
| WASAPI System Audio Loopback | Active | `WasapiLoopbackCaptureService` |
| Real-time Audio Analysis | Active | FFT, bands, RMS, peak, beat detection, BPM |
| OpenGL Rendering | Active | OpenGL 3.3 Core via OpenTK.Wpf |
| 2D Visual Effects | Active | Radial Spectrum, Fluid Waves, Waveform |
| 3D Visual Effects | Active | 3D Particles, 3D Audio Tunnel |
| Preset Selection | Active | Effects inspector |
| Effect Customization | Active | Sensitivity, bass/treble, color, camera |
| Window Resizing | Active | Viewport and geometry adapt |
| Stable Shutdown | Active | Clean disposal of GL, audio, temp files |

---

## Version 1.1 Deferred Features (Recording)

The following recording features are **deferred** to Version 1.1. Source files are preserved under `deferred/OLMVY.Recording/`.

| Feature | File(s) | Deferred To |
|---------|---------|-------------|
| LiveRecorder recording lifecycle | `deferred/OLMVY.Recording/LiveRecorder.cs` | V1.1 |
| Recording tests | `deferred/OLMVY.Recording.Tests/ExportTests.cs` | V1.1 |
| Recording UI controls | Removed from SidebarView/VisualizerView | V1.1 |
| Frame capture in render loop | Removed from VisualizerView | V1.1 |

### Recording files removed from V1.0 runtime

| Removed Item | Location |
|--------------|----------|
| `LiveRecorder` registration | `src/OLMVY.App/Program.cs` |
| `LiveRecorder` resolution | `src/OLMVY.App/Views/VisualizerView.xaml.cs` |
| `CaptureFrameAsync` / `SubmitFrameAsync` | `deferred/OLMVY.Recording/LiveRecorder.cs` |
| `FrameCapture.CaptureRgb24` in render loop | Removed from `VisualizerView.xaml.cs` |
| Recording test project source | `deferred/OLMVY.Recording.Tests/ExportTests.cs` |
| `InternalsVisibleTo` for Export.Tests | Removed from `OLMVY.Export.csproj` |

Recording is **deferred, not abandoned**. All recording source files, interfaces, and documentation are preserved for reactivation in Version 1.1.

---

## Verification Status

| Item | Status |
|------|--------|
| Solution GUIDs valid | Static inspection passed |
| Duplicate SDK items resolved | Static inspection passed |
| Project references valid | Static inspection passed |
| Startup and DI correct | Static inspection passed |
| Audio PCM format correct (IEEE float) | Static inspection passed |
| Playback tee architecture | Static inspection passed |
| WASAPI loopback NAudio 2.2.1 API | Static inspection passed |
| OpenGL context lifecycle | Static inspection passed |
| Visual effects shaders + geometry | Static inspection passed |
| Export no hardcoded duration | Static inspection passed |
| Recording removed from V1.0 | Static inspection passed |
| Automated tests updated | V1.0 tests retained; recording tests deferred |

---

## Pending (Cannot Verify in Linux Environment)

| Item | Reason |
|------|--------|
| `dotnet restore OLMVY.sln` | No .NET 10 SDK in Linux VM |
| `dotnet build OLMVY.sln -c Release` | No .NET 10 SDK in Linux VM |
| `dotnet test OLMVY.sln -c Release` | No .NET 10 SDK in Linux VM |
| WPF application execution | Requires Windows 11 |
| OpenGL rendering | Requires GPU with OpenGL 3.3+ |
| FFmpeg/FFprobe binaries | Must be bundled separately |
| Export A/V synchronization | Requires real hardware testing |

---

## Roadmap Summary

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

---

## Next Steps

1. Copy all files to a Windows 11 machine with .NET 10 SDK.
2. Run `dotnet restore`, `dotnet build -c Release`, `dotnet test -c Release`.
3. Fix any build errors discovered during the first real build.
4. Complete PHASE 10 (profiling/QA) and PHASE 11 (installer, GitHub Actions, release).
