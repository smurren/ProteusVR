# SteamVR motion input

The maintainer passed native gameplay on **PS VR2 Sense with Sony's official PC driver** using the production-equivalent portable build. The eight other motion-controller defaults have passed static checks and await community hardware confirmation. The preceding physical gamepad checkpoint covers Xbox Elite Series 2, DualShock 4 (USB and Bluetooth), and DualSense (USB and Bluetooth). Conventional gamepads and mapping overrides use SDL.

## Initial Sense run

The December 13, 2026 session used SteamVR 2.19.7 on a 120 Hz PS VR2. The maintainer reported normal gameplay and confirmed that Options and Square both recenter, with Square acting immediately.

- **Input**. OpenVR supplied `IVRInput_010`. The client confirmed registration of `Game/actions.json` and the server loaded the shipped Sense default for `system.generated.proteusvr.exe`. Four startup binding failure events align with missing SteamVR bindings for the gamepad and the PS VR2 HMD. Conventional input uses SDL. Twelve startup messages exhausted ProteusVR's input log budget before it printed an active-action mask. Successful default loading and usable controls establish that the Sense action path worked. The live `0xFF` mask and subsequent mask transitions remain unverified.
- **Lifecycle**. The logs cover title, island generation and entry, dashboard input suspension and recovery, return to title, and clean shutdown. Sony logged brief controller pose loss and reacquisition. Sleep and Bluetooth disconnect/reconnect still need a deliberate input test.
- **Rendering**. Effective resolution scale 1.0 at 4164×4244 per eye, 4× MSAA, and streamed sharp vegetation were active. The app submitted 25,262 island stereo pairs at 119.8 Hz across the island interval. The compositor recorded 7 dropped and 1,866 reprojected frames in its cumulative counters. These session-wide observations provide a production settings check. They cannot isolate a performance change from motion input.

### Recentering on Sense

| Input | Effect |
| --- | --- |
| Sense L3 / R3 | Previous / next options page. The app reads the gamepad chord from physical Player One only. |
| Conventional gamepad L3 + R3 | Hold both for about 0.65 seconds in eligible gameplay to recenter in ProteusVR. |
| Sense Options | Hold for Sony's system reset of the headset's line of sight. |
| Sense Square | Recenter in ProteusVR on a fresh press while focused and anchored on the island with the menu closed. The action can be rebound. |

Sony's driver logged five Options long presses and corresponding OpenVR zero-pose updates. The four presses after the island anchor was established line up with ProteusVR's standing-origin notices. ProteusVR logs these notices and keeps its in-game reference until the player explicitly recenters. Later in the run, the app logged ten `Full VR recenter via SteamVR` events. That label identifies the logical action. The shipped binding maps it to Square, and the maintainer confirmed the response. The log does not count raw physical presses.

