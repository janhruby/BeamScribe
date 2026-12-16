using System;
using System.Collections.Generic;

namespace BeamScribe.Core.Grbl;

public static class GrblErrorCatalog
{
    private static readonly Dictionary<int, string> Errors = new()
    {
        [1] = "G-code words consist of a letter and a value. Letter was not found.",
        [2] = "Numeric value format is not valid or missing an expected value.",
        [3] = "Grbl '$' system command was not recognized or supported.",
        [4] = "Negative value received for an expected positive value.",
        [5] = "Homing cycle is not enabled via settings ($22=1).",
        [6] = "Minimum step pulse time must be greater than 3 usec.",
        [7] = "EEPROM read failed. Reset and restored to default values.",
        [8] = "Grbl '$' command cannot be used unless Grbl is IDLE.",
        [9] = "G-code locked out during alarm or jog state.",
        [10] = "Soft limits cannot be enabled without homing also enabled.",
        [11] = "Max characters per line exceeded. Line was not processed.",
        [12] = "Grbl '$' setting value exceeds the maximum step rate supported.",
        [13] = "Safety door detected as opened and door state initiated.",
        [14] = "Build info or startup line exceeded EEPROM line length limit.",
        [15] = "Jog target exceeds machine travel. Command ignored.",
        [16] = "Jog command with no '=' or contains prohibited g-code.",
        [17] = "Laser mode requires PWM output.",
        [20] = "Unsupported or invalid g-code command found in block.",
        [21] = "More than one g-code command from same modal group found in block.",
        [22] = "Feed rate has not yet been set or is undefined.",
        [23] = "G-code command in block requires an integer value.",
        [24] = "Two G-code commands that both require the use of XYZ axis words were detected.",
        [25] = "A G-code word was repeated in the block.",
        [26] = "A G-code command requires XYZ axis words, and none were found.",
        [27] = "N line number value is not within the valid range of 1 - 9,999,999.",
        [28] = "A G-code command was sent, but is missing some required P or L value words.",
        [29] = "Grbl supports six work coordinate systems G54-G59. G59.1/.2/.3 are not supported.",
        [30] = "G53 only allowed with G0 and G1 motion modes.",
        [31] = "Unused axis words found in block when G80 active.",
        [32] = "No axis words found in block for G2/G3 arc command.",
        [33] = "The motion command has an invalid target (arc geometry invalid).",
        [34] = "Arc radius value is invalid.",
        [35] = "No axis words or offsets found in G2/G3 arc.",
        [36] = "Unused value words found in block.",
        [37] = "G43.1 dynamic tool length offset cannot apply to an axis other than Z.",
        [38] = "Tool number greater than max supported value."
    };

    private static readonly Dictionary<int, string> Alarms = new()
    {
        [1] = "Hard limit triggered. Machine position likely lost; re-homing recommended.",
        [2] = "G-code motion target exceeds machine travel. Position safely retained.",
        [3] = "Reset while in motion. Grbl cannot guarantee position; re-home.",
        [4] = "Probe fail. Probe is not in expected initial state before probing cycle.",
        [5] = "Probe fail. Probe did not contact workpiece within programmed travel.",
        [6] = "Homing fail. Reset during active homing cycle.",
        [7] = "Homing fail. Safety door opened during active homing cycle.",
        [8] = "Homing fail. Cycle failed to clear limit switch when pulling off.",
        [9] = "Homing fail. Could not find limit switch within search distance.",
        [10] = "Homing fail. On dual axis machines, could not find second limit switch."
    };

    public static string Describe(string line)
    {
        if (line.StartsWith("error:", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(line.AsSpan(6).Trim(), out int errCode))
        {
            return Errors.TryGetValue(errCode, out var desc)
                ? $"error:{errCode} - {desc}"
                : line;
        }

        if (line.StartsWith("ALARM:", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(line.AsSpan(6).Trim(), out int alarmCode))
        {
            return Alarms.TryGetValue(alarmCode, out var desc)
                ? $"ALARM:{alarmCode} - {desc}"
                : line;
        }

        return line;
    }
}
