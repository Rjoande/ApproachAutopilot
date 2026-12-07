using System;
using AtmosphereAutopilot;
using UnityEngine;

namespace ApproachAutopilot
{
    /// <summary>
    /// Ground assist settings, opened from the Approach window: the switch, what to do away from a known
    /// runway, when a take-off run engages it, the speed below which it lets go and its autobrake. Drawn by
    /// ApproachController after its own window; everything is stored on the controller.
    /// </summary>
    internal sealed class GroundAssistWindow
    {
        // Window id must be unique among every IMGUI window in the game: "AAPG" as bytes.
        const int WindowId = 0x41415047;
        const float Width = 300.0f;

        readonly ApproachController apr;
        Rect window = new Rect(0.0f, 0.0f, Width, 100.0f);
        bool placed;
        public bool shown;
        bool show_advanced, shrink, had_brake;

        public GroundAssistWindow(ApproachController controller) { apr = controller; }

        public float Left { get { return window.x; } set { window.x = value; placed = true; } }
        public float Top { get { return window.y; } set { window.y = value; placed = true; } }

        /// <summary>Draws the window left of the controller's one, lower than the Autoland window; called from its OnGUICustom.</summary>
        public void OnGUI(Rect main)
        {
            if (!shown)
                return;
            if (!placed)
            {
                window.x = main.xMin - Width - 5.0f;
                window.y = main.yMin + 200.0f;
                placed = true;
            }
            window.x = Common.Clampf(window.x, 5.0f - window.width, Screen.width - 5.0f);
            window.y = Common.Clampf(window.y, 5.0f - window.height, Screen.height - 5.0f);
            window = GUILayout.Window(WindowId, window, DrawWindow, "Ground assist");
            if (shrink)
            {
                shrink = false;
                window.height = 0.0f;
            }
        }

        void DrawWindow(int id)
        {
            if (GUI.Button(new Rect(window.width - 16.0f, 1.0f, 15.0f, 16.0f), "x", GUIStyles.toggleButtonStyle))
                shown = false;
            GUILayout.BeginVertical();
            apr.GroundAssist = GUILayout.Toggle(apr.ground_assist, apr.ground_assist ? "Ground assist: on" : "Ground assist: off", GUIStyles.toggleButtonStyle);
            apr.gnd_off_runway = GUILayout.Toggle(apr.gnd_off_runway, apr.gnd_off_runway ? "Off runway: track hold" : "Off runway: no assist", GUIStyles.toggleButtonStyle);
            ApproachController.DrawNumber("engage above throttle (%)", ref apr.gnd_throttle, "G3");
            bool gate = apr.gnd_speed_gate;
            apr.gnd_speed_gate = GUILayout.Toggle(apr.gnd_speed_gate, apr.gnd_speed_gate ? "Takeoff speed gate: on" : "Takeoff speed gate: off (engage from standstill)", GUIStyles.toggleButtonStyle);
            if (apr.gnd_speed_gate)
                ApproachController.DrawNumber("engage above (m/s)", ref apr.gnd_takeoff_speed, "G3");
            else if (gate)
                shrink = true;
            ApproachController.DrawNumber("release below (m/s)", ref apr.taxi_speed, "G3");
            bool autobrake = apr.gnd_autobrake;
            apr.gnd_autobrake = GUILayout.Toggle(apr.gnd_autobrake, apr.gnd_autobrake ? "Autobrake: on (landing roll, rejected takeoff)" :
                "Autobrake: off (brakes are yours)", GUIStyles.toggleButtonStyle);
            if (apr.gnd_autobrake)
            {
                ApproachController.DrawNumber("autobrake (m/s2), 0 = off", ref apr.autobrake_decel, "G3");
                ApproachController.DrawNumber("rejected takeoff (m/s2)", ref apr.autobrake_rto_decel, "G3");
            }
            else if (autobrake)
                shrink = true;

            GUILayout.Space(6.0f);
            GUILayout.Label(!apr.MasterOn ? "autopilot master is off" : apr.gnd.StatusText(), GUIStyles.labelStyleLeft);
            string brake = apr.gnd.BrakeText();
            if (brake.Length > 0)
                GUILayout.Label(brake, GUIStyles.labelStyleLeft);
            else if (had_brake)
                shrink = true;
            had_brake = brake.Length > 0;
            GUILayout.Label("rudder authority " + (apr.Ground.YawPerQ * 1e4).ToString("0.00") + "e-4 (" + apr.Ground.YawPerQSource + ")", GUIStyles.labelStyleLeft);

            bool was_advanced = show_advanced;
            show_advanced = GUILayout.Toggle(show_advanced, "Advanced", GUIStyles.toggleButtonStyle);
            if (show_advanced)
            {
                ApproachController.DrawNumber("rudder gain (1/s2)", ref apr.gnd_ky, "G3");
                ApproachController.DrawNumber("rudder damping (1/s)", ref apr.gnd_kr, "G3");
                ApproachController.DrawNumber("rudder integral (1/s3)", ref apr.gnd_ki, "G3");
                ApproachController.DrawNumber("steering gain (1/rad)", ref apr.gnd_kws, "G3");
                ApproachController.DrawNumber("steering damping (s/rad)", ref apr.gnd_kwr, "G3");
                ApproachController.DrawNumber("steering fade speed (m/s)", ref apr.gnd_ws_speed, "G3");
                ApproachController.DrawNumber("max lateral acc (m/s2)", ref apr.gnd_lat_acc, "G3");
                apr.gnd_limit_pilot_steer = GUILayout.Toggle(apr.gnd_limit_pilot_steer, apr.gnd_limit_pilot_steer ?
                    "Pilot steering: fades with speed" : "Pilot steering: full at any speed", GUIStyles.toggleButtonStyle);
                ApproachController.DrawNumber("intercept (deg)", ref apr.gnd_intercept, "G3");
                ApproachController.DrawNumber("lookahead (s)", ref apr.gnd_lookahead_time, "G3");
                ApproachController.DrawNumber("lookahead min (m)", ref apr.gnd_lookahead_min, "G4", "gnd lookahead min");
                double authority = apr.gnd_yaw_authority_default * 1e4;
                ApproachController.DrawNumber("default rudder authority (e-4)", ref authority, "G3");
                apr.gnd_yaw_authority_default = authority * 1e-4;
            }
            else if (was_advanced)
                shrink = true;
            GUILayout.EndVertical();
            GUI.DragWindow();
        }
    }
}
