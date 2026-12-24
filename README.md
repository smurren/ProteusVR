# ProteusVR

ProteusVR is a free, open-source VR mod for [Proteus](https://store.steampowered.com/app/219680/Proteus/) that brings its procedurally generated world, changing seasons, and interactive soundtrack to virtual reality through SteamVR.

## Features

- Stereoscopic VR rendering with positional and rotational head tracking.
- Mouse and keyboard, gamepad, and VR motion controller support with independent head movement.
- VR-compatible menus and headset recentering.
- VR-specific visual and performance improvements.
- Automatic first-run game preparation.
- No modifications to the original game installation.

## What's New in v1.1.1

- Fixed environmental interactions that previously ignored headset tracking.
- Looking at the sun now triggers its original glare and sound effects.
- Aurora, meteor and spirit guide sounds, ghost dust and tower teleportation now respond to where you're looking.
- Fixed scenery, rain clouds and rainfall disappearing when looking around independently of your character.
- Reduced visual artifacts around the sun, moon, towers and spirit statues.
- Fixed potential crashes when looking directly at the sun or loading saved postcards.

## Requirements

- Proteus installed through Steam (supported build: `26897856`).
- 64-bit Windows 11.
- .NET Framework 4.8 or 4.8.1.
- A SteamVR-compatible headset.
- A VR-capable PC.

## Installation

1. Download `ProteusVR-1.1.1-windows.zip` from the [latest release](https://github.com/smurren/ProteusVR/releases/latest).
2. Extract the entire ZIP into a writable folder outside your Steam installation and Program Files.
3. Start SteamVR and make sure your headset is ready.
4. Launch `ProteusVR.exe`.

On first launch, ProteusVR automatically locates your Steam installation, verifies the game files, and prepares a separate `Game` folder for VR. Allow approximately 110 MiB of additional disk space.

If automatic detection fails, locate the game through Steam by selecting **Proteus → Manage → Browse local files** and provide the requested directory.

No compilation or additional mod manager is required.

## Controls

Play with mouse and keyboard, a compatible gamepad, or SteamVR motion controllers. Keep the game window focused.

Movement follows your character's facing direction. Look around independently with your headset to experience directional environmental effects.

### Mouse, Keyboard and Gamepad

| Action | Mouse and keyboard (defaults) | Gamepad (Xbox-style names) |
| --- | --- | --- |
| Move | W/A/S/D. Hold left mouse button to move forward or right mouse button to move backward. | Left stick |
| Turn | Move the mouse | Right stick |
| Interact | Space | A |
| Open or close the in-game menu | F1 | Menu / Start |
| Select a menu item | Point and left-click | Point with the left stick, then press A |
| Recenter | F3 | Hold L3 + R3 for about 0.65 seconds on the island |

Look straight ahead to recenter. The game's options include mouse look and alternate keyboard movement and turning layouts.

### VR Motion Controllers

Use the left stick to move or point in menus and the right stick to turn. Use Back to leave a submenu, or hold Back on the island to return to the title screen.

The following default controller bindings are included:

| Controller | Interact / Confirm | Island Menu | Back | Recenter |
| --- | --- | --- | --- | --- |
| PS VR2 Sense | Cross | Options tap or Circle | Triangle | Hold L3 + R3 |
| Meta Quest / Oculus Touch | A | B | Y | X |
| Valve Index | Right A | Right B | Left B | Left A |
| Steam Frame | A | B | D-pad down | View |
| HTC Vive wands | Right trigger | Right menu | Left trigger | Left menu |
| HTC Vive Cosmos | A | B | Y | X |
| HTC Vive Focus 3 | A | B | Y | X |
| Windows Mixed Reality | Right trigger | Right menu | Left trigger | Left menu |
| Pico | A | B | Y | X |

Click the left or right stick to switch between options pages. Vive wands and Windows Mixed Reality controllers use the left and right grips instead. Vive wands use the trackpads for movement and turning.

**PS VR2 Sense:**

- Hold L3 + R3 for about 0.65 seconds to recenter the title screen or island view.
- Tap Options within 350 ms to open or close the in-game menu.
- Hold Options for the headset's normal recentering function.
- Press the PS button to open the SteamVR dashboard.

Controller bindings can be customized through SteamVR while ProteusVR is running.

See the [VR controller guide](docs/motion-input.md) for additional information.

## Compatibility and Known Issues

Gamepad support has been tested with the Xbox Elite Series 2, DualShock 4, and DualSense controllers. VR motion controller support has been tested with PS VR2 Sense.

Other VR hardware has not yet been physically tested or verified. Community testing and feedback are welcome.

ProteusVR uses SteamVR's recommended rendering resolution. Performance will vary depending on your hardware and resolution settings. Minimum hardware requirements have not yet been established.

- Flat leaves and some ground textures may exhibit minor visual shimmer.
- Occasional stuttering may occur in densely vegetated areas.

## Troubleshooting

- **Game files fail verification:** In Steam, open **Proteus → Properties → Installed Files → Verify integrity of game files**. Ensure that the installed game build is supported.
- **VR fails to start:** Make sure SteamVR recognizes your headset before launching ProteusVR. If initialization keeps failing even after SteamVR detects your headset, try restarting Windows.
- **Controller issues:** Check your active controller bindings in SteamVR. See the [VR controller guide](docs/motion-input.md) for additional information.
- **Performance issues:** Try reducing ProteusVR's rendering resolution in SteamVR and relaunching the game.

For additional troubleshooting, check `ProteusVR-Setup.log` in the extracted folder and `ProteusVR-VR.log` or `ProteusVR.log` in the `Game` folder, if present. Redact personal information before sharing logs.

## Updating and Uninstalling

To update, download and extract the latest release into a new folder.

To uninstall, close ProteusVR and delete its extracted folder.

The original game remains playable through Steam. Both versions share settings and postcards stored in `Documents\Proteus`. Close one version before starting the other, and retain this directory to preserve your saved data.

## Potential Future Improvements

Possible areas for future development include OpenXR support, further CPU and rendering optimizations, improved ground-texture stability, additional VR comfort and configuration options, and broader hardware testing.

## Building from Source

See the [build guide](docs/build.md) for step-by-step instructions to compile and run ProteusVR.

The [architecture overview](docs/architecture.md) explains how the mod works, and the [release guide](docs/release.md) covers packaging and distribution.

## License

ProteusVR is released under the [MIT License](LICENSE). Third-party dependencies retain their respective licenses.

ProteusVR is an unofficial modification and is not affiliated with the original game's developers. No original game files are distributed with the mod.
