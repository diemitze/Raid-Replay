# Raid Replay 2.0.0

Changes since 1.2.1 · SPT 5.0.1 · EFT 1.3.5.1.48982

## Movement and weapons

- Recordings now capture movement, viewing direction, stance and action commands. EFT's controllers handle animation transitions.
- Players can perform hand actions while sprinting. Improved reloads, magazine and chamber checks, grenade handling and throws.
- Fixed characters drifting away from their tactical markers and corrected weapon poses when switching between first and third person.
- Replay now captures frames after Unity updates character meshes. This reduces visible hand and head lag during sharp turns.
- Improved how actions resume after seeking. Falls and 3D hit reviews preserve detailed poses when the recording includes them.

## Lighting, effects and diagnostics

- Replay now uses the EFT rendering profile for each map. Fixed excessively dark lighting in The Lab.
- Muzzle flashes use the weapon's EFT components and light settings. Bullet impacts use EFT effects for the surface hit.

## Compatibility

Existing SPT 5 recordings open without conversion. Older replays may lack action commands or surface data, so movement and impacts can be approximate. Record a new raid for full detail. Weather, some effects and sound may differ from the live raid.

Back up new recordings before downgrading. SPT 4 recordings cannot be imported.
