using System;
using AtmosphereAutopilot;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Ground assist (GND): on the wheels, where Fly-By-Wire and Cruise Flight command nothing, it keeps
    /// the aircraft on a line with rudder and wheel steering and the wings level. It engages by itself on
    /// a take-off run (throttle lever) and on a landing roll, never while taxiing; pitch stays with the
    /// pilot, and so do the brakes unless its autobrake is switched on (landing roll, rejected take-off).
    /// Called for the active vessel after AtmosphereAutopilot has written its commands.
    /// </summary>
    internal sealed class GroundAssist
    {
        public enum Phase { Idle, Takeoff, LandingRoll }

        const string Tag = "[ApproachAutopilot] GND ";
        const double FlownTime = 2.0;           // s in the air before a landing roll may engage, and before an engagement lapses
        const double HeadingSpeed = 5.0;        // m/s below which the nose, not the ground track, gives the direction of a hold
        const double LetGoError = 45.0;         // deg off the line at which the assist lets go
        const double BrakeDelay = 0.5;          // s with both ends of the gear down before the autobrake starts
        const double Rad2Deg = 180.0 / Math.PI;

        readonly ApproachController apr;
        readonly Vessel vessel;
        readonly WheelContact wheels = new WheelContact();

        public Phase phase = Phase.Idle;
        public RunwayTrack line;

        bool has_flown;         // in the air long enough since the last time it was slow on the ground
        bool manual;            // engaged by the hotkey with the throttle still low: stays until the throttle comes up
        bool refused;           // nothing to track here, or the aircraft got away: do not try again every frame
        bool pilot_steering, limit_warned;
        bool braking;           // the autobrake is working for this roll
        bool rejected;          // this roll is a rejected take-off: it brakes harder
        double air_time, down_time, off_time;

        public GroundAssist(ApproachController controller, Vessel v)
        {
            apr = controller;
            vessel = v;
        }

        public void Update(FlightCtrlState cntrl)
        {
            if (vessel.packed)
                return;
            double dt = TimeWarp.fixedDeltaTime;
            if (!vessel.LandedOrSplashed)
            {
                StopBraking("airborne");
                air_time += dt;
                if (air_time >= FlownTime)
                {
                    has_flown = true;
                    if (phase != Phase.Idle)
                        Release(null, "airborne");
                }
                // whoever flies, the laws need the authorities of the last frame in the air
                if (apr.MasterOn && !apr.Active)
                    apr.RecordFlight(cntrl);
                return;
            }
            if (air_time >= FlownTime)
                apr.SaveAuthorities();
            air_time = 0.0;

            wheels.Update(vessel);
            double speed = vessel.srfSpeed;
            // a hop with the vessel still counted as landed: the line stays, as it does in the air
            bool on_wheels = wheels.OnWheels(vessel);
            off_time = on_wheels ? 0.0 : off_time + dt;
            bool hop = !on_wheels && phase != Phase.Idle && off_time < FlownTime;
            if (!apr.ground_assist || !apr.MasterOn || apr.Active || (!on_wheels && !hop))
            {
                if (phase != Phase.Idle)
                    Release(null, !apr.ground_assist ? "switched off" : !apr.MasterOn ? "autopilot master off" : apr.Active ? "APR flies" : "off the wheels");
                if (speed < apr.taxi_speed)
                    has_flown = false;
                return;
            }

            bool throttle_high = cntrl.mainThrottle > apr.gnd_throttle / 100.0;
            if (throttle_high)
                manual = false;
            switch (phase)
            {
                case Phase.Idle:
                    bool takeoff = throttle_high && (!apr.gnd_speed_gate || speed >= apr.gnd_takeoff_speed);
                    bool rolling = has_flown && speed >= apr.taxi_speed;
                    if (!takeoff && !rolling)
                        refused = false;
                    else if (!refused)
                        Engage(takeoff ? Phase.Takeoff : Phase.LandingRoll, cntrl, false);
                    break;

                case Phase.Takeoff:
                    if (throttle_high || manual)
                        break;
                    if (speed >= apr.taxi_speed)
                    {
                        phase = Phase.LandingRoll;
                        rejected = true;
                        Debug.Log(Tag + "throttle back at " + speed.ToString("0") + " m/s: rejected take-off, the line stays");
                    }
                    else
                        Release("GND: released", "throttle back below taxi speed");
                    break;

                case Phase.LandingRoll:
                    if (throttle_high)
                    {
                        phase = Phase.Takeoff;
                        rejected = false;
                        Debug.Log(Tag + "throttle up at " + speed.ToString("0") + " m/s: take-off, the line stays");
                    }
                    else if (speed < apr.taxi_speed)
                        Release("GND: released", "taxi speed");
                    break;
            }
            if (speed < apr.taxi_speed)
                has_flown = false;
            if (phase == Phase.Idle)
                return;

            // rudder or steering released by the pilot: a hold starts again from where the aircraft points
            bool steering = GroundLaws.PilotSteering(cntrl);
            if (pilot_steering && !steering && !line.is_runway)
            {
                line = RunwayTrack.Here(vessel, Direction());
                Debug.Log(Tag + "pilot released the steering: " + line.Label);
            }
            pilot_steering = steering;

            bool all = on_wheels && wheels.AllDown(vessel);
            apr.LateralControl(cntrl, line, all, true, true);

            // landing roll or rejected take-off: the throttle is back, so the brakes may come on
            down_time = all ? down_time + dt : 0.0;
            if (apr.gnd_autobrake && apr.autobrake_decel > 0.0 && phase == Phase.LandingRoll)
            {
                if (braking || down_time >= BrakeDelay)
                {
                    braking = true;
                    apr.Brake(all, rejected, false, "GND");
                }
            }
            else
                StopBraking(phase == Phase.Takeoff ? "throttle up" : "autobrake off");
            if (!steering && Math.Abs(apr.LateralHeadingError) > LetGoError)
            {
                // no new line until the throttle is back, or by the hotkey
                Release("GND: released", "heading " + apr.LateralHeadingError.ToString("+0;-0") + " deg off the line");
                refused = true;
                return;
            }
            if (apr.Ground.SteeringLimited && !limit_warned)
            {
                limit_warned = true;
                MessageManager.post_status_message("GND: steering limit");
                Debug.Log(Tag + "steering limit: rudder " + cntrl.yaw.ToString("+0.00;-0.00") + ", steering " + cntrl.wheelSteer.ToString("+0.00;-0.00") +
                    ", heading error " + apr.LateralHeadingError.ToString("+0.0;-0.0") + " deg, cross-track " + apr.LateralCrossTrack.ToString("+0.0;-0.0") +
                    " m, spd " + speed.ToString("0") + " m/s");
            }
        }

        /// <summary>Hotkey: engage now on the runway under the wheels, or on a line through here; again during a run, realign.</summary>
        public void TrackHere()
        {
            if (!apr.ground_assist)
            {
                MessageManager.post_status_message("Ground assist is off");
                return;
            }
            if (!apr.MasterOn || apr.Active)
            {
                MessageManager.post_status_message(apr.Active ? "GND: APR is flying" : "GND: autopilot master is off");
                return;
            }
            wheels.Update(vessel);
            if (!vessel.LandedOrSplashed || !wheels.OnWheels(vessel))
            {
                MessageManager.post_status_message("GND: not on the wheels");
                return;
            }
            FlightCtrlState cntrl = vessel.ctrlState;
            bool throttle_high = cntrl.mainThrottle > apr.gnd_throttle / 100.0;
            bool rolling = has_flown && vessel.srfSpeed >= apr.taxi_speed && !throttle_high;
            Engage(rolling ? Phase.LandingRoll : Phase.Takeoff, cntrl, true);
        }

        /// <summary>The switch went off.</summary>
        public void SwitchOff()
        {
            if (phase != Phase.Idle)
                Release(null, "switched off");
        }

        /// <summary>The player switched to another vessel: nobody would call Update to let the brakes go.</summary>
        public void VesselLeft()
        {
            if (phase != Phase.Idle)
                Release(null, "vessel switch");
        }

        void StopBraking(string reason)
        {
            if (!braking)
                return;
            braking = false;
            apr.brakes.Release(false, reason);
        }

        void Engage(Phase next, FlightCtrlState cntrl, bool by_key)
        {
            double heading = ApproachController.HeadingOf(vessel);
            RunwayTrack t = RunwayTrack.Recognize(vessel, heading);
            if (t == null && (apr.gnd_off_runway || by_key))
                t = RunwayTrack.Here(vessel, Direction());
            if (t == null)
            {
                refused = true;
                Debug.Log(Tag + "no runway here and track hold is off: no assist");
                return;
            }
            bool throttle_high = cntrl.mainThrottle > apr.gnd_throttle / 100.0;
            line = t;
            phase = next;
            manual = by_key && next == Phase.Takeoff && !throttle_high;
            pilot_steering = false;
            limit_warned = false;
            rejected = false;
            down_time = 0.0;
            apr.SetGroundTuning();
            apr.Ground.BeginLateral(cntrl);
            double xtk, along, course;
            line.Measure(vessel, out xtk, out along, out course);
            MessageManager.post_status_message("GND: " + line.Label);
            Debug.Log(Tag + (next == Phase.Takeoff ? "take-off" : "landing roll") + (by_key ? " (hotkey)" : "") + ": " + line.Label +
                ", cross-track " + xtk.ToString("+0.0;-0.0") + " m, heading " + ApproachController.Wrap180(heading - course).ToString("+0.0;-0.0") +
                " deg off, spd " + vessel.srfSpeed.ToString("0.0") + " m/s, throttle " + (cntrl.mainThrottle * 100.0f).ToString("0") +
                "%, rudder authority " + (apr.Ground.YawPerQ * 1e4).ToString("0.00") + "e-4 per q at Mach 0 (" + apr.Ground.YawPerQSource +
                "), " + wheels.Layout());
        }

        void Release(string message, string reason)
        {
            Debug.Log(Tag + "released (" + reason + ") at " + vessel.srfSpeed.ToString("0.0") + " m/s" +
                (line != null ? ", cross-track " + apr.LateralCrossTrack.ToString("+0.0;-0.0") + " m" : ""));
            StopBraking(reason);
            phase = Phase.Idle;
            line = null;
            manual = false;
            if (message != null)
                MessageManager.post_status_message(message);
        }

        /// <summary>Direction of a new hold: where the nose points when slow, the ground track when rolling.</summary>
        double Direction()
        {
            if (vessel.srfSpeed < HeadingSpeed)
                return ApproachController.HeadingOf(vessel);
            Vector3d up = FlightGlobals.getUpAxis(vessel.mainBody, vessel.vesselTransform.position);
            Vector3d hv = Vector3d.Exclude(up, vessel.srf_velocity);
            return ApproachController.Wrap360(Math.Atan2(Vector3d.Dot(hv, vessel.east), Vector3d.Dot(hv, vessel.north)) * Rad2Deg);
        }

        public string PhaseText()
        {
            switch (phase)
            {
                case Phase.Takeoff: return manual ? "armed" : "takeoff";
                case Phase.LandingRoll: return "landing roll";
                default: return "idle";
            }
        }

        public string StatusText()
        {
            if (phase == Phase.Idle || line == null)
                return "idle" + (has_flown ? "" : " (waiting for the throttle)");
            return PhaseText() + ": " + line.Label + "   xtk " + apr.LateralCrossTrack.ToString("+0.0;-0.0") + " m   hdg " +
                apr.LateralHeadingError.ToString("+0.0;-0.0") + " deg";
        }

        /// <summary>Second status line of the window: what the autobrake is doing, empty when it is not working.</summary>
        public string BrakeText() { return braking ? apr.brakes.Text() : ""; }
    }
}
