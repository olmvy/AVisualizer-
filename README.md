# OLMVY VISUALIZER
## Professional Native Windows Audio Visualization Software

OLMVY VISUALIZER is a professional, native Windows desktop application for real-time, GPU-accelerated music visualization. It analyzes audio in real time (FFT, frequency bands, RMS, beat detection, BPM estimation) and renders cinematic visual effects using OpenGL via OpenTK, all inside a WPF shell.

**Core philosophy:** Native Performance. Accurate Audio Analysis. Beautiful Real-Time Graphics.

---

## Version 1.0 Features

- **WPF Desktop Application** — Native Windows desktop shell with MainWindow, dark theme, sidebar, effects inspector, and audio player controls.
- **Audio File Mode** — Play MP3, WAV, FLAC, OGG, M4A, AAC and other formats via FFmpeg decoding to PCM.
- **Live System Audio Mode** — Capture system audio via Windows WASAPI loopback (Spotify, YouTube, browsers, games, etc.).
- **Audio Playback Controls** — Play, pause, resume, stop, seek, and volume.
- **Real-time Audio Analysis** — FFT, sub-bass/bass/mid/treble bands, RMS, peak, beat detection, onset detection, BPM estimation, smoothing.
- **GPU-Accelerated Visual Effects** — Radial Spectrum, 3D Particles, Fluid Waves, 3D Audio Tunnel, Waveform. All OpenGL/GLSL, GPU instancing.
- **Visual Preset Selection** — Switch between visual effects at runtime via the effects inspector.
- **Effect Customization** — Sensitivity, bass/treble response, glow, particle density, speed, rotation, color, camera speed/depth.
- **Window Resizing & Fullscreen** — Responsive viewport and effect geometry adapt to window size changes.
- **Stable Application Shutdown** — Clean disposal of OpenGL context, audio devices, and temp files.
- **OpenGL Rendering** — OpenGL 3.3 Core via OpenTK.Wpf with MakeCurrent/Viewport/Clear lifecycle.

---

## Version 1.1 Deferred Features (Recording & Export)

The following features are deferred to Version 1.1 and are **not** included in Version 1.0:

- **Live Recording** — Record system audio + visualization to MP4 via `LiveRecorder`.
- **Video Export** — 1920×1080 MP4, H.264 video + AAC audio, 30/60 FPS via `ExportPipeline` and `ExportService`.
- **Recording UI** — Recording controls in SidebarView and VisualizerView.

Recording source files are preserved under `deferred/OLMVY.Recording/` for future reactivation.

---

## Technology Stack

| Layer | Technology |
|-------|------------|
| UI Framework | WPF (.NET 10 LTS) |
| MVVM | CommunityToolkit.Mvvm |
| Graphics | OpenTK + OpenGL 3.3 Core |
| Audio | NAudio + Windows WASAPI |
| Audio Decoding | FFmpeg |
| Export | FFmpeg (H.264 + AAC, MP4) — Version 1.1 |
| DI | Microsoft.Extensions.DependencyInjection |
| Logging | Structured logging (file + console) |
| Tests | xUnit |

---

## Prerequisites (Windows)

- Windows 11 x64
- .NET 10 SDK (LTS)
- A GPU with OpenGL 3.3 support (NVIDIA recommended)
- FFmpeg binaries (included in release package, or available on PATH for development)

---

## Development Setup

1. Clone the repository:
   ```bash
   git clone <repository-url>
   cd OLMVY-Visualizer
   ```

2. Restore dependencies:
   ```bash
   dotnet restore
   ```

3. Build:
   ```bash
   dotnet build -c Release
   ```

4. Run (from Windows):
   ```bash
   dotnet run --project src/OLMVY.App/OLMVY.App.csproj -c Release
   ```

5. Run tests:
   ```bash
   dotnet test -c Release
   ```

6. Publish self-contained Windows x64:
   ```bash
   dotnet publish src/OLMVY.App/OLMVY.App.csproj -c Release -r win-x64 --self-contained
   ```

---

## Testing

Unit tests live in the `tests/` folder:

```bash
dotnet test -c Release --no-build
```

The `OLMVY.Export.Tests` project is included in the solution but contains no test cases in Version 1.0 (recording tests are deferred to Version 1.1).

---

## Documentation

- `docs/ARCHITECTURE.md` — Modules and data flow
- `docs/AUDIO_ENGINE.md` — Capture, playback, decoding, FFT, synchronization
- `docs/GRAPHICS_ENGINE.md` — OpenGL, shaders, rendering, visual effects
- `docs/EXPORT_PIPELINE.md` — Rendering, timestamps, encoding, synchronization
- `docs/BUILD_WINDOWS.md` — Build and package for Windows
- `docs/ROADMAP.md` — Phase tracking

---

## License

See `LICENSE` file.