System recenter changes the tracking reference used to deliver poses to the game. ProteusVR recenter captures the current head position and horizontal heading in that tracking space, then aligns the view to the avatar's eye position and body heading. A system reset can therefore change the in-game view while the previous app reference is still in use. If the view needs alignment afterward, face forward and press Square once. Each default button triggers its own operation. The startup message and origin-change hint in this build list legacy gamepad or keyboard controls. Sense uses its dedicated action. [Sony's PC controls](https://www.playstation.com/en-us/support/hardware/psvr2/) · [OpenVR tracking origins](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr.h)

## Deferred validation

Live validation of these scenarios is deferred beyond this development checkpoint:

- Personal SteamVR binding persistence across launches and portable relocation, and community binding publishing for the generated application key.
- Extended mixed input with a gamepad and motion controllers, including overlapping actions and independent neutral recovery.
- Motion-controller sleep, disconnect, reconnect and held-input recovery across drivers.

The automated fixtures covered mixed input, loss of availability, recovery and manifest loading from a prepared folder. A second portable folder passed installer and payload checks. Launching VR from the relocated folder and retaining SteamVR personal bindings remain unverified.

## Report controller compatibility

Try the shipped default. Check title and options navigation, movement and turning on an island, Confirm, Menu, Recenter, and Back. For Vive wands, check whether resting a thumb on the pad causes unwanted movement.

Open a compatibility report in the [ProteusVR issue tracker](https://github.com/smurren/ProteusVR/issues). Include the ProteusVR build, headset and controller models, connection method, SteamVR and driver versions, and the controller type if shown. Say whether SteamVR used the default, a remap or a personal binding. List any missing actions and any adjustments that worked, giving the action name, hand, button or axis, and activation mode if known. You can include relevant `Game/ProteusVR-VR.log` lines after redacting personal paths and device IDs.

## Defaults and evidence

[actions.json](../input/actions.json) references one `bindings_<controller_type>.json` per row. All nine files cover **8/8** logical actions and passed static source, side, mode and component checks. Only the Sony PC driver Sense row has initial hardware acceptance. Each direct binding takes precedence over compatibility remapping when selected as the default. SteamVR owns user overrides.

Paths below follow `/user/hand/{left,right}/input/`. Sticks use joystick position for Move and Turn and left/right click for Previous/Next options page. The last two rows use left/right grip clicks for those pages. The four button columns use button click. L and R specify the hand.

| Controller type | Axis sources L / R | Confirm | Menu | Back | Recenter | Direct evidence |
| --- | --- | --- | --- | --- | --- | --- |
| `playstation_vr2_sense` | left_stick / right_stick | R cross | R circle | L triangle | L square | Sony Sense profile, legacy binding and Touch remapping |
| `oculus_touch` | joystick | R a | R b | L y | L x | Oculus touch profile, also a compatibility source |
| `frame_controller` | thumbstick | R a | R b | L dpad_down | L view | Frame profile and [Valve controls](https://partner.steamgames.com/doc/steamhardware/steamframe/input) |
| `knuckles` | thumbstick | R a | R b | L b | L a | Index controller profile, also a compatibility source |
| `vive_cosmos_controller` | joystick | R a | R b | L y | L x | SteamVR Home Cosmos binding and default remapping |
| `pico_controller` | joystick | R a | R b | L y | L x | VR Link and default Pico profiles |
| `vive_focus3_controller` | joystick | R a | R b | L y | L x | VR Link Focus 3 profile |
| `vive_controller` | trackpad | R trigger | R application_menu | L trigger | L application_menu | HTC Vive controller profile and compositor binding, also a compatibility source |
| `holographic_controller` | joystick | R trigger | R application_menu | L trigger | L application_menu | SteamVR Home holographic binding, compositor and default remapping |

The local evidence was SteamVR build `27305959` and PlayStation VR2 App build `19697519`. [The profile check](../tests/motion-bindings.ps1) records the specific driver and SteamVR Home file locations. Wands use trackpad position on touch with the center dead zone. Lift both thumbs to stop. This preserves analog travel without continuous hard presses. Touch away from center can move or turn immediately.

- Quest devices reporting Touch use its direct default. Other types depend on the driver's [automatic rebinding layouts](https://github.com/ValveSoftware/openvr/blob/master/docs/Driver_API_Documentation.md#automatic-rebinding) or manual bindings. Valve documents Touch fallback on Frame when native bindings are absent. Sony's driver also prioritizes Touch for compatibility. The direct files avoid relying on simulated device types.
- **Sense driver difference**. Sony's PC driver and SteamVR's VR Link profile both advertise `playstation_vr2_sense`. VR Link uses `joystick` on each hand. The supplied file targets Sony. If using the streaming profile, rebind both positions and clicks in SteamVR. A direct binding under that same type can prevent automatic Touch fallback. [Sony's PC controls](https://www.playstation.com/en-us/support/hardware/psvr2/) reserve PS for the dashboard and holding Options for line-of-sight reset. [The Alyx binding example](https://github.com/vortigauntlet/psvr2-alyx-hapticsmod/blob/main/tools/fix_options_button.py) illustrates the Options path and the project's README explains Touch remapping. ProteusVR leaves both controls alone.
- Driver availability, mixed hardware, community publishing and automatic fallback for unlisted types remain unverified. A matching HMD name says nothing about controller input.

## Runtime and portability

[VrSession](../openvr/VrSession.cs) acquires the generated `CVRInput` wrapper through the existing session's function table lookup. [MotionInput](../openvr/MotionInput.cs) registers the full path beside the running child before the first event poll or action update, then caches the set and action handles. The probe and flat launch opt out. No second initialization, device emulation, device polling by headset model or new dependency is involved.

The Sense run used the standalone scene key `system.generated.proteusvr.exe`. Keep the executable name, action paths and set stable. A different key could split application-specific resolution and performance preferences. ProteusVR uses SteamVR's generated identity and supplies the action manifest on each launch with relative binding URLs. Valve documents binding saves for generated keys. Persistence for this app is deferred. [Valve's SteamVR notes](https://store.steampowered.com/news/posts/?appids=250820&enddate=1574890720)

The installer checks the JSON payload against the ZIP checksums and includes those hashes in the readiness marker. A missing or damaged input file disables the optional group. Re-extract to a fresh directory to restore defaults. Package checksum list, executable, library and stock integrity requirements still apply. Customize bindings through SteamVR instead of changing shipped files.

### Sampling and safety

- The supported build's Wuwei tick copies previous state then reads Player One once. [GameVr](../vr/GameVr.cs) samples there after event and focus handling. One successful action update supplies two vectors and six button levels for the tick. Both eyes and gameplay use the same state. Inactive values are ignored. Failed calls discard partial samples and retry handle resolution after 60 eligible ticks or on a binding change. Registration failure or a polling exception leaves conventional input available.
- [VrControls](../vr/VrControls.cs) keeps positive Y up and the stock independent 0.27 axis cutoff. The stronger whole vector wins per stick, with ties going to the physical pad. Combined button levels go through Wuwei's existing edge detector. Idle motion leaves the filtered pad untouched. The physical pad alone drives the original 0.65-second recenter chord.
- The stock title, postcard and options code uses both axes, A, B and shoulder page shortcuts. D-pad navigation duplicates stick navigation. Island gameplay uses Start, A and held Back. Trigger time adjustment is cheat-only. Back therefore selects B in menus and held Back in play. The recenter edge is consumed once with tracking anchored, menu closed, focus present and no quit request. It shares the existing anchor math.
- Motion requires neutral on startup, changed action availability, disconnect/reconnect, binding changes, dashboard and focus transitions, loading and entering/leaving gameplay. Each input source rearms independently. Interrupted motion turning clears residual smoothing. Runtime events and the active mask provide availability signals, so a driver that silently freezes active samples without reporting a change still needs physical investigation.

### ABI and implementation references

The verified [v2.5.1 C# declarations](https://github.com/ValveSoftware/openvr/blob/ae46a8dd0172580648c8922658a100439115d3eb/headers/openvr_api.cs), [C API](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr_capi.h) and [native header](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr.h) govern the ABI. [MotionSmoke](../tests/MotionSmoke.cs) exercises the generated wrapper with an in-memory function table in the x86 fixture. Win32 uses stdcall, 32 four-byte slots, UTF-8 strings, 64-bit handles, one-byte action booleans and sequential Windows alignment (pack 8). Set, analog and digital structures are 32, 48 and 24 bytes. Slots 0–2 register and resolve, slot 3 is input-source lookup, and slots 4–6 update and read digital and analog data. Device restriction zero accepts either hand.

[Valve's input guide](https://github.com/ValveSoftware/openvr/wiki/SteamVR-Input), [manifest format](https://github.com/ValveSoftware/openvr/wiki/Action-manifest) and [HelloVR OpenGL](https://github.com/ValveSoftware/openvr/blob/master/samples/hellovr_opengl/hellovr_opengl_main.cpp) informed initialization order, handle caching, unrestricted reads and active checks.

The following upstream branch references were reviewed for patterns. No mod code, assets or binaries were imported.

- UEVR master [VR.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/VR.cpp), [VR.hpp](https://github.com/praydog/UEVR/blob/master/src/mods/VR.hpp), [OpenVR.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/vr/runtimes/OpenVR.cpp), [Bindings.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/vr/Bindings.cpp) and [controls](https://docs.uevr.io/usage/vr_controller_bindings.html) informed cached action polling, controller roles, layout and translation into familiar gamepad controls. Pose-based controller selection and XInput hooks are unnecessary here. [All rights reserved](https://github.com/praydog/UEVR/blob/master/LICENSE).
- REFramework master [Bindings.cpp](https://github.com/praydog/REFramework/blob/master/src/mods/vr/Bindings.cpp) informed per-controller sources, stick positions and button modes. [MIT license](https://github.com/praydog/REFramework/blob/master/LICENSE).

For future ports, keep the runtime boundary at one normalized sample per simulation tick. Audit the real menu consumers separately from gameplay, verify driver-specific paths even for identical type strings, retain the existing application identity when possible and test rearming independently from rendering.
