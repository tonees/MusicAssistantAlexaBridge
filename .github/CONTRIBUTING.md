# Contributing

Thanks for your interest in contributing to **Music Assistant Alexa Bridge**!

## Development Setup

You only need the **.NET 10 SDK** (`10.0.100` or newer). Before opening a pull request, make sure all three checks pass cleanly (warnings are treated as errors):

```bash
dotnet build MusicAssistantAlexaBridge.slnx -c Release
dotnet test MusicAssistantAlexaBridge.slnx -c Release
dotnet format MusicAssistantAlexaBridge.slnx --verify-no-changes
```

## Guidelines

- Keep Minimal API endpoints thin and preserve the dual-port isolation (`8550` public `/alexa` only, `8551` private UI/API).
- Follow the existing one-type-per-file structure (`Abstractions/`, `Models/`, `DTOs/`, `Endpoints/`, `Services/`, `Storage/`).
- Register any new HTTP JSON DTOs in `BridgeJsonContext` (`System.Text.Json` source generation).
- If you add or change configuration options, update `BridgeOptions`, `music_assistant_alexa_bridge/config.yaml`, and `music_assistant_alexa_bridge/translations/*.yaml`.
- By submitting a contribution, you agree that your work is licensed under `GPL-3.0-only`.
