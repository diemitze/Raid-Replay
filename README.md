# Raid Replay 1.2.0

[Русская версия](docs/README.ru.md) · [Reporting a problem](docs/Diagnostics.txt)

Raid Replay records your SPT raids and lets you revisit them from the main menu. Fly around the map, follow a player in first person, or jump to two seconds before a kill. Tactical view shows shot paths and sight lines.

**Target** — SPT 5.0.1 on Windows, EFT 1.3.5.1.48982, Unity 6000.5.7f1 and BepInEx 6 IL2CPP. The day and night versions of Factory are supported. The event version is excluded.

## Install and play

1. Close the game. If you have the compiled release, extract its `BepInEx` folder into the folder containing `EscapeFromTarkov.exe`. The plugin belongs at `BepInEx\plugins\RaidReplay\RaidReplay.dll`.
2. Start the game and complete a raid. Recording defaults to 30 Hz.
3. Click the camera beside the play button in the main menu. Select a raid and click **Watch**. Open **Settings** in the archive to turn recording off or select 20, 30 or 60 Hz for the next raid.

| Control | Action |
| --- | --- |
| WASD, Q / E | Move, descend or ascend |
| Right mouse button, wheel | Rotate the camera, adjust field of view |
| Click a player repeatedly | Approach, switch to first person, detach |
| Space, left / right | Pause or resume, seek by five seconds |
| J / K | Jump to the previous or next kill |
| Tab, F1 | Toggle tactical view, show all controls |

## What's new in 1.2.0

- **Archive size.** Open **Settings → Recording and archive** to see how much space this profile's recordings use. The total next to **Delete all recordings** includes favorites. Automatic cleanup still skips favorites.
- **Smoother navigation.** Scroll the raid and hit lists with the mouse wheel. The raid details stay in place when you switch between the archive and gear. Replay loading fades into the first frame or back to the archive if you cancel.
- **3D Hits.** The initial camera checks the map for obstacles and tries to show both players. Drag to rotate and use the wheel to zoom. **Reset view** returns to the initial angle. The red dot marks the impact. Yellow arrows indicate the incoming direction when available. The line length is approximate.
- **Fika.** New recordings can include outgoing hits against other players. When only the other client knows the final HP loss, the attacker sees a dash. Solo play does not require Fika.

Earlier SPT 5 recordings remain playable. Hit review requires recorded hit data. The mod does not add events to old raids. See the [release notes](CHANGELOG.md) for upgrade instructions.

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
