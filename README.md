# ProteusVR

ProteusVR is a free, open-source VR mod for [Proteus](https://store.steampowered.com/app/219680/Proteus/) that brings its procedurally generated world, changing seasons, and interactive soundtrack to virtual reality through SteamVR.

## Features

- Stereoscopic VR rendering with positional and rotational head tracking.
- Mouse and keyboard, gamepad and experimental SteamVR controller input with independent head movement.
- VR-compatible menus and headset recentering.
- VR-specific visual and performance improvements.
- Automatic first-run game preparation.
- No modifications to the original game installation.

## Requirements

- Proteus installed through Steam (supported build: `26897856`).
- 64-bit Windows 11.
- .NET Framework 4.8 or 4.8.1.
- A SteamVR-compatible headset.
- A VR-capable PC.

## Installation

1. Download `ProteusVR-1.0.0-windows.zip` from the [latest release](https://github.com/smurren/ProteusVR/releases/latest).
2. Extract the entire ZIP into a writable folder outside your Steam installation and Program Files.
3. Start SteamVR and make sure your headset is ready.
4. Launch `ProteusVR.exe`.

On first launch, ProteusVR automatically locates your Steam installation, verifies the game files, and prepares a separate `Game` folder for VR. Allow approximately 110 MiB of additional disk space.

If automatic detection fails, locate the game through Steam by selecting **Proteus → Manage → Browse local files** and provide the requested directory.

No compilation or additional mod manager is required.

## Controls

Keep the game window focused. SteamVR motion-controller support is available in development builds from this branch. The published 1.0.0 ZIP predates it.

| Action | Mouse and keyboard (defaults) | Gamepad (Xbox-style names) |
| --- | --- | --- |
| Move | W/A/S/D. Hold left mouse button to move forward or right mouse button to move backward. | Left stick |
| Turn | Move the mouse | Right stick |
| Interact | Space | A |
| Open or close the in-game menu | F1 | Menu / Start |
| Select a menu item | Point and left-click | Point with the left stick, then press A |
| Recenter in ProteusVR | F3 at the VR title or on the island | Hold L3 + R3 for about 0.65 seconds on the island |

Look straight ahead to recenter. The game's options include mouse look and alternate keyboard movement and turning layouts.

### SteamVR controllers (development builds)

Move the left stick to point in menus or walk. The right stick turns and looks up or down. Release the controls after loading or closing the dashboard. Use Back to leave a submenu, or **hold Back on the island** to return to the title.

| Controller | Interact / confirm | Island menu | Back | Recenter |
| --- | --- | --- | --- | --- |
| PS VR2 Sense (Sony PC driver) | Cross | Options tap (up to 350 ms) or Circle | Triangle | Hold L3 + R3 for about 0.65 seconds |
| Touch, Pico, Cosmos, Vive Focus 3 | A | B | Y | X |
| Index | Right A | Right B | Left B | Left A |
| Steam Frame | A | B | D-pad down | View |
| Vive wands, Windows Mixed Reality | Right trigger | Right menu | Left trigger | Left menu |

Click the left or right stick for the previous or next options page. On Sense, the page changes when you release an individual click. Wands and Windows Mixed Reality use the left and right grips for pages. On wands, **touch** the trackpads in place of the sticks and lift your thumbs to stop.

On Sense, release Options within 350 ms to toggle the island menu. Hold Options until Sony resets the headset's line of sight. For game-level alignment, hold both stick clicks to reposition the VR title panel or recenter the island view, just as with F3. The PS button opens the SteamVR dashboard. Square is available for custom bindings. The dedicated **Recenter** action remains available in the binding editor and is the default on the other listed motion controllers.

## Compatibility and Known Issues

| Input | Validation |
| --- | --- |
| Xbox Elite Series 2, DualShock 4 (USB and Bluetooth), DualSense (USB and Bluetooth) | Physically validated conventional gamepads |
| PS VR2 Sense with Sony's official PC driver | Physically validated in native VR, including title and island recentering, Options tap, and Sony's native Options hold |
| Meta Quest / Oculus Touch, Steam Frame, Valve Index, Vive wands, Vive Cosmos, Windows Mixed Reality, Pico, Vive Focus 3 | Default SteamVR bindings implemented and statically validated. Community hardware confirmation pending. |

See the [binding details and community reporting guide](docs/motion-input.md#report-controller-compatibility). Live testing of personal binding persistence, community publishing, portable relocation, and extended mixed-input and reconnect behavior is deferred.

ProteusVR uses SteamVR's recommended rendering resolution. Performance will vary depending on your hardware and resolution settings.

Compatibility across different VR systems has not been extensively tested, and minimum hardware requirements have not yet been established.

- Flat leaves and some ground textures may exhibit minor visual shimmer.
- Occasional stuttering may occur in densely vegetated areas.

## Troubleshooting

- **Game files fail verification:** In Steam, open **Proteus → Properties → Installed Files → Verify integrity of game files**. Ensure that the installed game build is supported.
- **VR fails to start:** Make sure SteamVR recognizes your headset before launching ProteusVR.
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
