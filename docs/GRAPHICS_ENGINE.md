# GRAPHICS ENGINE — OLMVY VISUALIZER

## Overview

The graphics engine renders real-time, GPU-accelerated visual effects using OpenTK + OpenGL 3.3 Core. It hosts the OpenGL surface inside WPF via `OpenTK.Wpf.GlWpfControl`.

**Status:** Implemented (static audit passed). Pending Windows build validation.

## Architecture

```
WPF Window
└── Grid
    └── GlWpfControl (OpenTK.Wpf, OpenGL 3.3 Core)
        └── GlRenderer (render lifecycle)
            └── IVisualEffect (active effect)
                └── Shaders / GPU buffers / Uniforms
```

The host (`VisualizerView`) creates the `GlWpfControl` and adds it to a WPF `Grid`. The `GlRenderer` is invoked from the control's `Render` event so all OpenGL calls occur with the correct context current.

## Components

### OLMVY.Graphics.OpenGL
- `GlContext` — OpenGL context info, shader program creation with compile/link validation.
- `ShaderManager` — caches shader programs, sets uniforms (float, Vector3, Matrix4).

### OLMVY.Graphics.Renderer
- `GlRenderer` — implements `IRenderService`. Calls `MakeCurrent()`, sets viewport, clears framebuffer, dispatches to active effect. `Update(AudioFrame, deltaSeconds)` feeds audio to effects; `Render()` draws; `Resize()` handles viewport changes.

### OLMVY.Graphics.Effects (5 effects)
All implement `IVisualEffect` (Initialize, Update, Render, Resize, Configure, Dispose) with validated GLSL shaders and GPU geometry:

| Effect | Geometry | Audio Response |
|--------|----------|----------------|
| RadialSpectrum | Fullscreen triangle strip | Bass/treble modulate radial distance |
| Particles | GPU-instanced points (ParticleBuffer) | Bass moves Z-axis, treble affects size |
| FluidWaves | Fullscreen triangle strip | Bass modulates wave distortion |
| Tunnel | Fullscreen triangle strip (tunnel walls) | Bass/beat advance tunnel offset |
| Waveform | Line strip from actual waveform samples | Sensitivity scales amplitude |

### OLMVY.Graphics.Particles
- `ParticleBuffer` — GPU-instanced vertex buffer (position, color, size), `DrawArraysInstanced`.
- `Particle` — 28-byte struct (3+3+1 floats).

### OLMVY.Graphics.Camera
- `Camera3D` — view/projection matrices, movement helpers.

### OLMVY.Graphics.EffectFactory
- Maps effect type IDs ("RadialSpectrum", "Particles", "FluidWaves", "Tunnel", "Waveform") to implementations.

## Threading & Safety

- OpenGL calls confined to the render thread (GlWpfControl Render event).
- `MakeCurrent()` called before all GL operations.
- GPU resources (buffers, programs, vertex arrays) disposed deterministically.
- No per-frame large allocations; particle buffers reused with `StreamDraw`.

## Known Limitations

- Build not executed (no .NET SDK in Linux environment)
- Shader compilation validated statically only; runtime validation pending Windows build
- Visual effects not yet tested on actual GPU hardware
