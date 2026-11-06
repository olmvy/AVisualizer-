# BUILD WINDOWS — OLMVY VISUALIZER

## Prerequisites

- Windows 11 x64
- .NET 10 SDK (LTS)
- GPU with OpenGL 3.3 support (NVIDIA recommended)
- FFmpeg binary (`ffmpeg.exe` and required DLLs) — must be bundled with release

## Development Build

```powershell
dotnet restore OLMVY.sln
dotnet build OLMVY.sln -c Debug
dotnet build OLMVY.sln -c Release
dotnet test OLMVY.sln -c Release --no-build
```

## Run

```powershell
dotnet run --project src/OLMVY.App/OLMVY.App.csproj -c Release
```

## Publish (Self-Contained Windows x64)

```powershell
dotnet publish src/OLMVY.App/OLMVY.App.csproj -c Release -r win-x64 --self-contained true
```

Output: `src/OLMVY.App/bin/Release/net10.0-windows/win-x64/publish/`

## Packaging FFmpeg

Copy `ffmpeg.exe` and required DLLs (avcodec, avformat, avutil, swresample, swscale) into the publish folder next to `OLMVY.Visualizer.exe`.

## Windows Installer

Use Inno Setup or WiX to build an installer that:
- Installs the publish folder to `Program Files\OLMVY Visualizer`
- Creates a Start Menu shortcut
- Includes FFmpeg binaries and license notices
- Does not require the user to install .NET (self-contained)

## Release Checklist

- [ ] .NET 10 SDK installed on Windows 11
- [ ] `dotnet restore OLMVY.sln` succeeds
- [ ] `dotnet build OLMVY.sln -c Release` succeeds
- [ ] `dotnet test OLMVY.sln -c Release` succeeds
- [ ] `dotnet publish -c Release -r win-x64 --self-contained true` succeeds
- [ ] FFmpeg binaries copied to publish folder
- [ ] Application icon added to Resources/
- [ ] Version metadata set in .csproj
- [ ] Installer built and tested on clean Windows 11 machine
