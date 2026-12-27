using Godot;
using System;

internal partial class CampusView
{
    // Called at the end of DrawSurvey. v.Level.PresetId names the built-in preset (BP01-BP40) or is null.
    // at(point, height) maps plan metres to view space with the same mapping DrawSurvey uses.
    private void PresetSignature(CampusSurveyView v, Func<CampusPoint, double, Vector3> at)
    {
        if (v.Level.PresetId is not { Length: 4 } id || !int.TryParse(id.AsSpan(2), out int n)) return;
        var saved = _frame;
        if (n <= 10) PresetASignature(id, v, at); else if (n <= 20) PresetBSignature(id, v, at); else if (n <= 30) PresetCSignature(id, v, at); else PresetDSignature(id, v, at);
        _frame = saved;
    }
    // Overview exterior for a building built from a preset. Called by BlockBuilding with _frame at the block's 9 x 7 m plot.
    // Return true when the preset drew the whole building, false to fall back to the generic block.
    private bool PresetExterior(CampusBlock block)
    {
        if (block.PresetId is not { Length: 4 } id || !int.TryParse(id.AsSpan(2), out int n)) return false;
        return n <= 10 ? PresetAExterior(id, block) : n <= 20 ? PresetBExterior(id, block) : n <= 30 ? PresetCExterior(id, block) : PresetDExterior(id, block);
    }
}
