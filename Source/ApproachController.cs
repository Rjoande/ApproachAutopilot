using System;
using System.Collections.Generic;
using AtmosphereAutopilot;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// APR mode: arms on the runway tuned in NavInstruments, captures localizer then glideslope and
    /// flies the approach down to the decision height, where it hands the aircraft back to the pilot.
    /// Listed by AtmosphereAutopilot as one of its high-level autopilots. Armed, it only watches
    /// from the background while Cruise Flight or Fly-By-Wire keeps flying; at localizer capture it
    /// selects itself in the manager and steers through AA's Director controller.
    /// </summary>
    public sealed class ApproachController : StateController
    {
        const string Tag = "[ApproachAutopilot] ";
        const double Deg2Rad = Math.PI / 180.0;
        const double Rad2Deg = 180.0 / Math.PI;

        // Window id must be unique among every IMGUI window in the game: "AAPR" as bytes.
        internal ApproachController(Vessel v) : base(v, "Approach controller", 0x41415052)
        {
            window.width = 300.0f;
            runway_list = new RunwayListWindow(v);
            autoland_window = new AutolandWindow(this);
            gnd_window = new GroundAssistWindow(this);
            gnd = new GroundAssist(this, v);
            brakes = new Autobrake(v);
        }

        FlightModel imodel;
        DirectorController dir_c;
        PitchAngularVelocityController pitch_c;
        ProgradeThrustController thrust_c;
        StandardFlyByWire fbw;
        CruiseController cruise;
        TopModuleManager manager;
        readonly RunwayListWindow runway_list;
        readonly AutolandWindow autoland_window;
        readonly GroundAssistWindow gnd_window;
        internal readonly GroundAssist gnd;
        internal readonly Autobrake brakes;
        internal Vessel Vessel { get { return vessel; } }
        internal bool MasterOn { get { return manager != null && manager.Active; } }

        public override void InitializeDependencies(Dictionary<Type, AutopilotModule> modules)
        {
            imodel = modules[typeof(FlightModel)] as FlightModel;
            dir_c = modules[typeof(DirectorController)] as DirectorController;
            pitch_c = modules[typeof(PitchAngularVelocityController)] as PitchAngularVelocityController;
            thrust_c = modules[typeof(ProgradeThrustController)] as ProgradeThrustController;
            fbw = modules[typeof(StandardFlyByWire)] as StandardFlyByWire;
            cruise = modules[typeof(CruiseController)] as CruiseController;
            manager = modules[typeof(TopModuleManager)] as TopModuleManager;
        }

        #region State

        // Final and Flare: below the decision height with autoland on. Touchdown: on the wheels, lowering
        // the nose with the ground laws. Rollout: nose down, holding the runway axis and braking down to
        // taxi speed, or to a stop.
        // GoAround: climbing away at full throttle after a high bounce. Minimums: handing the aircraft
        // back, for one frame.
        public enum ApproachState { Off, Armed, Localizer, Glideslope, Final, Flare, Touchdown, GoAround, Minimums, Rollout }

        public ApproachState state = ApproachState.Off;

        /// <summary>Why APR is still waiting (shown in the window), empty when nothing blocks it.</summary>
        public string gate = "";

        public bool Armed
        {
            get { return state != ApproachState.Off; }
            set
            {
                if (value == Armed)
                    return;
                if (value)
                    Arm();
                else
                    Disarm(null);
            }
        }

        /// <summary>Arms on the tuned runway, or says why not. Repeats the message when already armed.</summary>
        void Arm()
        {
            RunwayInfo rwy = NavBridge.SelectedRunway;
            if (rwy == null || rwy.body != vessel.mainBody.name)
            {
                MessageManager.post_status_message("APR not armed: no runway tuned on " + vessel.mainBody.name);
                Debug.Log(Tag + "arm refused: no runway on " + vessel.mainBody.name);
                return;
            }
            if (!Armed)
            {
                state = ApproachState.Armed;
                gate = "";
                v_backstop = v_hold = 0.0;
                Debug.Log(Tag + "armed on " + rwy.shortID);
            }
            MessageManager.post_status_message("APR armed on " + rwy.shortID + " - waiting for LOC");
        }

        void Disarm(string reason)
        {
            state = ApproachState.Off;
            gate = "";
            MessageManager.post_status_message(reason == null ? "APR off" : "APR off: " + reason);
            Debug.Log(Tag + "disarmed" + (reason == null ? "" : " (" + reason + ")"));
            if (Active)
                HandBack(false);
        }

        #endregion

        #region Who flies

        // True while this module steers through the Director, from localizer capture on.
        bool steering;

        // Controller to give the seat back to (Cruise Flight or Fly-By-Wire): the one flying when
        // APR engaged or was selected by hand. Fly-By-Wire when nothing better was flying.
        Type return_to = typeof(StandardFlyByWire);

        // Engage() sets engaging so OnActivate knows the capture put this module in the seat; a manual
        // selection sets bounce_pending instead, and the flight addon hands the seat back next frame.
        bool engaging;
        internal bool bounce_pending;

        // Set around hand-backs that leave this module armed: OnDeactivate then keeps the state.
        bool keep_state;

        // The manager updates its private active_controller field only after Activate() of the new
        // controller: read during OnActivate it still names the controller that was flying.
        static readonly System.Reflection.FieldInfo manager_active_field = typeof(TopModuleManager).GetField(
            "active_controller", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        void RememberReturn()
        {
            object flying = manager_active_field != null ? manager_active_field.GetValue(manager) : null;
            return_to = flying == cruise ? typeof(CruiseController) : typeof(StandardFlyByWire);
        }

        /// <summary>Localizer captured from the background: take the manager's seat.</summary>
        void Engage()
        {
            RememberReturn();
            engaging = true;
            manager.activateAutopilot(typeof(ApproachController));
            global::AtmosphereAutopilot.AtmosphereAutopilot.Instance.mainMenuGUIUpdate();
        }

        /// <summary>Gives the seat back to the controller that flew before; the APR state survives if asked.</summary>
        void HandBack(bool stay_armed)
        {
            if (!Active)
                return;
            Debug.Log(Tag + "handing control back to " + return_to.Name + (stay_armed ? ", still armed" : ""));
            keep_state = stay_armed;
            manager.activateAutopilot(return_to);
            keep_state = false;
            global::AtmosphereAutopilot.AtmosphereAutopilot.Instance.mainMenuGUIUpdate();
        }

        /// <summary>Selected by hand: nothing to fly before capture, so the addon calls this next frame.</summary>
        internal void Bounce()
        {
            bounce_pending = false;
            HandBack(true);
        }

        void StartSteering()
        {
            if (steering)
                return;
            dir_c.Activate();
            thrust_c.Activate();
            imodel.Activate();
            steering = true;
            ground.Reset();
            retard = false;
            throttle_owned = false;
            bounced = false;
            bounce_ramp = false;
            landed_contact = false;
            pitch_limit_time = 0.0;
            pitch_limit_warned = false;
            stop_time = sink_time = 0.0;
            SinkingAtStop = LowSpeed = false;
            raised_warned = backstop_warned = low_speed_warned = hold_warned = false;
            pitch_use_time = 0.0;
            hold_active = false;
            excursion = false;
            throttle_count = 0;
        }

        void StopSteering()
        {
            if (!steering)
                return;
            if (brakes.Active)
                brakes.Release(false, "APR left the seat");
            LeaveThrottle();
            dir_c.Deactivate();
            thrust_c.Deactivate();
            imodel.Deactivate();
            steering = false;
        }

        #endregion

        #region Parameters

        [VesselSerializable("decision_height")]
        public double decision_height = 60.0;

        [GlobalSerializable("loc_capture_deg")]
        public double loc_capture_deg = 2.0;

        [GlobalSerializable("gs_capture_deg")]
        public double gs_capture_deg = 0.35;

        [GlobalSerializable("min_final_dme")]
        public double min_final_dme = 5000.0;

        [GlobalSerializable("apr_speed_control")]
        public bool apr_speed_control = false;

        [VesselSerializable("vref")]
        public double vref = 80.0;

        // "auto": fly the advised speed (minimum speed estimate plus margin) instead of the number above.
        [VesselSerializable("vref_auto")]
        public bool vref_auto = false;

        [GlobalSerializable("handover_master_off")]
        public bool handover_master_off = false;

        // Advanced parameters: serialized like the others, drawn by hand behind the "Advanced" toggle.
        [GlobalSerializable("max_intercept_deg")]
        public double max_intercept_deg = 30.0;

        [GlobalSerializable("tau_lat")]
        public double tau_lat = 10.0;

        [GlobalSerializable("lookahead_min")]
        public double lookahead_min = 300.0;

        [GlobalSerializable("lookahead_max")]
        public double lookahead_max = 3000.0;

        [GlobalSerializable("height_gain")]
        public double height_gain = 0.15;

        [GlobalSerializable("vspeed_gain")]
        public double vspeed_gain = 0.3;

        [GlobalSerializable("fpa_margin")]
        public double fpa_margin = 3.0;

        [VesselSerializable("strength_mult")]
        public double strength_mult = 0.6;

        [GlobalSerializable("allow_gs_from_above")]
        public bool allow_gs_from_above = false;

        [GlobalSerializable("use_radar_dh")]
        public bool use_radar_dh = true;

        [GlobalSerializable("gs_speed_margin")]
        public double gs_speed_margin = 15.0;

        [GlobalSerializable("speed_decel")]
        public double speed_decel = 1.0;

        // Minimum speed protection: margin over the estimated minimum speed, the share of the pitch input
        // the approach keeps free (it stops slowing down there, 0 = off), and whether APR acts on them
        // (speed never below, raised at the elevator stop) or only shows them.
        [GlobalSerializable("min_speed_margin")]
        public double min_speed_margin = 10.0;      // percent

        [GlobalSerializable("pitch_reserve")]
        public double pitch_reserve = 30.0;         // percent

        [GlobalSerializable("min_speed_protect")]
        public bool min_speed_protect = true;

        // Below go_around_height: go around when the glideslope is lost downwards or the aircraft sinks at its lift limit.
        [GlobalSerializable("low_go_around")]
        public bool low_go_around = true;

        // Autoland, drawn by AutolandWindow. Flare on = "Air Force style", off = "Navy style" (no flare).
        [VesselSerializable("autoland")]
        public bool autoland = false;

        [VesselSerializable("flare")]
        public bool flare = true;

        [VesselSerializable("idle_throttle")]
        public double idle_throttle = 5.0;          // percent, RETARD target with APR speed control

        [VesselSerializable("touchdown_sink")]
        public double touchdown_sink = 0.6;         // m/s

        [VesselSerializable("flare_tau")]
        public double flare_tau = 3.0;              // s

        // Height of the root part above the ground when parked: the gear is then exactly at zero.
        [VesselSerializable("gear_height")]
        public double gear_height = 0.0;

        [VesselSerializable("gear_height_set")]
        public bool gear_height_set = false;

        [GlobalSerializable("final_intercept_deg")]
        public double final_intercept_deg = 5.0;

        [GlobalSerializable("flare_gain")]
        public double flare_gain = 1.0;

        [GlobalSerializable("flare_h_min")]
        public double flare_h_min = 3.0;

        [GlobalSerializable("flare_h_max")]
        public double flare_h_max = 25.0;

        [GlobalSerializable("touchdown_confirm")]
        public double touchdown_confirm = 1.0;

        // On the wheels. Ground pitch: pitch of the craft parked on all its wheels, measured with the gear height.
        [VesselSerializable("ground_pitch")]
        public double ground_pitch = 0.0;           // deg

        [VesselSerializable("ground_pitch_set")]
        public bool ground_pitch_set = false;

        [VesselSerializable("derotation_rate")]
        public double derotation_rate = 2.0;        // deg/s

        [GlobalSerializable("ground_kp")]
        public double ground_kp = 4.0;              // 1/s2

        [GlobalSerializable("ground_kd")]
        public double ground_kd = 4.0;              // 1/s

        [GlobalSerializable("ground_ki")]
        public double ground_ki = 0.0;              // 1/s3

        [GlobalSerializable("bounce_height")]
        public double bounce_height = 3.0;          // m, a bounce above this is flown again

        [GlobalSerializable("bounce_push")]
        public double bounce_push = 3.0;            // m/s2, how fast the commanded V/S comes down after a bounce

        // Go-around: a bounce higher than go_around_bounce is not flared again, APR climbs away. With the
        // go-around off the same height gives the throttle back to the speed control; below it, idle.
        [VesselSerializable("go_around")]
        public bool go_around = true;

        [VesselSerializable("go_around_bounce")]
        public double go_around_bounce = 10.0;      // m of gear height

        [VesselSerializable("go_around_height")]
        public double go_around_height = 300.0;     // m above the runway where the climb ends

        // Aim point offsets per runway (m down the runway beyond the glideslope antenna), for runways whose
        // published antenna sits on the threshold. Stored as "body/ident:metres|..." in the global settings.
        readonly Dictionary<string, double> aim_offsets = new Dictionary<string, double>();

        [GlobalSerializable("aim_offsets")]
        public string AimOffsetsText
        {
            get
            {
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, double> kv in aim_offsets)
                    if (kv.Value != 0.0)
                        parts.Add(kv.Key + ":" + kv.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
                return string.Join("|", parts.ToArray());
            }
            set
            {
                aim_offsets.Clear();
                if (string.IsNullOrEmpty(value))
                    return;
                foreach (string part in value.Split('|'))
                {
                    int colon = part.LastIndexOf(':');
                    double m;
                    if (colon > 0 && double.TryParse(part.Substring(colon + 1), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out m))
                        aim_offsets[part.Substring(0, colon)] = m;
                }
            }
        }

        static string RunwayKey(RunwayInfo rwy) { return rwy.body + "/" + rwy.ident; }

        /// <summary>Aim point offset of the tuned runway, 0 when none is set.</summary>
        internal double AimOffset()
        {
            RunwayInfo rwy = NavBridge.SelectedRunway;
            double m;
            return rwy != null && aim_offsets.TryGetValue(RunwayKey(rwy), out m) ? m : 0.0;
        }

        internal void SetAimOffset(double m)
        {
            RunwayInfo rwy = NavBridge.SelectedRunway;
            if (rwy == null)
                return;
            aim_offsets[RunwayKey(rwy)] = m;
            Debug.Log(Tag + "aim point offset " + m.ToString("0") + " m on " + RunwayKey(rwy));
        }

        const double AimRampDist = 600.0;   // m flown below minimums while the aim point moves to its offset
        double final_along;                 // along_gs when Final began

        // Rollout: after the nose is down APR keeps the runway axis and brakes until taxi speed, then hands
        // over; with rollout_full_stop it brakes to a stop and leaves the parking brake on.
        [VesselSerializable("rollout")]
        public bool rollout = true;

        [VesselSerializable("rollout_full_stop")]
        public bool rollout_full_stop = false;

        // Autobrake, for the rollout and for the ground assist (gnd_autobrake): deceleration to hold, 0 = off.
        [VesselSerializable("autobrake_decel")]
        public double autobrake_decel = 3.0;        // m/s2

        [VesselSerializable("autobrake_rto_decel")]
        public double autobrake_rto_decel = 6.0;    // m/s2, rejected take-off and runway excursion

        [GlobalSerializable("brake_gain")]
        public double brake_gain = 0.15;            // brake command per second for each m/s2 missing

        [GlobalSerializable("brake_pulse")]
        public double brake_pulse = 0.1;            // s, shortest pulse of the Brakes group without wheel brakes

        [GlobalSerializable("brake_nose_margin")]
        public double brake_nose_margin = 1.5;      // deg below the ground pitch: the nose is dipping

        [GlobalSerializable("brake_yaw_error")]
        public double brake_yaw_error = 3.0;        // deg off the wanted heading: the brakes ease off (not off the runway)

        [GlobalSerializable("brake_yaw_rate")]
        public double brake_yaw_rate = 5.0;         // deg/s of yaw: the same

        [GlobalSerializable("stop_steer_speed")]
        public double stop_steer_speed = 3.0;       // m/s, braking to a stop: below this the wheels go straight

        [GlobalSerializable("ground_damp_margin")]
        public double ground_damp_margin = 0.3;     // control units the pitch damping may add above the trim

        [GlobalSerializable("rollout_xtrack_max")]
        public double rollout_xtrack_max = 25.0;    // m off the axis that count as a runway excursion

        // Ground assist, drawn by GroundAssistWindow: the same lateral law with Fly-By-Wire or Cruise Flight
        // in the seat, on a take-off run and on a landing roll.
        [VesselSerializable("ground_assist")]
        public bool ground_assist = true;

        [VesselSerializable("gnd_off_runway")]
        public bool gnd_off_runway = true;          // away from a known runway: hold the track (else no assist)

        [VesselSerializable("gnd_throttle")]
        public double gnd_throttle = 75.0;          // percent, a throttle lever above this is a take-off

        [VesselSerializable("gnd_speed_gate")]
        public bool gnd_speed_gate = false;

        [VesselSerializable("gnd_takeoff_speed")]
        public double gnd_takeoff_speed = 15.0;     // m/s, with the gate on: no engagement below this

        [VesselSerializable("taxi_speed")]
        public double taxi_speed = 15.0;            // m/s, below this the ground laws let go

        [VesselSerializable("gnd_autobrake")]
        public bool gnd_autobrake = false;          // autobrake on a manual landing roll and a rejected take-off

        // Rudder authority learnt in flight: rad/s2 per unit of input and of dynamic pressure, at Mach 0
        // (the pressure is LiftPressure); 0 = not yet.
        [VesselSerializable("gnd_yaw_authority_m0")]
        public double gnd_yaw_authority = 0.0;

        [GlobalSerializable("gnd_yaw_authority_default")]
        public double gnd_yaw_authority_default = DefaultYawAuthority;

        // The same for the ailerons: levels the wings on a take-off run, before the first flight of a session.
        [VesselSerializable("gnd_roll_authority_m0")]
        public double gnd_roll_authority = 0.0;

        [GlobalSerializable("gnd_ky")]
        public double gnd_ky = 4.0;                 // 1/s2

        [GlobalSerializable("gnd_kr")]
        public double gnd_kr = DefaultKr;           // 1/s

        [GlobalSerializable("gnd_ki")]
        public double gnd_ki = 0.5;                 // 1/s3, slow rudder integral on the heading error

        [GlobalSerializable("gnd_kws")]
        public double gnd_kws = DefaultKws;         // steering per rad

        [GlobalSerializable("gnd_kwr")]
        public double gnd_kwr = DefaultKwr;         // steering per rad/s

        // Saved settings older than this revision get the current defaults of the gains that changed with it.
        const int GroundTuningRev = 4;
        const double DefaultKr = 8.0, DefaultKws = 2.0, DefaultKwr = 0.0, DefaultYawAuthority = 2.5e-4;

        [GlobalSerializable("gnd_tuning_rev")]
        public int gnd_tuning_rev = GroundTuningRev;

        protected override void OnDeserialize(ConfigNode node, Type attribute_type)
        {
            if (attribute_type != typeof(GlobalSerializable))
                return;
            int rev;
            if (!int.TryParse(node.GetValue("gnd_tuning_rev"), out rev))
                rev = 1;
            if (rev < 2)
            {
                gnd_kr = DefaultKr;
                gnd_kws = DefaultKws;
                gnd_kwr = DefaultKwr;
                Debug.Log(Tag + "ground tuning revision " + rev + " -> 2: rudder damping, steering gain and steering damping back to their defaults");
            }
            if (rev < 3)
            {
                gnd_yaw_authority_default = DefaultYawAuthority;
                Debug.Log(Tag + "ground tuning revision " + rev + " -> 3: default rudder authority back to its default");
            }
            if (rev < 4)
            {
                gnd_kwr = DefaultKwr;
                Debug.Log(Tag + "ground tuning revision " + rev + " -> 4: steering damping back to its default");
            }
            gnd_tuning_rev = GroundTuningRev;
        }

        [GlobalSerializable("gnd_lat_acc")]
        public double gnd_lat_acc = 1.5;            // m/s2, sideways acceleration a heading correction may ask for

        [GlobalSerializable("gnd_limit_pilot_steer")]
        public bool gnd_limit_pilot_steer = true;   // on a line the pilot's wheel steering fades with the speed too

        [GlobalSerializable("gnd_ws_speed")]
        public double gnd_ws_speed = 20.0;          // m/s

        [GlobalSerializable("gnd_intercept")]
        public double gnd_intercept = 2.0;          // deg

        [GlobalSerializable("gnd_lookahead_time")]
        public double gnd_lookahead_time = 10.0;    // s

        [GlobalSerializable("gnd_lookahead_min")]
        public double gnd_lookahead_min = 150.0;    // m

        [GlobalSerializable("gnd_x")]
        public float GndLeft { get { return gnd_window.Left; } set { gnd_window.Left = value; } }
        [GlobalSerializable("gnd_y")]
        public float GndTop { get { return gnd_window.Top; } set { gnd_window.Top = value; } }

        // Polled by ApproachAddon, like apr_arm_key.
        [GlobalSerializable("gnd_assist_key")]
        [AutoHotkeyAttr("GND assist on/off")]
        internal static KeyCode gnd_assist_key = KeyCode.None;

        [GlobalSerializable("gnd_track_key")]
        [AutoHotkeyAttr("GND track here")]
        internal static KeyCode gnd_track_key = KeyCode.None;

        /// <summary>The Ground assist switch, with its message (window, hotkey, other mods).</summary>
        public bool GroundAssist
        {
            get { return ground_assist; }
            set
            {
                if (value == ground_assist)
                    return;
                ground_assist = value;
                if (!value)
                    gnd.SwitchOff();
                MessageManager.post_status_message(value ? "Ground assist on" : "Ground assist off");
                Debug.Log(Tag + "ground assist " + (value ? "on" : "off"));
            }
        }

        /// <summary>Engage the ground assist now, on the runway under the wheels or on a line through here.</summary>
        public void GroundTrackHere() { gnd.TrackHere(); }

        [GlobalSerializable("autoland_x")]
        public float AutolandLeft { get { return autoland_window.Left; } set { autoland_window.Left = value; } }
        [GlobalSerializable("autoland_y")]
        public float AutolandTop { get { return autoland_window.Top; } set { autoland_window.Top = value; } }

        // Take-off and landing recording, in KSP.log and on screen: read by ApproachAddon.
        [GlobalSerializable("telemetry")]
        internal static bool telemetry = false;

        bool show_advanced = false;
        bool shrink_window = false;

        // Polled by ApproachAddon in every flight frame, not here: AA only updates the active module.
        [GlobalSerializable("apr_arm_key")]
        [AutoHotkeyAttr("APR arm/disarm")]
        internal static KeyCode apr_arm_key = KeyCode.None;

        // Runway list window: position and preferences, persisted with the controller's own settings.
        [GlobalSerializable("rwy_list_x")]
        public float RwyListLeft { get { return runway_list.Left; } set { runway_list.Left = value; } }
        [GlobalSerializable("rwy_list_y")]
        public float RwyListTop { get { return runway_list.Top; } set { runway_list.Top = value; } }
        [GlobalSerializable("rwy_sort")]
        public int RwySort { get { return runway_list.sort; } set { runway_list.sort = value; } }
        [GlobalSerializable("rwy_sort_desc")]
        public bool RwySortDesc { get { return runway_list.sort_desc; } set { runway_list.sort_desc = value; } }
        [GlobalSerializable("rwy_filter_dist")]
        public bool RwyFilterDist { get { return runway_list.filter_dist; } set { runway_list.filter_dist = value; } }
        [GlobalSerializable("rwy_max_dist_km")]
        public int RwyMaxDistKm { get { return runway_list.max_dist_km; } set { runway_list.max_dist_km = value; } }
        [GlobalSerializable("rwy_filter_relbrg")]
        public bool RwyFilterRelBrg { get { return runway_list.filter_relbrg; } set { runway_list.filter_relbrg = value; } }
        [GlobalSerializable("rwy_relbrg_deg")]
        public int RwyRelBrgDeg { get { return runway_list.relbrg_deg; } set { runway_list.relbrg_deg = value; } }
        [GlobalSerializable("rwy_filter_intercept")]
        public bool RwyFilterIntercept { get { return runway_list.filter_intercept; } set { runway_list.filter_intercept = value; } }
        [GlobalSerializable("rwy_intercept_deg")]
        public int RwyInterceptDeg { get { return runway_list.intercept_deg; } set { runway_list.intercept_deg = value; } }

        #endregion

        #region Lifecycle

        protected override void OnActivate()
        {
            NavBridge.EnsureNavAids();
            if (engaging)
            {
                engaging = false;
                StartSteering();
                Debug.Log(Tag + "engaged, flying the approach");
                return;
            }
            // selected by hand from the manager: arm if a runway is tuned, then give the seat back
            RememberReturn();
            Arm();
            bounce_pending = true;
        }

        protected override void OnDeactivate()
        {
            StopSteering();
            engaging = false;
            bounce_pending = false;
            if (!keep_state && state != ApproachState.Off)
            {
                state = ApproachState.Off;
                gate = "";
                MessageManager.post_status_message("APR off");
                Debug.Log(Tag + "disarmed: controller changed");
            }
        }

        /// <summary>Per-frame work out of the seat: nav numbers for the window, capture watch when armed.</summary>
        internal void BackgroundUpdate()
        {
            UpdateNavigation();
            if (Armed && !vessel.LandedOrSplashed)
                UpdateState();
        }

        #endregion

        #region Navigation

        NavData nav;
        double track;               // ground track, degrees
        double intercept;           // track - runway course, degrees, -180..180
        double height_above_runway;
        double cross_track;         // meters from the extended centerline, + = right of course
        Vector3d up, runway_dir, runway_right;

        internal double ground_dist = -1.0;     // root part to the ground below, m, -1 when out of reach
        internal double gear_above;             // gear above the runway: ground below if at runway level, else runway elevation, m

        readonly WheelContact wheels = new WheelContact();
        bool on_wheels;             // a wheel on the ground (no stock wheels, or landing on skids: landed)
        bool other_contact;         // landed or splashed on something that is not a wheel
        bool landed_contact;        // this landing is on skids or the belly: the landed flag is the contact

        const double NoWheelConfirm = 0.3;  // s on the ground without wheels before it counts as the landing

        void UpdateNavigation()
        {
            WatchRadar();
            wheels.Update(vessel);
            on_wheels = wheels.OnWheels(vessel) || (landed_contact && vessel.LandedOrSplashed);
            other_contact = vessel.LandedOrSplashed && !on_wheels;
            UpdateMinSpeed();
            nav = NavBridge.Update();
            RunwayInfo rwy = NavBridge.SelectedRunway;
            if (!nav.valid || rwy == null)
                return;
            up = (vessel.ReferenceTransform.position - vessel.mainBody.position).normalized;
            Vector3d hv = Vector3d.Exclude(up, vessel.srf_velocity);
            track = Wrap360(Math.Atan2(Vector3d.Dot(hv, vessel.east), Vector3d.Dot(hv, vessel.north)) * Rad2Deg);
            intercept = Wrap180(track - nav.runwayHeading);
            height_above_runway = vessel.altitude - rwy.altMSL;

            // runway course and its right-hand normal in the local horizontal plane (course projected
            // at the vessel by NavInstruments, so no spherical correction is needed here)
            double hdg = nav.runwayHeading * Deg2Rad;
            runway_dir = Vector3d.Exclude(up, vessel.north * Math.Cos(hdg) + vessel.east * Math.Sin(hdg)).normalized;
            runway_right = Vector3d.Exclude(up, vessel.east * Math.Cos(hdg) - vessel.north * Math.Sin(hdg)).normalized;
            Vector3d loc = vessel.mainBody.GetWorldSurfacePosition(rwy.locLatitude, rwy.locLongitude, rwy.altMSL);
            cross_track = Vector3d.Dot(vessel.ReferenceTransform.position - loc, runway_right);
            Vector3d gs_ant = vessel.mainBody.GetWorldSurfacePosition(rwy.gsLatitude, rwy.gsLongitude, rwy.altMSL);
            along_gs = Vector3d.Dot(gs_ant - vessel.ReferenceTransform.position, runway_dir);

            // Radar first: the ground below is trusted within RunwayLevelTolerance of the published runway
            // elevation (which can be metres off) and whenever it is higher still (terrain_high); only ground
            // far below runway level (the sea floor, a valley) falls back to the published elevation.
            double root_alt = FlightGlobals.getAltitudeAtPos(vessel.vesselTransform.position, vessel.mainBody);
            double ground_vs_runway = root_alt - ground_dist - rwy.altMSL;
            bool use_radar = ground_dist >= 0.0 && ground_vs_runway >= -RunwayLevelTolerance;
            terrain_high = ground_dist >= 0.0 && ground_vs_runway > RunwayLevelTolerance;
            gear_above = (use_radar ? ground_dist : root_alt - rwy.altMSL) - gear_height;
        }

        const double RunwayLevelTolerance = 25.0;   // m

        internal double along_gs;   // m along the runway course to the glideslope antenna, + = antenna still ahead
        internal bool terrain_high; // ground below well above runway level

        /// <summary>
        /// Distance from the root part down to the ground along the local vertical, on the layer that holds
        /// terrain and runways (the one KSP uses for its own terrain height); -1 beyond 2 km or when nothing is hit.
        /// </summary>
        internal static double RootAboveGround(Vessel v)
        {
            Collider below;
            return RootAboveGround(v, out below);
        }

        static double RootAboveGround(Vessel v, out Collider below)
        {
            Vector3 pos = v.vesselTransform.position;
            RaycastHit hit;
            below = null;
            if (!Physics.Raycast(pos, -FlightGlobals.getUpAxis(v.mainBody, pos), out hit, 2000.0f, 1 << 15, QueryTriggerInteraction.Ignore))
                return -1.0;
            below = hit.collider;
            return hit.distance;
        }

        const double RadarWatchHeight = 30.0;   // m of gear above the ground
        const double RadarJump = 2.0;           // m in one physics frame that the vertical speed does not explain

        double radar_clock = -1.0;
        Collider radar_below;

        static string ColliderName(Collider c)
        {
            if (c == null)
                return "nothing";
            return (c.transform.parent != null ? c.transform.parent.name + "/" : "") + c.name;
        }

        /// <summary>
        /// Reads the ground below. Diagnostic, while APR flies or the telemetry is on: a reading that jumps
        /// low over the ground is logged with what the ray was hitting before and after.
        /// </summary>
        void WatchRadar()
        {
            Collider below;
            double before = ground_dist;
            ground_dist = RootAboveGround(vessel, out below);
            double dt = Time.fixedTime - radar_clock;
            if (dt <= 0.0)
                return;
            radar_clock = Time.fixedTime;
            double jump = ground_dist - before - vessel.verticalSpeed * dt;
            if ((Active || telemetry) && dt < 0.2 && before >= 0.0 && ground_dist >= 0.0 && !vessel.LandedOrSplashed && !on_wheels &&
                Math.Min(before, ground_dist) - gear_height < RadarWatchHeight && Math.Abs(jump) > RadarJump)
            {
                Debug.Log(Tag + "radar jump " + jump.ToString("+0.0;-0.0") + " m: root above ground " + before.ToString("0.0") + " -> " +
                    ground_dist.ToString("0.0") + " m, below " + ColliderName(radar_below) + " -> " + ColliderName(below) + " (spd " + vessel.srfSpeed.ToString("0") +
                    " m/s, V/S " + vessel.verticalSpeed.ToString("0.0") + " m/s, to the GS antenna " + along_gs.ToString("0") +
                    " m, cross-track " + cross_track.ToString("+0.0;-0.0") + " m)");
            }
            radar_below = below;
        }

        /// <summary>Both measured with the craft parked on all its wheels: root part height and pitch.</summary>
        internal void SetGearHeight(double h, double pitch, string source)
        {
            gear_height = h;
            gear_height_set = true;
            ground_pitch = pitch;
            ground_pitch_set = true;
            Debug.Log(Tag + "gear height " + h.ToString("0.00") + " m, ground pitch " + pitch.ToString("+0.0;-0.0") +
                " deg (" + source + ") on " + vessel.vesselName);
        }

        /// <summary>Pitch of the nose above the horizon, degrees.</summary>
        internal static double PitchOf(Vessel v)
        {
            Vector3 up = FlightGlobals.getUpAxis(v.mainBody, v.vesselTransform.position);
            return Math.Asin(Mathf.Clamp(Vector3.Dot(v.ReferenceTransform.up, up), -1.0f, 1.0f)) * Rad2Deg;
        }

        /// <summary>Where the nose points over the ground, degrees from north.</summary>
        internal static double HeadingOf(Vessel v)
        {
            Vector3d up = FlightGlobals.getUpAxis(v.mainBody, v.vesselTransform.position);
            Vector3d nose = Vector3d.Exclude(up, v.ReferenceTransform.up);
            return Wrap360(Math.Atan2(Vector3d.Dot(nose, v.east), Vector3d.Dot(nose, v.north)) * Rad2Deg);
        }

        /// <summary>
        /// Slope of the ground under the root part, degrees: along the nose (+ = uphill ahead) and across
        /// (+ = rising to the right). False when no ground is found below.
        /// </summary>
        internal static bool GroundSlope(Vessel v, out double along, out double across)
        {
            along = across = 0.0;
            Vector3 pos = v.vesselTransform.position;
            Vector3 up = FlightGlobals.getUpAxis(v.mainBody, pos);
            RaycastHit hit;
            if (!Physics.Raycast(pos, -up, out hit, 2000.0f, 1 << 15, QueryTriggerInteraction.Ignore))
                return false;
            Vector3 nose = Vector3.ProjectOnPlane(v.ReferenceTransform.up, up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(v.ReferenceTransform.right, up).normalized;
            float vertical = Mathf.Max(Vector3.Dot(hit.normal, up), 0.01f);
            along = Math.Atan2(-Vector3.Dot(hit.normal, nose), vertical) * Rad2Deg;
            across = Math.Atan2(-Vector3.Dot(hit.normal, right), vertical) * Rad2Deg;
            return true;
        }

        /// <summary>Bank angle, degrees, + = right wing down.</summary>
        internal static double RollOf(Vessel v)
        {
            Vector3 up = FlightGlobals.getUpAxis(v.mainBody, v.vesselTransform.position);
            return Math.Atan2(-Vector3.Dot(v.ReferenceTransform.right, up), -Vector3.Dot(v.ReferenceTransform.forward, up)) * Rad2Deg;
        }

        /// <summary>Gear height at which the flare starts: where the flare law meets the current sink rate.</summary>
        internal double FlareHeight()
        {
            double h = Math.Max(flare_tau, 0.5) * (-vessel.verticalSpeed - touchdown_sink);
            return Common.Clamp(h, flare_h_min, Math.Max(flare_h_min, flare_h_max));
        }

        double HeightForMinimums()
        {
            return use_radar_dh ? Math.Min(height_above_runway, vessel.radarAltitude) : height_above_runway;
        }

        /// <summary>Glideslope altitude (MSL) at the given distance from the antenna.</summary>
        double GlideslopeAltitude(RunwayInfo rwy, double dist)
        {
            return rwy.altMSL + dist * Math.Tan(nav.glideslope * Deg2Rad) + dist * dist / (2.0 * vessel.mainBody.Radius);
        }

        #endregion

        #region Speed

        double loc_capture_speed;   // m/s, base speed on the approach when AA's speed control is off

        /// <summary>Highest speed that still slows down to the speed at DH by the decision height, decelerating at speed_decel.</summary>
        double SpeedEnvelope(bool raised = true)
        {
            // DME is measured from the glideslope antenna, where the beam starts: the beam reaches DH at DH / sin(gs) from it
            double to_dh = Math.Max(0.0, nav.dme - decision_height / Math.Sin(Math.Max(nav.glideslope, 0.5) * Deg2Rad));
            double v_dh = raised ? SpeedAtDH : PlannedSpeedAtDH;
            return Math.Sqrt(v_dh * v_dh + 2.0 * Math.Max(speed_decel, 0.0) * to_dh);
        }

        /// <summary>Speed the approach was flown at before the envelope: AA's setpoint, or the speed at localizer capture.</summary>
        double BaseSpeed()
        {
            if (thrust_c.spd_control_enabled)
                return thrust_c.setpoint.mps();
            if (state != ApproachState.Off && state != ApproachState.Armed)
                return loc_capture_speed;
            return vessel.srfSpeed;
        }

        /// <summary>Speed to fly now: the base speed capped by the envelope, never below the speed at DH nor the minimum speed here.</summary>
        double TargetSpeed()
        {
            return Math.Max(Math.Max(SpeedAtDH, FloorSpeed), Math.Min(BaseSpeed(), SpeedEnvelope()));
        }

        /// <summary>The target is the minimum speed, not the pilot's own number.</summary>
        bool TargetAtMinSpeed(double target)
        {
            double limit = Math.Max(SpeedAtDH, FloorSpeed);
            bool raised = vref_auto ? min_speed_valid : limit > vref;
            return raised && target <= limit + 0.01;
        }

        const double RaisedNear = 1.2;      // the raised speed is announced with the target within this many times of it

        /// <summary>The target has come down to the raised speed, or close: from here APR does fly it.</summary>
        bool NearRaisedSpeed(double target)
        {
            double limit = Math.Max(SpeedAtDH, FloorSpeed);
            return limit > vref && target <= limit * RaisedNear;
        }

        /// <summary>Fastest speed the glideslope is captured at: a speed APR is only holding does not widen it.</summary>
        double GlideslopeSpeedMax { get { return SpeedEnvelope(false) * (1.0 + gs_speed_margin / 100.0); } }

        /// <summary>Glideslope capture refused while APR flies the throttle and the energy cannot be lost by DH.</summary>
        bool TooFastForGlideslope()
        {
            return apr_speed_control && vessel.srfSpeed > GlideslopeSpeedMax;
        }

        /// <summary>Throttle only: AA's speed control would also work the Brakes group, which stays with the pilot.</summary>
        void ApplySpeed(FlightCtrlState cntrl)
        {
            bool use_breaks = thrust_c.use_breaks;
            thrust_c.use_breaks = false;
            thrust_c.ApplyControl(cntrl, (float)TargetSpeed());
            thrust_c.use_breaks = use_breaks;
        }

        const double RetardTime = 2.0;      // s, from the current throttle to idle

        bool retard;
        double retard_from, retard_elapsed;
        float last_throttle;                // last throttle APR commanded
        bool throttle_owned;                // APR wrote the throttle on the last frame it flew

        const double ThrottleWindow = 2.5;  // s of APR throttle averaged into the lever at a hand-over
        readonly float[] throttle_ring = new float[256];
        int throttle_head, throttle_count;

        void RecordThrottle()
        {
            throttle_ring[throttle_head] = last_throttle;
            throttle_head = (throttle_head + 1) % throttle_ring.Length;
            throttle_count = Math.Min(throttle_count + 1, throttle_ring.Length);
        }

        /// <summary>Where APR has been holding the throttle lately: a lever left there does not jump.</summary>
        float MeanThrottle()
        {
            int n = Math.Min(throttle_count, Math.Max(1, (int)Math.Round(ThrottleWindow / Math.Max(TimeWarp.fixedDeltaTime, 0.001f))));
            if (n <= 0)
                return last_throttle;
            double sum = 0.0;
            for (int i = 1; i <= n; i++)
                sum += throttle_ring[(throttle_head - i + 2 * throttle_ring.Length) % throttle_ring.Length];
            return (float)(sum / n);
        }

        /// <summary>
        /// Leaving the seat: AA only overrides the throttle frame by frame, so the pilot's lever is still where
        /// it was before the approach. It is moved to the last throttle APR commanded.
        /// </summary>
        void LeaveThrottle()
        {
            if (!throttle_owned || vessel != FlightGlobals.ActiveVessel || FlightInputHandler.state == null)
                return;
            throttle_owned = false;
            FlightInputHandler.state.mainThrottle = Mathf.Clamp01(last_throttle);
            Debug.Log(Tag + "throttle lever left at " + (last_throttle * 100.0f).ToString("0") + "%");
        }

        /// <summary>RETARD: throttle to idle, in RetardTime or at once (on the ground). Only when APR flies the throttle.</summary>
        void StartRetard(bool at_once)
        {
            if (!apr_speed_control)
                return;
            if (retard)
            {
                if (at_once)
                    retard_elapsed = RetardTime;
                return;
            }
            retard = true;
            retard_from = last_throttle;
            retard_elapsed = at_once ? RetardTime : 0.0;
            MessageManager.post_status_message("APR: RETARD");
            Debug.Log(Tag + "retard from " + (retard_from * 100.0).ToString("0") + "% to " + idle_throttle.ToString("0") + "%");
        }

        float RetardThrottle()
        {
            retard_elapsed += TimeWarp.fixedDeltaTime;
            double k = Math.Min(1.0, retard_elapsed / RetardTime);
            double idle = Common.Clamp(idle_throttle / 100.0, 0.0, 1.0);
            return (float)(retard_from + (idle - retard_from) * k);
        }

        #endregion

        #region Minimum speed

        // Lowest speed that still holds level flight at AA's angle of attack limit: here (v_min) and in the
        // air of the runway (v_min_dh). No estimate on the ground, early in a flight, or while AA has no limit
        // of its own (moderation off, g limit in the way, model not learnt yet).
        const double MinSpeedPeriod = 0.4;      // s between two estimates
        const double MinSpeedFilter = 3.0;      // s
        const double MinSpeedFlight = 10.0;     // s in the air before the estimate counts
        const double MinSpeedHold = 5.0;        // s the last estimate outlives a gap
        const double DensityPeriod = 1.0;       // s between two readings of the air density

        const double WarpSettle = 3.0;          // s after a physics warp before the estimates move again

        double v_min, v_min_dh, lift_margin;
        bool min_speed_valid;
        double warp_hold;           // s left of the hold after a physics warp
        bool estimate_held;         // AA's model is not read under physics warp: the last estimates stay
        double flight_time, min_speed_gap, min_speed_clock = -1.0, density_clock, density_ratio = 1.0, runway_sound;

        readonly LiftMach lift_mach = new LiftMach();

        /// <summary>Dynamic pressure as the stock wings feel it: AA's, times the lift multiplier of the Mach number.</summary>
        double LiftPressure
        {
            get
            {
                UpdateLiftMach();
                return imodel.dyn_pressure * lift_mach.At(vessel.mach);
            }
        }

        void UpdateLiftMach()
        {
            if (!lift_mach.Update(vessel))
                return;
            Debug.Log(Tag + "lift against Mach on " + vessel.vesselName + ": " + lift_mach.Surfaces + " lifting surface(s), " +
                lift_mach.Curves + " curve(s), multiplier " + lift_mach.At(0.0).ToString("0.00") + " at Mach 0, " +
                lift_mach.At(0.3).ToString("0.00") + " at 0.3, " + lift_mach.At(0.6).ToString("0.00") + " at 0.6, " +
                lift_mach.At(0.9).ToString("0.00") + " at 0.9");
        }

        double v_backstop;          // m/s, speed raised at the elevator stop: kept until the landing or a disarm
        double v_hold;              // m/s, speed held to keep the pitch reserve, 0 = none: moves with the pitch input
        double v_pitch, v_pitch_dh;         // m/s, speed that needs the pitch input at its limit: here, in the air of the runway
        double pitch_predicted;             // log only: pitch input AA's model expects now
        double min_speed_vz;                // m/s, V/S at the last estimate
        bool pitch_near;                    // slow enough for v_pitch to be trusted: it is rough from far above

        internal double PitchSpeed { get { return v_pitch; } }
        internal double PitchPredicted { get { return pitch_predicted; } }
        internal double PitchUse { get { return pitch_use; } }

        /// <summary>Most nose-up pitch input the approach settles on; 1 = no limit.</summary>
        double PitchLimit { get { return 1.0 - Common.Clamp(pitch_reserve, 0.0, 90.0) / 100.0; } }

        /// <summary>Speed the approach was pushed up to, at the elevator stop or to keep the pitch reserve.</summary>
        double RaisedSpeed { get { return Math.Max(v_backstop, v_hold); } }

        internal bool MinSpeedValid { get { return min_speed_valid; } }
        internal double MinSpeedHere { get { return v_min; } }
        internal double LiftMargin { get { return lift_margin; } }      // lift at the limit over lift needed

        double Margin { get { return 1.0 + Common.Clamp(min_speed_margin, 0.0, 50.0) / 100.0; } }

        /// <summary>
        /// Advised speed at the decision height, 0 without an estimate: the minimum speed plus its margin, or
        /// the speed that leaves the pitch reserve when that is higher.
        /// </summary>
        internal double AdvisedSpeed
        {
            get { return min_speed_valid ? Math.Max(v_min_dh * Margin, pitch_near ? v_pitch_dh : 0.0) : 0.0; }
        }

        /// <summary>Speed APR does not go below at this altitude, 0 when nothing asks for one.</summary>
        double FloorSpeed
        {
            get { return Math.Max(min_speed_valid && min_speed_protect ? v_min * Margin : 0.0, RaisedSpeed); }
        }

        /// <summary>The speed at DH asked for: the pilot's number, raised to the advised one (or replaced by it, in auto).</summary>
        double PlannedSpeedAtDH
        {
            get
            {
                if (min_speed_valid && vref_auto)
                    return AdvisedSpeed;
                if (min_speed_valid && min_speed_protect)
                    return Math.Max(vref, AdvisedSpeed);
                return vref;
            }
        }

        /// <summary>The speed at DH in use: the one asked for, or the speed the approach was pushed up to.</summary>
        double SpeedAtDH { get { return Math.Max(PlannedSpeedAtDH, RaisedSpeed); } }

        /// <summary>In flight, whoever flies, a few times a second: both estimates and the pitch prediction, low-passed.</summary>
        void UpdateMinSpeed()
        {
            if (vessel.LandedOrSplashed || on_wheels)
            {
                flight_time = 0.0;
                min_speed_valid = false;
                v_pitch = v_pitch_dh = 0.0;
                pitch_near = false;
                return;
            }
            double dt = Time.fixedTime - min_speed_clock;
            if (dt < MinSpeedPeriod)
                return;
            min_speed_clock = Time.fixedTime;
            dt = Math.Min(dt, 1.0);
            flight_time += dt;
            double vz = vessel.verticalSpeed;
            // AA learns its model at the normal physics step: with a longer one its limits wander
            if (TimeWarp.CurrentRate > 1.01f)
                warp_hold = WarpSettle;
            else if (warp_hold > 0.0)
                warp_hold -= dt;
            if (estimate_held != warp_hold > 0.0)
            {
                estimate_held = warp_hold > 0.0;
                if (Active || telemetry)
                    Debug.Log(Tag + (estimate_held ? "physics warp x" + TimeWarp.CurrentRate.ToString("0.#") + ": estimates held (" : "estimates resumed (") +
                        "spd " + vessel.srfSpeed.ToString("0") + " m/s, " + MinSpeedLog() + ")");
            }
            if (estimate_held)
            {
                min_speed_vz = vz;
                return;
            }
            // the pitch prediction reads the angle of attack of level flight: not in a turn or a pull-up
            bool steady = Math.Abs(RollOf(vessel)) <= PitchHoldBank && Math.Abs(vz - min_speed_vz) <= SteadyVzRate * dt;
            min_speed_vz = vz;

            double v = imodel.surface_v_magnitude;
            double lift_max = dir_c.max_lift_acceleration(ControlUtils.PITCH);
            double lift_need = (imodel.gravity_acc + imodel.noninert_acc).magnitude;
            // AA's limit must be the angle of attack one: its g limit says nothing about the wing
            bool g_limited = pitch_c.moderate_g && pitch_c.res_equilibr_v_upper == pitch_c.max_g_v;
            bool fresh = imodel.Active && pitch_c.Active && flight_time >= MinSpeedFlight && v > 1.0 && lift_need > 0.1 &&
                pitch_c.res_max_aoa < 10.0f && !g_limited && !double.IsNaN(lift_max) && !double.IsInfinity(lift_max) && lift_max > 0.5;
            // the speed that would do if lift went with the dynamic pressure alone
            double raw = fresh ? v * Math.Sqrt(lift_need / lift_max) : 0.0;
            if (!fresh || raw < 0.2 * v || raw > 2.0 * v)
            {
                min_speed_gap += dt;
                if (min_speed_gap > MinSpeedHold)
                    min_speed_valid = false;
                return;
            }

            density_clock -= dt;
            if (density_clock <= 0.0)
            {
                density_clock = DensityPeriod;
                density_ratio = DensityRatio();
            }
            // slower means a lower Mach number, and on stock wings more lift for the same pressure
            UpdateLiftMach();
            double at_now = lift_mach.At(vessel.mach);
            double here = lift_mach.Speed(raw, at_now, vessel.speedOfSound);
            double at_runway = lift_mach.Speed(raw * Math.Sqrt(density_ratio), at_now, runway_sound);
            double k = min_speed_valid ? Math.Min(1.0, dt / MinSpeedFilter) : 1.0;
            v_min += (here - v_min) * k;
            v_min_dh += (at_runway - v_min_dh) * k;
            lift_margin += (lift_max / lift_need - lift_margin) * k;
            PredictPitch(v, lift_need, lift_max, at_now, k, steady);
            pitch_near = v_pitch > 0.0 && v <= (pitch_near ? PitchNearOut : PitchNearIn) * v_pitch;
            min_speed_valid = true;
            min_speed_gap = 0.0;
        }

        const double SteadyVzRate = 1.0;        // m/s2, V/S changing faster than this is no level flight
        const double PitchNearIn = 1.25;        // v_pitch counts within this many times itself...
        const double PitchNearOut = 1.35;       // ...and until the aircraft is this much faster again

        /// <summary>
        /// AA keeps the angles of attack it expects at full pitch input either way: between them the input
        /// goes with the angle of attack, which gives the input level flight should need now (log only) and,
        /// from the lift between this angle and the limit, the speed that needs the input at PitchLimit.
        /// </summary>
        void PredictPitch(double v, double lift_need, double lift_max, double at_now, double k, bool steady)
        {
            double a_hi = pitch_c.max_input_aoa, a_lo = pitch_c.min_input_aoa;
            double a_now = imodel.AoA(ControlUtils.PITCH), a_max = pitch_c.res_max_aoa;
            if (!pitch_c.staticaly_stable || a_hi < a_lo + 0.01)
            {
                v_pitch = v_pitch_dh = 0.0;
                return;
            }
            double half = 0.5 * (a_hi - a_lo), mid = 0.5 * (a_hi + a_lo);
            pitch_predicted += ((a_now - mid) / half - pitch_predicted) * k;
            double a_lim = Math.Min(mid + PitchLimit * half, a_max);
            if (!steady || a_max - a_now < 0.5 * Deg2Rad)
                return;
            double lift_lim = lift_need + (lift_max - lift_need) * (a_lim - a_now) / (a_max - a_now);
            if (lift_lim < 0.1 * lift_need)
                return;
            double raw = v * Math.Sqrt(lift_need / lift_lim);
            double here = lift_mach.Speed(raw, at_now, vessel.speedOfSound);
            double at_runway = lift_mach.Speed(raw * Math.Sqrt(density_ratio), at_now, runway_sound);
            if (v_pitch <= 0.0)
                k = 1.0;
            v_pitch += (here - v_pitch) * k;
            v_pitch_dh += (at_runway - v_pitch_dh) * k;
        }

        /// <summary>
        /// Air density here over the density at the elevation of the tuned runway, 1 without a runway; also
        /// sets the speed of sound down there (the one of here without a runway).
        /// </summary>
        double DensityRatio()
        {
            CelestialBody body = vessel.mainBody;
            RunwayInfo rwy = NavBridge.SelectedRunway;
            runway_sound = vessel.speedOfSound;
            if (rwy == null || rwy.body != body.name || !body.atmosphere)
                return 1.0;
            double here = body.GetDensity(body.GetPressure(vessel.altitude), body.GetTemperature(vessel.altitude));
            double pressure = body.GetPressure(rwy.altMSL);
            double there = body.GetDensity(pressure, body.GetTemperature(rwy.altMSL));
            if (here <= 0.0 || there <= 0.0)
                return 1.0;
            runway_sound = body.GetSpeedOfSound(pressure, there);
            return Common.Clamp(here / there, 0.05, 4.0);
        }

        string MinSpeedLog()
        {
            if (!min_speed_valid)
                return "min speed unknown";
            return "min speed " + v_min.ToString("0") + " here, " + v_min_dh.ToString("0") + " at the runway, lift margin " + lift_margin.ToString("0.00") +
                ", Mach " + vessel.mach.ToString("0.00") + " x" + lift_mach.At(vessel.mach).ToString("0.00") +
                (v_pitch > 0.0 ? ", pitch speed " + v_pitch.ToString("0") + ", pitch input expected " + pitch_predicted.ToString("+0.00;-0.00") : "") +
                ", advised " + AdvisedSpeed.ToString("0") +
                (v_hold > 0.0 ? ", holding " + v_hold.ToString("0") : "");
        }

        /// <summary>
        /// Lowest decision height worth setting, 0 when there is nothing to say: the height lost between
        /// deciding to go around and stopping the descent and, with autoland, the height the flare and the
        /// move to the aim point need.
        /// </summary>
        internal double MinDecisionHeight()
        {
            double gs = Math.Max(nav.valid ? nav.glideslope : 3.0, 0.5) * Deg2Rad;
            double v = Math.Max(SpeedAtDH, 1.0);
            double sink = v * Math.Sin(gs);
            double root = gear_height_set ? gear_height : 0.0;
            double h_loss = 0.0;
            if (min_speed_valid)
            {
                double ratio = v / Math.Max(v_min_dh, 1.0);
                double spare = Math.Max(0.5, (ratio * ratio - 1.0) * Math.Max(vessel.graviticAcceleration.magnitude, 1.0));
                h_loss = sink * GoAroundReaction + sink * sink / (2.0 * spare) + root;
            }
            double h_land = 0.0;
            if (autoland)
            {
                if (flare)
                    h_land = Common.Clamp(Math.Max(flare_tau, 0.5) * (sink - touchdown_sink), flare_h_min, Math.Max(flare_h_min, flare_h_max)) + root;
                if (AimOffset() != 0.0)
                    h_land += AimRampDist * Math.Tan(gs);
            }
            return Math.Max(h_loss, h_land);
        }

        const double GoAroundReaction = 2.0;    // s between the decision and the pull-up, in the advised decision height

        #endregion

        #region State machine

        double hold_altitude;       // altitude held while on the localizer, waiting for the glideslope
        ApproachState resume_state; // state to go back to if the aircraft bounces high off the ground
        double contact_time;        // s of continuous wheel contact
        double air_time;            // s off the wheels after a contact
        double other_time;          // s landed on something that is not a wheel
        bool light_bounce;
        bool bounced;               // left the runway again after a wheel contact, on this approach
        bool bounce_ramp;           // after a bounce: the commanded V/S comes down from the bounce's own at bounce_push
        double bounce_vs;           // m/s, that command
        string handover_message = "";

        void UpdateState()
        {
            if (state == ApproachState.Off)
                return;
            RunwayInfo rwy = NavBridge.SelectedRunway;
            if (!nav.valid || rwy == null || rwy.body != vessel.mainBody.name)
            {
                Disarm("runway lost");
                return;
            }
            double loc = Math.Abs(nav.locDeviation);
            double gs = Math.Abs(nav.gsDeviation);
            bool flying = state == ApproachState.Localizer || state == ApproachState.Glideslope ||
                state == ApproachState.Final || state == ApproachState.Flare;
            if (flying && other_contact)
            {
                // a tail strike is over at once; skids or the belly stay down, and from then on
                // the vessel's own landed flag is the contact for this landing
                if (other_time == 0.0)
                    Debug.Log(Tag + "contact without wheels in " + state + " (V/S " + vessel.verticalSpeed.ToString("0.00") +
                        " m/s, pitch " + PitchOf(vessel).ToString("+0.0;-0.0") + " deg)");
                other_time += TimeWarp.fixedDeltaTime;
                if (other_time >= NoWheelConfirm)
                {
                    landed_contact = true;
                    on_wheels = true;
                    other_contact = false;
                }
            }
            else
                other_time = 0.0;
            if (flying && on_wheels)
            {
                resume_state = state;
                contact_time = air_time = other_time = 0.0;
                light_bounce = false;
                state = ApproachState.Touchdown;
                SetGroundTuning();
                ground.Begin(PitchOf(vessel), TimeWarp.fixedDeltaTime);
                ground_line = RunwayTrack.FromRunway(rwy, vessel.mainBody);
                Debug.Log(Tag + (landed_contact ? "contact (no wheels: skids or belly) in " : "wheel contact in ") + resume_state +
                    " (V/S " + vessel.verticalSpeed.ToString("0.00") +
                    " m/s, spd " + vessel.srfSpeed.ToString("0") + " m/s, pitch " + PitchOf(vessel).ToString("+0.0;-0.0") +
                    " deg, wheels " + wheels.Grounded + "/" + wheels.Count + ", elevator " + ground.Trim.ToString("+0.00;-0.00") +
                    ", ground pitch " + (ground_pitch_set ? ground_pitch.ToString("+0.0;-0.0") : "unknown") + ")");
                if (autoland)
                    StartRetard(true);
                return;
            }
            switch (state)
            {
                case ApproachState.Armed:
                    if (nav.dme < min_final_dme)
                        gate = "too close: DME " + (nav.dme / 1000.0).ToString("0.0") + " km < " + (min_final_dme / 1000.0).ToString("0.0") + " km, fly out and re-intercept";
                    else if (Math.Abs(intercept) > 90.0)
                        gate = "intercept angle " + intercept.ToString("0") + " deg, flying away from the runway";
                    else if (loc > loc_capture_deg)
                        gate = "waiting LOC (dev " + nav.locDeviation.ToString("+0.0;-0.0") + " deg)";
                    else
                    {
                        hold_altitude = vessel.altitude;
                        loc_capture_speed = vessel.srfSpeed;
                        Transition(ApproachState.Localizer, "localizer captured, holding " + hold_altitude.ToString("0") + " m");
                        if (Active)
                            StartSteering();
                        else
                            Engage();
                    }
                    break;

                case ApproachState.Localizer:
                    if (loc > 3.0 * loc_capture_deg)
                    {
                        Transition(ApproachState.Armed, "localizer lost");
                        HandBack(true);
                    }
                    else if (gs <= gs_capture_deg && (nav.gsDeviation <= 0.0f || allow_gs_from_above))
                    {
                        if (TooFastForGlideslope())
                            TooFastGate();
                        else
                            Transition(ApproachState.Glideslope, "glideslope captured");
                    }
                    else if (nav.gsDeviation > 0.0f)
                        gate = "above GS " + nav.gsDeviation.ToString("+0.00") + " deg" +
                            (allow_gs_from_above ? "" : ": no capture from above, get below the beam");
                    else if (TooFastForGlideslope())
                        TooFastGate();
                    else
                        gate = "below GS " + nav.gsDeviation.ToString("0.00") + " deg, holding " + hold_altitude.ToString("0") + " m";
                    break;

                case ApproachState.Glideslope:
                    if (loc > 3.0 * loc_capture_deg)
                    {
                        Transition(ApproachState.Armed, "localizer lost");
                        HandBack(true);
                    }
                    else if (gs > 3.0 * gs_capture_deg)
                    {
                        // below the beam and near the ground there is no altitude worth holding
                        if (nav.gsDeviation < 0.0f && LowGoAroundArmed)
                            StartGoAround("glideslope lost low");
                        else
                        {
                            hold_altitude = vessel.altitude;
                            Transition(ApproachState.Localizer, "glideslope lost, holding " + hold_altitude.ToString("0") + " m");
                        }
                    }
                    else if (HeightForMinimums() < decision_height)
                    {
                        if (!autoland)
                            HandOverNext("MINIMUMS", "MINIMUMS - autopilot disconnected");
                        else if (terrain_high)
                            HandOverNext("terrain at minimums", "TERRAIN - autopilot disconnected");
                        else
                        {
                            final_along = along_gs;
                            Transition(ApproachState.Final, "MINIMUMS, aim point +" + AimOffset().ToString("0") + " m");
                        }
                    }
                    break;

                // below the decision height the glideslope deviation is no longer watched: near the
                // antenna its angle grows large while the vertical error stays small
                case ApproachState.Final:
                case ApproachState.Flare:
                    if (bounced && retard && !go_around && gear_above > Math.Max(go_around_bounce, FlareHeight()))
                    {
                        // too high to wait at idle and no go-around: back on speed until the flare starts again
                        retard = false;
                        Debug.Log(Tag + "bounce above " + go_around_bounce.ToString("0.#") + " m, retard cancelled");
                    }
                    if (bounced && autoland && go_around && gear_above > go_around_bounce)
                        StartGoAround("bounced to " + gear_above.ToString("0") + " m");
                    else if (loc > 3.0 * loc_capture_deg)
                        HandOverNext("localizer lost below minimums", "LOC lost - autopilot disconnected");
                    else if (terrain_high)
                        HandOverNext("terrain below minimums", "TERRAIN - autopilot disconnected");
                    else if (state == ApproachState.Final && flare && gear_above <= FlareHeight())
                    {
                        Transition(ApproachState.Flare, "FLARE");
                        StartRetard(false);
                    }
                    else if (state == ApproachState.Flare && !retard && gear_above <= FlareHeight())
                        StartRetard(false);     // flaring again after a bounce
                    break;

                case ApproachState.Touchdown:
                    if (on_wheels)
                    {
                        air_time = 0.0;
                        contact_time += TimeWarp.fixedDeltaTime;
                        // without autoland the aircraft goes back as soon as the contact is confirmed
                        if (!autoland && contact_time >= touchdown_confirm)
                            HandOverNext("TOUCHDOWN", "TOUCHDOWN - autopilot disconnected");
                        else if (autoland && ground.NoseDown)
                        {
                            string how = ground.NoseStopped ? "nose stopped at " + PitchOf(vessel).ToString("+0.0;-0.0") + " deg"
                                : ground.NoseTimedOut ? "all wheels down, pitch " + PitchOf(vessel).ToString("+0.0;-0.0") + " deg" : "nose down";
                            if (rollout)
                                Transition(ApproachState.Rollout, "ROLLOUT, " + how);
                            else
                                HandOverNext("TOUCHDOWN, " + how, "TOUCHDOWN - autopilot disconnected");
                        }
                        break;
                    }
                    contact_time = 0.0;
                    air_time += TimeWarp.fixedDeltaTime;
                    if (gear_above <= bounce_height && air_time < touchdown_confirm)
                    {
                        // light bounce: the ground laws keep the attitude until the wheels are back
                        if (!light_bounce)
                            Debug.Log(Tag + "light bounce, holding attitude (V/S " + vessel.verticalSpeed.ToString("0.00") + " m/s)");
                        light_bounce = true;
                        break;
                    }
                    light_bounce = false;
                    bounced = true;
                    double climb = Math.Max(vessel.verticalSpeed, 0.0);
                    double apex = gear_above + climb * climb / (2.0 * Math.Max(vessel.graviticAcceleration.magnitude, 1.0));
                    if (autoland && go_around && apex > go_around_bounce)
                    {
                        StartGoAround("bouncing to " + apex.ToString("0") + " m");
                        break;
                    }
                    // below the decision height a bounce is always flared, Navy style too: chasing the
                    // glideslope again from a few metres would dive at the runway
                    bool below_dh = resume_state == ApproachState.Final || resume_state == ApproachState.Flare;
                    state = autoland && below_dh ? ApproachState.Flare : resume_state;
                    bounce_ramp = state == ApproachState.Flare;
                    bounce_vs = vessel.verticalSpeed;
                    MessageManager.post_status_message("APR: bounce");
                    Debug.Log(Tag + "bounce: airborne " + air_time.ToString("0.00") + " s, gear above " + gear_above.ToString("0.0") +
                        " m, V/S " + vessel.verticalSpeed.ToString("0.00") + " m/s, back to " + state + (retard ? ", throttle stays idle" : ""));
                    break;

                case ApproachState.Rollout:
                    if (!on_wheels)
                    {
                        // off the runway again: the touchdown logic judges the bounce
                        state = ApproachState.Touchdown;
                        contact_time = air_time = 0.0;
                        light_bounce = false;
                        Debug.Log(Tag + "airborne in rollout (gear above " + gear_above.ToString("0.0") + " m, V/S " +
                            vessel.verticalSpeed.ToString("0.00") + " m/s)");
                    }
                    else
                    {
                        if (!excursion && Math.Abs(LateralCrossTrack) > rollout_xtrack_max)
                        {
                            excursion = true;
                            MessageManager.post_status_message("APR: runway excursion");
                            Debug.Log(Tag + "runway excursion: cross-track " + LateralCrossTrack.ToString("+0.0;-0.0") + " m at " +
                                vessel.srfSpeed.ToString("0") + " m/s, heading " + LateralHeadingError.ToString("+0.0;-0.0") + " deg off" +
                                (autobrake_decel > 0.0 ? ", braking to a stop" : ", autobrake off"));
                        }
                        if (!Stopping)
                        {
                            if (vessel.srfSpeed < taxi_speed)
                                HandOverNext("TAXI SPEED", "TAXI SPEED - autopilot disconnected");
                        }
                        else if (vessel.srfSpeed < StopSpeed)
                        {
                            brakes.Release(true, "stopped");
                            if (throttle_owned)
                            {
                                // the lever is left closed, not at the RETARD idle
                                retard = true;
                                last_throttle = 0.0f;
                            }
                            HandOverNext("ROLLOUT COMPLETE", "ROLLOUT COMPLETE - autopilot disconnected");
                        }
                    }
                    break;

                case ApproachState.GoAround:
                    if (height_above_runway >= go_around_height)
                    {
                        Transition(ApproachState.Armed, "go-around complete, still armed: fly the pattern");
                        HandBack(true);
                    }
                    break;

                case ApproachState.Minimums:
                    break;
            }
        }

        /// <summary>Full throttle and a climb along the runway up to go_around_height, then back to armed.</summary>
        void StartGoAround(string reason)
        {
            retard = false;
            Transition(ApproachState.GoAround, "GO AROUND (" + reason + ")");
        }

        /// <summary>In the air below go_around_height, with the low go-around switched on.</summary>
        bool LowGoAroundArmed
        {
            get { return low_go_around && !on_wheels && !vessel.LandedOrSplashed && height_above_runway < go_around_height; }
        }

        void TooFastGate()
        {
            bool first = !gate.StartsWith("too fast");
            gate = "too fast for GS: " + vessel.srfSpeed.ToString("0") + " m/s, max " +
                GlideslopeSpeedMax.ToString("0") + ", slowing down";
            if (first)
                Debug.Log(Tag + "glideslope capture blocked, " + gate + " (DME " + nav.dme.ToString("0") + " m)");
        }

        void Transition(ApproachState next, string message)
        {
            state = next;
            gate = "";
            MessageManager.post_status_message("APR: " + message);
            Debug.Log(Tag + message + " (DME " + nav.dme.ToString("0") + " m, LOC " + nav.locDeviation.ToString("0.00") +
                ", GS " + nav.gsDeviation.ToString("0.00") + ", cross-track " + cross_track.ToString("+0;-0") +
                " m, above rwy " + height_above_runway.ToString("0") + " m, gear above " + gear_above.ToString("0.0") +
                " m, V/S " + vessel.verticalSpeed.ToString("0.0") + " m/s, spd " + vessel.srfSpeed.ToString("0") +
                " m/s, target " + TargetSpeed().ToString("0") + ", " + MinSpeedLog() + ")");
        }

        /// <summary>Queues the hand-over: ApplyControl performs it on the same frame.</summary>
        void HandOverNext(string reason, string message)
        {
            handover_message = message;
            Transition(ApproachState.Minimums, reason);
        }

        /// <summary>
        /// Decision height, touchdown, end of the rollout or localizer lost below minimums: give the aircraft back as
        /// configured. AA's own speed control is switched off (it would chase its old setpoint as soon as
        /// Fly-By-Wire is back) and the lever is left where APR has been holding the throttle.
        /// </summary>
        void Handover(FlightCtrlState cntrl)
        {
            if (thrust_c.spd_control_enabled)
            {
                thrust_c.spd_control_enabled = false;
                MessageManager.post_status_message("APR: AA speed control off");
                Debug.Log(Tag + "AA speed control switched off at the hand-over");
            }
            if (throttle_owned)
            {
                if (!retard)
                    last_throttle = MeanThrottle();
                cntrl.mainThrottle = last_throttle;
            }
            MessageManager.post_status_message(handover_message);
            Debug.Log(Tag + "handover (" + handover_message + "): " + (handover_master_off ? "master off" : "Fly-By-Wire") +
                " (above rwy " + height_above_runway.ToString("0") + " m, radar " + vessel.radarAltitude.ToString("0") +
                " m, gear above " + gear_above.ToString("0.0") + " m, throttle " + (last_throttle * 100.0f).ToString("0") + "%)");
            // both paths call this module's Deactivate(), which releases the Director
            state = ApproachState.Off;
            gate = "";
            retard = false;
            if (handover_master_off)
                manager.Active = false;
            else
                manager.activateAutopilot(typeof(StandardFlyByWire));
            global::AtmosphereAutopilot.AtmosphereAutopilot.Instance.mainMenuGUIUpdate();
        }

        internal static double Wrap360(double a)
        {
            a %= 360.0;
            return a < 0.0 ? a + 360.0 : a;
        }

        internal static double Wrap180(double a)
        {
            a = Wrap360(a);
            return a > 180.0 ? a - 360.0 : a;
        }

        #endregion

        #region Control

        double desired_heading;     // degrees, shown in the window
        internal double desired_vspeed;     // m/s, shown in the window

        public override void ApplyControl(FlightCtrlState cntrl)
        {
            if (bounce_pending)
                return;
            UpdateNavigation();
            UpdateState();
            if (!Active)
                return;
            if (state == ApproachState.Minimums)
            {
                Handover(cntrl);
                return;
            }
            if (state == ApproachState.Touchdown || state == ApproachState.Rollout)
            {
                GroundControl(cntrl);
                return;
            }
            if (steering)
                Steer(cntrl);
        }

        readonly GroundLaws ground = new GroundLaws();

        RunwayTrack ground_line;    // axis of the runway landed on
        bool excursion;             // rolled off the side of the runway: brake to a stop

        const double StopSpeed = 0.5;       // m/s, stopped

        /// <summary>The rollout ends stopped with the parking brake, not with a hand-over at taxi speed.</summary>
        bool Stopping { get { return autobrake_decel > 0.0 && (excursion || rollout_full_stop); } }

        /// <summary>
        /// On the wheels (and through a light bounce) AA has nothing to fly with: the ground laws lower
        /// the nose and level the wings, the throttle stays at idle after RETARD. With the rollout (or the
        /// ground assist) the rudder holds the heading of the runway while the nose comes down, then
        /// rudder and steering keep the axis and the autobrake slows the aircraft down.
        /// </summary>
        void GroundControl(FlightCtrlState cntrl)
        {
            if (retard)
            {
                cntrl.mainThrottle = last_throttle = RetardThrottle();
                throttle_owned = true;
            }
            else if (throttle_owned)
                cntrl.mainThrottle = last_throttle;     // no RETARD (autoland off): the approach throttle stays
            if (throttle_owned)
                RecordThrottle();
            SetGroundTuning();
            ground.Apply(cntrl, PitchOf(vessel), imodel.AngularVel(ControlUtils.PITCH), RollOf(vessel), imodel.AngularVel(ControlUtils.ROLL),
                LiftPressure, on_wheels, wheels.Count > 0 && wheels.BothEnds, TimeWarp.fixedDeltaTime);
            bool all = on_wheels && (wheels.Count > 0 ? wheels.BothEnds : true);
            bool rolling = state == ApproachState.Rollout;
            if (ground_line != null && ((autoland && rollout) || ground_assist))
            {
                // the last metres before a stop: wheels straight, the axis is no longer chased
                bool creeping = Stopping && vessel.srfSpeed < stop_steer_speed;
                LateralControl(cntrl, ground_line, all, rolling && !creeping, false);
            }
            if (rolling && autobrake_decel > 0.0)
                Brake(all, excursion, excursion, "APR");
            else if (brakes.Active)
                brakes.Release(false, rolling ? "autobrake set to 0" : "off the runway again");
        }

        /// <summary>
        /// One frame of autobrake, for the rollout and for the ground assist: the set deceleration, or
        /// the harder one of a rejected take-off and of a runway excursion (hard); off while part of the
        /// gear is in the air or the nose dips below its parked pitch, halved while the heading runs
        /// away. At a walking pace the last one does not apply, nor does its heading error off the runway
        /// (any_heading): the aircraft must be able to stop.
        /// </summary>
        internal void Brake(bool all_wheels, bool hard, bool any_heading, string who)
        {
            brakes.gain = brake_gain;
            brakes.pulse = brake_pulse;
            Autobrake.Guard guard = Autobrake.Guard.None;
            if (!all_wheels)
                guard = Autobrake.Guard.Wheels;
            else if (ground_pitch_set && PitchOf(vessel) < ground_pitch - brake_nose_margin)
                guard = Autobrake.Guard.Nose;
            else if (vessel.srfSpeed >= stop_steer_speed &&
                (Math.Abs(imodel.AngularVel(ControlUtils.YAW)) * Rad2Deg > brake_yaw_rate || (!any_heading && Math.Abs(LateralError) > brake_yaw_error)))
                guard = Autobrake.Guard.Yaw;
            double target = hard ? Math.Max(autobrake_rto_decel, autobrake_decel) : autobrake_decel;
            brakes.Apply(target, guard, TimeWarp.fixedDeltaTime, who);
        }

        internal GroundLaws Ground { get { return ground; } }
        internal double LateralCrossTrack { get; private set; }     // m right of the line being held
        internal double LateralHeadingError { get; private set; }   // deg, nose right of the line
        internal double LateralError { get; private set; }          // deg the nose must still turn right

        /// <summary>The line the ground laws are holding now, for the log; null when none.</summary>
        internal RunwayTrack ActiveLine
        {
            get
            {
                if (Active && (state == ApproachState.Touchdown || state == ApproachState.Rollout))
                    return ground_line;
                return gnd.line;
            }
        }

        internal void SetGroundTuning()
        {
            ground.kp = ground_kp;
            ground.kd = ground_kd;
            ground.ki = ground_ki;
            ground.derotation_rate = derotation_rate;
            ground.damp_margin = ground_damp_margin;
            ground.ground_pitch = ground_pitch;
            ground.ground_pitch_known = ground_pitch_set;
            ground.ky = gnd_ky;
            ground.kr = gnd_kr;
            ground.kws = gnd_kws;
            ground.kwr = gnd_kwr;
            ground.ws_speed = gnd_ws_speed;
            ground.yaw_per_q_default = gnd_yaw_authority_default;
            ground.yaw_per_q_saved = gnd_yaw_authority;
            ground.roll_per_q_saved = gnd_roll_authority;
            ground.ki_yaw = gnd_ki;
            ground.lat_acc = gnd_lat_acc;
            ground.limit_pilot_steer = gnd_limit_pilot_steer;
        }

        /// <summary>
        /// Rudder and steering on a line, for the rollout and for the ground assist. With both ends of the
        /// gear down and pursue set it chases the line (small intercept angle, long lookahead); otherwise
        /// (nose still up, take-off rotation) the rudder alone holds the heading of the line. level: also
        /// keep the wings level.
        /// </summary>
        internal void LateralControl(FlightCtrlState cntrl, RunwayTrack line, bool all_wheels, bool pursue, bool level)
        {
            double xtk, along, course;
            line.Measure(vessel, out xtk, out along, out course);
            double speed = vessel.srfSpeed;
            double psi = 0.0;
            if (all_wheels && pursue)
            {
                double lookahead = Math.Max(gnd_lookahead_time * speed, Math.Max(gnd_lookahead_min, 1.0));
                psi = Common.Clamp(-Math.Atan2(xtk, lookahead) * Rad2Deg, Math.Max(gnd_intercept, 0.0));
            }
            LateralCrossTrack = xtk;
            LateralHeadingError = Wrap180(HeadingOf(vessel) - course);
            LateralError = psi - LateralHeadingError;
            SetGroundTuning();
            double dt = TimeWarp.fixedDeltaTime;
            double pressure = LiftPressure;
            ground.ApplyYaw(cntrl, LateralError * Deg2Rad, imodel.AngularVel(ControlUtils.YAW), pressure,
                speed, all_wheels && pursue, dt);
            if (level)
                ground.ApplyRoll(cntrl, RollOf(vessel), imodel.AngularVel(ControlUtils.ROLL), pressure, dt);
        }

        /// <summary>A frame flown in the air by any autopilot: command and authorities the ground laws start from.</summary>
        internal void RecordFlight(FlightCtrlState cntrl)
        {
            ground.RecordFlight(cntrl, Authority(imodel.pitch_rot_model, imodel.pitch_rot_model_undelayed, 1),
                Authority(imodel.roll_rot_model, imodel.roll_rot_model_undelayed, 0),
                Authority(imodel.yaw_rot_model, imodel.yaw_rot_model_undelayed, 1), LiftPressure);
        }

        /// <summary>Back on the ground: the rudder and aileron authorities learnt in flight are kept with the craft.</summary>
        internal void SaveAuthorities()
        {
            if (ground.RollPerQFlight > 0.0)
                gnd_roll_authority = ground.RollPerQFlight;
            if (ground.YawPerQFlight <= 0.0)
                return;
            gnd_yaw_authority = ground.YawPerQFlight;
            Debug.Log(Tag + "rudder authority " + (gnd_yaw_authority * 1e4).ToString("0.00") + "e-4, aileron authority " +
                (gnd_roll_authority * 1e4).ToString("0.00") + "e-4 rad/s2 per unit of dynamic pressure at Mach 0 (" + lift_mach.Surfaces +
                " lifting surfaces, Mach multiplier " + lift_mach.At(vessel.mach).ToString("0.00") + " now), saved with " + vessel.vesselName);
        }

        /// <summary>Angular acceleration per unit of control input, as AA's own acceleration controllers read it.</summary>
        double Authority(LinearSystemModel far, LinearSystemModel stock, int row)
        {
            bool is_far = global::AtmosphereAutopilot.AtmosphereAutopilot.AeroModel == global::AtmosphereAutopilot.AtmosphereAutopilot.AerodinamycsModel.FAR;
            return (is_far ? far : stock).B[row, 0];
        }

        internal string GroundText()
        {
            return (ground.Lowering ? "derotation" : "holding") + ": pitch ref " + ground.PitchRef.ToString("+0.0;-0.0") + " deg" +
                (ground.ModelValid ? "" : " (no model)");
        }

        internal double GroundPitchRef { get { return ground.PitchRef; } }
        internal double GroundFeedforward { get { return ground.Feedforward; } }
        internal bool OnWheels { get { return on_wheels; } }

        /// <summary>
        /// Lateral: pure pursuit on the extended centerline, intercept angle limited. Vertical: altitude
        /// hold on the localizer, straight-beam tracking on the glideslope. Both handed to the Director
        /// as a velocity direction plus the acceleration Cruise Flight would ask for.
        /// </summary>
        void Steer(FlightCtrlState cntrl)
        {
            if (state == ApproachState.GoAround)
            {
                cntrl.mainThrottle = last_throttle = 1.0f;     // whoever had the throttle on the approach
                throttle_owned = true;
            }
            else if (apr_speed_control)
            {
                if (retard)
                    cntrl.mainThrottle = RetardThrottle();
                else
                    ApplySpeed(cntrl);
                last_throttle = cntrl.mainThrottle;
                throttle_owned = true;
            }
            else
                throttle_owned = false;
            if (throttle_owned)
                RecordThrottle();
            else
                throttle_count = 0;
            bool below_minimums = state == ApproachState.Final || state == ApproachState.Flare || state == ApproachState.GoAround;
            bool pilot_pitch = cntrl.pitch != cntrl.pitchTrim;

            Vector3d planet2ves = vessel.ReferenceTransform.position - vessel.mainBody.position;
            Vector3d hor_v = Vector3d.Exclude(up, imodel.surface_v);
            double vh = Math.Max(hor_v.magnitude, 1.0);
            double vz = Vector3d.Dot(imodel.surface_v, up);

            // lateral
            double lookahead = Common.Clamp(tau_lat * vh, lookahead_min, lookahead_max);
            double max_psi = below_minimums ? Math.Min(final_intercept_deg, max_intercept_deg) : max_intercept_deg;
            double psi = Common.Clamp(-Math.Atan2(cross_track, lookahead) * Rad2Deg, max_psi);
            Vector3d heading_dir = runway_dir * Math.Cos(psi * Deg2Rad) + runway_right * Math.Sin(psi * Deg2Rad);
            desired_heading = Wrap360(nav.runwayHeading + psi);

            // vertical
            double margin_vz = vh * Math.Tan(fpa_margin * Deg2Rad);
            double vert_acc_mag;
            if (state == ApproachState.Localizer)
            {
                desired_vspeed = Common.Clamp(height_gain * (hold_altitude - vessel.altitude), margin_vz);
                vert_acc_mag = vspeed_gain * (desired_vspeed - vz);
            }
            else if (state == ApproachState.Flare)
            {
                // exponential flare: sink rate proportional to gear height, plus the touchdown sink rate;
                // -vz / tau is the rate of change of that command, fed forward
                double tau = Math.Max(flare_tau, 0.5);
                desired_vspeed = -(Math.Max(gear_above, 0.0) / tau + touchdown_sink);
                // high above the runway after a bounce: never steeper than the final descent
                double steepest = -vh * Math.Tan((nav.glideslope + fpa_margin) * Deg2Rad);
                if (desired_vspeed < steepest)
                {
                    desired_vspeed = steepest;
                    vert_acc_mag = flare_gain * (desired_vspeed - vz);
                }
                else
                    vert_acc_mag = -vz / tau + flare_gain * (desired_vspeed - vz);
                if (bounce_ramp)
                {
                    // the Director pushes as hard as the path error is wide: the command starts from the
                    // bounce's own V/S and comes down at bounce_push until it meets the flare law
                    double push = Math.Max(bounce_push, 0.5);
                    bounce_vs -= push * TimeWarp.fixedDeltaTime;
                    if (bounce_vs <= desired_vspeed)
                        bounce_ramp = false;
                    else
                    {
                        desired_vspeed = bounce_vs;
                        vert_acc_mag = -push + flare_gain * (desired_vspeed - vz);
                    }
                }
            }
            else if (state == ApproachState.GoAround)
            {
                // level off first, then climb as the speed comes back towards the approach speed
                double v_app = Math.Max(Math.Max(SpeedAtDH, FloorSpeed), 1.0);
                double k = Common.Clamp((vessel.srfSpeed / v_app - GoAroundSlow) / (1.0 - GoAroundSlow), 0.0, 1.0);
                desired_vspeed = k * vh * Math.Tan(GoAroundClimbDeg * Deg2Rad);
                vert_acc_mag = vspeed_gain * (desired_vspeed - vz);
            }
            else if (state == ApproachState.Final)
            {
                // below minimums the beam is replaced by the same straight path computed from the runway
                // geometry (the beam angles blow up near the antenna), moved down the runway by the aim
                // point offset over AimRampDist so that the change is gradual
                double tan_gs = Math.Tan(nav.glideslope * Deg2Rad);
                double offset = AimOffset();
                double k = Common.Clamp((final_along - along_gs) / AimRampDist, 0.0, 1.0);
                double shift_rate = k > 0.0 && k < 1.0 ? offset * vh / AimRampDist : 0.0;
                double path_error = height_above_runway - (along_gs + offset * k) * tan_gs;    // m, + = above the path
                desired_vspeed = (-vh + shift_rate) * tan_gs - height_gain * path_error;
                desired_vspeed = Common.Clamp(desired_vspeed, -vh * Math.Tan((nav.glideslope + fpa_margin) * Deg2Rad), margin_vz);
                vert_acc_mag = vspeed_gain * (desired_vspeed - vz);
            }
            else
            {
                double gs_error = nav.dme * Math.Tan(nav.gsDeviation * Deg2Rad);               // m, + = above the beam
                double fpa_nom = nav.glideslope + nav.dme / vessel.mainBody.Radius * Rad2Deg;  // straight beam over a curved surface
                desired_vspeed = -vh * Math.Tan(fpa_nom * Deg2Rad) - height_gain * gs_error;
                desired_vspeed = Common.Clamp(desired_vspeed, -vh * Math.Tan((nav.glideslope + fpa_margin) * Deg2Rad), margin_vz);
                vert_acc_mag = vspeed_gain * (desired_vspeed - vz);
            }

            Vector3d desired_velocity = (heading_dir * vh + up * desired_vspeed).normalized;
            Vector3d level_acc = -up * hor_v.sqrMagnitude / planet2ves.magnitude;
            Vector3d vert_acc = up * vert_acc_mag;

            double old_strength = dir_c.strength;
            if (state != ApproachState.Flare)
                dir_c.strength *= strength_mult;
            dir_c.ApplyControl(cntrl, desired_velocity, level_acc + vert_acc);
            dir_c.strength = old_strength;
            if (state == ApproachState.Localizer || state == ApproachState.Glideslope || state == ApproachState.Final)
            {
                ProtectSpeed(cntrl, pilot_pitch, vz);
                LogApproach(cntrl, vz);
            }
            else
            {
                stop_time = sink_time = 0.0;
                SinkingAtStop = LowSpeed = false;
                pitch_use_time = 0.0;
                hold_active = false;
            }
            WatchPitchAuthority(cntrl);
            // not while skids or the belly already rub the runway: that is no flight command
            if (!vessel.LandedOrSplashed)
                RecordFlight(cntrl);
        }

        const double GoAroundClimbDeg = 6.0;    // climb angle of the go-around at the approach speed or faster
        const double GoAroundSlow = 0.8;        // fraction of the approach speed below which it only levels off

        const double PitchLimitInput = 0.95;    // |pitch input| counted as the elevator at its stop
        const double PitchLimitTime = 1.0;      // s at the stop before the warning

        double pitch_limit_time;
        bool pitch_limit_warned;
        internal bool PitchLimited { get { return pitch_limit_time >= PitchLimitTime; } }

        /// <summary>Warns once per approach when the elevator stays at its stop: no margin left for the flare.</summary>
        void WatchPitchAuthority(FlightCtrlState cntrl)
        {
            if (Math.Abs(cntrl.pitch) >= PitchLimitInput)
                pitch_limit_time += TimeWarp.fixedDeltaTime;
            else
                pitch_limit_time = 0.0;
            if (!PitchLimited || pitch_limit_warned)
                return;
            pitch_limit_warned = true;
            if (!backstop_warned)
                MessageManager.post_status_message("APR: pitch authority limit - raise speed at DH");
            Debug.Log(Tag + "pitch authority limit in " + state + ": pitch input " + cntrl.pitch.ToString("0.00") + ", AoA " +
                (imodel.AoA(0) * Rad2Deg).ToString("0.0") + " deg, spd " + vessel.srfSpeed.ToString("0") + " m/s, V/S " +
                vessel.verticalSpeed.ToString("0.0") + " m/s, above rwy " + height_above_runway.ToString("0") + " m, " + MinSpeedLog());
        }

        const double BackstopStep = 1.05;       // speed raised to this many times the speed that did not hold the path
        const double StopSinkMargin = 0.5;      // m/s below the commanded V/S, and of V/S gained, that still count as sinking
        const double LowSinkMargin = 2.0;       // m/s below the commanded V/S that start the low go-around
        const double LowSinkTime = 2.0;         // s

        double stop_time;           // s with the elevator at its nose-up stop, the pilot off the stick
        double stop_vz;             // m/s, V/S when it got there
        double sink_time;           // s sinking at the lift limit, below go_around_height
        double backstop_logged;
        bool raised_warned, backstop_warned, low_speed_warned;

        const double PitchUseFilter = 2.0;      // s, low-pass on the pitch input
        const double PitchHoldBand = 0.15;      // input below the limit where the held speed is let go
        const double PitchHoldUp = 1.0;         // m/s per second the held speed rises with the input over the limit
        const double PitchHoldDown = 2.0;       // m/s per second it falls once the input is below the band
        const double PitchHoldBank = 20.0;      // deg, a steeper turn is not judged
        const double PitchUseSettle = 3.0;      // s of filtered input before it is judged

        double pitch_use;           // pitch input of the approach, low-passed
        double pitch_use_time;      // s the filter has run, 0 = starts again from zero
        bool hold_active, hold_warned;

        /// <summary>
        /// Keeps the reserve of pitch input: when the input passes the limit the approach stops slowing
        /// down, the held speed creeps up while it stays there, and comes down again once the input is
        /// well below, starting from the speed flown. Never above the speed the approach started from. The
        /// filter starts from zero: the first input after an engagement is a transient.
        /// </summary>
        void HoldPitchReserve(FlightCtrlState cntrl, double v, bool pilot_pitch, double dt)
        {
            if (pitch_use_time <= 0.0)
                pitch_use = 0.0;
            if (!pilot_pitch)
            {
                pitch_use += (cntrl.pitch - pitch_use) * Math.Min(1.0, dt / PitchUseFilter);
                pitch_use_time += dt;
            }

            double limit = PitchLimit;
            if (!apr_speed_control || !min_speed_protect || limit >= 1.0)
            {
                v_hold = 0.0;
                hold_active = false;
                return;
            }
            if (pilot_pitch || pitch_use_time < PitchUseSettle || Math.Abs(RollOf(vessel)) > PitchHoldBank)
                return;
            if (pitch_use > limit)
            {
                double cap = BaseSpeed();
                if (v_hold < Math.Min(v, cap))
                    v_hold = Math.Min(v, cap);
                else if (v >= v_hold - 1.0)
                    v_hold = Math.Min(v_hold + PitchHoldUp * dt, cap);
                if (!hold_active)
                {
                    hold_active = true;
                    if (!hold_warned)
                    {
                        hold_warned = true;
                        MessageManager.post_status_message("APR: pitch at " + (limit * 100.0).ToString("0") + "% - holding " + v_hold.ToString("0") + " m/s");
                    }
                    Debug.Log(Tag + "pitch reserve in " + state + ": input " + pitch_use.ToString("0.00") + " over " + limit.ToString("0.00") +
                        ", holding " + v_hold.ToString("0") + " m/s (spd " + v.ToString("0") + ", AoA " + (imodel.AoA(ControlUtils.PITCH) * Rad2Deg).ToString("0.0") +
                        " deg, throttle " + (last_throttle * 100.0f).ToString("0") + "%, above rwy " + height_above_runway.ToString("0") + " m, " + MinSpeedLog() + ")");
                }
            }
            else
            {
                hold_active = false;
                if (pitch_use < limit - PitchHoldBand && v_hold > 0.0)
                    v_hold = Math.Max(0.0, Math.Min(v_hold, v) - PitchHoldDown * dt);
            }
        }

        const double ApproachLogPeriod = 2.0;   // s
        double approach_log_clock;

        /// <summary>Diagnostic, with the telemetry on: speeds, throttle and estimates of the approach every couple of seconds.</summary>
        void LogApproach(FlightCtrlState cntrl, double vz)
        {
            if (!telemetry || Math.Abs(Time.fixedTime - approach_log_clock) < ApproachLogPeriod)
                return;
            approach_log_clock = Time.fixedTime;
            Debug.Log(Tag + "apr " + state + "  dme " + nav.dme.ToString("0") + "  h " + height_above_runway.ToString("0") + "  vs " + vz.ToString("0.0") +
                "  spd " + vessel.srfSpeed.ToString("0.0") + "  tgt " + (apr_speed_control ? TargetSpeed().ToString("0.0") : "-") +
                "  env " + SpeedEnvelope().ToString("0") + "  floor " + FloorSpeed.ToString("0") + "  thr " + (cntrl.mainThrottle * 100.0f).ToString("0") +
                "  aoa " + (imodel.AoA(ControlUtils.PITCH) * Rad2Deg).ToString("0.0") + "  pcmd " + cntrl.pitch.ToString("+0.00;-0.00") +
                "  puse " + pitch_use.ToString("+0.00;-0.00") + "  warp x" + TimeWarp.CurrentRate.ToString("0.#") + (estimate_held ? " held" : "") +
                "  " + MinSpeedLog());
        }

        /// <summary>Elevator at its nose-up stop for a second and the aircraft still sinking below the path.</summary>
        internal bool SinkingAtStop { get; private set; }

        /// <summary>Below the minimum speed plus margin with the throttle in the pilot's hand.</summary>
        internal bool LowSpeed { get; private set; }

        /// <summary>
        /// On the approach, after the Director has flown the frame. With APR on the throttle: says once that
        /// the speed at DH is raised to the advised one, as the target gets there, and raises it further when the elevator is at its
        /// stop and the aircraft keeps sinking. Without: the low speed warning. Near the ground, sinking at
        /// the lift limit ends in a go-around.
        /// </summary>
        void ProtectSpeed(FlightCtrlState cntrl, bool pilot_pitch, double vz)
        {
            double dt = TimeWarp.fixedDeltaTime;
            double v = vessel.srfSpeed;

            if (cntrl.pitch >= PitchLimitInput && !pilot_pitch)
            {
                if (stop_time == 0.0)
                    stop_vz = vz;
                stop_time += dt;
            }
            else
                stop_time = 0.0;
            SinkingAtStop = stop_time >= PitchLimitTime && vz <= stop_vz + StopSinkMargin && vz < desired_vspeed - StopSinkMargin;
            HoldPitchReserve(cntrl, v, pilot_pitch, dt);

            if (apr_speed_control && min_speed_protect)
            {
                // said once, when the target comes down to it: far out the estimate is rough and still moves
                if (!raised_warned && !vref_auto && min_speed_valid && vref < AdvisedSpeed - 0.5 && NearRaisedSpeed(TargetSpeed()))
                {
                    raised_warned = true;
                    MessageManager.post_status_message("APR: speed at DH " + vref.ToString("0") + " below min speed - flying " + AdvisedSpeed.ToString("0"));
                    Debug.Log(Tag + "speed at DH " + vref.ToString("0") + " m/s below the advised " + AdvisedSpeed.ToString("0") +
                        ": flying that (spd " + v.ToString("0") + " m/s, " + MinSpeedLog() + ", margin " + min_speed_margin.ToString("0") + "%)");
                }
                if (SinkingAtStop)
                {
                    v_backstop = Math.Max(v_backstop, Math.Min(v * BackstopStep, BaseSpeed()));
                    if (!backstop_warned)
                    {
                        backstop_warned = true;
                        backstop_logged = 0.0;
                        MessageManager.post_status_message("APR: pitch limit - speed raised to " + v_backstop.ToString("0"));
                    }
                    if (v_backstop > backstop_logged + 2.0)
                    {
                        backstop_logged = v_backstop;
                        Debug.Log(Tag + "elevator at its stop and sinking in " + state + ": speed raised to " + v_backstop.ToString("0") +
                            " m/s (spd " + v.ToString("0") + ", V/S " + vz.ToString("0.0") + " against " + desired_vspeed.ToString("0.0") +
                            " commanded, AoA " + (imodel.AoA(0) * Rad2Deg).ToString("0.0") + " deg, above rwy " + height_above_runway.ToString("0") +
                            " m, " + MinSpeedLog() + ")");
                    }
                }
            }

            LowSpeed = !apr_speed_control && min_speed_valid && v < v_min * Margin;
            if (LowSpeed && !low_speed_warned)
            {
                low_speed_warned = true;
                MessageManager.post_status_message("APR: LOW SPEED - add power");
                Debug.Log(Tag + "low speed in " + state + ": " + v.ToString("0") + " m/s, V/S " + vz.ToString("0.0") + " m/s, above rwy " +
                    height_above_runway.ToString("0") + " m, " + MinSpeedLog());
            }

            bool at_limit = (min_speed_valid && v <= v_min) || SinkingAtStop;
            if (LowGoAroundArmed && at_limit && vz < desired_vspeed - LowSinkMargin)
                sink_time += dt;
            else
                sink_time = 0.0;
            if (sink_time >= LowSinkTime)
            {
                Debug.Log(Tag + "sinking at the lift limit: spd " + v.ToString("0") + " m/s, V/S " + vz.ToString("0.0") + " against " +
                    desired_vspeed.ToString("0.0") + " commanded, pitch input " + cntrl.pitch.ToString("0.00") + ", " + MinSpeedLog());
                sink_time = 0.0;
                StartGoAround("sinking at the lift limit");
            }
        }

        #endregion

        #region GUI

        public bool DircGUI { get { return dir_c.IsShown(); } set { if (value) dir_c.ShowGUI(); else dir_c.UnShowGUI(); } }

        public bool PTCGUI { get { return thrust_c.IsShown(); } set { if (value) thrust_c.ShowGUI(); else thrust_c.UnShowGUI(); } }

        // Runs after GUILayout.Window has returned: a height reset made inside _drawGUI is overwritten
        // by the window's return value, so the window is shrunk here and IMGUI refits it next frame.
        protected override void OnGUICustom()
        {
            runway_list.OnGUI(window);
            autoland_window.OnGUI(window);
            gnd_window.OnGUI(window);
            if (!shrink_window)
                return;
            shrink_window = false;
            window.height = 0.0f;
        }

        public override void UnShowGUI()
        {
            base.UnShowGUI();
            runway_list.shown = false;
            autoland_window.shown = false;
            gnd_window.shown = false;
        }

        protected override void _drawGUI(int id)
        {
            close_button();
            GUILayout.BeginVertical();
            if (!NavBridge.Available)
                GUILayout.Label("NavInstruments not found", GUIStyles.labelStyleLeft);
            else
                DrawNavigation();
            GUILayout.Space(8.0f);
            DrawSettings();
            GUILayout.BeginHorizontal();
            autoland = GUILayout.Toggle(autoland, AutolandText(), GUIStyles.toggleButtonStyle);
            autoland_window.shown = GUILayout.Toggle(autoland_window.shown, "settings", GUIStyles.toggleButtonStyle, GUILayout.Width(70.0f));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GroundAssist = GUILayout.Toggle(ground_assist, GroundAssistText(), GUIStyles.toggleButtonStyle);
            gnd_window.shown = GUILayout.Toggle(gnd_window.shown, "settings", GUIStyles.toggleButtonStyle, GUILayout.Width(70.0f));
            GUILayout.EndHorizontal();
            bool was_advanced = show_advanced;
            show_advanced = GUILayout.Toggle(show_advanced, "Advanced", GUIStyles.toggleButtonStyle);
            if (show_advanced)
                DrawAdvanced();
            else if (was_advanced)
                shrink_window = true;
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        void DrawNavigation()
        {
            RunwayInfo rwy = NavBridge.SelectedRunway;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Runway", GUIStyles.labelStyleLeft, GUILayout.Width(55.0f));
            if (GUILayout.Button("<", GUIStyles.toggleButtonStyle, GUILayout.Width(25.0f)))
                NavBridge.StepRunway(-1);
            runway_list.shown = GUILayout.Toggle(runway_list.shown, rwy == null ? "no runway" : (rwy.isINSTarget ? "INS " : "") + rwy.shortID, GUIStyles.toggleButtonStyle, GUILayout.Width(90.0f));
            if (GUILayout.Button(">", GUIStyles.toggleButtonStyle, GUILayout.Width(25.0f)))
                NavBridge.StepRunway(1);
            GUILayout.EndHorizontal();
            if (rwy != null)
                GUILayout.Label("        hdg " + rwy.hdg.ToString("000") + "   elev " + rwy.altMSL.ToString("0") + " m   " + rwy.ident, GUIStyles.labelStyleLeft);

            GUILayout.BeginHorizontal();
            GUILayout.Label("GS", GUIStyles.labelStyleLeft, GUILayout.Width(55.0f));
            if (GUILayout.Button("<", GUIStyles.toggleButtonStyle, GUILayout.Width(25.0f)))
                NavBridge.StepGlideslope(-1);
            GUILayout.Label(nav.glideslope.ToString("0.0") + " deg", GUIStyles.labelStyleLeft, GUILayout.Width(90.0f));
            if (GUILayout.Button(">", GUIStyles.toggleButtonStyle, GUILayout.Width(25.0f)))
                NavBridge.StepGlideslope(1);
            GUILayout.EndHorizontal();

            GUILayout.Space(4.0f);
            Armed = GUILayout.Toggle(Armed, "APR  " + StateText(), GUIStyles.toggleButtonStyle);
            if (gate.Length > 0)
                GUILayout.Label(gate, GUIStyles.labelStyleLeft);

            if (nav.valid && rwy != null)
            {
                GUILayout.Label("DME " + (nav.dme / 1000.0).ToString("0.0") + " km   LOC " + nav.locDeviation.ToString("+0.0;-0.0") +
                    " deg   GS " + nav.gsDeviation.ToString("+0.00;-0.00") + " deg", GUIStyles.labelStyleLeft);
                DrawSpeed();
                GUILayout.Label("above rwy " + height_above_runway.ToString("0") + " m   throttle: " + ThrottleOwner(), GUIStyles.labelStyleLeft);
                GUILayout.Label("track " + track.ToString("000") + "   rwy " + nav.runwayHeading.ToString("000") + "   intercept " + intercept.ToString("+0;-0") +
                    " deg   xtk " + (Math.Abs(cross_track) / 1000.0).ToString("0.00") + (cross_track >= 0.0 ? " km R" : " km L"), GUIStyles.labelStyleLeft);
                if (state == ApproachState.Armed)
                {
                    double d = Math.Max(rwy.outerMarkerDist, min_final_dme);
                    GUILayout.Label("GS at " + (d / 1000.0).ToString("0.0") + " km: " + GlideslopeAltitude(rwy, d).ToString("0") + " m MSL   intercept hdg " +
                        Wrap360(nav.runwayHeading + (cross_track >= 0.0 ? -max_intercept_deg : max_intercept_deg)).ToString("000"), GUIStyles.labelStyleLeft);
                }
            }
            GUILayout.Label(FlyingText(), GUIStyles.labelStyleLeft);
            if (steering && PitchLimited)
                GUILayout.Label("PITCH LIMIT: elevator at its stop, raise speed at DH", RedLabel());
            if (steering && LowSpeed)
                GUILayout.Label("LOW SPEED: add power", RedLabel());
        }

        const float AdvicePeriod = 0.5f;    // s between two readings of the advised numbers shown in the window

        float advice_next;
        double shown_speed, shown_height;   // advised speed at DH and decision height, 0 = none

        /// <summary>
        /// The main settings. The two fields with an advised minimum show it ("min N") and turn red below
        /// it; "auto" replaces the speed at DH with the advised speed, once there is one.
        /// </summary>
        void DrawSettings()
        {
            DircGUI = GUILayout.Toggle(DircGUI, "Director controller GUI", GUIStyles.toggleButtonStyle);
            PTCGUI = GUILayout.Toggle(PTCGUI, "Thrust controller GUI", GUIStyles.toggleButtonStyle);
            // the rows must not change between the layout and the repaint of one frame
            if (Event.current.type == EventType.Layout && Time.realtimeSinceStartup >= advice_next)
            {
                advice_next = Time.realtimeSinceStartup + AdvicePeriod;
                shown_speed = Math.Round(AdvisedSpeed);
                shown_height = Math.Round(MinDecisionHeight());
            }

            bool low = shown_height > 0.0 && decision_height < shown_height;
            GUILayout.BeginHorizontal();
            GUILayout.Label("decision height (m)", GUIStyles.labelStyleLeft);
            if (shown_height > 0.0)
                GUILayout.Label("min " + shown_height.ToString("0"), GUIStyles.labelStyleLeft, GUILayout.ExpandWidth(false));
            decision_height = NumberField("decision height (m)", decision_height, "G4", low ? RedBox() : GUIStyles.textBoxStyle);
            GUILayout.EndHorizontal();

            DrawNumber("LOC capture (deg)", ref loc_capture_deg, "G3");
            DrawNumber("GS capture (deg)", ref gs_capture_deg, "G3");
            DrawNumber("min final DME (m)", ref min_final_dme, "G5");
            apr_speed_control = GUILayout.Toggle(apr_speed_control, "APR speed control", GUIStyles.toggleButtonStyle);

            bool advised = shown_speed > 0.0;
            low = advised && !vref_auto && vref < shown_speed;
            GUILayout.BeginHorizontal();
            GUILayout.Label("speed at DH (m/s)", GUIStyles.labelStyleLeft);
            if (advised && !vref_auto)
                GUILayout.Label("min " + shown_speed.ToString("0"), GUIStyles.labelStyleLeft, GUILayout.ExpandWidth(false));
            vref_auto = GUILayout.Toggle(vref_auto, "auto", GUIStyles.toggleButtonStyle, GUILayout.Width(40.0f));
            if (vref_auto && advised)
            {
                GUI.enabled = false;
                GUILayout.TextField(shown_speed.ToString("0"), GUIStyles.textBoxStyle);
                GUI.enabled = true;
            }
            else
                vref = NumberField("speed at DH (m/s)", vref, "G4", low ? RedBox() : GUIStyles.textBoxStyle);
            GUILayout.EndHorizontal();

            handover_master_off = GUILayout.Toggle(handover_master_off, "Minimums: master off (else FBW)", GUIStyles.toggleButtonStyle);
        }

        static GUIStyle red_box;

        static GUIStyle RedBox()
        {
            if (red_box == null)
            {
                red_box = new GUIStyle(GUIStyles.textBoxStyle);
                red_box.normal.textColor = red_box.hover.textColor = red_box.focused.textColor = Color.red;
            }
            return red_box;
        }

        static GUIStyle RedLabel()
        {
            if (red_label == null)
            {
                red_label = new GUIStyle(GUIStyles.labelStyleLeft);
                red_label.normal.textColor = Color.red;
            }
            return red_label;
        }

        string StateText()
        {
            switch (state)
            {
                case ApproachState.Armed: return "ARMED";
                case ApproachState.Localizer: return "LOC captured - GS armed";
                case ApproachState.Glideslope: return "LOC + GS captured";
                case ApproachState.Final: return "FINAL - " + (flare ? "flare armed" : "no flare");
                case ApproachState.Flare: return "FLARE";
                case ApproachState.Touchdown: return "TOUCHDOWN";
                case ApproachState.Rollout: return "ROLLOUT";
                case ApproachState.GoAround: return "GO AROUND";
                case ApproachState.Minimums: return "MINIMUMS";
                default: return "off";
            }
        }

        internal string AutolandText()
        {
            if (!autoland)
                return "Autoland off";
            return flare ? "Autoland: Air Force style" : "Autoland: Navy style";
        }

        internal string GroundAssistText()
        {
            return ground_assist ? "Ground assist: " + gnd.PhaseText() : "Ground assist off";
        }

        string FlyingText()
        {
            if (!steering)
                return (cruise.Active ? cruise.ModuleName : fbw.Active ? fbw.ModuleName : "pilot") + " flies" +
                    (ActiveLine != null ? ", GND " + gnd.PhaseText() : "");
            if (state == ApproachState.Rollout)
                return "rollout: xtk " + LateralCrossTrack.ToString("+0.0;-0.0") + " m   hdg " + LateralHeadingError.ToString("+0.0;-0.0") + " deg";
            if (state == ApproachState.Touchdown)
                return on_wheels ? "on the wheels, " + GroundText() : "bounce, " + GroundText();
            if (state == ApproachState.Localizer)
                return "APR flies: hdg " + desired_heading.ToString("000") + "   hold " + hold_altitude.ToString("0") + " m   V/S " + desired_vspeed.ToString("+0.0;-0.0");
            return "APR flies: hdg " + desired_heading.ToString("000") + "   V/S " + desired_vspeed.ToString("+0.0;-0.0") + " m/s";
        }

        static GUIStyle red_label;

        /// <summary>Current and suggested speed, shown whether or not APR flies the throttle; red above Mach 1.</summary>
        void DrawSpeed()
        {
            double spd = vessel.srfSpeed;
            if (vessel.mach > 1.0)
            {
                if (red_label == null)
                {
                    red_label = new GUIStyle(GUIStyles.labelStyleLeft);
                    red_label.normal.textColor = Color.red;
                }
                GUILayout.Label("spd " + spd.ToString("0") + " m/s   M " + vessel.mach.ToString("0.00") + "   slow down", red_label);
                return;
            }
            double target = TargetSpeed();
            double error = spd - target;
            string text = Math.Abs(error) <= 3.0 ? "on speed" : error.ToString("+0;-0") + (error > 0.0 ? " fast" : " slow");
            GUILayout.Label("spd " + spd.ToString("0") + " m/s   target " + target.ToString("0") + " m/s" +
                (TargetAtMinSpeed(target) ? " (min speed)   " : "   ") + text, GUIStyles.labelStyleLeft);
        }

        string ThrottleOwner()
        {
            if (steering)
                return apr_speed_control || state == ApproachState.GoAround ? "APR" : "pilot";
            return thrust_c.Active && thrust_c.spd_control_enabled ? "AA" : "pilot";
        }

        void DrawAdvanced()
        {
            DrawNumber("max intercept (deg)", ref max_intercept_deg, "G3");
            DrawNumber("lateral time const (s)", ref tau_lat, "G3");
            DrawNumber("lookahead min (m)", ref lookahead_min, "G4");
            DrawNumber("lookahead max (m)", ref lookahead_max, "G4");
            DrawNumber("height gain (1/s)", ref height_gain, "G3");
            DrawNumber("V/S gain (1/s)", ref vspeed_gain, "G3");
            DrawNumber("FPA margin (deg)", ref fpa_margin, "G3");
            DrawNumber("director strength mult", ref strength_mult, "G3");
            allow_gs_from_above = GUILayout.Toggle(allow_gs_from_above, "Allow GS capture from above", GUIStyles.toggleButtonStyle);
            use_radar_dh = GUILayout.Toggle(use_radar_dh, "Decision height on radar altitude", GUIStyles.toggleButtonStyle);
            DrawNumber("GS capture speed margin (%)", ref gs_speed_margin, "G3");
            DrawNumber("speed envelope decel (m/s2)", ref speed_decel, "G3");
            DrawNumber("min speed margin (%)", ref min_speed_margin, "G3");
            DrawNumber("pitch reserve (%), 0 = off", ref pitch_reserve, "G3");
            min_speed_protect = GUILayout.Toggle(min_speed_protect, min_speed_protect ? "Min speed protection: on" :
                "Min speed protection: off (advice only)", GUIStyles.toggleButtonStyle);
            low_go_around = GUILayout.Toggle(low_go_around, low_go_around ? "Sink near the ground: go around" :
                "Sink near the ground: hold altitude", GUIStyles.toggleButtonStyle);
            telemetry = GUILayout.Toggle(telemetry, telemetry ? "Telemetry: on (KSP.log and screen)" : "Telemetry: off", GUIStyles.toggleButtonStyle);
        }

        /// <summary>A label and its number field. The key names the field when two on screen share a label.</summary>
        internal static void DrawNumber(string label, ref double value, string format, string key = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUIStyles.labelStyleLeft);
            value = NumberField(key ?? label, value, format, GUIStyles.textBoxStyle);
            GUILayout.EndHorizontal();
        }

        // The field being typed in keeps its text from one frame to the next: printed again from the number,
        // "0." would lose its point before the next digit. One field is edited at a time.
        static string edit_key = "", edit_text = "";
        static double edit_value;
        static int edit_frame;

        /// <summary>Number field under a key unique among the fields on screen; returns the number, changed or not.</summary>
        internal static double NumberField(string key, double value, string format, GUIStyle style)
        {
            string name = "apr number " + key;
            bool focused = GUI.GetNameOfFocusedControl() == name;
            if (focused)
            {
                // just focused, or the number changed behind the field (a button, another window): start from the number
                if (edit_key != key || Time.frameCount - edit_frame > 1 || value != edit_value)
                    edit_text = value.ToString(format);
                edit_key = key;
                edit_value = value;
                edit_frame = Time.frameCount;
            }
            string shown = focused ? edit_text : value.ToString(format);
            GUI.SetNextControlName(name);
            string text = GUILayout.TextField(shown, style);
            if (!focused || text == shown)
                return value;
            edit_text = text;
            double parsed;
            if (double.TryParse(text, out parsed))
                value = edit_value = parsed;
            return value;
        }

        #endregion
    }
}
