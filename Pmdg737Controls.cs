using System;
using System.Collections.Generic;
using System.Linq;

namespace Phidgets2Prosim
{
    /// <summary>
    /// What the SDK header of the PMDG 737 does not say: controls that do not take a position number, and which of its
    /// events is which ProSim switch where the names are too different to tell.
    /// </summary>
    internal static class Pmdg737Controls
    {
        public static bool Is737(PmdgSdkHeader header) => header?.DataName == "PMDG_NG3_Data";

        // ── Controls moved with the mouse ────────────────────────────────────────

        internal sealed class Control
        {
            /// <summary>What the positions mean.</summary>
            public Dictionary<int, string> Labels;
            /// <summary>Spring-loaded: position -> true for the left button, false for the right one. Held until another position; others are the center.</summary>
            public Dictionary<int, bool> Hold;
            /// <summary>A lever: position -> what moves it there, tried in turn until <see cref="State"/> has that position.</summary>
            public Dictionary<int, string[]> Moves;
            public string State;
        }

        private static readonly Dictionary<string, Control> Controls = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
        {
            ["EVT_GEAR_LEVER"] = new Control
            {
                Labels = Names("UP", "OFF", "DOWN"), State = "MAIN_GearLever",
                Moves = new Dictionary<int, string[]>
                {
                    { 0, new[] { "EVT_GEAR_LEVER right", "K:GEAR_UP" } },
                    { 1, new[] { "EVT_GEAR_LEVER_OFF left" } },
                    { 2, new[] { "EVT_GEAR_LEVER left", "K:GEAR_DOWN" } },
                },
            },
            ["EVT_OH_ELEC_GEN1_SWITCH"] = Spring("OFF", "ON"),
            ["EVT_OH_ELEC_GEN2_SWITCH"] = Spring("OFF", "ON"),
            ["EVT_OH_ELEC_APU_GEN1_SWITCH"] = Spring("OFF", "ON"),
            ["EVT_OH_ELEC_APU_GEN2_SWITCH"] = Spring("OFF", "ON"),
            ["EVT_OH_ELEC_GRD_PWR_SWITCH"] = Spring("OFF", "ON"),
            ["EVT_OH_ALT_FLAPS_POS_SWITCH"] = Spring("UP", "DOWN"),
            ["EVT_OH_ICE_WINDOW_HEAT_TEST"] = Spring("OVHT", "PWR TEST"),
            ["EVT_FIRE_DETECTION_TEST_SWITCH"] = Spring("FAULT/INOP", "OVHT/FIRE"),
            ["EVT_OH_PRESS_VALVE_SWITCH"] = Spring("CLOSE", "OPEN", leftFirst: true),
            ["EVT_FCTL_AILERON_TRIM"] = Spring("LEFT", "RIGHT", leftFirst: true),
            ["EVT_FCTL_RUDDER_TRIM"] = Spring("LEFT", "RIGHT", leftFirst: true),
        };

        internal const string Center = "CENTER";

        private static Dictionary<int, string> Names(params string[] names) => names.Select((n, i) => new { n, i }).ToDictionary(x => x.i, x => x.n);

        private static Control Spring(string first, string last, bool leftFirst = false) => new Control
        {
            Labels = Names(first, Center, last),
            Hold = new Dictionary<int, bool> { { 0, leftFirst }, { 2, !leftFirst } },
        };

        /// <summary>The control when it needs more than its position number, or null.</summary>
        public static Control Find(PmdgSdkHeader header, string eventName) =>
            Is737(header) && eventName != null && Controls.TryGetValue(eventName, out var c) ? c : null;

        // ── Which ProSim switch is which event ───────────────────────────────────

        internal sealed class Pair
        {
            public string Event;
            public WriteAction Action = WriteAction.Position;
            public Dictionary<int, double> Values;
            public string State;
            /// <summary>It is this control, but its positions have to be checked by the user.</summary>
            public bool LookFirst;
        }

