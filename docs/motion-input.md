# VR controller guide

ProteusVR introduced SteamVR motion controller support in v1.1.0, including default bindings for PS VR2 Sense and eight additional VR controller families. With ProteusVR running, select it in SteamVR's controller binding editor to change the layout. The published v1.0.0 package predates motion controller support.

Physical VR motion controller testing covered **PS VR2 Sense with Sony's official PC driver**. The other eight defaults passed static binding and installed-profile checks and await physical testing. Gamepad testing covered Xbox Elite Series 2, PS4 (DualShock 4) over USB and Bluetooth, and PS5 (DualSense) over USB and Bluetooth. [Custom SDL mapping instructions](build.md#use-a-custom-mapping-with-the-portable-launcher)

## Final Sense acceptance

The December 13, 2026 acceptance session used SteamVR 2.19.7 on a 120 Hz PS VR2. The maintainer confirmed L3 + R3 recentering at the VR title and on the island, Options tap for opening and closing the island menu, and Sony's native reset on Options hold. The runtime loaded the shipped Sense default and ProteusVR logged the active mask `0x71F`, title and island chord activations, and return to title. The build ran at effective scale 1.0 with 4× MSAA.

The maintainer observed visually equivalent results from Options hold and L3 + R3 in that session. Sony's log identifies the Options holds as standing-origin resets, and the next island chord records the same prior game anchor across two of those resets. The reason for the improved native alignment over the initial Sense run remains unconfirmed.

### Initial Sense run

The first run on December 13 used the same SteamVR version and headset refresh rate. It confirmed gameplay, dashboard recovery and return to title. Sony logged temporary controller pose loss, and the startup input messages exhausted the app's log budget before an active mask was recorded. The initial binding used a fresh Square press for island recenter. The app logged ten dedicated recenter events separately from Sony's Options resets.

That run used effective scale 1.0 at 4164×4244 per eye, 4× MSAA and streamed sharp vegetation. Across the island interval it submitted 25,262 stereo pairs at 119.8 Hz. The compositor's cumulative counters showed 7 dropped and 1,866 reprojected frames.

## Sense controls

| Input | Effect |
| --- | --- |
| Keyboard F3 | Reposition the VR title panel or recenter the island view. |
| Conventional gamepad L3 + R3 | Hold both for about 0.65 seconds in eligible gameplay to recenter in ProteusVR. |
| Sense L3 + R3 | Hold both for about 0.65 seconds to reposition the VR title panel or recenter the island view. Release both before repeating. |
| Sense L3 / R3 individually | Release the click to go to the previous / next options page. Overlapping clicks cancel paging. |
| Sense Options | Press and release within 350 ms to toggle the island menu. Hold until Sony resets the headset's line of sight. |
| Sense Circle | Also toggles the island menu. |
| Sense Square | Available for custom bindings. |
| Sense Triangle / PS | Triangle goes back or returns to title when held in gameplay. PS opens the SteamVR dashboard. |

### Title and island recenter

On the initial VR title and on return from an island, F3 and the Sense stick chord both place the title panel in front of the current tracked head pose. They share the same panel placement operation without waiting for the automatic title alignment. The conventional gamepad chord and dedicated SteamVR Recenter action apply during island gameplay.

F3, the gamepad chord and the old dedicated Square action already converged in [GameVr.RenderStereo](../vr/GameVr.cs) after the compositor's `WaitGetPoses` in standing space. [GameTracking.TryAnchor](../vr/GameTracking.cs) captures the full current head position and horizontal heading. The view then aligns to the avatar's eye position and body yaw, preserving head pitch and roll. The Square action requested capture on its first sampled down edge. Extra time holding Square never updated that capture. The conventional chord instead captures after both clicks have held for about 0.65 seconds, allowing time to settle the headset. The new motion chord shares this timing and uses the focused, anchored, menu-closed, no-quit eligibility of gamepad recenter. F3 keeps its existing island-render focus gate, including the initial anchor and open menu.

