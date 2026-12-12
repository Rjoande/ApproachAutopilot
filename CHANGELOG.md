# Changelog

## v1.2.1

### Added
- Minimum speed protection: APR estimates the lowest speed the aircraft can fly and does not slow below it, nor past the point where less than 30% of the pitch control is left.
- Minimum speed protection: a *speed at DH* set too low turns red with the advised value, and *auto* flies it.
- Below the go-around height APR goes around when the glideslope is lost downwards or the aircraft keeps sinking at its lift limit (switch under *Advanced*).
- The *decision height* field shows the lowest advisable value and turns red below it.

### Changed
- Rollout and Ground assist hold the line more steadily; while a line is held the pilot's wheel steering fades with speed (switch under *Advanced*).
- Ground assist keeps the wings level on the take-off run too, from the second flight of a craft on.
- Autobrake halves the braking when the heading runs away, instead of releasing the brakes.
- Gear height and ground pitch are also measured when the craft is parked on level ground, and at launch even if the craft creeps a little.

### Fixed
- Decimals can be typed in the number fields of every window.
- Ground assist no longer drops the line on a short hop during the take-off run, nor engages again at once after letting go of an aircraft turned off its line.
- The ailerons no longer twitch at low speed on the landing roll.
- Leaving the flight scene no longer logs a NavInstruments error.

## v1.2.0

### Added
- **Autoland** (off by default, per craft): below the decision height APR flies on to the runway, with a flare (*Air Force style*) or without (*Navy style*), and brings the throttle to idle (*RETARD*) when *APR speed control* is on.
- **Derotation and bounces**: after touchdown the nose is lowered gently with the wings level; a small hop is ridden out, a higher bounce is flared again.
- **Go-around on a high bounce** (on by default): above 10 m APR sets full throttle, climbs straight ahead to 300 m and stays armed for another approach.
- **Rollout** (on by default with Autoland): APR keeps the runway centerline with rudder and wheel steering and brakes down to 15 m/s, or to a full stop with the parking brake on. An aircraft that runs off the side of the runway is always braked to a stop.
- **Autobrake** (3 m/s2 by default): holds a deceleration with the wheel brakes, without touching the Brakes action group; on landing gear without stock brakes it pulses the Brakes group instead.
- **Ground assist** (on by default, per craft): with Fly-By-Wire or Cruise Flight selected, rudder and wheel steering keep the aircraft straight on the take-off run and on the landing roll, on the runway centerline or on a straight line anywhere else. Optional autobrake, also for a rejected take-off.
- **Autoland** and **Ground assist** windows (*settings* buttons in the Approach window), with gear height and ground pitch measured at launch and an aim point per runway.
- Hotkeys **GND assist on/off** and **GND track here**, unassigned by default.
- *TERRAIN* disconnect below the decision height when the ground is well above runway level, and a **pitch authority warning** when the elevator stays at its stop.
- **Telemetry** switch (off by default, under *Advanced*): take-offs and landings recorded in `KSP.log`, for problem reports.

### Fixed
- An aircraft touching the ground before the decision height no longer leaves APR stuck in the manager.

### Changed
- **Default decision height is now 60 m** instead of 30 m; craft already flown with APR keep their saved value.
- At the hand-over the throttle lever is left where APR was holding it, and AtmosphereAutopilot's own speed control is switched off.

### Known limits
- Rollout, Ground assist and autobrake are tuned for **tricycle gear**: taildraggers, and some aircraft with the main gear very close to the centre of mass, weave on the runway. Switch *Rollout* and *Ground assist* off for those craft.
- A full rudder kick at speed during a Ground assist take-off run is answered sharply when released.

## v1.1.1

### Changed
- **Runways window**: runways are listed by their full name (e.g. *CMcAuliffe ILS 09L*) instead of the short code; the window is a bit wider, units moved into the column headers, and the distance filter reads *distance*.

## v1.1.0

### Added
- **APR speed control** (off by default): APR flies the throttle from localizer capture on, slowing down gradually so it reaches the desired speed at the decision height (default 80 m/s). *APR speed control* button replaces *Couple AA speed control*.

## v1.0.1

AtmosphereApproach is now **Approach Autopilot**: same mod, same features as v1.0.0, new name.

### Changed
- New folder, `GameData/ApproachAutopilot`, and new repository, [Rjoande/ApproachAutopilot](https://github.com/Rjoande/ApproachAutopilot). **Delete `GameData/AtmosphereApproach` when upgrading**: while it is installed, Approach Autopilot stays disabled and a message in the main menu says so. Settings and hotkey carry over.

## v1.0.0

First complete release: arm, capture, approach and hand-over work as designed, with the runway list and the background arming below.

### Added
- **Runway list window**: click the runway name in the Approach window to open a list of the runways on the current body, sortable by name, heading, distance or intercept angle and filterable by distance, relative bearing and intercept angle.

### Changed
- **Arming no longer selects the Approach controller.** Like a real APR mode, an armed APR waits in the background while whatever was flying (Cruise Flight, Fly-By-Wire or you) keeps flying; at localizer capture it selects itself in the manager and takes over, and it gives the seat back to that controller on localizer loss or disarm. The manager works as usual meanwhile: switch between Fly-By-Wire and Cruise Flight freely.
- Clicking **Approach controller** in the manager arms it (if a runway is tuned) and returns to the previous controller right away.
- The APR hotkey only arms and disarms; it no longer touches the manager or the master switch.
- All AtmosphereApproach messages now show top right, where AtmosphereAutopilot posts its own.

## v0.2.0

### Added
- **APR now flies the approach!** See README for how to use it.

## alpha

### Added
- **Approach controller** registered inside AtmosphereAutopilot: it shows up in the *Autopilot module manager* next to Fly-By-Wire, Cruise Flight and Mouse Director, with its own window and an *APR arm/disarm* entry in AtmosphereAutopilot's Hotkeys manager. AtmosphereAutopilot is untouched and required.
- The Approach window shows the runway and glideslope selected in NavInstruments (with `<` `>` buttons that keep the HSI in sync), the live DME, localizer and glideslope deviations, and the APR state: armed, localizer captured, glideslope captured, minimums. NavInstruments is required and read at run time only.
- Capture rules already in place: no localizer capture when too close to the runway, when flying away from it or when off the beam; glideslope captured only from within its band. The window says why APR is still waiting.
- While the controller is selected, Cruise Flight (default) or Fly-By-Wire keeps flying the aircraft, so it can be used today to fly vectors and watch the approach state.

### Not yet
- The controller does not steer on the localizer or the glideslope, and does not hand over at minimums: this is an integration preview.
