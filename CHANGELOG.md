# Changelog

## v1.2.0

### Added
- **Autoland** (off by default, per craft): with *Autoland* on, APR no longer disconnects at the decision height (it only calls *MINIMUMS*) and flies on down to the runway, keeping the localizer with small bank angles. Two styles:
  - **Air Force style** (*Flare* on, default): an automatic flare that slows the descent down to about 0.6 m/s at touchdown.
  - **Navy style** (*Flare* off): no flare, the glideslope is flown all the way to the deck.
- With *APR speed control* on, **RETARD** brings the throttle to idle (5% by default, per craft) at the start of the flare, or at touchdown in Navy style.
- **Derotation**: when the wheels touch, APR keeps the elevator where it was in flight (no sudden release) and eases it off as the nose comes down, with the wings level; it never pulls harder than in flight, so the aircraft is not thrown back into the air. The nose is lowered at 2 deg/s at most (per craft): a nose that falls faster is slowed down, and a nose wheel that bounces is not pushed back onto the runway.
- **Rollout** (on by default, per craft): with the nose wheel down APR keeps the runway centerline with rudder and wheel steering and brakes (see *Autobrake*) down to 15 m/s, then says *TAXI SPEED* and hands the aircraft back. With *Rollout ends: full stop* it brakes to a standstill instead, leaves the parking brake on and says *ROLLOUT COMPLETE*. An aircraft that runs off the side of the runway (*runway excursion*) is always braked to a stop, harder (6 m/s2 by default). With *Rollout* off in the Autoland window, APR says *TOUCHDOWN* and hands back as soon as the nose is down.
- **Autobrake** (in the rollout: 3 m/s2 by default, per craft, 0 = off): APR holds a deceleration with the wheel brakes, applying them partially and without touching the Brakes action group, so airbrakes assigned to it stay yours. It eases off if the nose dips, the heading runs away or part of the gear is in the air (on a taildragger, until the tail is down). Hold the brake key and the brakes are yours at full strength; let go and APR takes over again. The braking works within the *brake %* set on each wheel. On craft without stock wheel brakes (modded landing gear) APR taps the Brakes group on and off instead, like a player tapping the brake key: everything assigned to that group pulses with it.
- **Ground assist** (on by default, per craft; needs the AtmosphereAutopilot master on): on the wheels, where Fly-By-Wire and Cruise Flight do nothing, rudder and wheel steering keep the aircraft straight and the ailerons keep the wings level. It engages by itself on a **take-off run**, from standstill, when the throttle goes above 75% (*GND: runway track SC09* on a runway NavInstruments knows, *GND: track hold 092* anywhere else), and on a **landing roll** after a hand-flown landing or an approach ended at minimums; it lets go at lift-off and below 15 m/s (*GND: released*), and never engages while taxiing. A rejected take-off or a touch and go keep the same line. Rudder, steering or ailerons you deflect are yours while you hold them; pitch is always yours, and so are the brakes unless you switch on its *Autobrake* (off by default): the same autobrake on a hand-flown landing roll and, harder (6 m/s2 by default, per craft), on a rejected take-off, let go below 15 m/s or as soon as the throttle goes up again.
- **Ground assist window** (*settings* next to the Ground assist button): track hold or no assist away from a runway, throttle that engages it, an optional minimum speed for the take-off engagement, release speed, autobrake.
- Two more hotkeys in AtmosphereAutopilot's hotkey manager, unassigned by default: **GND assist on/off** and **GND track here** (engage now on the runway under the wheels or on a line straight ahead, without waiting for the throttle; pressed during a run, it realigns the line).
- **Bounces**: a small hop (under 3 m) is ridden out holding the attitude; a higher one is flared again, in Navy style too, with the throttle left at idle.
- **Throttle lever**: when APR hands the aircraft back after flying the throttle, your throttle lever is left where APR had been holding it (idle after a touchdown) instead of jumping back to where you left it before the approach. If AtmosphereAutopilot's own speed control was on, APR switches it off at the hand-over (*AA speed control off*), so that it does not chase its old setpoint.
- **Go-around on a high bounce** (on by default, per craft): if the aircraft bounces above 10 m APR calls *GO AROUND*, sets full throttle (even when the throttle was yours) and climbs straight ahead over the runway to 300 m, then gives the aircraft back to Cruise Flight or Fly-By-Wire and stays armed for the next approach. Switch it to *flare again* in the Autoland window if you prefer: above the same height the throttle then goes back to the speed control until the new flare.
- **Autoland window** (*settings* next to the Autoland button): flare, touchdown sink rate, idle throttle, derotation rate, rollout and autobrake, go-around, and the **gear height** and **ground pitch**, measured by themselves when the craft sits on the launch site, or with *Set gear height* whenever you are parked.
- **Aim point per runway**: some runway definitions put the glideslope antenna right on the threshold, so the aircraft touches down at the very start of the runway. In the Autoland window you can move the aim point down the runway for the tuned runway (e.g. 300 m); APR shifts its path gradually below the decision height. Saved per runway.
- Below the decision height APR trusts the ground below (radar) over the published runway elevation, and disconnects with *TERRAIN* if the ground is well above runway level.
- **Pitch authority warning**: if the elevator stays at its stop for a second while APR flies, APR says so (*raise speed at DH*): there is no margin left for the flare.
- **Telemetry** (off by default, under *Advanced* in the Approach window): records every take-off and landing in `KSP.log` (lines tagged `[ApproachAutopilot] tlm`) and shows the live numbers under the altimeter. Switch it on before reporting a problem on the ground: those lines are what is needed to fix it.

### Fixed
- An aircraft touching the ground before the decision height no longer leaves APR stuck in the manager: it hands over once it is down.

### Changed
- **Default decision height is now 60 m** (about 200 ft, the usual ILS minimum) instead of 30 m: more room for a gentle flare without ballooning. Craft you already flew with APR keep their saved value; set *decision height* to 60 in the Approach window to switch them.

### Known limits
- Rollout, Ground assist and the autobrake are tuned for **tricycle gear**. On a taildragger the ground steering weaves and the autobrake waits for the tail wheel: keep *Rollout* and *Ground assist* off for that craft and brake by hand.
- Aircraft with the main gear very close to the centre of mass can weave on the runway, more and more on some of them. If yours does, switch *Rollout* and *Ground assist* off for that craft.
- A full rudder kick at speed during a Ground assist take-off run is answered sharply when you let go: on a narrow gear it can put a wing on the ground. Steer gently.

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

## [alpha pre-release]

### Added
- **Approach controller** registered inside AtmosphereAutopilot: it shows up in the *Autopilot module manager* next to Fly-By-Wire, Cruise Flight and Mouse Director, with its own window and an *APR arm/disarm* entry in AtmosphereAutopilot's Hotkeys manager. AtmosphereAutopilot is untouched and required.
- The Approach window shows the runway and glideslope selected in NavInstruments (with `<` `>` buttons that keep the HSI in sync), the live DME, localizer and glideslope deviations, and the APR state: armed, localizer captured, glideslope captured, minimums. NavInstruments is required and read at run time only.
- Capture rules already in place: no localizer capture when too close to the runway, when flying away from it or when off the beam; glideslope captured only from within its band. The window says why APR is still waiting.
- While the controller is selected, Cruise Flight (default) or Fly-By-Wire keeps flying the aircraft, so it can be used today to fly vectors and watch the approach state.

### Not yet
- The controller does not steer on the localizer or the glideslope, and does not hand over at minimums: this is an integration preview.