A Sony reset changes the standing-space poses received by the app. ProteusVR retains its previous island anchor until an explicit in-game recenter. If alignment changes after the system reset, face forward and use either island shortcut. [Sony's PC controls](https://www.playstation.com/en-gb/support/hardware/pc-play-ps-vr2/) · [OpenVR tracking origins](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr.h)

### Options tap and hold

The installed Sony profile exposes the right-hand `/user/hand/right/input/options` as a clickable button. Sony remaps Touch Menu to `complex_button`/`single` on Options. Its compositor binding pairs `single` and `long` on the PS buttons and leaves Options to the Sony driver. These files establish native syntax. They leave open when Single fires with only one slot bound, whether it suppresses the Sony hold, and whether an interrupted press can emit a late action. The local UI describes Single as engaging on button-down, and the Alyx example uses ordinary `button`/`click` on Options. [Alyx Options example](https://github.com/vortigauntlet/psvr2-alyx-hapticsmod/blob/main/tools/fix_options_button.py) · [SteamVR activation modes](https://github.com/OpenVR-Advanced-Settings/OpenVR-AdvancedSettings/blob/master/docs/SteamVRInputGuide.md)

ProteusVR reads the ordinary SteamVR click level through an optional short-tap action. It emits one stock Start pulse on release after a valid press and release from the same runtime origin within 350 ms. Focus loss, dashboard changes, device and binding interruptions, menu or island transitions, and a reported standing-origin reset invalidate a pending tap. Automated fixtures cover these events and timing. Circle remains an alternative through the manifest's required direct Menu action.

### Release package smoke check

1. Launch the release package with SteamVR running and both Sense controllers connected. At the VR title, turn away from the panel and hold L3 + R3. Compare the result with F3 from the same head pose. Keep the game window focused.
2. Enter an island and keep the avatar still. From the same displaced head position and heading, compare F3 and a Sense L3 + R3 hold. Both should align to the same island view. Keep the clicks down past the first recenter and move your head slightly to check that it fires once. Release both before another hold.
3. Tap Options twice to open and close the island menu. With it closed, hold Options until Sony resets your line of sight. Verify that the menu stays closed through release.
4. Open the menu again and check normal navigation, Cross, individual stick clicks on the options pages, and Triangle Back. Close it and briefly check gamepad Start and the gamepad L3 + R3 hold. Walk and turn along a familiar route to compare clarity and pacing, then hold Triangle to return to the title. Verify the Sense chord repositions the returned panel.

## Deferred validation

The following scenarios still need live validation.

- Personal SteamVR binding persistence across launches and portable relocation, and community binding publishing for the generated application key.
- Extended mixed input with a gamepad and motion controllers, including overlapping actions and independent neutral recovery.
- Motion-controller sleep, disconnect, reconnect and held-input recovery across drivers.

The automated fixtures covered mixed input, loss of availability, recovery and manifest loading from a prepared folder. A second portable folder passed installer and payload checks. Launching VR from the relocated folder and retaining SteamVR personal bindings remain unverified.

## Report controller compatibility

Try the shipped default. Check title and options navigation, movement and turning on an island, Confirm, Menu, Recenter, and Back. For Vive wands, check whether resting a thumb on the pad causes unwanted movement.

Open a compatibility report in the [ProteusVR issue tracker](https://github.com/smurren/ProteusVR/issues). Include the ProteusVR build, headset and controller models, connection method, SteamVR and driver versions, and the controller type if shown. Say whether SteamVR used the default, a remap or a personal binding. List any missing actions and any adjustments that worked, giving the action name, hand, button or axis, and activation mode if known. You can include relevant `Game/ProteusVR-VR.log` lines after redacting personal paths and device IDs.

## Defaults and evidence

[actions.json](../input/actions.json) references one `bindings_<controller_type>.json` per row. All nine defaults cover movement, turning, confirm, menu, back, both options pages and island recenter. Validation accepts either dedicated page and recenter actions or the pair of explicit stick clicks. Sense uses Options for the optional Menu Tap action and Circle for the required direct Menu action. SteamVR owns user overrides.

Paths below follow `/user/hand/{left,right}/input/`. Sticks use joystick position for Move and Turn. Sense binds the clicks to explicit Left Stick Click and Right Stick Click actions. The other defaults retain Previous and Next on stick clicks, or on left and right grip clicks in the last two rows. L and R specify the hand.

| Controller type | Axis sources L / R | Confirm | Menu | Back | Recenter | Direct evidence |
| --- | --- | --- | --- | --- | --- | --- |
| `playstation_vr2_sense` | left_stick / right_stick | R cross | R options tap or R circle | L triangle | L3 + R3 hold | Physical acceptance with Sony's PC driver |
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
- **Sense driver difference**. Sony's PC driver and SteamVR's VR Link profile both advertise `playstation_vr2_sense`. VR Link uses `joystick` on each hand. The supplied file targets Sony. If using the streaming profile, check its button paths and rebind the positions and clicks in SteamVR if necessary. A direct binding under that same type can prevent automatic Touch fallback.
- The installed Touch, Frame and Index profiles expose clickable sticks on both hands. Their owners can bind those clicks to the two explicit actions in place of the corresponding page bindings. Their shipped defaults retain the existing dedicated Recenter shortcuts pending hardware confirmation of any layout change. Vive wands can use their left menu button or rebind Recenter to another suitable button.
- Driver availability, mixed hardware, community publishing and automatic fallback for unlisted types remain unverified. A matching HMD name says nothing about controller input.

## Runtime and portability

[VrSession](../openvr/VrSession.cs) acquires the generated `CVRInput` wrapper through the existing session's function table lookup. [MotionInput](../openvr/MotionInput.cs) registers the full path beside the running child before the first event poll or action update, then caches the set and action handles. The probe and flat launch opt out. No second initialization, device emulation, device polling by headset model or new dependency is involved.

The Sense run used the standalone scene key `system.generated.proteusvr.exe`. Keep the executable name, action paths and set stable. A different key could split application-specific resolution and performance preferences. ProteusVR uses SteamVR's generated identity and supplies the action manifest on each launch with relative binding URLs. Valve documents binding saves for generated keys. Persistence for this app is deferred. [Valve's SteamVR notes](https://store.steampowered.com/news/posts/?appids=250820&enddate=1574890720)

The installer checks the JSON payload against the ZIP checksums and includes those hashes in the readiness marker. A missing or damaged input file disables the optional group. Re-extract to a fresh directory to restore defaults. Package checksum list, executable, library and stock integrity requirements still apply. Customize bindings through SteamVR instead of changing shipped files.

### Sampling and safety

- The supported build's Wuwei tick copies previous state then reads Player One once. [GameVr](../vr/GameVr.cs) samples there after event and focus handling. One successful action update supplies two vectors and up to nine button levels for the tick. Both eyes and gameplay use the same state. Inactive values are ignored. Failed calls discard partial samples and retry handle resolution after 60 eligible ticks or on a binding change. Registration failure or a polling exception leaves conventional input available. The log reports the active mask and the availability of dedicated Recenter, the stick chord and Menu Tap.
- [VrControls](../vr/VrControls.cs) keeps positive Y up and the stock independent 0.27 axis cutoff. The stronger whole vector wins per stick, with ties going to the physical pad. Combined button levels go through Wuwei's existing edge detector. Idle motion leaves the filtered pad untouched. Each source has its own instance of the same 0.65-second hold detector, so clicks from different sources cannot combine.
- The stock title, postcard and options code uses both axes, A, B and shoulder page shortcuts. D-pad navigation duplicates stick navigation. Island gameplay uses Start, A and held Back. Trigger time adjustment is cheat-only. Back selects B in menus and held Back in play. Explicit motion stick clicks generate page pulses only in menus, after a completed individual click. An overlapping hold generates no page pulse, including when either stick is released first.
- Motion requires neutral on startup, changed action availability, disconnect/reconnect, binding changes, dashboard and focus transitions, loading and entering/leaving gameplay. Each input source rearms independently. Interrupted motion turning clears residual smoothing. Runtime events and the active mask provide availability signals, so a driver that silently freezes active samples without reporting a change still needs physical investigation.

### ABI and implementation references

The verified [v2.5.1 C# declarations](https://github.com/ValveSoftware/openvr/blob/ae46a8dd0172580648c8922658a100439115d3eb/headers/openvr_api.cs), [C API](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr_capi.h) and [native header](https://github.com/ValveSoftware/openvr/blob/v2.5.1/headers/openvr.h) govern the ABI. [MotionSmoke](../tests/MotionSmoke.cs) exercises the generated wrapper with an in-memory function table in the x86 fixture. Win32 uses stdcall, 32 four-byte slots, UTF-8 strings, 64-bit handles, one-byte action booleans and sequential Windows alignment (pack 8). Set, analog and digital structures are 32, 48 and 24 bytes. Slots 0–2 register and resolve, slot 3 is input-source lookup, and slots 4–6 update and read digital and analog data. Device restriction zero accepts either hand.

[Valve's input guide](https://github.com/ValveSoftware/openvr/wiki/SteamVR-Input), [manifest format](https://github.com/ValveSoftware/openvr/wiki/Action-manifest) and [HelloVR OpenGL](https://github.com/ValveSoftware/openvr/blob/master/samples/hellovr_opengl/hellovr_opengl_main.cpp) informed initialization order, handle caching, unrestricted reads and active checks.

The following upstream branch references were reviewed for patterns. No mod code, assets or binaries were imported.

- UEVR master [VR.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/VR.cpp), [VR.hpp](https://github.com/praydog/UEVR/blob/master/src/mods/VR.hpp), [OpenVR.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/vr/runtimes/OpenVR.cpp), [Bindings.cpp](https://github.com/praydog/UEVR/blob/master/src/mods/vr/Bindings.cpp) and [controls](https://docs.uevr.io/usage/vr_controller_bindings.html) informed cached action polling, controller roles, layout and translation into familiar gamepad controls. Pose-based controller selection and XInput hooks are unnecessary here. [All rights reserved](https://github.com/praydog/UEVR/blob/master/LICENSE).
- REFramework master [Bindings.cpp](https://github.com/praydog/REFramework/blob/master/src/mods/vr/Bindings.cpp) informed per-controller sources, stick positions and button modes. [MIT license](https://github.com/praydog/REFramework/blob/master/LICENSE).

## Notes for future ports

- Route each supported recenter shortcut through the existing operation for its context. Compare panel placement or camera anchoring from the same rendered pose, and check activation timing separately.
- Reserve ordinary face buttons for gameplay when the hardware offers a deliberate two-stick hold. Bind the physical clicks explicitly and keep per-source timers. Let individual page clicks complete on release so staggered chords suppress both pages.
- Verify the driver's input path and the runtime's activation semantics when a system function and a game action share a control. Consume a short release only after a valid in-context press. Test the hardware hold, release and interruption paths before retiring a fallback.
- Keep a rebindable recenter action and a practical button for trackpad-only controllers. Verify driver-specific paths even for identical type strings and retain the current application identity for binding customization.
- Keep one normalized sample per simulation tick. Clear pending gestures on focus, device and lifecycle transitions. Rearm on neutral independently for each source.
