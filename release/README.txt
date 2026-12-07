ProteusVR 1.0.0 for Windows

ProteusVR is an unofficial VR mod for Proteus. You need Steam Proteus build
26897856, 64-bit Windows 11, .NET Framework 4.8 or 4.8.1, a headset set up
and working with SteamVR, and a gamepad.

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

Use a gamepad to play. The left stick moves, the right stick turns, A
interacts or selects, and Menu / Start opens the menu. In the island, look
straight ahead and hold both stick clicks (L3 + R3) for about 0.65 seconds,
or press F3 with the game window focused, to recenter. VR motion controllers
are unsupported.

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