        // ProSim switch | event | what its values are there, "hold" for a button, "toggle <state>" | ? = check the positions
        private const string List = @"
S_OH_FUEL_PUMP_LF|EVT_OH_FUEL_PUMP_1_FORWARD
S_OH_FUEL_PUMP_LA|EVT_OH_FUEL_PUMP_1_AFT
S_OH_FUEL_PUMP_RF|EVT_OH_FUEL_PUMP_2_FORWARD
S_OH_FUEL_PUMP_RA|EVT_OH_FUEL_PUMP_2_AFT
S_OH_FUEL_PUMP_CL|EVT_OH_FUEL_PUMP_L_CENTER
S_OH_FUEL_PUMP_CR|EVT_OH_FUEL_PUMP_R_CENTER
S_OH_SOURCE_GEN1|EVT_OH_ELEC_GEN1_SWITCH|0:1,1:0,2:2
S_OH_SOURCE_GEN2|EVT_OH_ELEC_GEN2_SWITCH|0:1,1:0,2:2
S_OH_SOURCE_APU1|EVT_OH_ELEC_APU_GEN1_SWITCH|0:1,1:0,2:2
S_OH_SOURCE_APU2|EVT_OH_ELEC_APU_GEN2_SWITCH|0:1,1:0,2:2
S_OH_GROUND_POWER|EVT_OH_ELEC_GRD_PWR_SWITCH
S_OH_BUS_TRANSFER|EVT_OH_ELEC_BUS_TRANSFER_SWITCH
S_OH_DISCONNECT1|EVT_OH_ELEC_DISCONNECT_1_SWITCH|hold
S_OH_DISCONNECT2|EVT_OH_ELEC_DISCONNECT_2_SWITCH|hold
S_OH_ELEC_HYD_PUMP_1|EVT_OH_HYD_ELEC1
S_OH_ELEC_HYD_PUMP_2|EVT_OH_HYD_ELEC2
S_OH_ENG_HYD_PUMP_L|EVT_OH_HYD_ENG1
S_OH_ENG_HYD_PUMP_R|EVT_OH_HYD_ENG2
S_OH_BLEED_L|EVT_OH_BLEED_ENG_1_SWITCH
S_OH_BLEED_R|EVT_OH_BLEED_ENG_2_SWITCH
S_OH_RECIRC_L|EVT_OH_BLEED_RECIRC_FAN_L_SWITCH
S_OH_RECIRC_R|EVT_OH_BLEED_RECIRC_FAN_R_SWITCH
S_OH_PNEUMATIC_ISOLATION|EVT_OH_BLEED_ISOLATION_VALVE_SWITCH|0:1,1:0,2:2
S_OH_PRESS_MODE|EVT_OH_PRESS_SELECTOR
S_OH_OUTFLOW_VALVE|EVT_OH_PRESS_VALVE_SWITCH|0:1,1:2,2:0
S_OH_WINDOW_HEAT_SL|EVT_OH_ICE_WINDOW_HEAT_1
S_OH_WINDOW_HEAT_FL|EVT_OH_ICE_WINDOW_HEAT_2
S_OH_WINDOW_HEAT_FR|EVT_OH_ICE_WINDOW_HEAT_3
S_OH_WINDOW_HEAT_SR|EVT_OH_ICE_WINDOW_HEAT_4
S_OH_WINDOW_HEAT_TEST|EVT_OH_ICE_WINDOW_HEAT_TEST|0:1,1:0,2:2
S_OH_PROBE_HEAT_A|EVT_OH_ICE_PROBE_HEAT_1
S_OH_PROBE_HEAT_B|EVT_OH_ICE_PROBE_HEAT_2
S_OH_TAT_TEST|EVT_OH_ICE_TAT_TEST|hold
S_OH_WAI|EVT_OH_ICE_WING_ANTIICE
S_OH_LIGHT_ANTI_COLLISION|EVT_OH_LIGHTS_ANT_COL
S_OH_LIGHT_MAIN_FIXED1|EVT_OH_LIGHTS_L_FIXED
S_OH_LIGHT_MAIN_FIXED2|EVT_OH_LIGHTS_R_FIXED
S_OH_LIGHT_RETRACT_L_3POS|EVT_OH_LIGHTS_L_RETRACT
S_OH_LIGHT_RETRACT_R_3POS|EVT_OH_LIGHTS_R_RETRACT
S_OH_LIGHT_RWY1|EVT_OH_LIGHTS_L_TURNOFF
S_OH_LIGHT_RWY2|EVT_OH_LIGHTS_R_TURNOFF
S_OH_LIGHT_STROBE_STEADY|EVT_OH_LIGHTS_POS_STROBE|0:2,1:1,2:0|?
S_OH_EMERG_EXIT_LIGHTS|EVT_OH_EMER_EXIT_LIGHT_SWITCH
S_OH_ATTEND|EVT_OH_ATTND_CALL_SWITCH|hold
S_OH_DISPLAY_SOURCE|EVT_OH_NAVDSP_DISPLAYS_SOURCE_SEL|0:1,1:0,2:2
S_OH_DISP_PAN|EVT_OH_NAVDSP_CONTROL_PANEL_SEL|0:1,1:0,2:2
S_OH_FMC|EVT_OH_NAVDSP_FMC_SEL|0:1,1:0,2:2
S_OH_IRS_SEL|EVT_OH_NAVDSP_IRS_SEL|0:1,1:0,2:2
S_OH_IRS_SEL_L|EVT_IRU_MSU_LEFT|0:2,1:0,2:1,3:3
S_OH_IRS_SEL_R|EVT_IRU_MSU_RIGHT|0:2,1:0,2:1,3:3
S_OH_ALT_FLAP_CTRL|EVT_OH_ALT_FLAPS_POS_SWITCH|0:1,1:0,2:2
S_OH_EEC1_LATCH|EVT_OH_EEC_L_SWITCH
S_OH_EEC2_LATCH|EVT_OH_EEC_R_SWITCH
S_MC_ACK_CP|EVT_MASTER_CAUTION_LIGHT_LEFT|hold
S_MC_ACK_FO|EVT_MASTER_CAUTION_LIGHT_RIGHT|hold
S_FIRE_CUTOUT_CP|EVT_FIRE_WARN_LIGHT_LEFT|hold
S_FIRE_CUTOUT_FO|EVT_FIRE_WARN_LIGHT_RIGHT|hold
S_RECALL_CP|EVT_SYSTEM_ANNUNCIATOR_PANEL_LEFT|hold
S_RECALL_FO|EVT_SYSTEM_ANNUNCIATOR_PANEL_RIGHT|hold
S_MIP_GEAR|EVT_GEAR_LEVER|0:1,1:2,2:0
S_MIP_GS_PUSH_INHIBIT|EVT_DSP_CPT_BELOW_GS_INHIBIT_SWITCH|hold
S_MIP_GS_PUSH_INHIBIT_FO|EVT_DSP_FO_BELOW_GS_INHIBIT_SWITCH|hold
S_MIP_LIGHTTEST|EVT_DSP_CPT_MASTER_LIGHTS_SWITCH|0:1,1:2,2:0
S_MIP_LOWER_DU_CAPT|EVT_DSP_CPT_LOWER_DU_SELECTOR|0:1,1:2,2:0
S_MIP_LOWER_DU_FO|EVT_DSP_FO_LOWER_DU_SELECTOR|0:1,1:0,2:2|?
S_MIP_MAIN_DU_CAPT|EVT_DSP_CPT_MAIN_DU_SELECTOR|0:1,1:0,2:2,3:3,4:4
S_MIP_MAIN_DU_FO|EVT_DSP_FO_MAIN_DU_SELECTOR|0:3,1:4,2:2,3:1,4:0|?
S_MIP_N1_SET|EVT_MPM_N1SET_SELECTOR|0:2,1:1,2:0,3:3
S_MIP_SPDREF|EVT_MPM_SPEED_REFERENCE_SELECTOR|0:1,1:2,2:3,3:4,4:5,5:6,6:0
S_MIP_AUTOBRAKE|EVT_MPM_AUTOBRAKE_SELECTOR|0:1,1:0,2:2,3:3,4:4,5:5
S_ASA_AP1|EVT_DSP_CPT_AP_RESET_SWITCH|hold
S_ASA_AT1|EVT_DSP_CPT_AT_RESET_SWITCH|hold
S_ASA_FMC1|EVT_DSP_CPT_FMC_RESET_SWITCH|hold
S_ASA_AP2|EVT_DSP_FO_AP_RESET_SWITCH|hold
S_ASA_AT2|EVT_DSP_FO_AT_RESET_SWITCH|hold
S_ASA_FMC2|EVT_DSP_FO_FMC_RESET_SWITCH|hold
S_GPWS_FLAP_INHIBIT|EVT_GPWS_FLAP_INHIBIT_SWITCH|0:1,1:0
S_GPWS_GEAR_INHIBIT|EVT_GPWS_GEAR_INHIBIT_SWITCH|0:1,1:0
S_GPWS_TERRAIN_INHIBIT|EVT_GPWS_TERR_INHIBIT_SWITCH|0:1,1:0
S_FIRE_FAULT_TEST|EVT_FIRE_DETECTION_TEST_SWITCH|0:1,1:0,2:2
S_FIRE_CARGO_ARM_FWD_LATCHED|EVT_CARGO_FIRE_ARM_SWITCH_FWD|toggle CARGO_ArmedSw[0]
S_FIRE_CARGO_ARM_AFT_LATCHED|EVT_CARGO_FIRE_ARM_SWITCH_AFT|toggle CARGO_ArmedSw[1]
S_FIRE_CARGO_DISCH|EVT_CARGO_FIRE_DISC_SWITCH|hold
S_FLIGHT_DEK_DOOR|EVT_FLT_DK_DOOR_KNOB|0:2,1:0,2:3
S_AILERON_TRIM|EVT_FCTL_AILERON_TRIM|0:1,1:0,2:2
S_RUDDER_TRIM|EVT_FCTL_RUDDER_TRIM|0:1,1:0,2:2
S_THROTTLE_AT_DISENGAGE|EVT_CONTROL_STAND_AT1_DISENGAGE_SWITCH|hold
S_THROTTLE_AT_DISENGAGE_2|EVT_CONTROL_STAND_AT2_DISENGAGE_SWITCH|hold
S_THROTTLE_TOGA|EVT_CONTROL_STAND_TOGA1_SWITCH|hold
S_THROTTLE_TOGA_2|EVT_CONTROL_STAND_TOGA2_SWITCH|hold
S_THROTTLE_FUEL_CUTOFF1|EVT_CONTROL_STAND_ENG1_START_LEVER||?
S_THROTTLE_FUEL_CUTOFF2|EVT_CONTROL_STAND_ENG2_START_LEVER||?";

        internal static readonly IReadOnlyDictionary<string, Pair> Pairs = List.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => l.Split('|')).ToDictionary(p => "system.switches." + p[0], Read, StringComparer.OrdinalIgnoreCase);

        private static Pair Read(string[] p)
        {
            var pair = new Pair { Event = p[1], LookFirst = p.Length > 3 };
            string how = p.Length > 2 ? p[2] : "";
            if (how == "hold") pair.Action = WriteAction.Hold;
            else if (how.StartsWith("toggle ")) { pair.Action = WriteAction.Toggle; pair.State = how.Substring(7); }
            else if (how.Length > 0) pair.Values = how.Split(',').Select(v => v.Split(':')).ToDictionary(v => int.Parse(v[0]), v => double.Parse(v[1]));
            return pair;
        }

        /// <summary>What a ProSim switch is in the PMDG 737, or null when that is not known.</summary>
        public static Pair PairFor(PmdgSdkHeader header, string prosimRef) =>
            Is737(header) && prosimRef != null && Pairs.TryGetValue(prosimRef, out var p) ? p : null;
    }
}
