# Raid Replay 1.0.1

[Русская версия](docs/README.ru.md) · [Reporting a problem](docs/Diagnostics.txt)

Raid Replay records your SPT raids and lets you revisit them from the main menu. Fly around the map, follow a player in first person, or jump to two seconds before a kill. Tactical view shows shot paths and sight lines.

**Target** — SPT 5.0.1 on Windows, EFT 1.3.5.1.48982, Unity 6000.5.7f1 and BepInEx 6 IL2CPP. The day and night versions of Factory are supported. The event version is excluded.

## Install and play

1. Close the game. If you have the compiled release, extract its `BepInEx` folder into the folder containing `EscapeFromTarkov.exe`. The plugin belongs at `BepInEx\plugins\RaidReplay\RaidReplay.dll`.
2. Start the game and complete a raid. Recording defaults to 30 Hz. F12 lets you turn recording off or select 20, 30 or 60 Hz for the next raid.
3. Click the camera beside the play button in the main menu. Select a raid and open **Replay**.

| Control | Action |
| --- | --- |
| WASD, Q / E | Move, descend or ascend |
| Right mouse button, wheel | Rotate the camera, adjust field of view |
| Click a player repeatedly | Approach, switch to first person, detach |
| Space, left / right | Pause or resume, seek by five seconds |
| J / K | Jump to the previous or next kill |
| Tab, F1 | Toggle tactical view, show all controls |

## Changes in 1.0.1

- The archive and diagnostic report show the SPT version loaded by the game.
- When a recording references a missing item template, playback, portraits and the gear panel skip that item and its contents. Other gear stays in place. The original files remain unchanged.
- For distant bots with missing leg motion, the viewer can use locomotion clips from your local game. The recorded path still determines movement.

## Build from source

Use PowerShell 7, a .NET SDK, the .NET 10 runtime and Node.js. The reference build used SDK 11.0.101 and Node.js 24.22.1. Start SPT once to generate `BepInEx\interop`, then close the game. The build references your local game libraries.

From the repository root, replace the example path with your SPT folder.

```powershell
.\Build.ps1 -Game 'C:\Games\SPT' -Test
```

This writes `dist\RaidReplay.dll` and runs offline checks without installing the plugin. The checks cover recording, seeking, equipment filtering, scene metadata and diagnostics. Visuals and audio still need an in-game check.

To build, test and install the DLL, run the following commands. Both scripts also accept the `SPT_GAME` environment variable in place of `-Game`.

```powershell
.\Build.ps1 -Game 'C:\Games\SPT' -Install
.\Status.ps1 -Game 'C:\Games\SPT'
```

## Local files

Recordings are stored per profile under `BepInEx\RaidReplay\Raids`. The plugin reads existing SPT 5 recordings. It cannot import SPT 4 recordings. Keep recordings, profiles and full game logs out of public issues. [Diagnostic reports](docs/Diagnostics.txt) stay on your computer.

The control icons are covered by the [Lucide and Feather notices](assets/Lucide-LICENSE.txt).
