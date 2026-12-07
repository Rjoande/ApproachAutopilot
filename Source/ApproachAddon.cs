using System;
using System.Collections.Generic;
using AtmosphereAutopilot;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Per-frame flight addon for the Approach controller of the active vessel. AtmosphereAutopilot
    /// updates only the controller in the seat, while an armed APR watches for capture from the
    /// background and its hotkeys must work whatever autopilot is flying. It also measures the gear
    /// height and the ground pitch at launch, when AA may not have created the controller yet, and
    /// gives the ground assist its turn after AA has written the controls of the active vessel.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ApproachAddon : MonoBehaviour
    {
        const string Tag = "[ApproachAutopilot] ";

        void Awake()
        {
            if (OldVersionCheck.Disabled)
                Destroy(this);
        }

        void Update()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            global::AtmosphereAutopilot.AtmosphereAutopilot aa = global::AtmosphereAutopilot.AtmosphereAutopilot.Instance;
            if (v == null || aa == null)
                return;
            Hook(v);
            WatchLaunch(v);
            ApproachController apr = GetController(aa.getVesselModules(v));
            if (apr == null)
                return;
            double h;
            if (launch_gear.TryGetValue(v.id, out h))
            {
                launch_gear.Remove(v.id);
                // a measure taken away from the launch site does not replace one the craft already has
                bool was_parked = parked.Contains(v.id);
                if (!was_parked || !apr.gear_height_set)
                    apr.SetGearHeight(h, launch_pitch[v.id], was_parked ? "measured parked" : "measured at launch");
            }

            if (!apr.Active)
                apr.BackgroundUpdate();
            else if (apr.bounce_pending)
                apr.Bounce();

            if (FlightDriver.Pause || !InputLockManager.IsUnlocked(ControlTypes.KEYBOARDINPUT))
                return;
            if (Pressed(ApproachController.apr_arm_key))
            {
                apr.Armed = !apr.Armed;
                Debug.Log(Tag + "APR hotkey fired (" + ApproachController.apr_arm_key + "), armed = " + apr.Armed);
            }
            if (Pressed(ApproachController.gnd_assist_key))
            {
                apr.GroundAssist = !apr.GroundAssist;
                Debug.Log(Tag + "GND assist hotkey fired (" + ApproachController.gnd_assist_key + "), on = " + apr.GroundAssist);
            }
            if (Pressed(ApproachController.gnd_track_key))
            {
                Debug.Log(Tag + "GND track hotkey fired (" + ApproachController.gnd_track_key + ")");
                apr.GroundTrackHere();
            }
        }

        static bool Pressed(KeyCode key) { return key != KeyCode.None && Input.GetKeyDown(key); }

        // The ground assist writes the controls last, in the vessel's fly-by-wire callback: AA has already
        // had its turn there, and on the ground has left them to the pilot.
        Vessel hooked;

        void Hook(Vessel v)
        {
            if (v == hooked)
                return;
            Unhook();
            hooked = v;
            hooked.OnFlyByWire += GroundAssistControl;
            Autobrake.Sanitize(v);
        }

        void Unhook()
        {
            if (hooked != null)
            {
                hooked.OnFlyByWire -= GroundAssistControl;
                // the ground assist only runs for the active vessel: it must not leave its brakes on
                global::AtmosphereAutopilot.AtmosphereAutopilot aa = global::AtmosphereAutopilot.AtmosphereAutopilot.Instance;
                ApproachController apr = aa != null ? GetController(aa.getVesselModules(hooked)) : null;
                if (apr != null)
                    apr.gnd.VesselLeft();
            }
            hooked = null;
        }

        void GroundAssistControl(FlightCtrlState cntrl)
        {
            global::AtmosphereAutopilot.AtmosphereAutopilot aa = global::AtmosphereAutopilot.AtmosphereAutopilot.Instance;
            if (hooked == null || aa == null)
                return;
            ApproachController apr = GetController(aa.getVesselModules(hooked));
            if (apr != null)
                apr.gnd.Update(cntrl);
        }

        readonly TouchdownTelemetry telemetry = new TouchdownTelemetry();
        bool ui_hidden;

        void Start()
        {
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
        }

        void OnDestroy()
        {
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            Unhook();
        }

        void OnHideUI() { ui_hidden = true; }
        void OnShowUI() { ui_hidden = false; }

        void OnGUI()
        {
            if (!ui_hidden && ApproachController.telemetry)
                telemetry.OnGUI();
        }

        void FixedUpdate()
        {
            if (!ApproachController.telemetry)
            {
                telemetry.Stop();
                return;
            }
            Vessel v = FlightGlobals.ActiveVessel;
            global::AtmosphereAutopilot.AtmosphereAutopilot aa = global::AtmosphereAutopilot.AtmosphereAutopilot.Instance;
            if (v == null || aa == null)
                return;
            double gear;
            if (!launch_value.TryGetValue(v.id, out gear))
                gear = 0.0;
            telemetry.FixedUpdate(v, GetController(aa.getVesselModules(v)), gear);
        }

        // Gear height and pitch measured on the launch site, waiting for the vessel's controller to exist;
        // launch_value keeps the height for the landing log of craft that never create the controller.
        readonly Dictionary<Guid, double> launch_gear = new Dictionary<Guid, double>();
        readonly Dictionary<Guid, double> launch_pitch = new Dictionary<Guid, double>();
        readonly Dictionary<Guid, double> launch_value = new Dictionary<Guid, double>();
        readonly HashSet<Guid> measured = new HashSet<Guid>();
        readonly HashSet<Guid> parked = new HashSet<Guid>();
        readonly HashSet<Guid> explained = new HashSet<Guid>();
        Guid watched;
        float still_time, wait_time;

        const float SettleTime = 1.0f;      // s parked and settled before measuring
        const float ExplainTime = 10.0f;    // s on the ground without a measure before the log says why
        const double CreepSpeed = 1.0;      // m/s, a parked craft may creep this fast (propeller at idle, sloping apron)
        const double SettledSink = 0.1;     // m/s, but it must have stopped moving up or down
        const double LevelSlope = 0.5;      // deg, ground that counts as level away from the launch site
        const double LevelRoll = 2.0;       // deg, and wings that count as level there

        /// <summary>
        /// Parked on the launch site the gear is exactly at zero: the root part height above the ground is the
        /// gear height, and the pitch is the one the nose comes down to after landing. A craft that is no
        /// longer in prelaunch is measured the same way when it stands on all its wheels on level ground.
        /// </summary>
        void WatchLaunch(Vessel v)
        {
            if (measured.Contains(v.id))
                return;
            if (v.id != watched)
            {
                watched = v.id;
                still_time = wait_time = 0.0f;
            }
            string missing = LaunchBlock(v);
            if (missing != null)
            {
                still_time = 0.0f;
                if (!v.packed && v.LandedOrSplashed)
                {
                    wait_time += Time.deltaTime;
                    if (wait_time >= ExplainTime && explained.Add(v.id))
                        Debug.Log(Tag + "no gear height measure yet for " + v.vesselName + ": " + missing);
                }
                return;
            }
            still_time += Time.deltaTime;
            if (still_time < SettleTime)
                return;
            double h = ApproachController.RootAboveGround(v);
            if (h < 0.0)
                return;
            bool at_launch = v.situation == Vessel.Situations.PRELAUNCH;
            string when = at_launch ? "at launch: " : "parked: ";
            measured.Add(v.id);
            if (!at_launch)
                parked.Add(v.id);
            launch_gear[v.id] = h;
            launch_value[v.id] = h;
            launch_pitch[v.id] = ApproachController.PitchOf(v);
            Debug.Log(Tag + when + "gear height " + h.ToString("0.00") + " m, ground pitch " +
                launch_pitch[v.id].ToString("+0.0;-0.0") + " deg (" + v.vesselName + ")");

            // where it stands and on what: gear layout, slope of the ground, runway under the wheels
            launch_wheels.Update(v);
            double heading = ApproachController.HeadingOf(v);
            double slope, cross_slope;
            ApproachController.GroundSlope(v, out slope, out cross_slope);
            RunwayTrack runway = RunwayTrack.Recognize(v, heading);
            string where = "not on a known runway";
            if (runway != null)
            {
                double xtk, along, course;
                runway.Measure(v, out xtk, out along, out course);
                where = "on runway " + runway.name + ", " + xtk.ToString("+0.0;-0.0") + " m off the axis, heading " +
                    ApproachController.Wrap180(heading - course).ToString("+0.0;-0.0") + " deg off";
            }
            Debug.Log(Tag + when + launch_wheels.Layout() + "; ground slope " + slope.ToString("+0.0;-0.0") + " deg ahead, " +
                cross_slope.ToString("+0.0;-0.0") + " deg across; heading " + heading.ToString("000") + ", " + where);
        }

        /// <summary>What keeps the gear height from being measured now; null when nothing does.</summary>
        string LaunchBlock(Vessel v)
        {
            if (v.packed)
                return "packed";
            if (v.precalc == null || v.precalc.isEasingGravity)
                return "gravity still easing in";
            bool at_launch = v.situation == Vessel.Situations.PRELAUNCH;
            if (!at_launch && v.situation != Vessel.Situations.LANDED)
                return "situation " + v.situation;
            if (v.srfSpeed > CreepSpeed || Math.Abs(v.verticalSpeed) > SettledSink)
                return v.situation + ", moving at " + v.srfSpeed.ToString("0.00") + " m/s (V/S " + v.verticalSpeed.ToString("+0.00;-0.00") + ")";
            if (at_launch)
                return null;
            launch_wheels.Update(v);
            if (!launch_wheels.AllDown(v))
                return "landed, gear not all on the ground (" + launch_wheels.Grounded + "/" + launch_wheels.Count + ")";
            double slope, cross_slope;
            if (!ApproachController.GroundSlope(v, out slope, out cross_slope))
                return "landed, no ground found below";
            double roll = ApproachController.RollOf(v);
            if (Math.Abs(slope) > LevelSlope || Math.Abs(cross_slope) > LevelSlope || Math.Abs(roll) > LevelRoll)
                return "landed, not level (slope " + slope.ToString("+0.0;-0.0") + " deg ahead, " + cross_slope.ToString("+0.0;-0.0") +
                    " across, roll " + roll.ToString("+0.0;-0.0") + ")";
            return null;
        }

        readonly WheelContact launch_wheels = new WheelContact();

        static ApproachController GetController(Dictionary<Type, AutopilotModule> modules)
        {
            AutopilotModule m;
            return modules != null && modules.TryGetValue(typeof(ApproachController), out m) ? m as ApproachController : null;
        }
    }
}
