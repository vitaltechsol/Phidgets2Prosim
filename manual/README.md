# Phidgets2Prosim User Manual

## Overview

Phidgets2Prosim connects Phidgets VINT hubs and modules to ProSim-AR 737. Everything is set up from the application's own screens: you add your hubs, then map each Phidgets channel (inputs, outputs, motors, gauges…) to a ProSim DataRef. Changes are saved automatically to `config.yaml` in the installation folder, so there is no need to edit that file by hand.

## Index

- [Installation](#installation)
- [The main window](#the-main-window)
- [Dashboard](#dashboard)
- [Phidgets](#phidgets)
- [I/O Mappings: the basics](#io-mappings-the-basics)
- Mapping types
  - [Outputs](#outputs)
  - [Gates](#gates)
  - [Audio](#audio)
  - [Inputs](#inputs)
  - [Multi-Input](#multi-input)
  - [Encoders](#encoders)
  - [Voltage Out (gauges)](#voltage-out-gauges)
  - [Voltage In (potentiometers)](#voltage-in-potentiometers)
  - [DC Motors](#dc-motors)
  - [BL DC Motors](#bl-dc-motors)
  - [Servos](#servos)
  - [Links](#links)
  - [Buttons](#buttons)
- [Special Drives](#special-drives)
  - [Trim Wheel](#trim-wheel)
  - [Parking Brake](#parking-brake)
- [Settings](#settings)
- [When changes take effect](#when-changes-take-effect)
- [Updating](#updating)
- [Upgrading from an older version](#upgrading-from-an-older-version)
- [Motor tuning guide](#motor-tuning-guide)

ProSim DataRefs reference: [ProSim DataRefs list](https://docs.google.com/spreadsheets/d/1CSBgNBA1x6DjuY8paAMT7_TFc9DFpK48wiUeUQj5Lz8/edit)

---

## Installation

1. **Download**
   - Go to the [GitHub Releases](https://github.com/vitaltechsol/Phidgets2Prosim/releases) page and download the latest `.zip` file (you don't need the source files).

2. **Install**
   - Unzip the file to a folder of your choice.
   - If you use more than one PC, install it on a secondary PC. USB-connected Phidgets must be plugged into that same secondary PC, not the main ProSim PC.

3. **Run**
   - Start ProSim.
   - Close the Phidgets Control Panel (or at least close any channels open in it). A channel open in the Control Panel cannot be used by this application.
   - Start `Phidgets2Prosim.exe`.

On first run the application creates an empty `config.yaml` and opens on the Dashboard. Then:

1. Enter the ProSim IP address on the [Dashboard](#dashboard) and connect.
2. Add your hubs and USB devices on the [Phidgets](#phidgets) page.
3. Create your mappings on [I/O Mappings](#io-mappings-the-basics).

> **Sharing hardware with ProSim:** USB Phidgets already registered in ProSim cannot be used by this application; they must be dedicated to it. Network (Ethernet) hubs can be used by ProSim and this application at the same time.

---

## The main window

The sidebar on the left switches between the pages:

| Page | Purpose |
|---|---|
| **Dashboard** | ProSim connection, status of every hub and device, console log |
| **Phidgets** | Find and add the Phidgets the application uses: network hubs and USB devices |
| **I/O Mappings** | Add, edit and delete the mapping for every channel |
| **Special Drives** | Trim wheel motor and parking brake |
| **Settings** | Blink speeds and default dim level for outputs, reset the window position, check for updates |

Below the pages, **ProSim Shortcuts** lists one button for each [Buttons](#buttons) mapping (only when there are some).

The ProSim connection status (Connected / Paused / Disconnected) stays visible at the bottom of the sidebar on every page.

When an error is logged or a device stops being detected, a red dot appears on the application's taskbar button, so you notice it even while the window is in the background. It goes away when the device is back, or when you press **Acknowledge** or **Clear** on the console log. (Windows hides the dot when the taskbar uses small buttons.)

Keyboard shortcuts:

- **Ctrl+S**: save the mapping (I/O Mappings and Special Drives)
- **Ctrl+N**: start a new mapping (I/O Mappings)
- **Del**: delete the selected mapping or Phidget
- **Esc** in the search box: clear the search

### Window size and position

The window opens where you left it, with the same size (and maximized, if it was). If that place is no longer on any monitor, it opens centered on the main monitor. If you leave it there, it goes back to its old place once the monitor is connected again.

To go back to the default size, centered on the main monitor:

- Press **Reset window position** on [Settings](#settings), or
- when you can't see the window (for example it is on a monitor that is switched off): hold **Shift**, right-click the application's taskbar button and choose **Reset window position**, or
- close the application and delete `window.yaml`, next to `config.yaml`.

---

## Dashboard

- **ProSim IP**: address of the PC running ProSim (`127.0.0.1` if it is the same PC). Press **Save** to remember it.
- **Connect / Disconnect**: connects to ProSim. At startup the application opens all outputs and then connects automatically.

Below that, two tabs:

**Status** (shown first) updates every second:

- **Banner**: the overall state, for example *All 60 devices running*, *Starting up…*, *Waiting for ProSim*, or which devices are not detected.
- **Devices by type**: one tile per mapping type with how many are running (for example `58 / 60`). Click a tile to open that type on I/O Mappings.
- **Phidgets**: one card per hub or USB device, in alphabetical order, with its state (*Connected*, *Checking devices…*, *Waits for ProSim*, *Not reachable*, *Disabled*…) and a hint on what to check. A card lists its motors and gauges one by one, and under **NOT DETECTED** the mappings whose device does not answer. Click a card's header to open or close it. Mappings on a USB device or hub that is not in your list, or with no Phidget selected, get cards of their own.

Each device shows as *Running*, *Starting…*, *Waits for ProSim* (inputs are opened once ProSim connects) or *Not detected*.

**Console log**: everything the application does. Errors are shown in red, and the tab shows how many there are (for example *Console log (3)*). **Acknowledge** marks them as seen (the count and the taskbar dot go away; the lines stay red), and **Clear** empties the on-screen log (the log file on disk is kept). Select text with the mouse and copy it with **Ctrl+C** or right-click > **Copy**; **Select All** is on the same menu. While you scroll up or select text, new lines don't move the view; scroll back to the bottom to follow the log again.

### When a hub or device loses power

You don't need to restart the application. When a hub comes back (after losing power or its network, or when it is switched on after the application started), the devices on it that could not be opened are opened again. The same happens when a single device comes back on a hub that stayed on, for example a motor controller whose own power supply is switched on again. Devices that reconnect by themselves get their settings and state back: output levels, gauge positions, motor acceleration and current limit, input rates, link frequency and so on. DC motors stay stopped until ProSim sends the next target.

---

## Phidgets

Every mapping is attached to a hub or to a USB Phidget, so add yours before you create mappings.

The page has two parts:

- **Found on USB and network** (right): when you open the page, the application searches automatically for hubs on the network and Phidgets plugged into this PC by USB. This takes a few seconds. Each one found is listed with its **Serial**, **Model**, **Connection** (`USB`, or the hub's server name) and **Status** (`New` or `✓ Added`). Press **Find Phidgets** to search again.
- **Your Phidgets** (left): the hubs and USB devices you can pick in your mappings. A USB device is listed by its model.

Both lists are in alphabetical order by name (numbers in a name count as numbers, so `OH-2` comes before `OH-10`).

**To add a Phidget:** select it in *Found on USB and network* and press **Add selected**, or double-click it. You can select several at once.

**To stop using a network hub without removing it:** untick **Enabled**. It is saved straight away. (USB Phidgets are always enabled.)

**To remove a Phidget:** select it in *Your Phidgets* and press **Remove selected** (or the Del key). Mappings that use it are kept, so you can add it again later.

If a Phidget is not found:

- USB: check the cable, and that the Phidget drivers are installed.
- Hub: check that it is powered and on the same network as this PC.
- Close the Phidgets Control Panel.
- Press **Find Phidgets** again.
- Add it by hand (see below).

**To add a Phidget the search does not find:** press **Add manually** under the search results and fill in the form:

- **Connection**: *Network hub*, or *USB Phidget* for a device plugged straight into this PC.
- **Server name** (network hub): what Phidget's software calls the hub's *ServerName*, for example `hub5000-MIP-1`. The hub's IP address works too, for example `192.168.1.50`.
- **Name** (USB Phidget, optional): any name, to recognize it in your mappings.
- **Serial number**: digits only, for example `668522`. For a hub, use the hub's own serial number, not that of a module plugged into it.

The Phidget Control Panel shows the server name and the serial number.

Press **Add**. A network hub is connected straight away; the [Dashboard](#dashboard) shows whether it answers.

> **Tip:** Give your Ethernet hubs descriptive names in the hub's web interface (for example `hub-mip`, `hub-overhead`). The name appears as the connection and makes it easier to pick the right hub when mapping.

---

## I/O Mappings: the basics

All mapping types share the same page layout.

1. **Category tabs** at the top: Outputs, Gates, Audio, Inputs, Multi-Input, Encoders, Voltage Out, Voltage In, DC Motors, BL DC Motors, Servos, Links, Buttons.
2. **Mapping list** on the left: every saved mapping of the selected category, with its **Phidget** (serial), **Port** (or `USB`), **Channel** and **DataRef** (or `var: <name>` for a mapping set to Variable). The list is sorted by DataRef; click the **Phidget** header to sort by hub, port and channel, and click **DataRef** to go back. Type in the search box to filter by DataRef or name.
3. **Editor** on the right: the form for the selected mapping.

A mapping whose device is not detected is shown in **red** in the list (it updates while the page is open). Hover over its DataRef for a reminder; the [Dashboard](#dashboard) shows its Phidget's state.

### Add a mapping

1. Choose the category tab. The editor opens on an empty **New …** form. (You can also press **+ New** or Ctrl+N at any time.)
2. Fill in the common fields at the top of the form:
   - **Phidget**: the hub the module is plugged into, or the USB device itself. Only those added on the [Phidgets](#phidgets) page appear here.
   - **Port**: the hub port (0–7) the module is connected to, or **USB** for a device connected straight to the PC. When you pick a USB device, the port is set to **USB** for you and has no other choice.
   - **Channel**: the channel on the module (for example the input number on a digital input board).
   - **Connect to** (Inputs, Outputs, Voltage In and Voltage Out): **ProSim DataRef** to talk to ProSim, or **Variable (name)** to give the mapping a name instead. A [Link](#links) picks its input and outputs by that name. (Buttons have a Connect to of their own; see [Buttons](#buttons).)
   - **ProSim DataRef**: start typing and pick from the suggestions; any part of the name matches. Each category only suggests the DataRefs that fit it (for example Inputs suggest switches, Outputs suggest indicators), and you don't need to type the `system.switches.` / `system.indicators.` prefix. The full list of DataRefs is loaded from ProSim when it connects; until then the last known list is used.
   - **Variable name** (shown instead of the DataRef when *Connect to* is Variable): the name of this mapping, for example `Cabin Dimmer Pot`. The fields that only matter to ProSim (extra DataRefs, delays, dim level) are hidden.
3. Fill in the fields specific to the type (described below). Hover over a field label to see a short explanation. On Inputs, Outputs, Gates and Audio these fields are folded under **Advanced**: click it to show them. It stays open (or closed) as you move between mappings and categories.
4. Press **Save** (Ctrl+S). The mapping appears in the list and stays selected, so further saves update it. A mapping set to Variable shows as `var: <name>` in the list.

Some types don't use every common field: Voltage Out and Multi-Input have no Channel, motors have no Channel or DataRef, Links have no hub of their own (their input and output carry the wiring), and Buttons have no Phidget, Port or Channel (they are on-screen buttons).

### Edit a mapping

Click it in the list, change the fields and press **Save**.

### Delete a mapping

Select it in the list and press **Delete** (or the Del key), then confirm.

### Test before you save

Most types have a **Test (not saved)** section at the bottom of the form. It uses the values currently on the form, so you can check your wiring and settings before saving. A test stops automatically when you select another mapping or change page.

---

## Outputs

Turns a digital output (LED, lamp, relay) on and off from a ProSim indicator DataRef.

**Common fields:** Phidget, Port, Channel, ProSim DataRef (an indicator, for example `I_MIP_GEAR_NOSE_DOWN`).

**Behaviour**

| Field | Description |
|---|---|
| Turn-on delay (ms) | Wait this long before switching on. 0 = no delay. |
| Max on (ms) | Switch off again after this long. 0 = stay on. |
| Invert signal logic | Swap on and off. |

**DataRefs**

| Field | Description |
|---|---|
| Off trigger ref | Optional. A second DataRef that switches the output **off** while it is active. |

**Brightness** (0 to 1, where 1 = 100 %)

| Field | Default | Description |
|---|---|---|
| On | 1 | Level when the indicator is on. A [Link](#links) uses it at the top of its input. |
| Off | 0 | Level when the indicator is off. A Link uses it at the bottom of its input. |
| Dim | 0.7 | Level when ProSim sets the indicator to dim. |
| Frequency (Hz) | empty | Optional PWM frequency, set whenever the output opens. Leave empty to keep the module's default. |

Set **Connect to** to **Variable** to drive the output from a [Link](#links) (or from a variable another mapping sets) instead of ProSim. Then only Invert, On, Off and Frequency apply.

Outputs also follow ProSim's fast and slow blink states automatically; the blink speeds are set on [Settings](#settings).

**Test:** press **Test** to switch the output on at the *On* brightness. Press again to switch it off.

---

## Gates

Same as Outputs, but driven by a ProSim **gate** DataRef (for example `B_STICKSHAKER_FO`). Gates have the Behaviour and DataRefs fields of Outputs (without brightness or user variable), plus:

| Field | Description |
|---|---|
| Alternative ref 2 | Optional second gate DataRef. |
| Operator | How the DataRef and *Alternative ref 2* combine: **OR** (either one switches the output on) or **AND** (both must be on). |

Example: a trim motor relay that runs when either `B_TRIM_MOTOR_DOWN` **OR** `B_TRIM_MOTOR_UP` is active.

**Test:** switches the output on until you press Test again.

---

## Audio

Same as Gates, but driven by a ProSim **audio** DataRef (for example `Gear_warning`). Use it to switch an output (horn, buzzer, relay) when ProSim plays a sound. Fields: Turn-on delay, Max on, Invert signal logic and Off trigger ref.

---

## Inputs

Sends a value to a ProSim switch DataRef when a digital input (switch, push button) changes.

**Common fields:** Phidget, Port, Channel, ProSim DataRef (a switch, for example `S_FIRE_FAULT_TEST`).

**Values**

| Field | Default | Description |
|---|---|---|
| Active value | 1 | Value sent when the input is active (closed). |
| Inactive value | 0 | Value sent when the input is inactive (open). |

Check the [ProSim DataRefs list](https://docs.google.com/spreadsheets/d/1CSBgNBA1x6DjuY8paAMT7_TFc9DFpK48wiUeUQj5Lz8/edit) for the values a switch expects. For example a three-position switch might use 0, 1 and 2.

**API call** (optional): next to each value there is an **API call** field. Enter a full `http://` or `https://` URL and the application calls it (an HTTP GET) when the input sends that value, for example to trigger a voice announcement or a home-automation scene. See [API calls](#api-calls) for when exactly the call is made.

**Also drive** (optional)

| Field | Description |
|---|---|
| DataRef 2 / DataRef 3 | More switch DataRefs that receive the same value. |

Set **Connect to** to **Variable** to use the switch with a [Link](#links) (or to set a variable another mapping follows) instead of ProSim. The active and inactive values still apply: a Link turns its output on for any value but 0.

**Test:** press **Test** and operate the switch. The form shows whether the input is ON or off, which value would be sent, and the live value of the DataRef in ProSim (when connected). Nothing is sent to ProSim during the test.

---

## Multi-Input

Combines several digital inputs into **one** ProSim switch. This is common with OEM rotary and multi-position switches, where each position closes a different combination of contacts.

**Common fields:** Phidget, Port, ProSim DataRef. There is no single Channel; you choose the channels below.

**1 · Channels:** tick every channel the switch is wired to on that hub port (at least 2, at most 8).

**2 · ProSim value per combination:** the table lists every possible combination of the ticked channels (`ON` = active, `off` = inactive). For each combination the switch can produce, pick the value to send to ProSim. Leave the other rows on **Not used**; nothing is sent for those. When ProSim is connected, the value list shows what each number means (for example `2 – Start`).

**Example: APU switch** (`S_OH_APU`: 0 = Off, 1 = On, 2 = Start), wired to channels 14 and 15:

| Ch 14 | Ch 15 | ProSim value |
|---|---|---|
| off | off | 1 – On |
| off | ON | 2 – Start |
| ON | off | 0 – Off |
| ON | ON | Not used |

**API call (optional):** the last column of the table takes a URL that is called (an HTTP GET) when the switch is in that combination. A row can have an API call and no ProSim value. See [API calls](#api-calls).

**Test:** the table does not follow the switch by itself. Press **Test** and turn the switch: the matching row is highlighted, and the form shows the input states, the value that would be sent and the live ProSim value. Use it to find out which combination each switch position produces.

### API calls

Inputs and Multi-Inputs can call a URL when the switch reaches a value or combination. The call is made:

- only after the switch has **stayed** there for **250 ms**. A bounce, or a position the switch only passes through (common on rotary and three-position switches), calls nothing.
- only when you **move** the switch. Nothing is called when the application starts or a hub reconnects, even though the switch's position is sent to ProSim then.
- in the background, so the switch never waits for it. It is not made during **Test**.

Every call shows in the **Console log** as an `[API]` line with the result (for example `-> 200`), and so does a call that was skipped (for example `changed again after 12 ms (needs 250 ms), not called`). If a URL never seems to fire, check that line: often the switch only passes through that combination and the URL belongs on another row.

---

## Encoders

Sends the count of a rotary encoder to a ProSim encoder DataRef.

**Common fields:** Phidget, Port, Channel, ProSim DataRef.

| Field | Default | Description |
|---|---|---|
| Speed | 1 | How fast ProSim follows the encoder: the steps sent per encoder count. 1 = one step per count, 0.25 = one step every 4 counts, 5 = five steps per count. Drag the slider (0.05 to 10) or type an exact value. Saved as `ScaleFactor` in `config.yaml`. |
| Update rate (/s) | 20 | How many times per second the encoder reports while it turns. Higher = smoother. An encoder that can't go that fast uses its own maximum; **Test** shows the rate in use. |
| Reverse direction | Off | Turning the encoder one way moves ProSim the other way. A negative `ScaleFactor` from an older `config.yaml` still works and shows as reversed. |

**ProSim DataRef** only suggests encoder refs, without their `system.encoders.` prefix (for example `E_MCP_HEADING`). The prefix is added for you.

**Test** reads the encoder live: turn it to see its position, the last turn, and how many steps your turns would have sent at the current speed. You can change every setting while the test runs; the count starts again when you change the speed or direction. Nothing is sent to ProSim. If the encoder can't be opened, the line next to the button says why, for example that nothing is detected on that port.

---

## Voltage Out (gauges)

Drives an OEM gauge or indicator from a ProSim value using a Phidgets voltage output module.

**Common fields:** Phidget, Port, ProSim DataRef (for example `G_MIP_BRAKE_PRESSURE`; only gauges are suggested, without their `system.gauge.` prefix). There is no Channel.

**Output**

| Field | Description |
|---|---|
| Mode | **Scaling** (default) divides the gauge value by one number: right for a gauge with an even scale. **Points** sets the volts for each mark on a graph: for a scale that is not even. Each mode keeps its own settings, so you can switch back. |
| Interval (ms) | Time between two steps of the needle, 10 to 200 on the slider (the box takes 1 to 10000). Each step is at most 0.1 V (`SmoothFactor` in `config.yaml`), so a shorter interval makes the needle smoother and also faster: 0.1 V every 50 ms is 2 V per second. Phidgets gives no update interval for its voltage outputs; this one is the application's own. |

**Scaling**

| Field | Description |
|---|---|
| Scale factor | The ProSim value is **divided** by this number to get volts. Example: ProSim sends 0–5000 and the gauge needs 0–10 V, so Scale factor = 500. |
| Offset | Volts added after scaling. Example: a gauge that runs from 1 V to 5 V needs Offset = 1. With a −10 V to +10 V module, Offset = −10 makes the range start at −10 V. |
| Amplitude (V) | Peak voltage of the output (used in SIN/COS mode). |
| Wrap 360° (gauges) | Treat the value as an angle that wraps at 360° and always turns the short way. Use it for heading-type gauges; leave it off for pitch or roll. |
| SIN/COS vector outputs | Drive two outputs with the sine and cosine of the value, for synchro-style gauges (for example a standby attitude indicator). Only with Scaling. |

**Test** drives the gauge as if ProSim sent the **Test gauge value**, so you can check the scale factor and offset without ProSim.

**Points**

| Field | Default | Description |
|---|---|---|
| Min / Max voltage | 0 / 10 | The output never leaves this range. Set it to what the gauge can take; use a negative Min voltage for a gauge that needs one, on a ±10 V module. |

The graph shows which voltage goes with which gauge value: the ProSim gauge value across, the volts up. It works like the [Servos](#servos) graph: click the line to add a point, click a point to select it, drag its arrows or type its values to move it, right-click to remove it. The voltage goes in a straight line between the points and stops at the first and last one. There are always at least two points: the first and the last are the lowest and highest gauge value. A new graph starts with points at 0 and 64, or at the marks of [gauges whose marks are known](#servos), spread evenly between Min and Max voltage. It keeps following Min and Max voltage until you change a point.

The easiest way to make the scale is with the real needle, with ProSim connected:

1. Pick the **ProSim DataRef**, set **Mode** to **Points** and press **Test**.
2. In the simulator, move the gauge to a mark. **ProSim gauge now** and the orange line show the value ProSim sends.
3. Drag **Test voltage** until the needle is on the same mark, then press **Set point**.
4. Repeat for each mark, then **Save**. The points at 0 and 64 go away once two marks are set.

In both modes the settings apply while the test runs, and the output already running on that port hands it to the test and takes it back when the test ends. **Save** applies the new settings right away: the needle moves straight to its new place, and only a change of the gauge, Phidget, port or SIN/COS opens the output again.

Set **Connect to** to **Variable** to drive the gauge from a [Link](#links) instead of ProSim. The link's value is turned into volts with the same Scale factor and Offset, or the same points, on one channel (no SIN/COS).

---

## Voltage In (potentiometers)

Reads a potentiometer or other analogue sensor and sends a value to a ProSim analogue DataRef (for example `A_ASP2_VHF_1_VOLUME`).

**Common fields:** Phidget, Port, Channel, ProSim DataRef.

| Field | Default | Description |
|---|---|---|
| Interval (ms) | 50 | How often the value is sent. Lower is faster; 20 ms is the practical minimum. |
| Min change | 0.002 | Ignore changes smaller than this. Raise it if the value jitters. |
| Max output | 255 | Top of the value range sent to ProSim. If you pick a DataRef whose description ends in `[0 - 1024]`, this is set to 1024 for you. |
| Use 1–5 V range | off | Read the input in volts (1–5 V) instead of the 0–1 ratio. |
| Interpolation | Linear | **Linear**: straight lines between points. **Curve**: a power curve. **Spline**: a smooth curve through the points. |
| Power | 2.0 | Exponent of the power curve (Curve mode only). |

**Response curve:** the graph shows how the sensor reading (horizontal) turns into the value sent to ProSim (vertical).

- Set **Min input** and **Max input** to the readings at the two ends of the pot's travel. **Invert** reverses the direction.
- Click the line to add a point, and right-click a point to remove it. To shape the curve, click a point to select it and drag one of its arrows: up and down for the output, left and right for the sensor reading (the first and last point only move left and right). Clicking a point never moves it. You can also type its **In** and **Out** values, or use **+ Add point** and **Remove**.
- **Reset** returns to a straight line.

**Preview:** press **▶ Preview** and turn the pot. A marker moves along the curve with the live reading and the value it would send, so you can find the readings for Min/Max input and shape the curve. Nothing is sent to ProSim.

Set **Connect to** to **Variable** to use the pot with a [Link](#links) (a dimmer, for example) instead of ProSim. The link uses everything above: the curve value, as a share of **Max output**, sets how far up the output's range it goes.

---

## DC Motors

Drives a brushed DC motor to follow a ProSim position (for example the rudder or aileron trim indicator), optionally with a potentiometer for position feedback.

**Common fields:** Phidget and Port only.

**ProSim**

| Field | Description |
|---|---|
| Target position | The DataRef the motor follows, written in full, for example `system.gauge.G_PED_ELEV_TRIM`. |
| Forward (optional) | DataRef that drives the motor forward. |
| Backward (optional) | DataRef that drives the motor backward. |

**Motor**

| Field | Description |
|---|---|
| Acceleration | How quickly the controller ramps the speed up and down (duty cycle per second). The slider is logarithmic. |
| Current limit (A) | Maximum motor current in amps. |
| Reverse motor direction | Flip the direction of rotation. |

The sliders span what the controller accepts. Until the controller is connected they use typical values; once it is, the limits it reports are used and shown under the Motor section.

**Position feedback** (needed to move to an exact target position)

Tick **Use a voltage input as position sensor**, then set:

| Field | Description |
|---|---|
| Sensor hub port / Sensor channel | Where the potentiometer's voltage input is connected (same hub as the motor). |
| Input points | Sensor readings, comma separated, for example `0.164,0.292,0.411`. |
| Output points | The position value for each input point, for example `0,5,10`. Must have the same number of values. |
| Min change | Ignore sensor changes smaller than this. |

**Speed & Motion** and **PID & Accuracy:** fine-tuning of the motion, one slider per setting. The settings measured in position units (for example the deadbands) follow the range of the **Output points**. See the [Motor tuning guide](#motor-tuning-guide).

**Test:** set the **Speed (%)** slider (negative = backward) and press **Test** to run the motor. You can move the slider, and change Acceleration, Current limit and direction, while it runs. Press again to stop.

**Position test** (shown when a position sensor is set up): drag the **Target position** slider, on the scale of the output points, and press **Test**. The motor moves there with its position sensor and the tuning above. Tuning, acceleration, current limit and direction apply while it runs, so you can tune the motor by watching it. The test stops when you change the sensor's points.

During either test, the motor already running on that port (and its sensor) hands its channel to the test and takes it back when the test ends.

---

## BL DC Motors

Drives a brushless DC motor to follow a ProSim position, for example motorised throttles or the speed brake lever.

**Common fields:** Phidget and Port only.

**ProSim** (DataRefs written in full)

| Field | Required | Description |
|---|---|---|
| Turn-on | yes | DataRef that switches the motor on, for example `system.gates.B_THROTTLE_SERVO_POWER_RIGHT`. |
| Turn-on 2 | no | A second DataRef that can also switch the motor on. The motor runs when **either** one is on. Example: speed brake, with `B_SPEED_BRAKE_DEPLOY` and `B_SPEED_BRAKE_RESTOW`. |
| Current position | yes | DataRef with the lever's current position, for example `system.analog.A_THROTTLE_RIGHT`. |
| Target position | yes | DataRef the motor follows, for example `system.gauge.G_THROTTLE_RIGHT`. |

**Motor**

| Field | Description |
|---|---|
| Offset | Position offset. If one motor is not in sync with the other, a small offset evens them out. |
| Acceleration | How fast the controller ramps the speed (duty cycle per second). The slider is logarithmic and spans what the controller accepts (shown under the Motor section). |
| Reverse motor direction | Invert the direction. |

**Speed & Motion** and **PID & Accuracy:** optional fine-tuning, one slider per setting. See the [Motor tuning guide](#motor-tuning-guide).

**Test** (needs ProSim connected): press **Test** and move the **Target** slider (0–254). It stands in for the target DataRef: the motor follows it, using the current position from ProSim. The motor holds still until you move the slider and ProSim has sent a position. Offset, acceleration, direction and tuning apply while it runs. The motor running on that port hands its channel to the test meanwhile.

---

## Servos

Moves an RC servo to follow a ProSim gauge, using a Phidgets servo controller (for example the 16x RC Servo Phidget or the PhidgetAdvancedServo). The servo controls its own position, so it needs no potentiometer and no tuning.

**Common fields:** Phidget, Port and Channel (the servo's connector on the controller).

**ProSim**

| Field | Description |
|---|---|
| Target position | The gauge the servo follows, without the `system.gauge.` prefix, for example `G_PED_ELEV_TRIM`. The full name also works. |

**Servo**

| Field | Default | Description |
|---|---|---|
| Min / Max position | 0 / 180 | The positions at the two ends of the travel. The units are yours: degrees, or the scale of the gauge. |
| Min / Max pulse (µs) | 1000 / 2000 | The pulse widths at the two ends of the travel, from the servo's data sheet. The defaults suit most servos. For more travel, widen them in small steps and stop before the servo hits its end stop. |
| Servo voltage | Not set | Supply voltage of the servos (5, 6 or 7.4 V), on controllers that can set it. It is **shared by every servo on the controller**: use the same value on all of them, and no more than the servos are rated for. |
| Reverse direction | off | Turn the other way within the same range. |

**Gauge scale**

The graph shows which servo position goes with which gauge value: the ProSim gauge value across, the servo position up. The servo moves in a straight line between the points and stops at the first and last one. There are always at least two points: the first and the last are the lowest and highest gauge value. **Min / Max position** stay the limits of the servo, whatever the points are.

A new graph starts with points at 0 and 64, or at the marks of the gauge when they are known, spread evenly between Min and Max position. It keeps following Min and Max position until you change a point. A servo saved by an older version may have no points: the gauge value itself is then the position (the dashed line), and it stays that way until you add a point.

- **Add** a point: click the line, or press **+ Add**.
- **Move** a point: click it to select it, then drag one of its arrows (up and down for the servo position, left and right for the gauge value), or type its values in **Gauge** and **Servo**. Clicking a point never moves it.
- **Remove** a point: right-click it, or select it and press **Remove**. The last two stay. **Reset** starts the graph again.

ProSim only tells the application the value of a gauge, not its range or its marks. So the easiest way to make the scale is with the real needle, with ProSim connected:

1. Pick the **Target position** and press **Test**.
2. In the simulator, move the gauge to a mark. **ProSim gauge now** and the orange line show the value ProSim sends, and the lowest and highest value seen so far.
3. Drag **Servo position** until the needle is on the same mark, then press **Set point**.
4. Repeat for each mark, then **Save**. The points at 0 and 64 go away once two marks are set.

For these gauges, whose marks are known, a new scale starts with points at the marks: only their servo positions are left to set.

| Gauge | Marks |
|---|---|
| Elevator trim (`G_PED_ELEV_TRIM`) | 0, 5, 10, 15, 17 |
| APU EGT (`G_OH_EGT`) | 0, 1000, 1100 |
| Outflow valve (`G_OH_OUTFLOW_VALVE`) | 0, 50, 100 |
| Duct pressure left and right (`G_OH_DUCT_PRESS_L`, `G_OH_DUCT_PRESS_R`) | 0, 40, 80 |
| Brake pressure (`G_MIP_BRAKE_PRESSURE`) | 0, 1000, 2000, 3000, 4000 |

While the test runs, selecting a point or dragging it up or down moves the servo there.

**Test** also works without ProSim, to try the range and the motion. The servo and motion settings apply while it runs. The servo already running on that channel hands it to the test and takes it back when the test ends.

**Motion**

| Field | Default | Description |
|---|---|---|
| Limit speed and acceleration | on | Smooth motion using the two settings below. Off: every move is as fast as the servo can. |
| Max speed | 200 | Position units per second. |
| Acceleration | 1000 | Position units per second, per second. |
| Torque | 1 | Share of the available torque, on controllers that can set it. Left at 1 it is not sent. |
| Release after (ms) | 0 | Stop driving the servo this long after it arrived, so it does not buzz or heat up. It no longer holds its position then, and is driven again at the next change. 0 = always hold. |

Values beyond what the controller accepts are kept within its limits, which the form shows while the test runs.

The servo stays released when the application starts, until ProSim sends the first value. Its first move is at full speed, because the controller cannot know where the servo is.

---

## Links

Drives one or more outputs directly from an input, **without ProSim**. For example, a potentiometer that dims all the panel backlighting, or a switch that turns a light on.

A link only picks its ends, by name: one input and any number of outputs. Everything else is set on those mappings, in their own editors:

1. Add the input under **Inputs** (a switch) or **Voltage In** (a potentiometer or sensor). Set **Connect to** to **Variable** and give it a name, for example `Cabin Dimmer Pot`.
2. Add each output under **Outputs** (PWM) or **Voltage Out**, also with **Connect to: Variable** and a name, for example `Cabin Lights` and `Galley Lights`.
3. Under **Links**, pick the input and the first output. Press **+ Add output** for each further output.

Only mappings set to **Variable** with a name appear in the Link's lists. Names must match exactly (capitals and spaces count), so give each mapping its own name. If you rename a mapping later, pick it again in the link. The editor shows these steps at the top under **How links work**.

| Field | Description |
|---|---|
| Name (optional) | A label shown in the list, for example `Cabin light dimmer`. Without a name, the list shows the input and outputs, for example `Cabin Dimmer Pot → Cabin Lights, Galley Lights`. |
| Input | An Input or Voltage In set to Variable. Below it, the form shows where it is wired and how it reads. |
| Output | An Output or Voltage Out set to Variable. Below each one, the form shows where it is wired and its range. |
| + Add output | Adds another Output row. It is available once every row has an output picked, as long as there are outputs left to pick. Each row only lists the outputs the other rows haven't picked. |
| ✕ | Removes that Output row (shown when the link has more than one). |

One input drives all of a link's outputs together, but each output follows its own settings (On / Off, Invert, Frequency, Scale factor), so one pot can, for example, take one light from 0 to 100 % and another only from 10 to 90 %, while also moving a Voltage Out gauge.

An input or output can belong to one link only. To drive more outputs from an input, add them to the link that already reads it rather than making a second link. The form shows in red, under the input or output, when another link already uses it, and won't save the link until you pick another one. (A config edited by hand that has two links on the same input only starts the first; an output already driven by an earlier link is left out of the later one. The console log says which.)

**Where each setting lives**

| Setting | Set on |
|---|---|
| Hub, port, channel | The Input / Voltage In and the Output / Voltage Out |
| Volts or ratio, min / max input, response curve, sampling interval, min change | The Voltage In (its curve editor) |
| Which switch position counts as on | The Input's active / inactive values (any value but 0 is on) |
| Output level at the bottom / top of the input | The Output's **Off** and **On** brightness |
| Invert | The Output's **Invert signal logic** |
| PWM frequency | The Output's **Frequency (Hz)** |
| Volts for a Voltage Out | The Voltage Out's **Scale factor** and **Offset**, or its points |

The input and outputs a link uses belong to it: they are not opened on their own while the link uses them. An Input set to Variable still sets its variable while a link uses it.

If one of the outputs can't be found or opened (its name changed, or its module is missing), the link still runs the others; the console log and the startup status show which output is missing, and it is opened when its hub or module comes back.

**Test:** press **Test**, turn the pot or flip the switch, and watch the outputs follow. The form shows the input reading and each output's percentage (or volts).

---

## Buttons

Software buttons on the sidebar (under **ProSim Shortcuts**).

**Type** chooses how a button works:

- **Momentary** (default): on while you hold it down, off when you let go.
- **Toggle**: click once to turn it on. It stays on, and lit, until you click it again.
- **Send Once**: each click sends one **Value**. There is no on or off, and nothing is sent when you let go. Not available for a Link switch.

**Connect to** chooses what the button does:

- **ProSim DataRef**: sends **On value** (default 1) to a ProSim DataRef when the button turns on, and **Off value** (default 0) when it turns off. A short name such as `S_FLIGHT_DEK_DOOR` is a switch (`system.switches.` is added for you); a full name starting with `system.` is used as it is, so a button can write any kind of DataRef. These buttons are greyed out while ProSim is not connected.
- **Link switch**: pick a switch Input that a [Link](#links) reads. While the button is on, the Link works as if that switch were on (and the switch's variable takes its Active value); when it is off, the switch's real position counts again. This works without ProSim.

**Button name** is shown in the list and on the sidebar button.

A Toggle shows what you last clicked, not the switch's position in ProSim. When ProSim disconnects, its Toggle buttons go back to off without sending anything. A Toggle that you delete, or whose settings (other than its name) you change, while it is on is turned off first. Closing the application leaves it as it is in ProSim.

---

## Special Drives

Single, purpose-built drives. Choose the tab at the top, fill in the form and press **Save**. **Delete** removes that drive's configuration. Changes take effect after restarting the application.

### Trim Wheel

Uses a DC motor to spin the stabiliser trim wheel, with different speeds depending on the aircraft configuration.

**Motor**

| Field | Description |
|---|---|
| Phidget / Hub port | Where the trim motor's controller is connected. |
| Reverse motor direction | Flip the direction of rotation. |
| Accelerate as the wheel spins | Speed up the longer the wheel keeps turning. |
| Acceleration | Shown when *Accelerate* is on. How quickly the wheel gets to full speed: from about 15 seconds (0) to 1 second (100). The default, 50, takes about 4 seconds. |
| Reverse on stop | Drive the motor the other way for a moment when the trim stops, so the wheel does not coast on. On by default. |
| Reverse time (ms) | Shown when *Reverse on stop* is on. How long the motor is driven the other way, 0 to 500 (default 250). Longer stops a heavy wheel better; too long turns it back. |

**Speeds (0–1)**, where 1 = 100 %. Up and down speeds differ because of the air loads on the trim tab.

| Field | Used when |
|---|---|
| Dirty up / Dirty down | Flaps extended |
| Clean up / Clean down | Flaps retracted |
| Autopilot clean / Autopilot dirty | Autopilot is trimming |

**Range (−1 to 1):** **Minimum** and **Maximum** limit the motor command. Minimum must be lower than Maximum.

**Encoder (optional):** tick **Use an encoder for the manual trim wheel position** and set the encoder's **Phidget**, **Hub port**, **Channel** and **Scale factor**.

### Parking Brake

The parking brake works with **variable names**, not ProSim DataRefs (it reads the toe brakes and ProSim's parking brake state by itself). Set it up like this:

1. Under **Inputs**, add the parking brake switch with **Connect to: Variable** and a name, for example `BrakeLatchSwitch`. Leave its **Active value** at `1`.
2. Under **Outputs**, add the brake relay with **Connect to: Variable** and a name, for example `BrakeLatchRelay`.
3. Under **Outputs**, add the release solenoid the same way, for example `BrakeReleaseTrigger`.
4. On **Special Drives > Parking Brake**, type those three names. They must match exactly (capitals and spaces count).

Gates can't be set to Variable, so the relay and the release must be Outputs.

**How it works:** the relay turns on while the switch is on, both toe brakes are pressed past the *Engage threshold* and ProSim's parking brake is not set yet. When ProSim releases its parking brake, the release output is pulsed: it turns on after *Delay* and off again after *Max on time*.

| Field | Description |
|---|---|
| Switch | Variable name of the Input wired to the parking brake switch. |
| Relay | Variable name of the Output that drives the brake relay. |
| Release | Variable name of the Output that drives the release solenoid. Leave empty to never drive a release. |
| Engage threshold | Toe brake pressure (both pedals) above which the relay turns on. |
| Release threshold | Not used at the moment: the release follows ProSim's own parking brake release. |
| Delay (ms) | Wait this long after ProSim releases the parking brake before driving the release. |
| Max on time (ms) | Stop driving the release after this long (0 = leave it on). |

---

## Settings

Defaults for dimmable and blinking outputs. Changes are saved automatically.

| Field | Default | Description |
|---|---|---|
| Fast blink (ms) | 300 | Interval of outputs that ProSim sets to blink fast. |
| Slow blink (ms) | 600 | Interval of outputs that ProSim sets to blink slowly. |
| Default dim | 0.7 | Brightness used by dimmed outputs that don't set their own *Dim* value. |

**Reset window position** puts the window back to its default size, centered on the main monitor. See [Window size and position](#window-size-and-position).

**Check for updates** looks for a newer version. See [Updating](#updating).

---

## When changes take effect

| Change | Takes effect |
|---|---|
| Inputs, Multi-Input, Encoders, Voltage Out, Voltage In, Servos, Links, Buttons | Immediately after **Save** (a Link also picks up changes to the Outputs it uses right away) |
| Outputs, Gates, Audio, DC Motors, BL DC Motors, Special Drives, hubs | After restarting the application |

The editor and the console log tell you when a restart is needed ("Saved (restart to apply)").

---

## Updating

On [Settings](#settings), press **Check for updates**. If there is a newer version on GitHub, the application shows what is new and asks if you want to install it. If you press **Yes**, it downloads the new version, closes, replaces its own files and starts again. All devices stop meanwhile, so don't do it during a flight, and save your changes first.

Your `config.yaml`, other config files, backups, logs and window position are kept. Only `config_sample.yaml`, which is an example, is replaced. If a file can't be replaced, the version you had is put back. What was done is in `Logs\update.log`.

The PC needs internet access, and the application must be in a folder where it may change files (not under *Program Files*).

Versions before 2.1.0 don't have this button: update those by hand, as described below.

---

## Upgrading from an older version

- Copy your existing `config.yaml` into the new installation folder before you start the application.
- Older versions listed hubs by name only. On first start the application upgrades the file automatically, searches the network to fill in each hub's serial number, and keeps a backup of the original file as `config.yaml.v1.bak`. Afterwards, open the **Phidgets** page to check that all your hubs are listed with a serial number.
- All your existing mappings appear on the I/O Mappings page and can be edited there. Settings that the editor doesn't show (for example the advanced SIN/COS settings of a Voltage Out) are kept when you save.
- Links made with an older version carried their own hub, port and channel. Those links no longer run and show **(not found)** in the list. Set the input and the output to **Connect to: Variable** with a name, then pick them in the link.
- Links can now drive several outputs. A link saved by the previous version keeps its input, but its output is dropped: open the link under **Links**, pick the output again (and press **+ Add output** for any more), then **Save**.

---

## Motor tuning guide

These settings appear under **Speed & Motion** and **PID & Accuracy** on the DC Motors and BL DC Motors forms. Each one is a slider with a number box next to it: the slider covers the useful range, and the box takes an exact value (anywhere the setting allows). The small mark on the slider is the built-in default, and **↺** goes back to it. A setting left at its default is not written to `config.yaml`. Change one setting at a time; the motor tests on those forms apply your changes while the motor runs.

### What each field does

| Field | Range | Description |
|---|---|---|
| Max velocity | 0–1 | Top speed when the position error is large. Higher = faster moves, more risk of overshoot. |
| Min velocity | 0–1 | Smallest speed used close to the target, to overcome friction. Too high causes buzzing; too low can stall. |
| Slow-down band | position units | Error at which the motor reaches Max velocity. Smaller = more aggressive. |
| Curve gamma | ≈0.5–1.5 | Shape of the speed curve. Lower = gentler approach to the target, higher = more bite near zero. |
| Max speed step/tick | 0–1 per tick | Limits how fast the speed can change each tick. Lower = smoother. |
| Target slew/tick | | DC motors only: limits how fast the target moves each tick. |
| Kp (proportional) | | Push proportional to the error. Too high → overshoot/oscillation; too low → stops short. |
| Ki (integral) | | Removes a steady error. Use tiny values and only once Kp is stable. |
| Kd (derivative) | | Damps overshoot. Noisy signals limit its use; keep very small. |
| Integral on-band | position units | The integral only acts within this distance of the target. |
| Integral limit | 0–1 | Clamp on the integral term. Smaller = safer. |
| Deadband enter | position units | Stop when this close to the target. |
| Deadband exit | position units | Start moving again when farther than this. Must be larger than Deadband enter; the gap prevents chatter. |
| Position filter | 0–1 | Smoothing of the position reading. Higher = more responsive but noisier; lower = smoother but more lag. |
| Control tick (ms) | | Control loop period. Faster loops respond quicker but may need a smaller Max speed step/tick. |
| Acceleration | | Hardware ramp on speed changes (Motor section). Combine with Max speed step/tick for very smooth motion. |

### Tuning workflow

Goal: first stable and smooth, then accurate, then fast.

**0. Smooth baseline.** Set Kp, Ki and Kd to 0 and use conservative values: Max velocity 0.20, Min velocity 0.02–0.03, Slow-down band 200–300, Curve gamma 0.55–0.65, Deadband enter 3, Deadband exit 6, Max speed step/tick 0.004–0.008, Position filter 0.18–0.30, Control tick 20. Check that long and short moves are smooth and that the motor doesn't hunt at rest. If it dithers, lower Min velocity, widen the deadbands or lower Curve gamma.

**1. Accuracy.** Add a small Kp, starting at 0.0003. If it still stops short try 0.0004; if it overshoots, go back down. Only if a small steady error remains, add a tiny Ki (0.00008–0.00012) with Integral limit 0.12–0.18 and Integral on-band a bit wider than Deadband exit (8–12).

**2. Stop window.** Once stable and accurate, narrow Deadband enter (3 → 2.5 → 2.0). Keep Deadband exit larger (around 6).

**3. Responsiveness (optional).** Reduce Slow-down band slightly (250 → 200) or raise Curve gamma a touch (0.60 → 0.65). If motion becomes edgy, undo one change or lower Max speed step/tick.

**4. Kd (optional).** If you still see overshoot with a clean signal, try a very small Kd (0.001–0.002). If it causes twitching, remove it.

### Quick fixes

| Symptom | Try |
|---|---|
| Wiggles near the target | Lower Min velocity; widen Deadband enter/exit; reduce Ki; lower Curve gamma; reduce Max speed step/tick; lower Acceleration. |
| Stops short | Raise Kp a little; reduce Slow-down band slightly; add a tiny Ki with a small Integral limit. |
| Overshoots on long moves | Lower Kp; lower Ki or Integral limit; lower Max speed step/tick; optionally a tiny Kd. |
| Feels sluggish | Raise Max velocity; reduce Slow-down band; raise Curve gamma slightly; raise Position filter a little. |
| Buzzing / sticking | Raise Min velocity slightly; make sure Acceleration isn't too low; don't make Max speed step/tick too small. |

### Starting presets

| Field | Smooth & safe | Faster but still civil |
|---|---|---|
| Max velocity | 0.20 | 0.30 |
| Min velocity | 0.02 | 0.022 |
| Slow-down band | 250 | 200 |
| Curve gamma | 0.60 | 0.65 |
| Deadband enter | 3.0 | 2.5 |
| Deadband exit | 6.0 | 6.0 |
| Max speed step/tick | 0.005 | 0.006 |
| Kp | 0.0003 | 0.00035 |
| Ki | 0.00010 | 0.00010 |
| Kd | 0 | 0 (0.001 only if needed) |
| Integral on-band | 10 | 10–12 |
| Integral limit | 0.15 | 0.15 |
| Position filter | 0.22 | 0.20 |
| Control tick (ms) | 20 | 20 |
