using System;
using System.Collections.Generic;
using AtmosphereAutopilot;
using ModuleWheels;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Which landing gear wheels of a vessel touch the ground, read from the stock wheel modules
    /// (landing legs excluded), split in the group ahead of the centre of mass and the one behind.
    /// A vessel without stock wheels has Count 0: the caller then falls back on the vessel's own landed flag.
    /// </summary>
    internal sealed class WheelContact
    {
        readonly List<ModuleWheelBase> wheels = new List<ModuleWheelBase>();
        Guid vessel_id;
        int part_count = -1;

        public int Count { get { return wheels.Count; } }
        public int Grounded { get; private set; }
        public int FrontCount { get; private set; }
        public int RearCount { get; private set; }
        public int FrontGrounded { get; private set; }
        public int RearGrounded { get; private set; }
        public double FrontPos { get; private set; }    // m ahead of the centre of mass, mean of the group
        public double RearPos { get; private set; }

        public void Update(Vessel v)
        {
            if (v.id != vessel_id || v.parts.Count != part_count)
            {
                vessel_id = v.id;
                part_count = v.parts.Count;
                wheels.Clear();
                foreach (ModuleWheelBase w in v.FindPartModulesImplementing<ModuleWheelBase>())
                    if (w.wheelType != WheelType.LEG)
                        wheels.Add(w);
            }
            Vector3d com = v.CoMD;
            Vector3d nose = v.ReferenceTransform.up;
            int n = 0, front = 0, rear = 0, front_down = 0, rear_down = 0;
            double front_sum = 0.0, rear_sum = 0.0;
            for (int i = 0; i < wheels.Count; i++)
            {
                ModuleWheelBase w = wheels[i];
                if (w == null || w.part == null)
                    continue;
                Transform t = w.wheelColliderHost != null ? w.wheelColliderHost : w.part.transform;
                double x = Vector3d.Dot((Vector3d)t.position - com, nose);
                bool down = w.isGrounded;
                if (down)
                    n++;
                if (x >= 0.0)
                {
                    front++;
                    front_sum += x;
                    if (down)
                        front_down++;
                }
                else
                {
                    rear++;
                    rear_sum += x;
                    if (down)
                        rear_down++;
                }
            }
            Grounded = n;
            FrontCount = front;
            RearCount = rear;
            FrontGrounded = front_down;
            RearGrounded = rear_down;
            FrontPos = front > 0 ? front_sum / front : 0.0;
            RearPos = rear > 0 ? rear_sum / rear : 0.0;
        }

        /// <summary>On its wheels, or simply landed when the vessel has no stock wheels.</summary>
        public bool OnWheels(Vessel v) { return Count > 0 ? Grounded > 0 : v.LandedOrSplashed; }

        /// <summary>
        /// Nose (or tail) wheel and main gear both on the ground: a wheel down in each group, so that a
        /// spare wheel that never touches does not count. With one group only, every wheel.
        /// </summary>
        public bool BothEnds
        {
            get { return FrontCount > 0 && RearCount > 0 ? FrontGrounded > 0 && RearGrounded > 0 : Count > 0 && Grounded == Count; }
        }

        /// <summary>Both ends of the gear on the ground; without stock wheels, landed.</summary>
        public bool AllDown(Vessel v) { return Count > 0 ? BothEnds : v.LandedOrSplashed; }

        /// <summary>Which wheels steer and which have brakes, by group, for the log.</summary>
        public string Controls(Vessel v)
        {
            if (Count == 0)
                return "no stock wheels";
            Vector3d com = v.CoMD;
            Vector3d nose = v.ReferenceTransform.up;
            int steer_front = 0, steer_rear = 0, brake_front = 0, brake_rear = 0;
            for (int i = 0; i < wheels.Count; i++)
            {
                ModuleWheelBase w = wheels[i];
                if (w == null || w.part == null)
                    continue;
                Transform t = w.wheelColliderHost != null ? w.wheelColliderHost : w.part.transform;
                bool front = Vector3d.Dot((Vector3d)t.position - com, nose) >= 0.0;
                ModuleWheelSteering steering = w.part.FindModuleImplementing<ModuleWheelSteering>();
                if (steering != null && steering.steeringEnabled)
                {
                    if (front) steer_front++; else steer_rear++;
                }
                if (w.part.FindModuleImplementing<ModuleWheelBrakes>() != null)
                {
                    if (front) brake_front++; else brake_rear++;
                }
            }
            return "steering f" + steer_front + "/" + FrontCount + " r" + steer_rear + "/" + RearCount +
                ", brakes f" + brake_front + "/" + FrontCount + " r" + brake_rear + "/" + RearCount;
        }

        /// <summary>
        /// Gear layout for the log: where the two groups sit and how the weight splits between them when
        /// parked. The group that carries most of it is the main gear: behind the centre of mass on a
        /// tricycle, ahead of it on a taildragger.
        /// </summary>
        public string Layout()
        {
            if (Count == 0)
                return "no stock wheels";
            if (FrontCount == 0 || RearCount == 0)
                return Count + " wheel(s), all " + (FrontCount > 0 ? "ahead of the CoM (" + FrontPos.ToString("+0.00") :
                    "behind the CoM (" + RearPos.ToString("0.00")) + " m)";
            double span = FrontPos - RearPos;
            double front_share = span > 0.01 ? -RearPos / span : 0.5;
            bool taildragger = front_share > 0.5;
            return (taildragger ? "taildragger" : "tricycle") + ": " + FrontCount + " ahead of the CoM (" + FrontPos.ToString("+0.00") +
                " m), " + RearCount + " behind (" + RearPos.ToString("0.00") + " m), " +
                (100.0 * (taildragger ? front_share : 1.0 - front_share)).ToString("0") + "% of the weight on the " +
                (taildragger ? "front" : "rear") + " group";
        }
    }

    /// <summary>
    /// Control laws for an aircraft rolling on its wheels, where AtmosphereAutopilot commands nothing:
    /// the elevator starts from the trim it had in flight and lets the nose down at a set rate, never
    /// holding it up harder than that trim (a nose thrown back up at landing speed flies again); the
    /// ailerons keep the wings level; rudder and wheel steering hold a heading. Kept apart from the
    /// approach state machine: the caller feeds the attitude and the control state every physics frame.
    /// </summary>
    internal sealed class GroundLaws
    {
        const double Deg2Rad = Math.PI / 180.0;
        const double Rad2Deg = 180.0 / Math.PI;

        const int RingSize = 64;
        const double TrimWindow = 0.5;          // s of flight command averaged into the starting elevator
        const double TrimSkip = 0.06;           // s before the contact left out: the impact is already in them
        const double FadeMinSpan = 0.5;         // deg of nose to lower below which the trim is dropped at once
        const double DerotationDelay = 0.3;     // s on the wheels before the nose starts down
        const double NoseDownMargin = 0.5;      // deg above the parked pitch that counts as nose down
        const double NoseDownTime = 0.3;        // s
        const double NoseDownTimeout = 0.5;     // s since every wheel first touched: nose down whatever it does next
        const double SteadyRate = 0.5;          // deg/s, pitch rate of a nose that has stopped
        const double SteadyTime = 1.0;          // s
        const double RestMargin = 2.0;          // deg above the parked pitch where a stopped nose is still down
        const double InputStop = 0.99;          // |input| counted as the control at its stop
        const double MinDynPressure = 60.0;     // below this AtmosphereAutopilot's aero model is void
        const double MinAuthority = 1e-4;       // same threshold AtmosphereAutopilot uses
        const double MaxScale = 1.25;
        const double MaxInputRate = 4.0;        // control units per second
        const double FadeTime = 2.0;            // s, fallback: starting elevator faded out
        const double FallbackRateGain = 1.0;    // fallback: control units per rad/s of pitch rate
        const double LearnDynPressure = 1000.0; // flight frames above this teach the rudder authority
        const double LearnRate = 0.02;          // per frame, low-pass on that authority
        const double MinYawAuthority = 0.25;    // rad/s2 per unit of rudder: caps the rudder gain at low speed
        const double MinYawPerQ = 2e-5;
        const double MaxYawPerQ = 2e-3;
        const double LimitTime = 1.0;           // s at the stops before the steering counts as limited
        const double MinRollAuthority = 1.0;    // rad/s2 per unit of aileron: caps the aileron gain at low speed
        const double IntegralBand = 2.0 * Deg2Rad;  // heading error inside which the rudder integral works
        const double IntegralLimit = 3.0 * Deg2Rad; // it may add what this much heading error would
        const double IntegralLeak = 2.0;        // s, how fast it empties when it may not work

        // tuning, set by the owner
        public double kp = 4.0;                 // 1/s2
        public double kd = 4.0;                 // 1/s
        public double ki = 0.0;                 // 1/s3
        public double derotation_rate = 2.0;    // deg/s
        public double damp_margin = 0.3;        // control units the pitch damping may add above the trim
        public double ground_pitch;             // deg, pitch when parked on all wheels
        public bool ground_pitch_known;
        public double ky = 4.0;                 // 1/s2, rudder on the heading error
        public double kr = 4.0;                 // 1/s, rudder on the yaw rate
        public double kws = 6.0;                // steering units per rad of heading error
        public double kwr = 0.0;                // steering units per rad/s of yaw rate
        public double ws_speed = 20.0;          // m/s above which the steering authority fades
        public double yaw_per_q_default = 1.5e-4;
        public double yaw_per_q_saved;          // learnt on an earlier flight of this craft, 0 = none
        public double roll_per_q_saved;         // the same for the ailerons
        public double ki_yaw = 0.5;             // 1/s3, slow rudder integral on the heading error, 0 = off
        public double lat_acc = 1.5;            // m/s2, most sideways acceleration a heading correction asks for
        public bool limit_pilot_steer = true;   // the pilot's wheel steering fades with the speed like the law's own

        // last frame flown in the air
        readonly float[] ring = new float[RingSize];
        int ring_head, ring_count;
        float flight_pitch_cmd, flight_roll_cmd;
        double pitch_authority, roll_authority, flight_dyn_pressure;
        double yaw_per_q_flight, roll_per_q_flight;

        // on the ground
        double trim, trim_dyn_pressure, begin_pitch, integral, contact_time, ground_time, lower_time, down_time, steady_time, all_time;
        bool trim_set, all_touched;
        float pitch_out, roll_out, yaw_out, steer_out;
        double limit_time, yaw_integral;

        public double PitchRef { get; private set; }
        public double Trim { get { return trim; } }
        public double Feedforward { get; private set; }
        public bool ModelValid { get; private set; }
        public bool NoseDown { get { return down_time >= NoseDownTime || steady_time >= SteadyTime || all_time >= NoseDownTimeout; } }
        /// <summary>Nose down called because the nose stopped moving, not because it reached the parked pitch.</summary>
        public bool NoseStopped { get { return down_time < NoseDownTime && all_time < NoseDownTimeout && steady_time >= SteadyTime; } }
        /// <summary>Nose down called on time: every wheel has touched, the nose may still be bouncing.</summary>
        public bool NoseTimedOut { get { return down_time < NoseDownTime && all_time >= NoseDownTimeout; } }
        public bool Lowering { get { return contact_time >= DerotationDelay; } }
        public double SteerLimit { get; private set; }
        public double YawIntegral { get { return yaw_integral; } }
        public bool SteeringLimited { get { return limit_time >= LimitTime; } }

        /// <summary>Rudder authority learnt on this flight, rad/s2 per unit of input and of dynamic pressure; 0 = none yet.</summary>
        public double YawPerQFlight { get { return yaw_per_q_flight; } }

        /// <summary>Rudder authority in use: this flight's, else the craft's saved one, else the default.</summary>
        public double YawPerQ
        {
            get
            {
                double k = yaw_per_q_flight > 0.0 ? yaw_per_q_flight : yaw_per_q_saved > 0.0 ? yaw_per_q_saved : yaw_per_q_default;
                return Math.Max(MinYawPerQ, Math.Min(MaxYawPerQ, k));
            }
        }

        public string YawPerQSource { get { return yaw_per_q_flight > 0.0 ? "this flight" : yaw_per_q_saved > 0.0 ? "saved" : "default"; } }

        /// <summary>Aileron authority learnt on this flight, per unit of input and of dynamic pressure; 0 = none yet.</summary>
        public double RollPerQFlight { get { return roll_per_q_flight; } }

        /// <summary>Aileron authority for a craft that has not flown since it was loaded: this flight's, else the saved one, else 0.</summary>
        public double RollPerQ { get { return roll_per_q_flight > 0.0 ? roll_per_q_flight : Math.Max(roll_per_q_saved, 0.0); } }

        /// <summary>New approach: the next contact measures the trim again.</summary>
        public void Reset()
        {
            ring_head = ring_count = 0;
            trim_set = false;
        }

        /// <summary>
        /// Called every frame an autopilot flies in the air, after it wrote its commands: authorities
        /// are rad/s2 of angular acceleration per unit of control input, positive like the input. Here and
        /// below dyn_pressure is the one the wings feel (the owner's LiftPressure): the authorities per
        /// unit of it hold at any speed.
        /// </summary>
        public void RecordFlight(FlightCtrlState cntrl, double pitch_auth, double roll_auth, double yaw_auth, double dyn_pressure)
        {
            ring[ring_head] = cntrl.pitch;
            ring_head = (ring_head + 1) % RingSize;
            ring_count = Math.Min(ring_count + 1, RingSize);
            flight_pitch_cmd = cntrl.pitch;
            flight_roll_cmd = cntrl.roll;
            pitch_authority = pitch_auth;
            roll_authority = roll_auth;
            flight_dyn_pressure = dyn_pressure;
            if (dyn_pressure >= LearnDynPressure && yaw_auth >= MinAuthority)
            {
                double k = yaw_auth / dyn_pressure;
                yaw_per_q_flight = yaw_per_q_flight > 0.0 ? yaw_per_q_flight + LearnRate * (k - yaw_per_q_flight) : k;
            }
            if (dyn_pressure >= LearnDynPressure && roll_auth >= MinAuthority)
            {
                double k = roll_auth / dyn_pressure;
                roll_per_q_flight = roll_per_q_flight > 0.0 ? roll_per_q_flight + LearnRate * (k - roll_per_q_flight) : k;
            }
        }

        /// <summary>
        /// Contact: the laws start from the attitude of that moment. The trim is the flight command averaged
        /// before the first contact of the approach; later contacts (after a bounce) keep it.
        /// </summary>
        public void Begin(double pitch_deg, double dt)
        {
            if (!trim_set)
            {
                dt = Math.Max(dt, 0.001);
                int skip = Math.Min((int)Math.Round(TrimSkip / dt), Math.Max(ring_count - 1, 0));
                int n = Math.Min(ring_count - skip, Math.Max(1, (int)Math.Round(TrimWindow / dt)));
                double sum = 0.0;
                for (int i = 1; i <= n; i++)
                    sum += ring[(ring_head - skip - i + 2 * RingSize) % RingSize];
                trim = n > 0 ? sum / n : 0.0;
                trim_dyn_pressure = flight_dyn_pressure;
                trim_set = true;
            }
            pitch_out = (float)trim;
            roll_out = ring_count > 0 ? flight_roll_cmd : 0.0f;
            yaw_out = steer_out = 0.0f;
            PitchRef = begin_pitch = pitch_deg;
            integral = contact_time = ground_time = lower_time = down_time = steady_time = all_time = limit_time = yaw_integral = 0.0;
            all_touched = false;
        }

        /// <summary>Roll, rudder and steering start from what the controls are doing now.</summary>
        public void BeginLateral(FlightCtrlState cntrl)
        {
            roll_out = cntrl.roll;
            yaw_out = cntrl.yaw;
            steer_out = cntrl.wheelSteer;
            limit_time = yaw_integral = 0.0;
        }

        /// <summary>
        /// Writes pitch and roll. Angles in degrees (pitch + = nose up, roll + = right wing down), rates in
        /// rad/s with the same signs. An axis the pilot is deflecting is left alone for that frame.
        /// all_wheels: every wheel is on the ground.
        /// </summary>
        public void Apply(FlightCtrlState cntrl, double pitch, double pitch_rate, double roll, double roll_rate,
            double dyn_pressure, bool on_wheels, bool all_wheels, double dt)
        {
            ground_time += dt;
            contact_time = on_wheels ? contact_time + dt : 0.0;
            if (all_wheels)
                all_touched = true;
            if (all_touched)
                all_time += dt;
            bool lowering = contact_time >= DerotationDelay;
            if (lowering)
            {
                lower_time += dt;
                double step = Math.Max(derotation_rate, 0.0) * dt;
                if (!ground_pitch_known)
                    PitchRef -= step;
                else if (PitchRef > ground_pitch)
                    PitchRef = Math.Max(PitchRef - step, ground_pitch);
                else
                    PitchRef = Math.Min(PitchRef + step, ground_pitch);
            }
            // a nose that comes down by itself takes the reference with it: it is never pulled back up
            if (pitch < PitchRef)
                PitchRef = ground_pitch_known ? Math.Max(pitch, Math.Min(PitchRef, ground_pitch)) : pitch;

            bool aero = flight_dyn_pressure >= MinDynPressure && dyn_pressure >= MinDynPressure;
            double scale = aero ? Math.Min(dyn_pressure / flight_dyn_pressure, MaxScale) : 0.0;
            double trim_scale = aero && trim_dyn_pressure >= MinDynPressure ? Math.Min(dyn_pressure / trim_dyn_pressure, MaxScale) : 0.0;

            // the trim goes with the nose: all of it at the contact pitch, none at the parked pitch
            double fade;
            if (!ground_pitch_known)
                fade = Math.Max(0.0, 1.0 - lower_time / FadeTime);
            else if (begin_pitch - ground_pitch < FadeMinSpan)
                fade = 0.0;
            else
                fade = Math.Max(0.0, Math.Min(1.0, (PitchRef - ground_pitch) / (begin_pitch - ground_pitch)));
            Feedforward = trim * trim_scale * fade;
            // nose-up ceiling of the holding terms: the flight trim, or neutral for a craft trimmed nose down
            double ceiling = Math.Max(trim * trim_scale, 0.0);
            double damp_ceiling = ceiling + Math.Max(damp_margin, 0.0);

            // while the nose is on its way down the damping works around the derotation rate, in both
            // directions: it slows a nose that falls faster and does not hold up one that hangs
            bool coming_down = lowering && !all_touched && (!ground_pitch_known || pitch > ground_pitch + NoseDownMargin);
            double rate_error = pitch_rate + (coming_down ? Math.Max(derotation_rate, 0.0) * Deg2Rad : 0.0);

            double error = (PitchRef - pitch) * Deg2Rad;
            double u;
            ModelValid = aero && pitch_authority >= MinAuthority;
            if (ModelValid)
            {
                double b = pitch_authority * scale;
                bool saturated = Math.Abs(pitch_out) >= 1.0f || pitch_out >= ceiling;
                if (ki > 0.0 && !saturated)
                    integral += ki * error * dt;
                else if (ki <= 0.0)
                    integral = 0.0;
                double held = Math.Min(Feedforward + (kp * error + integral) / b, ceiling);
                u = Math.Min(held - kd * rate_error / b, damp_ceiling);
            }
            else
            {
                double held = Math.Min(trim * Math.Max(0.0, 1.0 - ground_time / FadeTime), ceiling);
                u = Math.Min(held - FallbackRateGain * rate_error, damp_ceiling);
            }
            // once every wheel has touched, a nose wheel that bounces is not pushed back down
            if (all_touched)
                u = Math.Max(u, Math.Min(0.0, trim * trim_scale));
            pitch_out = Output(cntrl.pitch, cntrl.pitchTrim, pitch_out, u, dt);
            cntrl.pitch = pitch_out;

            ApplyRoll(cntrl, roll, roll_rate, dyn_pressure, dt);

            // nose down: at the parked pitch, or stopped where the elevator can take it no lower (resting a
            // little above the parked pitch, elevator at its nose-down stop, or every wheel on the ground)
            bool at_ground_pitch = ground_pitch_known && pitch <= ground_pitch + NoseDownMargin;
            down_time = on_wheels && at_ground_pitch ? down_time + dt : 0.0;
            bool ref_done = ground_pitch_known && Math.Abs(PitchRef - ground_pitch) < 1e-6;
            bool resting = (ref_done && pitch <= ground_pitch + RestMargin) || pitch_out <= -InputStop ||
                (!ground_pitch_known && all_wheels);
            bool stopped = Math.Abs(pitch_rate) * Rad2Deg < SteadyRate && resting;
            steady_time = on_wheels && lowering && stopped ? steady_time + dt : 0.0;
        }

        /// <summary>
        /// Wings level while the ailerons still bite: with the roll authority of the last flown frame, or
        /// on a take-off run before any flight with the one learnt earlier and kept with the craft.
        /// </summary>
        public void ApplyRoll(FlightCtrlState cntrl, double roll, double roll_rate, double dyn_pressure, double dt)
        {
            double b = 0.0;
            if (dyn_pressure >= MinDynPressure)
            {
                if (flight_dyn_pressure >= MinDynPressure && roll_authority >= MinAuthority)
                    b = Math.Max(roll_authority * Math.Min(dyn_pressure / flight_dyn_pressure, MaxScale), MinRollAuthority);
                else if (RollPerQ > 0.0)
                    b = Math.Max(RollPerQ * dyn_pressure, MinRollAuthority);
            }
            if (b > 0.0)
            {
                double r = (-kp * roll * Deg2Rad - kd * roll_rate) / b;
                roll_out = Output(cntrl.roll, cntrl.rollTrim, roll_out, r, dt);
                cntrl.roll = roll_out;
            }
            else
                roll_out = cntrl.roll;
        }

        /// <summary>
        /// Writes rudder and wheel steering. error: rad, + = the nose must go right; yaw_rate: rad/s, + = the
        /// nose is going right. The rudder authority follows the dynamic pressure, the steering fades above
        /// ws_speed and is left straight when steer is false (a wheel in the air). The yaw rate a heading
        /// error asks for is capped so that the turn never pulls more than lat_acc sideways.
        /// </summary>
        public void ApplyYaw(FlightCtrlState cntrl, double error, double yaw_rate, double dyn_pressure, double speed, bool steer, double dt)
        {
            bool pilot = PilotSteering(cntrl);
            double rate_max = lat_acc > 0.0 ? lat_acc / Math.Max(speed, 1.0) : double.PositiveInfinity;
            double rudder_error = ky > 0.0 && kr > 0.0 ? Limit(error, rate_max * kr / ky) : error;
            double steer_error = kws > 0.0 && kwr > 0.0 ? Limit(error, rate_max * kwr / kws) : error;

            // slow integral for what the rudder must hold against the tyres: only close to the heading and
            // where the rudder bites, with all the wheels down and the controls free; otherwise it empties
            double aero = YawPerQ * dyn_pressure;
            if (ki_yaw > 0.0 && steer && !pilot && aero > MinYawAuthority && Math.Abs(error) < IntegralBand && Math.Abs(yaw_out) < InputStop)
                yaw_integral = Limit(yaw_integral + ki_yaw * error * dt, ky * IntegralLimit);
            else if (ki_yaw <= 0.0)
                yaw_integral = 0.0;
            else if (!pilot)
                yaw_integral -= yaw_integral * Math.Min(1.0, dt / IntegralLeak);

            double b = Math.Max(aero, MinYawAuthority);
            yaw_out = Output(cntrl.yaw, cntrl.yawTrim, yaw_out, (ky * rudder_error + yaw_integral - kr * yaw_rate) / b, dt);
            cntrl.yaw = yaw_out;

            // KSP steers left with a positive input
            double fade = ws_speed > 0.0 && speed > ws_speed ? ws_speed / speed : 1.0;
            SteerLimit = fade * fade;
            if (limit_pilot_steer && cntrl.wheelSteer != cntrl.wheelSteerTrim)
            {
                // the pilot steers: his deflection shrinks with the speed like the law's own
                steer_out = Mathf.Clamp(cntrl.wheelSteerTrim + (cntrl.wheelSteer - cntrl.wheelSteerTrim) * (float)SteerLimit, -1.0f, 1.0f);
            }
            else
            {
                double ws = steer ? -Limit(kws * steer_error - kwr * yaw_rate, SteerLimit) : 0.0;
                steer_out = Output(cntrl.wheelSteer, cntrl.wheelSteerTrim, steer_out, ws, dt);
            }
            cntrl.wheelSteer = steer_out;

            bool at_stops = !pilot && Math.Abs(yaw_out) >= InputStop &&
                (!steer || Math.Abs(steer_out) >= SteerLimit - 0.01);
            limit_time = at_stops ? limit_time + dt : 0.0;
        }

        /// <summary>The pilot is deflecting the rudder or the steering.</summary>
        public static bool PilotSteering(FlightCtrlState cntrl)
        {
            return cntrl.yaw != cntrl.yawTrim || cntrl.wheelSteer != cntrl.wheelSteerTrim;
        }

        static double Limit(double x, double limit) { return Math.Max(-limit, Math.Min(limit, x)); }

        /// <summary>Rate-limited command, or the pilot's own input when the axis is being deflected.</summary>
        static float Output(float input, float input_trim, float last, double wanted, double dt)
        {
            if (input != input_trim)
                return Mathf.Clamp(input, -1.0f, 1.0f);
            double step = MaxInputRate * dt;
            double u = Math.Max(-1.0, Math.Min(1.0, wanted));
            if (double.IsNaN(u))
                u = last;
            return (float)(last + Math.Max(-step, Math.Min(step, u - last)));
        }
    }
}
