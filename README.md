# ProteusVR

ProteusVR is a free, open-source VR mod for [Proteus](https://store.steampowered.com/app/219680/Proteus/) that brings its procedurally generated world, changing seasons, and interactive soundtrack to virtual reality through SteamVR.

## Features

- Stereoscopic VR rendering with positional and rotational head tracking.
- Mouse and keyboard or gamepad controls with independent head movement.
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

Play with mouse and keyboard or a compatible gamepad. VR motion controllers are not currently supported. Keep the game window focused.

| Action | Mouse and keyboard (defaults) | Gamepad (Xbox-style names) |
| --- | --- | --- |
| Move | W/A/S/D. Hold left mouse button to move forward or right mouse button to move backward. | Left stick |
| Turn | Move the mouse | Right stick |
| Interact | Space | A |
| Open or close the in-game menu | F1 | Menu / Start |
| Select a menu item | Point and left-click | Point with the left stick, then press A |
| Recenter headset view | F3 | Hold L3 + R3 for about 0.65 seconds |

To recenter, look straight ahead while on the island. The game's options include mouse look and alternate keyboard movement and turning layouts.

## Compatibility and Known Issues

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