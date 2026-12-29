using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAOverhead
    {
        private readonly Dictionary<(uint Part, int Module), (ModuleControlSurface Surface, float Angle)> _flapAngles =
            new Dictionary<(uint, int), (ModuleControlSurface, float)>();
        private int _flapLevel;
        private bool _flapStateLoaded;

        private IEnumerable<PartModule> FlapSurfaces()
        {
            var aircraft = S.FcPart != null ? S.FcPart.transform : RefTf;
            foreach (Part part in V.parts)
                foreach (PartModule module in part.Modules)
                {
                    if (IsFarFlap(module)) yield return module;
                    else if (module is ModuleControlSurface surface && !(surface is ModuleAeroSurface))
                    {
                        Transform lift = string.IsNullOrEmpty(surface.transformName) ? surface.transform :
                            part.FindModelTransform(surface.transformName) ?? surface.transform;
                        Vector3 normal = surface.transformDir == ModuleLiftingSurface.TransformDir.X ? lift.right :
                            surface.transformDir == ModuleLiftingSurface.TransformDir.Y ? lift.up : lift.forward;
                        if (Mathf.Abs(Vector3.Dot(normal, aircraft.forward)) > 0.7f)
                            yield return surface;
                    }
                }
        }

        private static bool IsFarFlap(PartModule module) => module.moduleName == "FARControllableSurface" &&
            ReadField(module, "isFlap") is bool flap && flap;

        private void ReadFlaps(out bool available, out int level)
        {
            LoadFlapState();
            available = false;
            level = 0;
            foreach (PartModule module in FlapSurfaces())
            {
                available = true;
                if (module is ModuleControlSurface surface)
                {
                    if (surface.deploy)
                    {
                        var key = (surface.part.persistentId, surface.part.Modules.IndexOf(surface));
                        bool controlled = _flapAngles.TryGetValue(key, out var original) && original.Surface == surface;
                        level = Math.Max(level, controlled ? _flapLevel : 3);
                    }
                }
                else if (ReadField(module, "flapDeflectionLevel") is int farLevel)
                    level = Math.Max(level, farLevel);
            }
        }

        public int FlapLevel => _flapLevel;

        public void StepFlaps(int direction)
        {
            ReadFlaps(out bool available, out int level);
            if (available) SetFlaps(Math.Max(0, Math.Min(3, level + direction)));
        }

        private void ToggleFlaps()
        {
            ReadFlaps(out bool available, out int level);
            if (available) SetFlaps(level == 0 ? 3 : 0);
        }

        private void SetFlaps(int level)
        {
            LoadFlapState();
            foreach (PartModule module in FlapSurfaces())
            {
                if (module is ModuleControlSurface surface)
                {
                    var key = (surface.part.persistentId, surface.part.Modules.IndexOf(surface));
                    if (!_flapAngles.TryGetValue(key, out var original) || original.Surface != surface)
                    {
                        original = (surface, surface.deployAngle);
                        if (level > 0) _flapAngles[key] = original;
                    }
                    surface.deployAngle = level == 0 ? original.Angle : original.Angle * level / 3f;
                    surface.deploy = level != 0;
                }
                else Invoke(module, "SetDeflection", level);
            }
            _flapLevel = level;
            if (level == 0) RestoreFlapAngles();
            else SaveFlapState();
        }

        /// <param name="persist">false only at scene teardown: angles go back to the originals but the saved lever
        /// state is kept, because KSP may write the vessel to the save file after this.</param>
        private void RestoreFlapAngles(bool persist = true)
        {
            foreach (var original in _flapAngles.Values)
                if (original.Surface != null) original.Surface.deployAngle = original.Angle;
            _flapAngles.Clear();
            if (persist) SaveFlapState();
        }

        /// <summary>Writes the lever level and the unscaled angles into the vessel module (only when it changed).</summary>
        private void SaveFlapState()
        {
            var m = Module();
            if (m == null) return;
            string state = "";
            if (_flapLevel > 0 && _flapAngles.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(_flapLevel);
                foreach (var kv in _flapAngles)
                    sb.Append('|').Append(kv.Key.Part).Append(':').Append(kv.Key.Module).Append('=')
                      .Append(kv.Value.Angle.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                state = sb.ToString();
            }
            if (m.flapState != state) m.flapState = state;
        }

        /// <summary>Once per vessel: rebuilds the original-angle table from the save and re-applies the scaled angle,
        /// so the result is the same whether the save caught the scaled or the restored deployAngle.</summary>
        private void LoadFlapState()
        {
            if (_flapStateLoaded || V == null) return;
            _flapStateLoaded = true;
            var m = Module();
            if (m == null || string.IsNullOrEmpty(m.flapState)) return;
            var items = m.flapState.Split('|');
            if (!int.TryParse(items[0], out int level) || level < 1 || level > 3) { m.flapState = ""; return; }
            foreach (string item in items)
            {
                int colon = item.IndexOf(':'), eq = item.IndexOf('=');
                if (colon < 0 || eq < colon ||
                    !uint.TryParse(item.Substring(0, colon), out uint pid) ||
                    !int.TryParse(item.Substring(colon + 1, eq - colon - 1), out int index) ||
                    !float.TryParse(item.Substring(eq + 1), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float angle)) continue;
                foreach (Part part in V.parts)
                {
                    if (part.persistentId != pid) continue;
                    if (index >= 0 && index < part.Modules.Count && part.Modules[index] is ModuleControlSurface surface)
                    {
                        _flapAngles[(pid, index)] = (surface, angle);
                        surface.deployAngle = angle * level / 3f;
                    }
                    break;
                }
            }
            if (_flapAngles.Count > 0) _flapLevel = level;
            SaveFlapState();   // drops entries whose parts are gone (staged / undocked)
        }
    }
}
