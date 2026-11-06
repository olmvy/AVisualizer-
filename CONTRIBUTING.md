# Contributing

Thank you for considering contributing to OLMVY VISUALIZER!

## How to Contribute

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/your-feature`)
3. Commit your changes (`git commit -m 'Add some feature'`)
4. Push to the branch (`git push origin feature/your-feature`)
5. Open a Pull Request

## Development Guidelines

- Target .NET 10 LTS, WPF, C#
- Follow the MVVM pattern (CommunityToolkit.Mvvm)
- Use dependency injection; avoid static global state
- Dispose GPU and audio resources deterministically
- Never block the UI thread with audio processing
- Never block audio threads with rendering
- Write tests for new functionality
- Update documentation when architecture changes

## Code Style

- Use C# coding conventions
- Prefer `var` when type is obvious
- Use `async`/`await` for long-running operations with `CancellationToken`
- Use structured logging

## Reporting Issues

Use GitHub Issues to report bugs or request features. Include:
- Windows version
- .NET runtime version
- GPU model
- Steps to reproduce
