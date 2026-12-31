# Raid Replay 1.1.0

[Русская версия](docs/README.ru.md) · [Reporting a problem](docs/Diagnostics.txt)

Raid Replay records your SPT raids and lets you revisit them from the main menu. Fly around the map, follow a player in first person, or jump to two seconds before a kill. Tactical view shows shot paths and sight lines.

**Target** — SPT 5.0.1 on Windows, EFT 1.3.5.1.48982, Unity 6000.5.7f1 and BepInEx 6 IL2CPP. The day and night versions of Factory are supported. The event version is excluded.

## Install and play

1. Close the game. If you have the compiled release, extract its `BepInEx` folder into the folder containing `EscapeFromTarkov.exe`. The plugin belongs at `BepInEx\plugins\RaidReplay\RaidReplay.dll`.
2. Start the game and complete a raid. Recording defaults to 30 Hz.
3. Click the camera beside the play button in the main menu. Select a raid and click **Watch**. Open **Settings** in the archive to turn recording off or select 20, 30 or 60 Hz for the next raid.

## Clips

Turn on **Clips only** in the archive settings to keep the raid in memory and save just the parts you pick. It applies from the next raid. Keys and lengths are in the `Clips` section of the plugin config.

| Key in raid | Action |
| --- | --- |
| F8 | Save the last 15 seconds |
| F9 | Save the last 60 seconds |
| F10 | Start recording, press again to stop and save (10 minutes at most) |

In raid a small panel shows the keys, how much is buffered and the REC timer. `Clip widget` and `Widget corner` hide or move it.

Dying saves the last 60 seconds by itself (`Clip on death`). A clip can start up to a second early, and bodies of players killed before it starts are not shown.

## Controls

| Control | Action |
| --- | --- |
| WASD, Q / E | Move, descend or ascend |
| Right mouse button, wheel | Rotate the camera, adjust field of view |
| Click a player repeatedly | Approach, switch to first person, detach |
| Space, left / right | Pause or resume, seek by five seconds |
| J / K | Jump to the previous or next kill |
| Tab, F1 | Toggle tactical view, show all controls |

## What's new in 1.1.0

- Select a new recording and open **3D Hits**. Choose **Received** or **Dealt**, then select a hit to see the impact and health lost by body part. Drag to rotate and scroll to zoom. Older recordings still play, but lack hit data.
- Click the star on a raid to add it to **Favorites**. Optional auto cleanup limits the number of regular recordings per profile. It skips favorites and is off by default.
- Open **Settings** in the archive or press **F1** and select **Settings** during playback to change the interface scale and shot trails.

## Build from source

Use PowerShell 7, a .NET SDK, the .NET 10 runtime and Node.js. The reference build used SDK 11.0.101 and Node.js 24.22.1. Start SPT once to generate `BepInEx\interop`, then close the game. The build references your local game libraries.

From the repository root, replace the example path with your SPT folder.

```powershell
.\Build.ps1 -Game 'C:\Games\SPT' -Test
```

This writes `dist\RaidReplay.dll` and runs offline checks without installing the plugin. The checks cover recording, seeking, 3D hits, favorites, cleanup, equipment filtering, scene metadata and diagnostics. Visuals and audio still need an in-game check.

The archive includes the scene index for 3D Hits. To regenerate `assets\HitCells.bin` from your local game files, run `node tests\Scenes.cjs 'C:\Games\SPT' --cells` before building.

To build, test and install the DLL, run the following commands. Both scripts also accept the `SPT_GAME` environment variable in place of `-Game`.

```powershell
.\Build.ps1 -Game 'C:\Games\SPT' -Install
.\Status.ps1 -Game 'C:\Games\SPT'
```

## Local files

Recordings are stored per profile under `BepInEx\RaidReplay\Raids`. The plugin reads existing SPT 5 recordings. It cannot import SPT 4 recordings. Keep recordings, profiles and full game logs out of public issues. [Diagnostic reports](docs/Diagnostics.txt) stay on your computer.

The control icons are covered by the [Lucide and Feather notices](assets/Lucide-LICENSE.txt).
