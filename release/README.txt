ProteusVR 1.1.1 for Windows

ProteusVR is an unofficial VR mod for Proteus. You need Steam Proteus build
26897856, 64-bit Windows 11, .NET Framework 4.8 or 4.8.1, and a headset set
up and working with SteamVR.

1. Extract the entire ProteusVR-1.1.1-windows.zip archive to a writable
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

What's new in v1.1.1

- Fixed environmental interactions that previously ignored headset tracking.
- Looking at the sun now triggers its original glare and sound effects.
- Aurora, meteor and spirit guide sounds, ghost dust and tower teleportation
  now respond to where you're looking.
- Fixed scenery, rain clouds and rainfall disappearing when looking
  around independently of your character.
- Reduced visual artifacts around the sun, moon, towers and spirit statues.
- Fixed potential crashes when looking directly at the sun or loading
  saved postcards.

Mouse, keyboard, and Xbox controller support are still available. Gamepad
support was tested with Xbox Elite Series 2, DualShock 4, and DualSense.
The other VR controller families await physical testing. Community testing
and feedback are welcome.

Controls

Keep the game window focused.

Movement follows your character's facing direction. Look around independently
with your headset to experience directional environmental effects.

SteamVR controllers: Point or move with the left stick. Turn with the
right stick. Click the sticks to change options pages. Release controls
after loading, switching menus or closing the dashboard. Use Back to leave
a submenu or hold it during gameplay to return to the title.

Controller                Confirm        Island Menu         Back           Recenter
PS VR2 Sense              Cross          Options tap/Circle  Triangle       Hold L3 + R3
Meta Quest/Oculus Touch   A              B                   Y              X
Valve Index               Right A        Right B             Left B         Left A
Steam Frame               A              B                   D-pad down     View
HTC Vive wands            Right trigger  Right menu          Left trigger   Left menu
HTC Vive Cosmos           A              B                   Y              X
HTC Vive Focus 3          A              B                   Y              X
Windows Mixed Reality     Right trigger  Right menu          Left trigger   Left menu
Pico                      A              B                   Y              X

On PS VR2 Sense, hold L3 + R3 for about 0.65 seconds to recenter the title
screen or island view. Tap and release Options within 350 ms to open or
close the island menu, or press Circle. Hold Options for the headset's
normal recentering function. Press PS to open the SteamVR dashboard.
Individual stick clicks change options pages on release.

Vive wands use the trackpads for movement and turning. Lift your thumbs to
stop. Vive wands and Windows Mixed Reality controllers use grips for options
pages. Customize controller bindings through SteamVR while ProteusVR is
running. If the packaged bindings fail verification, extract the ZIP into
a fresh folder.

Report compatibility at https://github.com/smurren/ProteusVR/issues.
Include your headset, controller, how it is connected, and which bindings
worked or needed changes. The VR controller guide has more compatibility
details and reporting tips.
https://github.com/smurren/ProteusVR/blob/v1.1.1/docs/motion-input.md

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
