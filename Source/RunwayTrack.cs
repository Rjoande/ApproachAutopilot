using System;
using System.Collections.Generic;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// A straight line on the ground to roll along: the axis of a runway known to NavInstruments, or a
    /// line through a point with a heading (track hold). Stored as a point on the body and the heading
    /// there, so it survives the floating origin; near that point the ground is taken as flat.
    /// </summary>
    internal sealed class RunwayTrack
    {
        const double Deg2Rad = Math.PI / 180.0;
        const double Rad2Deg = 180.0 / Math.PI;

        const double MaxCrossTrack = 40.0;      // m off the axis and still on that runway
        const double MaxHeadingError = 20.0;    // deg off the runway heading and still using it
        const double BeforeThreshold = 500.0;   // m before the glideslope antenna that still belong to the runway

        readonly CelestialBody body;
        readonly double lat, lon, alt;          // anchor: localizer antenna of a runway, or where the hold began
        readonly double heading;                // deg, direction of the line at the anchor

        public readonly bool is_runway;
        public readonly string name;            // "KSC 09", or "hold 092"

        public string Label { get { return is_runway ? "runway track " + name : "track " + name; } }

        RunwayTrack(CelestialBody body, double lat, double lon, double alt, double heading, bool is_runway, string name)
        {
            this.body = body;
            this.lat = lat;
            this.lon = lon;
            this.alt = alt;
            this.heading = heading;
            this.is_runway = is_runway;
            this.name = name;
        }

        /// <summary>Runway axis: NavInstruments gives the heading at the localizer antenna, at the far end.</summary>
        public static RunwayTrack FromRunway(RunwayInfo rwy, CelestialBody body)
        {
            return new RunwayTrack(body, rwy.locLatitude, rwy.locLongitude, rwy.altMSL, rwy.hdg, true, rwy.shortID);
        }

        /// <summary>Line through the vessel in the given direction (degrees).</summary>
        public static RunwayTrack Here(Vessel v, double direction)
        {
            return new RunwayTrack(v.mainBody, v.latitude, v.longitude, v.altitude, direction, false,
                "hold " + ApproachController.Wrap360(direction).ToString("000"));
        }

        /// <summary>
        /// Where the vessel is against the line: metres right of it (+), metres along it from the anchor
        /// and the direction of the line as a heading at the vessel, degrees.
        /// </summary>
        public void Measure(Vessel v, out double cross_track, out double along, out double course)
        {
            Vector3d dir, right;
            Vector3d anchor = Axes(out dir, out right);
            Vector3d d = (Vector3d)v.ReferenceTransform.position - anchor;
            cross_track = Vector3d.Dot(d, right);
            along = Vector3d.Dot(d, dir);
            course = ApproachController.Wrap360(Math.Atan2(Vector3d.Dot(dir, v.east), Vector3d.Dot(dir, v.north)) * Rad2Deg);
        }

        /// <summary>World position of the anchor, with the line direction and its right-hand normal there.</summary>
        Vector3d Axes(out Vector3d dir, out Vector3d right)
        {
            Vector3d anchor = body.GetWorldSurfacePosition(lat, lon, alt);
            Vector3d up = (anchor - body.position).normalized;
            Vector3d north = Vector3d.Exclude(up, body.transform.up).normalized;
            // the way the ground moves with the body's rotation, also on a body that does not rotate
            Vector3d east = Vector3d.Cross(up, north);
            double h = heading * Deg2Rad;
            dir = north * Math.Cos(h) + east * Math.Sin(h);
            right = east * Math.Cos(h) - north * Math.Sin(h);
            return anchor;
        }

        /// <summary>
        /// The runway the vessel stands on, among those NavInstruments lists for this body: close to the
        /// axis, pointing along it, between the threshold and the far end. Null when there is none.
        /// </summary>
        public static RunwayTrack Recognize(Vessel v, double vessel_heading)
        {
            NavBridge.EnsureNavAids();
            IList<RunwayInfo> runways = NavBridge.Runways;
            RunwayTrack best = null;
            double best_error = double.MaxValue;
            for (int i = 0; i < runways.Count; i++)
            {
                RunwayInfo rwy = runways[i];
                if (rwy.body != v.mainBody.name)
                    continue;
                RunwayTrack t = FromRunway(rwy, v.mainBody);
                double xtk, along, course;
                t.Measure(v, out xtk, out along, out course);
                double error = Math.Abs(ApproachController.Wrap180(vessel_heading - course));
                if (Math.Abs(xtk) > MaxCrossTrack || error > MaxHeadingError || error >= best_error)
                    continue;
                // along is measured from the localizer antenna: negative on the runway, the glideslope antenna further back
                Vector3d dir, right;
                Vector3d anchor = t.Axes(out dir, out right);
                Vector3d gs = v.mainBody.GetWorldSurfacePosition(rwy.gsLatitude, rwy.gsLongitude, rwy.altMSL);
                double gs_along = Vector3d.Dot(gs - anchor, dir);
                if (along > 0.0 || along < gs_along - BeforeThreshold)
                    continue;
                best = t;
                best_error = error;
            }
            return best;
        }

        /// <summary>The runway under the vessel, or a hold in the given direction when there is none.</summary>
        public static RunwayTrack RecognizeOrHere(Vessel v, double vessel_heading, double direction)
        {
            return Recognize(v, vessel_heading) ?? Here(v, direction);
        }
    }
}
