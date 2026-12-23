![Approach Autopilot](https://rjoande.github.io/headers/approach-autopilot.jpg)

[![CKAN](https://img.shields.io/badge/CKAN-indexed-3fa34d?labelColor=1b2130)](https://github.com/KSP-CKAN/CKAN-meta/tree/master/ApproachAutopilot)
[![Version](https://img.shields.io/github/v/release/Rjoande/ApproachAutopilot?include_prereleases&label=version&labelColor=1b2130&color=f2a541)](https://github.com/Rjoande/ApproachAutopilot/releases)

# Approach Autopilot (APR)

*Formerly AtmosphereApproach.*

This mod is an add-on for [AtmosphereAutopilot](https://github.com/Boris-Barboris/AtmosphereAutopilot) replicating an **APR** (ILS approach) mode: using reflection on [NavInstruments](https://github.com/linuxgurugamer/NavInstruments) for runway selection and flight parameters, the AP captures the localizer and the glideslope, and flies the approach down to the decision height, where it hands the plane back to you for the flare, the touchdown and the braking. Like the APR button on a general-aviation autopilot panel. With **Autoland** switched on it goes on to the runway instead: flare, touchdown, rollout on the centerline and braking. And on the wheels, where AtmosphereAutopilot does nothing, **Ground assist** keeps the aircraft straight on the take-off run and on the landing roll.

> **Status: 1.2.** The approach is flown end to end (localizer intercept and tracking, glideslope descent, hand-over at minimums), with optional approach speed control, optional autoland and a ground assist for the runway. The ground part is new and tuned on tricycle-gear jets (see *Known limits*). Tuning feedback on the [forum thread](https://forum.kerbalspaceprogram.com/topic/231869-1125-approach-autopilot-landing-controller-for-atmosphereautopilot/) is welcome.

## How it works

AtmosphereAutopilot is built as a library of autopilots: it looks for high-level controllers in every loaded plugin and lists them in its *Autopilot module manager* window. Approach Autopilot adds one, **Approach controller**, next to AA's bundled *Standard Fly-By-Wire*, *Cruise Flight* and *Mouse Director*. This is not a fork: AtmosphereAutopilot stays untouched and is a required dependency. The controller drives the aircraft through AtmosphereAutopilot's own director and stability controllers, so it inherits their tuning, moderation and craft settings.

The runway and the glideslope are the ones selected in NavInstruments' HSI (or you can step through them from the Approach window): what the HSI shows is what the autopilot flies.

What it does:

- **Arm** APR while flying vectors with Cruise Flight (heading / altitude hold) or by hand with Fly-By-Wire: until capture, that controller keeps flying.
- **Localizer capture** when established within the capture band at a sane intercept angle and far enough from the runway. APR then takes over, intercepts the extended centerline at up to 30 degrees and tracks it, holding the capture altitude until the glideslope is met from below.
- **Glideslope capture** and descent on localizer + glideslope.
- **Minimums**: at the decision height the autopilot announces it and hands the aircraft back to Fly-By-Wire (or switches the master off, by option).
- Too close, above the glideslope or flying away from the runway: no capture, with the reason and an intercept hint shown in the window. Realistic, like a real APR mode: fly out and re-intercept.
- **Speed**: optional APR speed control slows the aircraft down along the approach to the speed you want at the decision height (throttle only), and never below the lowest speed it estimates the aircraft can fly. Off by default: the throttle stays yours, and the window still shows the suggested speed for hand-flown approaches. Propeller and rotor aircraft fly the approach the same way.
- **Autoland** (optional, off by default): below the decision height APR flies on to the runway, with a flare (*Air Force style*) or without (*Navy style*), lowers the nose, keeps the centerline and brakes down to taxi speed or to a full stop. A high bounce is answered with a go-around.
- **Ground assist** (on by default): with Fly-By-Wire or Cruise Flight selected, rudder and wheel steering hold the runway centerline, or a straight line anywhere else, on the take-off run and on the landing roll after a hand-flown landing. Optional autobrake.
- Later: automatic vectors-to-final, go-around on command, and an unpowered / steep glide profile for shuttle-style landings.

## Requirements

- KSP 1.12.x
- [AtmosphereAutopilot](https://github.com/Boris-Barboris/AtmosphereAutopilot) 1.6.1 (not bundled)
- [NavInstruments Continued](https://github.com/linuxgurugamer/NavInstruments) 0.8.1 or later (not bundled; the plugin refuses to load without it)

## Installation

With [CKAN](https://github.com/KSP-CKAN/CKAN): search for **Approach Autopilot**; AtmosphereAutopilot and NavInstruments are installed with it.

By hand: drop the `ApproachAutopilot` folder into `GameData`, so you end up with `GameData/ApproachAutopilot/Plugins/ApproachAutopilot.dll`, next to `GameData/AtmosphereAutopilot` and `GameData/NavInstruments`.

**Upgrading from AtmosphereApproach** (the name of this mod up to v1.0.0): delete `GameData/AtmosphereApproach`. While it is installed, Approach Autopilot stays disabled and says so in the main menu. Your settings and hotkey carry over.

## Usage

### Setting up

1. In flight, open AtmosphereAutopilot's *Autopilot module manager* (Shift + master switch key, `P` by default) and switch the master on.
2. Open the **Approach controller** GUI (the *GUI* button next to its name). There is no need to select it: keep flying with Cruise Flight (heading and altitude hold, as you set them in its own window) or Fly-By-Wire if you would rather hand-fly the intercept. Clicking the module itself arms it and returns to the previous controller, with a message saying so.
3. Pick the runway and the glideslope with the `<` `>` buttons. The selection is the same as the NavInstruments HSI: changing it in either window updates the other.
4. Optionally bind the *APR arm/disarm* key in AtmosphereAutopilot's *Hotkeys manager*: it arms and disarms from any autopilot without touching the manager.

### Flying the approach

1. **Intercept.** Fly towards the extended centerline at 30 degrees or less, 6 to 10 km from the threshold, **below** the glideslope. The window helps: *GS at X km: Y m MSL* is the altitude of the beam at the outer marker, *intercept hdg* is the suggested heading, *xtk* is your distance from the centerline (R/L).
2. **Arm.** Press **APR** (button or hotkey). The state reads *ARMED* and the line below says what APR is waiting for: *waiting LOC*, *too close* (fly out beyond the minimum final distance and re-intercept), or *intercept angle* (you are flying away from the runway). Like a real APR mode it does not go looking for the beam: whoever was flying keeps flying until capture.
3. **Localizer.** When the localizer deviation enters the capture band (2 degrees by default) APR selects itself in the manager, takes over from Cruise Flight / Fly-By-Wire, turns onto the centerline and holds the altitude it had at capture. The window shows the commanded heading and vertical speed and *below GS* with the current deviation.
4. **Glideslope.** When the beam comes down to you (within 0.35 degrees, from below) APR starts the descent and tracks localizer and glideslope together. Capture from above is refused by default: get below the beam and re-arm, or enable *Allow GS capture from above* under *Advanced*.
5. **Minimums.** At the decision height (60 m above the runway by default, or the radar altitude if lower) the screen says *MINIMUMS - autopilot disconnected* and Fly-By-Wire gets the aircraft, with its AoA and G moderation to help the flare. Throttle, flare, touchdown and brakes are yours, unless *Autoland* is on (see below). Next to the *decision height* field the window shows the lowest advisable value (*min N*), and the field turns red below it.

Losing the localizer (beyond three times the capture band) hands the aircraft back to Cruise Flight / Fly-By-Wire with APR still armed; losing the glideslope goes back to localizer tracking with altitude hold at the current altitude. Pressing APR again disarms at any time; while APR is flying, selecting another controller in the manager or switching the master off disarms too. An armed APR survives a master off and switches it back on at capture.

### Speed

The window always shows your speed, the suggested speed and how far off you are (*on speed*, *+17 fast*, *-6 slow*); the line turns red above Mach 1. The suggested speed is AtmosphereAutopilot's speed setpoint if its speed control is on, otherwise the speed at localizer capture, capped so that the aircraft can still slow down to the *speed at DH* (80 m/s by default, per craft) by the decision height, and never below it.

The throttle is not touched by default, like a general-aviation autopilot without autothrottle. Tick *APR speed control* to have APR fly the throttle to the suggested speed from localizer capture on, through AtmosphereAutopilot's thrust controller (jets and rockets: it has no model for propellers or rotors). Throttle only: airbrakes stay yours. If the aircraft is too fast to slow down in time, glideslope capture is held off (*too fast for GS*) while APR keeps the altitude on the localizer and slows down; if it is still too fast when the beam comes down, the approach is lost, like a real one flown high and fast. The window also says who has the throttle: *APR*, *AA* or *pilot*.

**Minimum speed.** A few seconds into a flight APR starts estimating the lowest speed the aircraft can fly, from AtmosphereAutopilot's angle of attack limit, and the speed that still leaves 30% of the pitch control. Next to *speed at DH* the window shows the advised value (*min N*) and the field turns red when your number is below it; the *auto* button flies the advised speed instead of your number. The estimate is rough far out and settles as the aircraft slows down; it stands still under physics warp.

With *APR speed control* on, APR does not slow below the advised speed (*speed at DH 40 below min speed - flying 52*), stops slowing down once 70% of the elevator is in use (*pitch at 70% - holding N m/s*) and speeds up if the elevator reaches its stop while the aircraft sinks. With the throttle in your hands it only warns: *LOW SPEED - add power*. Below the go-around height (300 m), an aircraft that keeps sinking at its lift limit, or drops out of the glideslope, goes around. *Min speed protection* and *Sink near the ground* under *Advanced* switch the two off; the indications stay.

### Autoland

Off by default, per craft: the **Autoland** button in the Approach window, with *settings* next to it for the Autoland window. With it on, *MINIMUMS* is only a call and APR keeps flying:

1. **Final.** Below the decision height APR stays on localizer and glideslope with small bank angles, trusting the ground it sees below (radar) over the published runway elevation.
2. **Flare** (*Flare: on*, Air Force style): the descent is slowed down to about 0.6 m/s at touchdown. With *Flare: off* (Navy style) the glideslope is flown all the way to the deck. With *APR speed control* on, **RETARD** brings the throttle to idle at the start of the flare, or at touchdown in Navy style.
3. **Touchdown.** APR keeps the elevator where it was and eases it off as the nose comes down (2 deg/s at most), wings level. A small hop is ridden out, a higher bounce is flared again, and above 10 m APR calls *GO AROUND*: full throttle, straight ahead to 300 m, then the aircraft goes back to Cruise Flight or Fly-By-Wire with APR armed for another approach (or *flare again*, by option).
4. **Rollout.** With the nose wheel down APR holds the centerline with rudder and wheel steering and brakes at 3 m/s2 (*autobrake*, 0 = off) down to 15 m/s, where it says *TAXI SPEED* and hands the aircraft back. With *Rollout ends: full stop* it brakes to a standstill and leaves the parking brake on (*ROLLOUT COMPLETE*). An aircraft that leaves the runway sideways is always braked to a stop, harder.

The autobrake applies the stock wheel brakes partially, wheel by wheel, without touching the Brakes action group: airbrakes and spoilers assigned to it stay yours. It lets go if the nose dips or part of the gear is in the air, and brakes half as hard if the heading runs away. Hold the brake key and the brakes are yours at full strength. On landing gear without stock brakes (some part mods) APR taps the Brakes group on and off instead, and everything assigned to that group pulses with it.

Autoland needs to know how high the root part sits above the wheels (**gear height**) and the pitch at rest (**ground pitch**): both are measured by themselves when the craft sits still on the runway at launch, or the first time it is parked on level ground. If the Autoland window says *gear height not measured*, park and press *Set gear height*. Where a runway definition puts the glideslope antenna right on the threshold, move the **aim point** down the runway in the same window (saved per runway). If the elevator sits at its stop on final, APR warns you: raise the *speed at DH*.

### Ground assist

On by default, per craft: the **Ground assist** button in the Approach window, with *settings* next to it. It works with the AtmosphereAutopilot master on and Fly-By-Wire or Cruise Flight selected, and only on the wheels:

- **Take-off run.** From a standstill, when the throttle goes above 75%, it engages on the runway under the wheels (*GND: runway track SC09*) or, away from any runway NavInstruments knows, on a straight line ahead (*GND: track hold 092*). It lets go at lift-off. Cut the throttle and it keeps the same line through the rejected take-off.
- **Landing roll.** After a hand-flown landing, or an approach ended at minimums, it engages at touchdown and lets go below 15 m/s (*GND: released*).
- It keeps the wings level on both runs (on take-off from the second flight of a craft on) and never engages while taxiing.
- Rudder, steering or ailerons you deflect are yours while you hold them, but on a held line your wheel steering fades with speed like the autopilot's (*Pilot steering* under *Advanced*). Pitch is always yours.
- **Autobrake** (off by default): the same autobrake on the landing roll and, harder (6 m/s2), on a rejected take-off.

Two hotkeys in AtmosphereAutopilot's *Hotkeys manager*, unassigned by default: *GND assist on/off* and *GND track here* (engage now, without waiting for the throttle; during a run, realign the line).

### Known limits

- Rollout, Ground assist and the autobrake are tuned for **tricycle gear**. On a taildragger the ground steering weaves and the autobrake waits for the tail wheel: keep *Rollout* and *Ground assist* off for that craft and brake by hand.
- Aircraft with the main gear very close to the centre of mass can weave on the runway, more and more on some of them. If yours does, switch *Rollout* and *Ground assist* off for that craft.
- A full rudder kick at speed during a Ground assist take-off run is answered sharply when you let go: on a narrow gear it can put a wing on the ground. Steer gently.
- Reporting a problem on the runway? Switch on *Telemetry* under *Advanced* in the Approach window, repeat the run and attach `KSP.log`: every take-off and landing is recorded there, and the live numbers show under the altimeter. See *Sending logs and screenshots* below.

### Options

Main window: *decision height* (per craft), *LOC capture*, *GS capture*, *min final DME*, *APR speed control*, *speed at DH* and its *auto* button (per craft), *Minimums: master off*, *Autoland* and *Ground assist* (per craft). Under *Advanced*: maximum intercept angle, lateral time constant and look-ahead limits, height and vertical-speed gains, flight-path-angle margin, director strength multiplier, glideslope capture from above, decision height on radar altitude, GS capture speed margin, speed envelope deceleration, minimum speed margin, pitch reserve, *Min speed protection*, *Sink near the ground* and the *Telemetry* switch. The Autoland and Ground assist windows have their own settings (per craft) and their own *Advanced* section with the ground gains (global). Everything is saved in AtmosphereAutopilot's own settings files (`Global_settings.txt` and the per-craft `designs/` files).

## Building

`dotnet build -c Release` in `Source/` (SDK-style project, .NET Framework 4.7.2). Reference assemblies are taken from the KSP install set by the `KspRoot` property; the build copies the DLL into `GameData/ApproachAutopilot/Plugins/`.

## Sending logs and screenshots

If a bug is hard to describe, files help more than words. Zip them and upload the archive here — no account needed:

**https://www.dropbox.com/request/3yix5g4b6kxagxwebn10**

Name the zip `ApproachAutopilot_<issue number or forum nick>.zip` (for example `ApproachAutopilot_issue12.zip`) and mention it in your issue or forum post.

Useful files, in order of importance:

- `KSP.log`, in the KSP folder. For a problem at take-off or landing, switch on *Telemetry* first (under *Advanced* in the Approach window) and repeat the flight;
- `GameData/AtmosphereAutopilot/Global_settings.txt` and `GameData/AtmosphereAutopilot/designs/<craft name>.txt`, where Approach Autopilot keeps its settings;
- the `.craft` file of the aircraft (`saves/<save name>/Ships/SPH/`), and the name of the runway;
- screenshots (F1, saved in `Screenshots/`), with the Approach window open;
- `Player.log`:
  - Windows: `%USERPROFILE%\AppData\LocalLow\Squad\Kerbal Space Program\Player.log`
  - Linux: `~/.config/unity3d/Squad/Kerbal Space Program/Player.log`
  - macOS: `~/Library/Logs/Unity/Player.log`

Please reproduce the problem in a fresh game session first, then quit KSP before zipping, so the logs are complete.

**Privacy.** Logs contain the paths of your KSP install, which on Windows usually include your user name. Edit them out if you prefer; it does not affect the diagnosis. Dropbox asks for a name and an email before uploading: a nickname is fine. Files are deleted once the issue is closed.

## License

GPL-3.0, see [LICENSE](LICENSE). Approach Autopilot links against AtmosphereAutopilot (GPL-3.0) and extends its classes. NavInstruments is accessed at run time by reflection only; nothing from either mod is redistributed.

## Credits

Author: Rjoande. Built with the help of Claude Code.

Boris-Barboris and contributors for AtmosphereAutopilot; kujuman, Ser and linuxgurugamer for NavInstruments.
