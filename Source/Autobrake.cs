using System;
using System.Collections.Generic;
using AtmosphereAutopilot;
using ModuleWheels;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Autobrake for a roll on the ground: holds a deceleration with the wheel brakes, lets them go when
    /// the nose dips or part of the gear is in the air and halves it when the heading runs away. Stock wheel brakes take an
    /// analog command wheel by wheel and the Brakes group is left alone; a vessel without them has its
    /// Brakes group pulsed on and off to the same average. The pilot's brakes always win.
    /// </summary>
    internal sealed class Autobrake
    {
        public enum Guard { None, Wheels, Nose, Yaw }

        const string Tag = "[ApproachAutopilot] BRAKE ";
        const double RampUp = 0.5;          // 1/s, fastest the command builds up
        const double RampDown = 2.0;        // 1/s, how fast it comes off
        const double AnalogFilter = 0.3;    // s, low-pass on the measured deceleration
        const double PulsedFilter = 1.0;    // s, the same when pulsing: longer than the pulses
        const double PulsedGain = 0.5;      // share of the gain used on that slower measure
        const double GuardHold = 0.5;       // s the pulsed group stays off after a protection
        const double AlwaysOn = 0.95;       // command above which the pulsed group stays on
        const double AlwaysOff = 0.05;      // and below which it stays off
        const double RetryTime = 0.5;       // s before asking again a group that did not switch
        const double LimitTime = 2.0;       // s at full command and short of the target before logging it
        const double YawEase = 0.5;         // share of the deceleration kept while the heading runs away

        readonly Vessel vessel;
        readonly List<ModuleWheelBrakes> brakes = new List<ModuleWheelBrakes>();

        public double gain = 0.15;          // command per second for each m/s2 still missing
        public double pulse = 0.1;          // s, shortest pulse of the Brakes group

        public bool Active { get; private set; }
        public bool Pulsed { get; private set; }            // no analog brakes: the Brakes group is pulsed
        public double Command { get; private set; }         // 0..1
        public double Decel { get; private set; }           // m/s2, filtered
        public Guard Protection { get; private set; }
        public bool PilotBraking { get; private set; }

        double last_speed, last_target, modulator, hold, retry, limit_time;
        bool limit_logged, blocked_logged;
        string who = "APR";

        public Autobrake(Vessel v) { vessel = v; }

        /// <summary>
        /// One physics frame of braking. target: m/s2 to hold; guard: the protection that asks to ease
        /// off now; who: prefix of the messages.
        /// </summary>
        public void Apply(double target, Guard guard, double dt, string who)
        {
            if (!Active)
                Begin(target, who);
            double speed = vessel.horizontalSrfSpeed;
            if (target != last_target)
            {
                Debug.Log(Tag + "target " + last_target.ToString("0.0") + " -> " + target.ToString("0.0") + " m/s2" + State(speed));
                last_target = target;
                limit_logged = false;
            }
            if (dt > 0.0)
                Decel += ((last_speed - speed) / dt - Decel) * Math.Min(1.0, dt / (Pulsed ? PulsedFilter : AnalogFilter));
            last_speed = speed;

            // analog: nobody but the pilot switches the Brakes group; pulsed: the group is ours, the key is his
            bool pilot = Pulsed ? KeyHeld() : vessel.ActionGroups[KSPActionGroup.Brakes];
            if (pilot != PilotBraking)
            {
                PilotBraking = pilot;
                Debug.Log(Tag + (pilot ? "pilot braking, autobrake waits" : "pilot let go, autobrake back") + State(speed));
            }
            if (guard != Protection)
            {
                Protection = guard;
                Debug.Log(Tag + (guard == Guard.None ? "protection over" : (guard == Guard.Yaw ? "half braking: " : "brakes off: ") + GuardText(guard)) + State(speed));
            }
            if (pilot)
            {
                modulator = 0.0;
                return;
            }

            // wheels in the air or the nose dipping: brakes off; heading running away: half the
            // deceleration, because letting go altogether keeps the aircraft fast where it is hard to hold
            bool let_go = guard == Guard.Wheels || guard == Guard.Nose;
            if (let_go)
            {
                Command = Math.Max(0.0, Command - RampDown * dt);
                hold = GuardHold;
            }
            else
            {
                double wanted = guard == Guard.Yaw ? target * YawEase : target;
                double k = Pulsed ? gain * PulsedGain : gain;
                double rate = Math.Max(-RampDown, Math.Min(RampUp, k * (wanted - Decel)));
                Command = Math.Max(0.0, Math.Min(1.0, Command + rate * dt));
                hold = Math.Max(0.0, hold - dt);
            }
            if (Pulsed)
                Pulse(let_go || hold > 0.0, dt);
            else
                Write((float)Command);

            bool short_of_target = guard == Guard.None && Command >= 0.999 && Decel < 0.8 * target;
            limit_time = short_of_target ? limit_time + dt : 0.0;
            if (limit_time >= LimitTime && !limit_logged)
            {
                limit_logged = true;
                Debug.Log(Tag + "brakes at the limit, short of " + target.ToString("0.0") + " m/s2" + State(speed));
            }
        }

        void Begin(double target, string who)
        {
            this.who = who;
            brakes.Clear();
            string percent = "";
            foreach (ModuleWheelBrakes b in vessel.FindPartModulesImplementing<ModuleWheelBrakes>())
            {
                brakes.Add(b);
                percent += (percent.Length > 0 ? "/" : "") + b.brakeTweakable.ToString("0");
            }
            Pulsed = brakes.Count == 0;
            Active = true;
            Command = Decel = modulator = hold = retry = limit_time = 0.0;
            limit_logged = blocked_logged = false;
            Protection = Guard.None;
            PilotBraking = false;
            last_speed = vessel.horizontalSrfSpeed;
            last_target = target;
            MessageManager.post_status_message(who + ": autobrake " + target.ToString("0.#") + " m/s2");
            if (Pulsed)
                MessageManager.post_status_message(who + ": no wheel brakes, pulsing the Brakes group");
            Debug.Log(Tag + who + " autobrake on at " + last_speed.ToString("0.0") + " m/s, target " + target.ToString("0.0") + " m/s2, " +
                (Pulsed ? "no stock wheel brakes: pulsing the Brakes group, shortest pulse " + pulse.ToString("0.00") + " s" :
                brakes.Count + " wheel brake(s), analog, brake % " + percent));
        }

        /// <summary>
        /// Lets the brakes go: wheel brakes back to what the Brakes group says, a pulsed group off.
        /// parking: leave the Brakes group on instead, as a parking brake.
        /// </summary>
        public void Release(bool parking, string reason)
        {
            if (Active)
            {
                Active = false;
                Debug.Log(Tag + who + " autobrake off (" + reason + ")" + State(vessel.horizontalSrfSpeed));
                if (Pulsed)
                {
                    if (!parking && !KeyHeld())
                        vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, false);
                }
                else
                    Write(vessel.ActionGroups[KSPActionGroup.Brakes] ? 1.0f : 0.0f);
                Command = 0.0;
                Protection = Guard.None;
                PilotBraking = false;
            }
            if (parking)
            {
                vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, true);
                Debug.Log(Tag + "parking brake: Brakes group on");
            }
        }

        /// <summary>
        /// A save made while braking keeps the partial brake value of each wheel and KSP loads it as it
        /// is; stock code only ever writes 0 or 1, so anything in between goes back to the Brakes group's state.
        /// </summary>
        public static void Sanitize(Vessel v)
        {
            if (v == null || v.ActionGroups == null)
                return;
            float value = v.ActionGroups[KSPActionGroup.Brakes] ? 1.0f : 0.0f;
            int n = 0;
            foreach (ModuleWheelBrakes b in v.FindPartModulesImplementing<ModuleWheelBrakes>())
                if (b.brakeInput > 0.0f && b.brakeInput < 1.0f)
                {
                    b.brakeInput = value;
                    n++;
                }
            if (n > 0)
                Debug.Log(Tag + n + " wheel brake(s) of " + v.vesselName + " found partly applied, set to " + value.ToString("0"));
        }

        void Write(float value)
        {
            for (int i = 0; i < brakes.Count; i++)
                if (brakes[i] != null)
                    brakes[i].brakeInput = value;
        }

        /// <summary>
        /// Brakes group on for a share of the time equal to the command: the modulator fills while the
        /// group is off and drains while it is on, switching at pulse and at zero, so no pulse is shorter
        /// than that and half command is a square wave of twice the pulse on and twice off.
        /// </summary>
        void Pulse(bool off, double dt)
        {
            bool on = vessel.ActionGroups[KSPActionGroup.Brakes];
            double p = Math.Max(pulse, 0.02);
            bool want;
            if (off || Command <= AlwaysOff)
            {
                want = false;
                modulator = 0.0;
            }
            else if (Command >= AlwaysOn)
            {
                want = true;
                modulator = 0.0;
            }
            else
            {
                modulator = Math.Max(-p, Math.Min(2.0 * p, modulator + (Command - (on ? 1.0 : 0.0)) * dt));
                want = on ? modulator > 0.0 : modulator >= p;
            }
            retry = Math.Max(0.0, retry - dt);
            if (want == on || retry > 0.0)
                return;
            vessel.ActionGroups.SetGroup(KSPActionGroup.Brakes, want);
            if (vessel.ActionGroups[KSPActionGroup.Brakes] != want)
            {
                // an action in the group has set a cooldown: asking every frame would only fill the log
                retry = RetryTime;
                if (!blocked_logged)
                    Debug.Log(Tag + "the Brakes group did not switch " + (want ? "on" : "off") + ", trying again every " + RetryTime.ToString("0.0") + " s");
                blocked_logged = true;
            }
        }

        bool KeyHeld()
        {
            return vessel == FlightGlobals.ActiveVessel && InputLockManager.IsUnlocked(ControlTypes.GROUP_BRAKES) && GameSettings.BRAKES.GetKey();
        }

        string State(double speed)
        {
            return " (spd " + speed.ToString("0.0") + " m/s, command " + (Command * 100.0).ToString("0") + "%" + (Pulsed ? " pulsed" : "") +
                ", decel " + Decel.ToString("0.0") + " m/s2)";
        }

        static string GuardText(Guard guard)
        {
            switch (guard)
            {
                case Guard.Wheels: return "gear not all on the ground";
                case Guard.Nose: return "nose dipping";
                case Guard.Yaw: return "heading running away";
                default: return "";
            }
        }

        /// <summary>For the windows: "brake 42% pulsed, 2.9 m/s2".</summary>
        public string Text()
        {
            return "brake " + (Command * 100.0).ToString("0") + "%" + (Pulsed ? " pulsed" : "") + ", " + Decel.ToString("0.0") + " m/s2" +
                (PilotBraking ? " (pilot)" : Protection != Guard.None ? " (" + GuardText(Protection) + ")" : "");
        }

        /// <summary>For the telemetry: command, a = analog or p = pulsed, then b = pilot braking, w/n = off for wheels or nose, y = halved for yaw.</summary>
        public string Code()
        {
            return Command.ToString("0.00") + (Pulsed ? "p" : "a") +
                (PilotBraking ? "b" : Protection == Guard.Wheels ? "w" : Protection == Guard.Nose ? "n" : Protection == Guard.Yaw ? "y" : "");
        }
    }
}
