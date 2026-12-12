using System;
using System.Collections.Generic;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Stock lift does not follow the dynamic pressure alone: every lifting surface multiplies it by its
    /// own curve of the Mach number (the one named in Physics.cfg, or the one written in the part). This
    /// is that multiplier for the whole craft, each surface weighted by its lift coefficient; 1 when the
    /// craft has no stock lifting surface (FAR removes them).
    /// </summary>
    internal sealed class LiftMach
    {
        const float MaxMach = 3.0f;
        const float Step = 0.02f;
        const double Floor = 0.02;      // the multiplier is divided by

        readonly float[] table = new float[(int)(MaxMach / Step) + 1];
        readonly List<FloatCurve> curves = new List<FloatCurve>();
        readonly List<float> weights = new List<float>();
        Vessel vessel;
        int part_count = -1;
        bool any;

        /// <summary>Surfaces and distinct curves found on the craft, for the log.</summary>
        public int Surfaces { get; private set; }
        public int Curves { get { return curves.Count; } }

        /// <summary>Reads the surfaces again when the craft or its part count has changed; true when it did.</summary>
        public bool Update(Vessel v)
        {
            if (v == null || (v == vessel && v.parts.Count == part_count))
                return false;
            vessel = v;
            part_count = v.parts.Count;

            // surfaces on a named curve share one object: one entry per curve, the weights added up
            curves.Clear();
            weights.Clear();
            Surfaces = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                List<ModuleLiftingSurface> list = v.parts[i].FindModulesImplementing<ModuleLiftingSurface>();
                for (int j = 0; j < list.Count; j++)
                {
                    ModuleLiftingSurface s = list[j];
                    if (s.liftMachCurve == null || s.deflectionLiftCoeff <= 0.0f)
                        continue;
                    Surfaces++;
                    int at = curves.IndexOf(s.liftMachCurve);
                    if (at >= 0)
                        weights[at] += s.deflectionLiftCoeff;
                    else
                    {
                        curves.Add(s.liftMachCurve);
                        weights.Add(s.deflectionLiftCoeff);
                    }
                }
            }

            float total = 0.0f;
            for (int i = 0; i < weights.Count; i++)
                total += weights[i];
            any = total > 0.0f;
            if (!any)
                return true;
            for (int k = 0; k < table.Length; k++)
            {
                float sum = 0.0f;
                for (int i = 0; i < curves.Count; i++)
                    sum += weights[i] * curves[i].Evaluate(k * Step);
                table[k] = sum / total;
            }
            return true;
        }

        /// <summary>Lift multiplier at a Mach number, never below a small floor.</summary>
        public double At(double mach)
        {
            if (!any || double.IsNaN(mach))
                return 1.0;
            double x = Math.Max(mach, 0.0) / Step;
            int i = (int)x;
            if (i >= table.Length - 1)
                return Math.Max(table[table.Length - 1], Floor);
            return Math.Max(table[i] + (table[i + 1] - table[i]) * (x - i), Floor);
        }

        /// <summary>
        /// The speed at which the lift equals what a speed "raw" would give if the multiplier stayed the
        /// one of now (at_now): u^2 * At(u / sound) = raw^2 * at_now. sound: speed of sound where u is flown.
        /// </summary>
        public double Speed(double raw, double at_now, double sound)
        {
            if (!any || sound <= 1.0 || raw <= 0.0)
                return raw;
            double rhs = raw * raw * at_now;
            double u = raw;
            for (int i = 0; i < 12; i++)
                u = Math.Sqrt(rhs / At(u / sound));
            return u;
        }
    }
}
