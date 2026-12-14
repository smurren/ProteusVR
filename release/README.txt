ProteusVR 1.0.0 for Windows

ProteusVR is an unofficial VR mod for Proteus. You need Steam Proteus build
26897856, 64-bit Windows 11, .NET Framework 4.8 or 4.8.1, and a headset set
up and working with SteamVR.

1. Extract the entire ProteusVR-1.0.0-windows.zip archive to a writable
   folder outside Steam and Program Files. Allow about 110 MiB of free space.
2. Start SteamVR and make sure it recognizes your headset.
3. Launch ProteusVR.exe from the extracted folder. The first launch verifies
   the Steam game files and prepares a separate Game folder for VR.

If asked for the game folder, open Proteus > Manage > Browse local files
in Steam and paste the folder path into the launcher. You can also run this
from the extracted folder in Windows PowerShell, replacing the example path:

    .\ProteusVR.exe --game-dir "C:\Program Files (x86)\Steam\steamapps\common\Proteus"

If file verification fails, use Proteus > Properties > Installed Files >
Verify integrity of game files in Steam, then check that the installed build
is supported.

Keep the game window focused. Play with mouse and keyboard, a compatible
gamepad or SteamVR motion controllers (experimental).

SteamVR controllers: Point or move with the left stick. Turn and look with
the right stick. Click the sticks to change options pages. Release controls
after loading, switching menus or closing the dashboard. Use Back to leave
a submenu or hold it during gameplay to return to the title.

Controller             Confirm     Menu        Back        Recenter
PS VR2 Sense (Sony)    Cross       Options tap Triangle    Hold L3 + R3
Touch/Pico/Cosmos      A           B           Y           X
Vive Focus 3           A           B           Y           X
Valve Index            Right A     Right B     Left B      Left A
Steam Frame            A           B           D-pad down  View
Vive wands / WMR       R trigger   R menu      L trigger   L menu

PS VR2 Sense passed physical acceptance with Sony's official PC driver,
including title and island recentering, Options tap, and native Options hold.
The eight other defaults passed static checks and await community
hardware confirmation.
Physically tested gamepads are Xbox Elite Series 2, DualShock 4 and
DualSense. Both PlayStation gamepads passed over USB and Bluetooth.

On Sense, hold both stick clicks (L3 + R3) for about 0.65 seconds to
reposition the VR title panel or recenter the island view, as with F3.
Release Options within 350 ms to toggle the island menu. Circle also
toggles the menu. Hold Options until Sony resets the headset's line of
sight. PS opens the SteamVR dashboard. Individual stick clicks change
options pages on release. Square is available for custom bindings.
The dedicated Recenter action remains rebindable in SteamVR.

Wands use trackpad touch instead of sticks. Lift your thumbs to stop.
Wands and WMR use grips for options pages. If a binding needs adjustment,
use the running application's SteamVR binding editor. Keep the packaged
JSON files unchanged.
If input files fail verification, extract the ZIP into a fresh folder.

Report compatibility at https://github.com/smurren/ProteusVR/issues.
Include controller, connection, headset, SteamVR and driver versions,
whether defaults worked, and any action and button changed. Live checks
for personal binding persistence, community publishing, relocation,
and extended mixed input or controller reconnect behavior are deferred.

Mouse and keyboard (defaults): W/A/S/D moves, and moving the mouse turns.
Hold the left mouse button to move forward or the right mouse button to
move backward. Space interacts, F1 opens or closes the in-game menu, and
you can point and left-click to select menu items. Press F3 to reposition
the VR title panel or recenter the island view.

Gamepad (Xbox-style names): The left stick moves, the right stick turns,
A interacts, and Menu / Start opens or closes the in-game menu. Point
with the left stick and press A to select a menu item. Hold both
thumbstick buttons (L3 + R3) for about 0.65 seconds to recenter on the island.

Look straight ahead to recenter. The game's options include mouse look
and alternate keyboard movement and turning layouts.

Headset and hardware coverage is limited, and minimum hardware requirements
have yet to be established. Flat leaves and some ground textures can shimmer
slightly while moving. Occasional stuttering may occur in densely vegetated
areas. If performance is uneven, try lowering SteamVR's rendering resolution
and relaunch ProteusVR.

If startup fails, check ProteusVR-Setup.log in the extracted folder and
ProteusVR-VR.log or ProteusVR.log in Game if present. Remove private paths
before sharing logs.

Launch the original game through Steam for flat play. Both versions share
settings and postcards, so close one before starting the other. To update,
extract the new release to a fresh folder. To uninstall, close ProteusVR and
delete its extracted folder. Keep Documents\Proteus for settings and postcards.

LICENSE.txt covers original ProteusVR project material. See LICENSE-OpenVR.txt
and THIRD-PARTY-NOTICES.txt for dependency terms. SHA256SUMS.txt records the
payload checksums. The download page provides the ZIP checksum separately.
