using System;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Take-off and landing log for the active vessel, whoever flies it. A landing is recorded below
    /// StartHeight of gear height, a take-off from the throttle coming up on the wheels: a sample every
    /// SamplePeriod, plus a line at every ground contact, lift-off, APR state change and change of the
    /// line held on the ground, until the aircraft has slowed down on the ground or climbed away. Used to
    /// compare hand-flown and automatic runs. The same numbers are shown in green under the altimeter.
    /// </summary>
    internal sealed class TouchdownTelemetry
    {
        const string Tag = "[ApproachAutopilot] tlm ";
        const double StartHeight = 100.0;   // m of gear height to start recording a landing
        const double ArmHeight = 120.0;     // m to climb above before the next landing, and where a take-off ends
        const double SamplePeriod = 0.25;   // s
        const double GroundPeriod = 0.1;    // s, rolling on the wheels: the lateral laws move faster than the flare
        const double GroundSpeed = 5.0;     // m/s above which a roll is sampled at that rate
        const double AfterContact = 5.0;    // s on the ground before the recording may end
        const double MaxGround = 60.0;      // s on the ground after which it ends anyway
        const double StoppedSpeed = 1.0;    // m/s
        const double RollingSpeed = 2.0;    // m/s on the wheels that starts a take-off recording
        const double DefaultThrottle = 0.75;// throttle lever that starts one, when the craft has no controller yet
        const double HeadingSpeed = 5.0;    // m/s below which the nose gives the direction of the reference line
        const double Rad2Deg = 180.0 / Math.PI;

        Guid vessel_id;
        bool armed, takeoff_ready, recording, takeoff, on_ground;
        double t, next_sample, ground_time;
        int contacts;
        double first_contact_vs;
        double last_pitch, last_heading;
        bool has_last;
        readonly WheelContact wheels = new WheelContact();
        ApproachController.ApproachState last_state;

        // line the lateral numbers are measured against: the one the ground laws hold, else its own
        // (the runway under the wheels, or a line through the point where the run began)
        RunwayTrack own_line, last_line;

        // on-screen copy: live sample, last contact, summary kept ShowAfter seconds after the end
        const float ShowAfter = 10.0f;
        string screen_sample = "", screen_contact = "";
        float show_until;
        static GUIStyle style, shadow;

        /// <summary>Switched off: forgets the vessel, so that switching it on again starts as on a new one.</summary>
        public void Stop()
        {
            if (recording)
                Debug.Log(Tag + "end: switched off");
            vessel_id = Guid.Empty;
            recording = false;
            show_until = 0.0f;
        }

        public void FixedUpdate(Vessel v, ApproachController apr, double known_gear)
        {
            if (v.id != vessel_id)
            {
                vessel_id = v.id;
                recording = has_last = takeoff_ready = false;
                armed = !v.LandedOrSplashed;    // a quickload on short final records at once
            }
            if (v.packed)
                return;

            double dt = TimeWarp.fixedDeltaTime;
            double root = ApproachController.RootAboveGround(v);
            bool gear_known = apr != null && apr.gear_height_set;
            double gear = gear_known ? apr.gear_height : known_gear;
            double h = root >= 0.0 ? root - gear : double.PositiveInfinity;
            bool landed = v.LandedOrSplashed;
            wheels.Update(v);

            double pitch = ApproachController.PitchOf(v);
            double heading = ApproachController.HeadingOf(v);
            double q = has_last && dt > 0.0 ? (pitch - last_pitch) / dt : 0.0;
            double r = has_last && dt > 0.0 ? ApproachController.Wrap180(heading - last_heading) / dt : 0.0;
            last_pitch = pitch;
            last_heading = heading;
            has_last = true;

            if (!recording)
            {
                if (!landed && h > ArmHeight)
                    armed = true;
                if (landed && v.srfSpeed < StoppedSpeed)
                    takeoff_ready = true;
                double lever = apr != null ? apr.gnd_throttle / 100.0 : DefaultThrottle;
                bool start_takeoff = takeoff_ready && landed && wheels.Grounded > 0 &&
                    (v.ctrlState.mainThrottle > lever || v.srfSpeed > RollingSpeed);
                bool start_landing = armed && !landed && h < StartHeight;
                if (!start_takeoff && !start_landing)
                    return;
                recording = true;
                takeoff = start_takeoff;
                on_ground = start_takeoff;
                armed = takeoff_ready = false;
                t = next_sample = ground_time = 0.0;
                contacts = 0;
                last_state = apr != null ? apr.state : ApproachController.ApproachState.Off;
                screen_contact = "";
                own_line = takeoff ? RunwayTrack.RecognizeOrHere(v, heading, heading) : null;
                last_line = null;
                Debug.Log(Tag + "start (" + (takeoff ? "take-off" : "landing") + "): " + v.vesselName + ", gear height " + gear.ToString("0.00") + " m (" +
                    (gear_known ? "APR" : known_gear > 0.0 ? "launch" : "unknown") + "), ground pitch " +
                    (apr != null && apr.ground_pitch_set ? apr.ground_pitch.ToString("+0.0;-0.0") : "unknown") + ", " + wheels.Layout() +
                    ", " + wheels.Controls(v) +
                    "; sign: pitch/q/aoa + = nose up, roll + = right wing down, r/herr + = nose right, xtk + = right of the line, " +
                    "slope + = uphill ahead, xslope + = rising to the right, pcmd/rcmd/ycmd/ws as KSP inputs (ws + = left), " +
                    "wog = wheels on the ground (f = ahead of the CoM, r = behind), brk = Brakes group, " +
                    "ab = autobrake command (a analog, p pulsed group; b pilot braking, w/n off for wheels/nose, y halved for yaw), dec = its measured m/s2, " +
                    "yi = rudder integral in rad/s2, vmin = minimum speed estimate here, nmax = lift at the angle of attack limit over lift needed, " +
                    "puse = pitch input low-passed (on the approach), upred = pitch input the model expects, vpit = speed that needs the pitch input at its limit");
            }

            t += dt;
            if (landed != on_ground)
            {
                on_ground = landed;
                if (landed)
                {
                    contacts++;
                    ground_time = 0.0;
                    if (contacts == 1)
                        first_contact_vs = v.verticalSpeed;
                    if (own_line == null)
                        own_line = RunwayTrack.RecognizeOrHere(v, heading, v.srfSpeed < HeadingSpeed ? heading : TrackOf(v));
                    Debug.Log(Tag + Line(v, apr, "CONTACT " + contacts, h, pitch, q, heading, r));
                    screen_contact = "CONTACT " + contacts + "   V/S " + v.verticalSpeed.ToString("0.00") + "   spd " + v.srfSpeed.ToString("0") +
                        "   pitch " + pitch.ToString("+0.0;-0.0") + "   q " + q.ToString("+0.0;-0.0");
                }
                else
                    Debug.Log(Tag + Line(v, apr, "AIRBORNE", h, pitch, q, heading, r));
            }
            if (on_ground)
                ground_time += dt;
            if (apr != null && apr.state != last_state)
            {
                last_state = apr.state;
                Debug.Log(Tag + Line(v, apr, "STATE " + apr.state, h, pitch, q, heading, r));
            }
            RunwayTrack line = CurrentLine(apr);
            if (line != last_line && (on_ground || wheels.Grounded > 0))
            {
                last_line = line;
                if (line != null)
                    Debug.Log(Tag + Line(v, apr, "LINE " + line.Label + (apr != null && line == apr.ActiveLine ? "" : " (reference only)"),
                        h, pitch, q, heading, r));
            }

            if (t >= next_sample)
            {
                bool rolling = wheels.Grounded > 0 && v.srfSpeed > GroundSpeed;
                next_sample = Math.Max(next_sample + (rolling ? GroundPeriod : SamplePeriod), t);
                Debug.Log(Tag + Line(v, apr, apr == null ? "-" : apr.state.ToString(), h, pitch, q, heading, r));
                screen_sample = "h " + (double.IsInfinity(h) ? "-" : h.ToString("0.0")) + " m   V/S " + v.verticalSpeed.ToString("0.0") +
                    "   spd " + v.srfSpeed.ToString("0") + "   pitch " + pitch.ToString("+0.0;-0.0") + "   AoA " + PitchAoA(v).ToString("+0.0;-0.0") +
                    "   thr " + (v.ctrlState.mainThrottle * 100.0f).ToString("0") + "%" +
                    (apr != null && apr.state == ApproachController.ApproachState.Flare ? "   V/S cmd " + apr.desired_vspeed.ToString("0.0") : "") +
                    (on_ground && line != null ? "   " + LateralText(v, line) : "");
            }

            if (on_ground && ground_time >= AfterContact && (v.srfSpeed < StoppedSpeed || ground_time >= MaxGround))
            {
                string summary = contacts > 0 ? contacts + " contact(s), first at V/S " + first_contact_vs.ToString("0.00") + " m/s" :
                    v.srfSpeed < StoppedSpeed ? "stopped on the ground" : "still on the ground after " + MaxGround.ToString("0") + " s";
                Debug.Log(Tag + "end: " + summary);
                recording = false;
                screen_sample = (contacts > 0 ? "touchdown: " : "take-off: ") + summary;
                show_until = Time.realtimeSinceStartup + ShowAfter;
            }
            else if (!on_ground && h > ArmHeight)
            {
                Debug.Log(Tag + "end: climbing away, " + contacts + " contact(s)");
                recording = false;
                armed = true;
                screen_sample = "climbing away, " + contacts + " contact(s)";
                show_until = Time.realtimeSinceStartup + ShowAfter;
            }
        }

        RunwayTrack CurrentLine(ApproachController apr)
        {
            RunwayTrack held = apr != null ? apr.ActiveLine : null;
            return held ?? own_line;
        }

        /// <summary>Green text centered under the altimeter, while recording and for a while after.</summary>
        public void OnGUI()
        {
            if (!recording && Time.realtimeSinceStartup > show_until)
                return;
            float scale = GameSettings.UI_SCALE > 0.0f ? GameSettings.UI_SCALE : 1.0f;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label);
                style.alignment = TextAnchor.UpperCenter;
                style.fontStyle = FontStyle.Bold;
                style.normal.textColor = new Color(0.3f, 1.0f, 0.3f);
                shadow = new GUIStyle(style);
                shadow.normal.textColor = Color.black;
            }
            style.fontSize = shadow.fontSize = Mathf.RoundToInt(13.0f * scale);
            string text = screen_contact.Length > 0 ? screen_sample + "\n" + screen_contact : screen_sample;
            Rect r = new Rect(0.0f, 80.0f * scale, Screen.width, 60.0f * scale);
            GUI.Label(new Rect(r.x + 1.0f, r.y + 1.0f, r.width, r.height), text, shadow);
            GUI.Label(r, text, style);
        }

        string Line(Vessel v, ApproachController apr, string what, double h, double pitch, double q, double heading, double r)
        {
            bool ground_state = apr != null && (apr.state == ApproachController.ApproachState.Touchdown || apr.state == ApproachController.ApproachState.Rollout);
            string text = t.ToString("0.00").PadLeft(6) + " " + what +
                "  h " + (double.IsInfinity(h) ? "-" : h.ToString("0.0")) +
                "  vs " + v.verticalSpeed.ToString("0.00") +
                "  spd " + v.srfSpeed.ToString("0.0") +
                "  pitch " + pitch.ToString("+0.0;-0.0") +
                "  q " + q.ToString("+0.0;-0.0") +
                "  aoa " + PitchAoA(v).ToString("+0.0;-0.0") +
                "  thr " + (v.ctrlState.mainThrottle * 100.0f).ToString("0") +
                "  pcmd " + v.ctrlState.pitch.ToString("+0.00;-0.00") +
                "  roll " + ApproachController.RollOf(v).ToString("+0.0;-0.0") +
                "  rcmd " + v.ctrlState.roll.ToString("+0.00;-0.00") +
                "  wog " + wheels.Grounded + "/" + wheels.Count + " f" + wheels.FrontGrounded + "/" + wheels.FrontCount +
                    " r" + wheels.RearGrounded + "/" + wheels.RearCount +
                "  brk " + (v.ActionGroups[KSPActionGroup.Brakes] ? "1" : "0") +
                (apr != null && apr.state == ApproachController.ApproachState.Flare ? "  vscmd " + apr.desired_vspeed.ToString("0.00") : "") +
                (ground_state ? "  thref " + apr.GroundPitchRef.ToString("+0.0;-0.0") + "  ff " + apr.GroundFeedforward.ToString("+0.00;-0.00") : "");
            if (!v.LandedOrSplashed && wheels.Grounded == 0)
            {
                if (apr != null && apr.MinSpeedValid)
                    text += "  vmin " + apr.MinSpeedHere.ToString("0.0") + "  nmax " + apr.LiftMargin.ToString("0.00") +
                        "  puse " + apr.PitchUse.ToString("+0.00;-0.00") + "  upred " + apr.PitchPredicted.ToString("+0.00;-0.00") +
                        "  vpit " + apr.PitchSpeed.ToString("0.0");
                return text;
            }

            // on the ground: what the rudder and the steering do, where the aircraft is against the line, what it rolls on
            text += "  hdg " + heading.ToString("000.0") +
                "  r " + r.ToString("+0.0;-0.0") +
                "  ycmd " + v.ctrlState.yaw.ToString("+0.00;-0.00") +
                "  ws " + v.ctrlState.wheelSteer.ToString("+0.00;-0.00");
            RunwayTrack line = CurrentLine(apr);
            if (line != null)
            {
                double xtk, along, course;
                line.Measure(v, out xtk, out along, out course);
                text += "  herr " + ApproachController.Wrap180(heading - course).ToString("+0.0;-0.0") + "  xtk " + xtk.ToString("+0.0;-0.0");
            }
            double slope, cross_slope;
            if (ApproachController.GroundSlope(v, out slope, out cross_slope))
                text += "  slope " + slope.ToString("+0.0;-0.0") + "  xslope " + cross_slope.ToString("+0.0;-0.0");
            if (apr != null)
                text += "  yi " + apr.Ground.YawIntegral.ToString("+0.000;-0.000") + "  gnd " + (apr.ground_assist ? apr.gnd.PhaseText() : "off");
            if (apr != null && apr.brakes.Active)
                text += "  ab " + apr.brakes.Code() + "  dec " + apr.brakes.Decel.ToString("0.0");
            return text;
        }

        static string LateralText(Vessel v, RunwayTrack line)
        {
            double xtk, along, course;
            line.Measure(v, out xtk, out along, out course);
            return "xtk " + xtk.ToString("+0.0;-0.0") + " m   hdg " +
                ApproachController.Wrap180(ApproachController.HeadingOf(v) - course).ToString("+0.0;-0.0");
        }

        /// <summary>Ground track, degrees from north.</summary>
        static double TrackOf(Vessel v)
        {
            Vector3d up = FlightGlobals.getUpAxis(v.mainBody, v.vesselTransform.position);
            Vector3d hv = Vector3d.Exclude(up, v.srf_velocity);
            return ApproachController.Wrap360(Math.Atan2(Vector3d.Dot(hv, v.east), Vector3d.Dot(hv, v.north)) * Rad2Deg);
        }

        /// <summary>Pitch angle of attack in degrees, measured as AtmosphereAutopilot does (nose = transform up, belly = forward).</summary>
        static double PitchAoA(Vessel v)
        {
            Transform rt = v.ReferenceTransform;
            Vector3 vel = v.srf_velocity;
            Vector3 proj = Vector3.Project(vel, rt.up) + Vector3.Project(vel, rt.forward);
            if (proj.sqrMagnitude < 1.0f)
                return 0.0;
            double aoa = Math.Asin(Mathf.Clamp(Vector3.Dot(rt.forward, proj.normalized), -1.0f, 1.0f)) * Rad2Deg;
            return Vector3.Dot(proj, rt.up) < 0.0f ? 180.0 - aoa : aoa;
        }
    }
}
