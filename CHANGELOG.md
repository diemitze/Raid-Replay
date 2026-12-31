# Raid Replay 2.0.0

Changes since 1.2.1 · SPT 5.0.1 · EFT 1.3.5.1.48982

## FilmMaker

- Added an experimental video editor to the raid archive. After the scene loads, click **Got it** or press **Enter** or **Esc** to dismiss the notice.
- Fly freely, follow a player, attach the camera to a weapon or use the player's point of view. **Orbit** and **Push in** create editable starter shots.
- Add camera keyframes, drag them to adjust timing, and change field of view and roll. Choose smooth movement, linear movement or a cut between shots. Check the camera path from above.
- Set clip boundaries, step through frames, change speed, loop the preview, and undo or redo edits.
- FilmMaker automatically saves one project per raid. A camera icon marks these recordings in the archive. Automatic cleanup skips them. Manually deleting a raid removes the project but leaves exported files intact.

## Video and audio

- **OBS** mode plays the selected range with the interface and cursor hidden. Start recording separately in OBS Studio.
- Export MP4 or PNG sequences frame by frame at 24, 30 or 60 fps. Landscape sizes range from 720p to 4K. Portrait and square presets are also available.
- Available raid sounds are mixed in stereo based on camera position and playback speed. PNG sequences can include a separate WAV file. Export continues without audio if no usable sounds are available.
- MP4 requires FFmpeg with libx264 and AAC. FFmpeg is not bundled. PNG export works without FFmpeg. Completed exports go to `BepInEx\RaidReplay\Films`.

## Movement and weapons

- Recordings now capture movement, viewing direction, stance and action commands. EFT's controllers handle animation transitions.
- Players can perform hand actions while sprinting. Improved reloads, magazine and chamber checks, grenade handling and throws.
- Fixed characters drifting away from their tactical markers and corrected weapon poses when switching between first and third person.
- Replay and FilmMaker now capture frames after Unity updates character meshes. This reduces visible hand and head lag during sharp turns.
- Improved how actions resume after seeking. Falls and 3D hit reviews preserve detailed poses when the recording includes them.

## Lighting, effects and diagnostics

- Replay and FilmMaker now use the EFT rendering profile for each map. Fixed excessively dark lighting in The Lab.
- Muzzle flashes use the weapon's EFT components and light settings. Bullet impacts use EFT effects for the surface hit.
- Added **Show report** to FilmMaker's **F1** help panel.

## Compatibility

Existing SPT 5 recordings open without conversion. Older replays may lack action commands or surface data, so movement and impacts can be approximate. Record a new raid for full detail. Weather, some effects and sound may differ from the live raid.

Back up new recordings before downgrading. SPT 4 recordings cannot be imported.
