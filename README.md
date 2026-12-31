# Raid Replay 2.0.0

Raid Replay automatically records your single-player raids in SPT. Watch a firefight from another player's perspective, or inspect the shot that ended it.

**Windows · SPT 5.0.1 · EFT 1.3.5.1.48982 · BepInEx 6 IL2CPP**

[Changes since 1.2.1](CHANGELOG.md) · [Reporting a problem](docs/Diagnostics.txt)

## Install or update

1. Close the game and download `RaidReplay-2.0.0-SPT-5.0.1.7z` from the release page.
2. Extract the archive's `BepInEx` folder into your SPT folder, alongside `EscapeFromTarkov.exe`. When updating, replace the plugin files and keep your recordings and settings.
3. Check that the plugin is at `BepInEx\plugins\RaidReplay\RaidReplay.dll`, then launch SPT.

Existing SPT 5 recordings open without conversion. Record a new raid to capture the additional weapon actions and impact details introduced in 2.0.0. SPT 4 recordings cannot be imported.

## Your first replay

Recording is on by default. Finish a raid, return to the main menu and click the **camera icon next to Play**. Select a recording in **Raid Archive**.

| Open | What you can do |
| --- | --- |
| **Watch** | Fly around the map, follow a grenade or switch to another player's first-person view. Pause, change speed or step through the action frame by frame. |
| **Gear** | Inspect the equipment you brought into the raid, including the items inside containers. |
| **3D Hits** | Filter hits dealt or received. Rotate the scene to check the impact point, incoming direction, damage, ammunition and penetration. |

**Looking for a particular fight?** Click a kill marker during playback to jump back two seconds before the kill. Turn on **Tactical** to see shot paths and where players were looking. You can also switch between normal, night vision and thermal views.

Press **F1** during playback to see the controls and open settings. You can adjust the interface scale and keep shot trails visible longer in normal and tactical views.

## Clips

Turn on **Clips only** in the archive settings to keep the raid in memory and save just the parts you pick. It applies from the next raid. Keys and lengths are in the `Clips` section of the plugin config.

| Key in raid | Action |
| --- | --- |
| F8 | Save the last 15 seconds |
| F9 | Save the last 60 seconds |
| F10 | Start recording, press again to stop and save (10 minutes at most) |

In raid a small panel shows the keys, how much is buffered and the REC timer. `Clip widget` and `Widget corner` hide or move it.

The **Clips** tab in the archive lists them, and clicking **Location** filters by map.

Dying saves the last 60 seconds by itself (`Clip on death`). A clip can start up to a second early, and bodies of players killed before it starts are not shown.

## Recordings and storage

In the archive settings, you can turn recording on or off, choose **20, 30 or 60 Hz** and set a recording limit. Higher rates capture more detail and use more disk space. Changes to the recording rate apply to the next raid.

| Content | Location relative to the SPT folder |
| --- | --- |
| Raid recordings | `BepInEx\RaidReplay\Raids` |

Automatic cleanup skips favorites. They do not count toward the limit.

## Troubleshooting

- **No recordings appear.** Check that recording is enabled in the archive settings, then finish a new raid.
- **Something looks wrong.** In a replay, press **F1** and choose **Settings → Show report**. Follow the [diagnostic instructions](docs/Diagnostics.txt) before sharing a report.

## Build from source

Use PowerShell 7 and the .NET 10 SDK. The test suite also requires Node.js. Launch your local SPT 5.0.1 installation once so BepInEx generates the interop assemblies, then close the game. The repository does not include game files.

From the repository root, set `SPT_GAME` to the folder containing `EscapeFromTarkov.exe` and run the build and tests.

```powershell
$env:SPT_GAME = 'C:\Games\SPT'
pwsh -File ./Build.ps1 -Test
```

The build produces `dist\RaidReplay.dll`. To run the checks and copy the DLL into the selected SPT installation, run `pwsh -File ./Build.ps1 -Install` with the game closed.

### Optional checks

| Command | Requirements and purpose |
| --- | --- |
| `pwsh -File ./tests/TestUnityOrigin.ps1` | Checks character positioning in an isolated Unity project. Set `UNITY_EDITOR` to the full path of `Unity.exe` and keep `SPT_GAME` set. |
| `pwsh -File ./tests/TestRenderTiming.ps1` | Checks render timing in an isolated Unity project. Uses the same `UNITY_EDITOR` setting. |

The Unity scripts create temporary projects under `obj`.

## Credits

The controls use [Lucide icons](assets/Lucide-LICENSE.txt).
