# Raid Replay 1.0.0

A client plugin for SPT 5.0.0 on Windows. It records local raids and lets you revisit them from the main menu. You can move the camera freely, follow a player, pause, change speed and jump to a kill.

The plugin targets EFT 1.3.5.1.48982, Unity 6000.5.7f1 and BepInEx 6 IL2CPP. The event variant of Factory is unsupported. Day and night Factory use separate presets.

## Build and test

Use PowerShell 7, a .NET SDK, the .NET 10 runtime and Node.js. The reference build used SDK 11.0.101 and Node.js 24.22.1. You need a local SPT 5 installation with generated BepInEx interop assemblies. Game files and third-party DLLs are excluded from this repository.

From the project directory, replace the example path with the folder containing EscapeFromTarkov.exe.

```powershell
.\Build.ps1 -Game 'C:\Games\SPT' -Test
```

The output is `dist\RaidReplay.dll`. The test command leaves the installed plugin unchanged. Tests cover the recording format, seeking, scene metadata and diagnostic reports. They do not verify rendering or audible playback inside the game.

## Project files

- `src/` contains the plugin code and the scene table for build 48982.
- `tests/` contains offline checks and the scene table generator.
- `assets/` contains the control icons and their [Lucide license](assets/Lucide-LICENSE.txt).
- [Reporting a problem / Как сообщить об ошибке](docs/Diagnostics.txt) explains how to locate the local diagnostic file. Nothing is uploaded automatically.

Keep recordings, profile data and full game logs out of the repository.
