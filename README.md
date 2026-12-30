# Phidgets2Prosim

A Windows application that connects [Phidgets](https://www.phidgets.com/) VINT hubs and modules to [ProSim-AR 737](https://prosim-ar.com/), running on Microsoft Flight Simulator or Prepar3D (P3D).

ProSim supports Phidgets natively; this application adds features it doesn't have, which are especially useful with OEM panels. Everything is set up on screen, with no config file editing.

**[Installation and user manual](manual/README.md)** | **[Download the latest release](https://github.com/vitaltechsol/Phidgets2Prosim/releases)**

## Supported mappings

| Type | What it does |
|---|---|
| **Outputs** | LEDs, lamps and relays from ProSim indicators: On/Off/Dim brightness, fast and slow blink, turn-on delay, maximum time on, invert, separate "off" DataRef |
| **Gates** | Outputs driven by ProSim gates, with two DataRefs combined by AND/OR |
| **Audio** | Outputs (horn, buzzer, relay) that follow ProSim sounds |
| **Inputs** | Switches and push buttons: custom on/off values, up to three DataRefs, optional URL call per value |
| **Multi-Input** | Combines 2 to 8 inputs into one ProSim switch, for OEM rotary and multi-position switches |
| **Encoders** | Rotary encoders, with adjustable speed |
| **Voltage Out** | OEM analogue gauges, including SIN/COS synchro-style indicators |
| **Voltage In** | Potentiometers and analogue sensors, with an editable response curve |
| **DC Motors** | Follow a ProSim position using a potentiometer for feedback, or run forward/backward by DataRef |
| **BL DC Motors** | Motorised throttles and speed brake, following a ProSim position |
| **Servos** | RC servos on a Phidgets servo controller, following a ProSim gauge |
| **Links** | Drive outputs directly from an input, without ProSim (for example a panel light dimmer) |
| **Buttons** | On-screen buttons that write to ProSim or operate a Link |

**Special drives:** trim wheel (separate speeds for flaps up/down and autopilot) and parking brake.

<img width="1018" height="763" alt="image" src="https://github.com/user-attachments/assets/d0700989-7a84-436b-a68e-cab9f0509576" />

<img width="1018" height="763" alt="image" src="https://github.com/user-attachments/assets/3ea6844d-ccde-4026-a5a5-72b7f82f73e4" />

<img width="1018" height="763" alt="image" src="https://github.com/user-attachments/assets/ea04b4ec-3d52-4f36-b4bc-52788bc14979" />

<img width="1018" height="769" alt="image" src="https://github.com/user-attachments/assets/965df17a-65dd-418a-9d44-a389d7f41453" />


## Other features

- Finds Phidgets hubs on the network and Phidgets connected by USB
- Dashboard with the live status of every hub and device, plus a console log
- Test most mappings before saving them
- Recovers automatically when a hub or device loses power and comes back

## Building from source

Requires Windows and Visual Studio with the .NET Framework 4.7.2 targeting pack. Open `Phidgets2Prosim.sln`, restore the NuGet packages and build. Unit tests are in `Phidgets2Prosim.Tests`.

To make a release, run `make-release.cmd` on an up-to-date `master`: it builds the Release configuration and creates `bin\Phidgets2Prosim_v<version>.zip`. Publish it as a GitHub release with the tag `v<version>` and that zip attached: **Check for updates** in the application looks at the latest release (not at pre-releases).
