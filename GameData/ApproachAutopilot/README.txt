Approach Autopilot (APR) - ILS approach mode for AtmosphereAutopilot
=====================================================================

Adds an "Approach controller" to AtmosphereAutopilot's Autopilot module
manager: arm it on the runway tuned in NavInstruments while Fly-By-Wire
or Cruise Flight keeps flying; at localizer capture it takes over, tracks
localizer and glideslope and flies the approach down to the decision
height. Optional APR speed control flies the throttle down to the speed
you set for the decision height, never below the lowest speed it
estimates the aircraft can fly. Flare, touchdown and braking stay with
you, unless you switch on Autoland (off by default): flare or Navy-style
touchdown, rollout on the centerline, autobrake, go-around on a high
bounce.

Ground assist (on by default, with Fly-By-Wire or Cruise Flight
selected) keeps the aircraft straight on the take-off run and on the
landing roll, with an optional autobrake. The ground part is tuned for
tricycle gear: on a taildragger, or if a craft weaves on the runway,
switch Rollout and Ground assist off for that craft.

Formerly AtmosphereApproach: if GameData/AtmosphereApproach is still
installed, delete it (Approach Autopilot stays disabled until you do).

Requires (not bundled):
  - AtmosphereAutopilot 1.6.1   https://github.com/Boris-Barboris/AtmosphereAutopilot
  - NavInstruments Continued 0.8.1+   https://github.com/linuxgurugamer/NavInstruments

Install: copy this folder into GameData, next to AtmosphereAutopilot and
NavInstruments.

License: GPL-3.0 (see LICENSE in the repository).
Source and issues: https://github.com/Rjoande/ApproachAutopilot

Sending logs and screenshots
----------------------------
Found a bug? Zip the files and upload the archive here (no account
needed):
  https://www.dropbox.com/request/3yix5g4b6kxagxwebn10
Name the zip ApproachAutopilot_<issue number or forum nick>.zip (for
example ApproachAutopilot_issue12.zip) and mention it in your issue or
forum post.

Useful files: KSP.log from the KSP folder (for a problem at take-off or
landing, switch on Telemetry under Advanced in the Approach window and
repeat the flight first); GameData/AtmosphereAutopilot/Global_settings.txt
and GameData/AtmosphereAutopilot/designs/<craft name>.txt; the .craft
file and the name of the runway; screenshots (F1). Quit KSP before
zipping, so the logs are complete.

Privacy: logs contain the paths of your KSP install, which on Windows
usually include your user name. Edit them out if you prefer. Dropbox
asks for a name and an email before uploading: a nickname is fine. Files
are deleted once the issue is closed.
