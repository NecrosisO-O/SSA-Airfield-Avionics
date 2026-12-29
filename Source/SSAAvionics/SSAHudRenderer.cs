using System;
using UnityEngine;
using static SSAAvionics.SSAGlCanvas;

namespace SSAAvionics
{
    /// <summary>
    /// HUD combiner page: perspective at 22.3 px/deg on axis. The physical aperture is applied by the shader.
    /// Boresight captain (368, 238), F/O (464, 238). Synthetic runway edges
    /// extend below the glareshield to the optical boundary of each combiner.
    /// Modes: ATM / ORB symbology (AUTO resolves it from the flight phase) and DCLT (minimum set of the resolved regime).
    /// Clear colour is transparent black: the combiner glass shows alpha 0 as clear.
    /// </summary>
    internal sealed class SSAHudRenderer
    {
        internal const int PageWidth = 832, PageHeight = 608;
        internal const float BoresightY = 238, Kx = 22.3f, Ky = Kx, Coaming = 410;
        private const float Focal = Kx * Mathf.Rad2Deg;
        internal static Vector4 Projection(int side) => new Vector4(BoresightX(side)/PageWidth,
            1f-BoresightY/PageHeight,Focal/PageWidth,Focal/PageHeight);
        internal static float BoresightX(int side) => side == 0 ? 368 : 464;

        private const float FieldTop = 116, FieldBottom = 390;
        private const float RailHalf = 127;
        private float SpeedX => Mathf.Max(196,_bx-216);
        private float AltX => Mathf.Min(626,_bx+216);
        private const float LeftCol = 142, RightCol = 690, PageCenter = PageWidth / 2f;
        private const float Row1 = Coaming + 16, Row2 = Coaming + 42, Row3 = Coaming + 68;   // text band, ends above y 495

        internal static readonly Color Green = SSADisplayStyle.Rgb(34, 255, 136), Dim = SSADisplayStyle.Rgb(134, 239, 172),
            Magenta = SSADisplayStyle.Rgb(244, 114, 182), Amber = SSADisplayStyle.Rgb(250, 204, 21),
            Red = SSADisplayStyle.Rgb(255, 70, 55);
        private static readonly string[] SpeedLabels = { "IAS", "SRF", "ORB" };

        private readonly Vector2[] _pts = new Vector2[8];
        private readonly Vector3[] _rays = new Vector3[4];
        private float _bx;
        private Vector2 _bore;

        internal void Draw(SSAGlCanvas c, in SSAHudModel m)
        {
            _bx = BoresightX(m.Side);
            _bore = P(_bx, BoresightY);
            bool dclt = m.Mode == SSAHudMode.Declutter;

            c.Clip(0, 102, PageWidth, Coaming);
            Horizon(c, in m, !dclt, m.Orbital ? 10 : 5);
            if (!m.Orbital && !dclt && m.GsReference.HasValue) GlideslopeReference(c, in m, m.GsReference.Value);
            c.ResetClip();
            if (!m.Orbital && !dclt && (m.RunwayRays != null || m.Pfd.ShowRunway)) Runway(c, in m);
            Waterline(c);
            if (m.Orbital) OrbitMarkers(c, in m, dclt);
            else if (m.Fpv.HasValue) FlightPath(c, in m, dclt);

            SpeedAltitude(c, in m, dclt);
            ModeLabel(c, in m);
            if (m.GearDown) c.Text(AltX + 8, BoresightY - 85, "3G DN", 22, Amber, -1);
            if (!dclt || m.Pfd.EntryActive || m.Pfd.ControlConflict || m.Pfd.Unexpected) Fma(c, in m);
            if (dclt) return;
            c.Box(_bx - 46, 62, _bx + 46, 98, Green, 0, 2.5f);
            c.Number(_bx, 80, Mathf.Repeat(Mathf.Round(m.Heading), 360), 26, Green, 0, 0, 3);
            if (m.Orbital) OrbitData(c, in m);
            else
            {
                Ils(c, in m);
                AtmosphereData(c, in m);
            }
        }

        // ------------------------------------------------------------------------------------------ geometry
        // Input is an angle and bearing about the cockpit nose. Project to the
        // tangent plane used by the shader, keeping true angles for off-scale cues.
        private static float Offset(float degrees) => Focal * Mathf.Tan(Mathf.Clamp(degrees,-70f,70f)*Mathf.Deg2Rad);
        private Vector2 Screen(Vector2 deg)
        {
            float angle = deg.magnitude;
            float scale = angle > .0001f ? Offset(angle)/angle : Kx;
            return P(_bx + deg.x*scale, BoresightY - deg.y*scale);
        }
        private Vector2 Rolled(float x, float y, float roll) => Rotate(P(x, y), _bore, roll);
        private bool InField(Vector2 p) =>
            p.x >= SpeedX + 30 && p.x <= AltX - 30 && p.y >= FieldTop && p.y <= FieldBottom;

        /// <summary>Where the ray from the boresight toward p leaves the marker field.</summary>
        private Vector2 Pin(Vector2 p, out Vector2 unit)
        {
            Vector2 d = p - _bore;
            if (d.sqrMagnitude < 1e-4f) d = P(0, 1);
            unit = d.normalized;
            float t = float.PositiveInfinity;
            // Leave room for the 37 px arrow beyond the pinned symbol.
            const float margin = 40;
            if (unit.x > 1e-5f) t = (AltX - margin - _bx) / unit.x;
            if (unit.x < -1e-5f) t = (SpeedX + margin - _bx) / unit.x;
            if (unit.y > 1e-5f) t = Mathf.Min(t, (Coaming - margin - BoresightY) / unit.y);
            if (unit.y < -1e-5f) t = Mathf.Min(t, (FieldTop + 12 - BoresightY) / unit.y);
            return _bore + unit * t;
        }

        // ------------------------------------------------------------------------------------------ horizon / ladder
        private static bool Window(Vector2 a, Vector2 b, float left, float right, out float lo, out float hi)
        {
            lo = 0; hi = 1;
            return HalfSpace(a.x-left,b.x-left,ref lo,ref hi) && HalfSpace(right-a.x,right-b.x,ref lo,ref hi) &&
                HalfSpace(a.y-BoresightY+47,b.y-BoresightY+47,ref lo,ref hi) &&
                HalfSpace(BoresightY+47-a.y,BoresightY+47-b.y,ref lo,ref hi);
        }

        private void HorizonLine(SSAGlCanvas c, Vector2 a, Vector2 b)
        {
            // The horizon can sweep through the fixed digits in level flight.
            if (Window(a,b,SpeedX-100,SpeedX+12,out float lo,out float hi) ||
                Window(a,b,AltX-12,AltX+126,out lo,out hi))
            {
                if (lo>0) c.Line(a,Vector2.Lerp(a,b,lo),Green,3);
                if (hi<1) c.Line(Vector2.Lerp(a,b,hi),b,Green,3);
            }
            else c.Line(a,b,Green,3);
        }

        private void Horizon(SSAGlCanvas c, in SSAHudModel m, bool full, int step)
        {
            float hy = BoresightY + Offset(m.Pitch), roll = m.Roll;
            HorizonLine(c,Rolled(_bx - 265, hy, roll), Rolled(_bx - 40, hy, roll));
            HorizonLine(c,Rolled(_bx + 40, hy, roll), Rolled(_bx + 265, hy, roll));
            if (!full) return;
            // conformal heading ticks on the horizon line: 10 deg ticks, two-digit labels every 30 deg
            for (int h = 0; h < 360; h += 10)
            {
                float off = Mathf.DeltaAngle(m.Heading, h);
                if (Mathf.Abs(off) > 20) continue;
                float x = _bx + Offset(off) / Mathf.Max(.25f, Mathf.Cos(m.Pitch*Mathf.Deg2Rad));
                bool major = h % 30 == 0;
                var tick = Rolled(x, hy, roll);
                if (Mathf.Abs(tick.y-BoresightY)<65 && (tick.x<SpeedX+16 || tick.x>AltX-16)) continue;
                c.Line(tick, Rolled(x, hy - (major ? 12 : 7), roll), Green, 2.5f);
                if (!major) continue;
                Vector2 t = Rolled(x, hy - 26, roll);
                if (t.y>Coaming-13 || t.y<FieldTop || tick.y>Coaming) continue;
                if ((t - _bore).sqrMagnitude < 50 * 50) continue;     // keep the waterline clear
                c.Number(t.x, t.y, h / 10, 20, Green, 0, 0, 2);
            }
            float end = Mathf.Min(_bx-SpeedX-48,AltX-_bx-64);
            for (int deg = -90; deg <= 90; deg += step)
            {
                if (deg == 0) continue;
                // At 15° and 20° the selected descent line already marks this pitch.
                if (!m.Orbital && m.GsReference.HasValue && Mathf.Abs(deg + m.GsReference.Value) < .01f) continue;
                float y = BoresightY + Offset(m.Pitch-deg), rel = (y - BoresightY) / Ky;
                if (rel < -5.6f || rel > 6.6f) continue;
                float tick = deg > 0 ? 12 : -12;     // rung end ticks point toward the horizon
                float w = deg > 0 ? 2.5f : 2f;
                for (int s = -1; s <= 1; s += 2)
                {
                    _pts[0] = Rolled(_bx + s * end, y + tick, roll);
                    _pts[1] = Rolled(_bx + s * end, y, roll);
                    if (deg > 0)
                    {
                        _pts[2] = Rolled(_bx + s * 52, y, roll);
                        c.Polyline(_pts, 3, Green, w);
                    }
                    else
                    {   // dashed below the horizon
                        float dash = (end-52)/5;
                        _pts[2] = Rolled(_bx + s * (end-dash), y, roll);
                        c.Polyline(_pts, 3, Green, w);
                        c.Line(Rolled(_bx+s*(end-2*dash),y,roll),Rolled(_bx+s*(52+2*dash),y,roll),Green,w);
                        c.Line(Rolled(_bx+s*(52+dash),y,roll),Rolled(_bx+s*52,y,roll),Green,w);
                    }
                    Vector2 t = Rolled(_bx + s * (end+20), y, roll);
                    if (t.x<SpeedX+22 || t.x>AltX-38 || t.y>Coaming-13 || t.y<FieldTop) continue;
                    c.Number(t.x, t.y, Math.Abs(deg), 20, Green, 0);
                }
            }
        }

        private void GlideslopeReference(SSAGlCanvas c, in SSAHudModel m, float angle)
        {
            float y = BoresightY + Offset(m.Pitch + angle);
            if (y < FieldTop || y > FieldBottom + 10) return;
            Vector2 mid = Rolled(_bx, y, m.Roll);
            Vector2 along = Rotate(Vector2.right, Vector2.zero, m.Roll);
            // Keep the upright number inside the speed trend bar as the reference banks.
            // Slide along the actual descent line, leaving its projected angle unchanged.
            float halfWidth = .5f * c.Measure(angle < 10 ? "-0.0" : "-00.0", 20);
            float left = SpeedX + 22 + halfWidth;
            float reach = 172;
            if (along.x > .001f) reach = Mathf.Min(reach, (mid.x - left) / along.x);
            // Allow for the heading window above and the localizer scale below.
            if (along.y > .001f) reach = Mathf.Min(reach, (mid.y - (FieldTop - 10)) / along.y);
            if (along.y < -.001f && mid.y < FieldBottom - 26)
                reach = Mathf.Min(reach, (FieldBottom - 26 - mid.y) / -along.y);
            Vector2 label = mid - along * reach;
            bool visible = label.x + halfWidth < AltX - 46 && label.y <= Coaming - 12 &&
                (label.y <= FieldBottom - 26 || label.x + halfWidth < _bx - 120);
            float gap = halfWidth * Mathf.Abs(along.x) + 10 * Mathf.Abs(along.y) + 9;
            for (float x = -132; x < 180; x += 34)
            {
                if (visible && x < gap - reach) continue;
                if (mid.x + (x+18)*along.x >= AltX-36) continue;
                c.Line(mid + along * x, mid + along * (x + 18), Green, 2.5f);
            }
            if (visible) c.Number(label.x, label.y, -angle, 20, Green, 0, 1);
        }

        // Use the same eye and perspective as the combiner shader. A displaced
        // eye can see only part of the page through the physical glass.
        internal static bool ProjectRim(Matrix4x4 deck, Vector3 eye, int side, Vector3[] rim, Vector2[] page)
        {
            for (int i=0;i<rim.Length;i++)
            {
                Vector3 delta = deck.MultiplyPoint3x4(rim[i])-eye;
                if (delta.z >= -.01f) return false;
                page[i] = P(BoresightX(side)+Focal*delta.x/delta.z, BoresightY+Focal*delta.y/delta.z);
            }
            return true;
        }

        // Keep the perspective denominator until both endpoints have been
        // clipped. An edge can cross the entire display with both ends outside,
        // or run behind the eye as the aircraft crosses the green lights.
        private static bool HalfSpace(float a,float b,ref float lo,ref float hi)
        {
            if (a < 0 && b < 0) return false;
            if (a < 0) lo = Mathf.Max(lo,a/(a-b));
            if (b < 0) hi = Mathf.Min(hi,a/(a-b));
            return lo <= hi;
        }

        private static Vector2 Divide(Vector3 p) => P(p.x/p.z,p.y/p.z);
        private Vector3 PageRay(Vector3 r) => new Vector3(_bx*r.z + Focal*r.x, BoresightY*r.z - Focal*r.y, r.z);

        private static bool ClipEdge(Vector3 a, Vector3 b, Vector2[] rim, float margin, out Vector2 p, out Vector2 q)
        {
            p = q = Vector2.zero;
            float lo = 0, hi = 1;
            if (!HalfSpace(a.z-.001f,b.z-.001f,ref lo,ref hi) ||
                !HalfSpace(a.x-margin*a.z,b.x-margin*b.z,ref lo,ref hi) ||
                !HalfSpace((PageWidth-margin)*a.z-a.x,(PageWidth-margin)*b.z-b.x,ref lo,ref hi) ||
                !HalfSpace(a.y-margin*a.z,b.y-margin*b.z,ref lo,ref hi) ||
                !HalfSpace((PageHeight-margin)*a.z-a.y,(PageHeight-margin)*b.z-b.y,ref lo,ref hi)) return false;
            if (rim != null)
            {
                Vector2 edge = rim[rim.Length-1];
                for (int i=0;i<rim.Length;i++)
                {
                    Vector2 next = rim[i], n = P(edge.y-next.y,next.x-edge.x);
                    float offset = Vector2.Dot(n,edge)+margin*n.magnitude;
                    if (!HalfSpace(n.x*a.x+n.y*a.y-offset*a.z, n.x*b.x+n.y*b.y-offset*b.z,ref lo,ref hi)) return false;
                    edge = next;
                }
            }
            p = Divide(Vector3.Lerp(a,b,lo));
            q = Divide(Vector3.Lerp(a,b,hi));
            return (p-q).sqrMagnitude > .25f;
        }

        private static bool DrawEdge(SSAGlCanvas c, Vector3 a, Vector3 b, Vector2[] rim, float width)
        {
            if (!ClipEdge(a,b,rim,5,out Vector2 p,out Vector2 q)) return false;
            c.Line(p,q,Dim,width);
            return true;
        }

        private void Runway(SSAGlCanvas c, in SSAHudModel m)
        {
            Vector3 aim = Vector3.zero;
            for (int i = 0; i < 4; i++)
            {
                Vector3 ray;
                if (m.RunwayRays != null) ray = m.RunwayRays[i];
                else
                {
                    Vector2 deg = m.Pfd.Runway[i];
                    float angle = deg.magnitude*Mathf.Deg2Rad;
                    Vector2 lateral = deg.normalized*Mathf.Sin(angle);
                    ray = new Vector3(lateral.x,lateral.y,Mathf.Cos(angle));
                }
                _rays[i] = PageRay(ray);
                aim += ray;
            }
            bool visible = false;
            for (int i=0;i<4;i++)
                visible |= DrawEdge(c,_rays[i],_rays[(i+1)%4],m.Aperture,2);
            visible |= DrawEdge(c,_rays[0]+_rays[1],_rays[2]+_rays[3],m.Aperture,1.5f);
            if (visible) return;
            Vector2 u = P(aim.x,-aim.y).normalized;
            var origin = new Vector3(_bx,BoresightY,1);
            if (!ClipEdge(origin,origin+new Vector3(u.x,u.y,0)*1200,m.Aperture,22,out _,out Vector2 tip)) return;
            Chevron(c,tip,u,Dim);
            Vector2 label = tip-u*34;
            if (label.y < FieldTop && Mathf.Abs(label.x-_bx)<80) label.x = _bx+(u.x<0 ? -85 : 85);
            c.Text(label.x,label.y,"RWY",18,Dim,0);
        }

        private void Waterline(SSAGlCanvas c)
        {
            _pts[0] = P(_bx - 30, BoresightY);
            _pts[1] = P(_bx - 11, BoresightY);
            _pts[2] = P(_bx, BoresightY + 11);
            _pts[3] = P(_bx + 11, BoresightY);
            _pts[4] = P(_bx + 30, BoresightY);
            c.Polyline(_pts, 5, Green, 3);
        }

        // ------------------------------------------------------------------------------------------ ATM symbols
        private void FlightPath(SSAGlCanvas c, in SSAHudModel m, bool dclt)
        {
            Vector2 p = Screen(m.Fpv.Value);
            if (!InField(p))
            {
                Vector2 e = Pin(p, out Vector2 u);
                FpvSymbol(c, e, Green);
                PinArrow(c, e, u, 14, Green, "FPV", m.Fpv.Value.magnitude);
                return;
            }
            FpvSymbol(c, p, Green);
            if (dclt) return;
            float cy = p.y - Mathf.Clamp(m.Acceleration, -4, 4) * 9;     // acceleration caret on the left wing
            if (cy >= FieldTop && cy <= Coaming - 10 && p.x - 54 > SpeedX)
            {
                c.Line(p.x - 52, cy - 7, p.x - 44, cy, Green, 3);
                c.Line(p.x - 44, cy, p.x - 52, cy + 7, Green, 3);
            }
            if (!m.ShowGuidance) return;
            Vector2 q = p + P(m.Pfd.HideRollBar ? 0 : Mathf.Clamp(m.CueBank * 3, -110, 110),
                              m.Pfd.HidePitchBar ? 0 : Mathf.Clamp(-m.CuePitch * Ky, -140, 140));
            if (!InField(q))
            {
                // An out-of-view command must not look like a capturable guidance circle.
                Vector2 dir = (q - p).normalized;
                Vector2 tip = P(Mathf.Clamp(q.x, SpeedX + 30, AltX - 30), Mathf.Clamp(q.y, FieldTop, FieldBottom));
                Chevron(c, tip + dir * 14, dir, Magenta);
                return;
            }
            // A single needle follows the controlled axis only, just as on the PFD.
            if (m.Pfd.HidePitchBar || m.Pfd.HideRollBar)
            {
                if (m.Pfd.HidePitchBar) c.Line(q.x, q.y - 17, q.x, q.y + 17, Magenta, 3.5f);
                else c.Line(q.x - 17, q.y, q.x + 17, q.y, Magenta, 3.5f);
                return;
            }
            c.Circle(q, 7, Magenta, 3.5f);
            c.Line(q.x - 18, q.y, q.x - 9, q.y, Magenta, 3.5f);
            c.Line(q.x + 9, q.y, q.x + 18, q.y, Magenta, 3.5f);
        }

        private static void FpvSymbol(SSAGlCanvas c, Vector2 p, Color col)
        {
            c.Circle(p, 12, col, 3);
            c.Line(p.x - 36, p.y, p.x - 12, p.y, col, 3);
            c.Line(p.x + 12, p.y, p.x + 36, p.y, col, 3);
            c.Line(p.x, p.y - 12, p.x, p.y - 24, col, 3);
        }

        private void Ils(SSAGlCanvas c, in SSAHudModel m)
        {
            if (m.Pfd.Loc.HasValue)
            {
                float y = FieldBottom - 4;
                c.Line(_bx - 110, y, _bx + 110, y, Green, 2.5f);
                for (int k = -2; k <= 2; k++) if (k != 0) c.Circle(P(_bx + k * 50, y), 4, Green, 2);
                Diamond(c, _bx + Mathf.Clamp(m.Pfd.Loc.Value, -2.2f, 2.2f) * 50, y);
            }
            if (m.Pfd.Glideslope.HasValue)
            {
                float x = AltX - 24;
                c.Line(x, BoresightY - 100, x, BoresightY + 100, Green, 2.5f);
                for (int k = -2; k <= 2; k++) if (k != 0) c.Circle(P(x, BoresightY + k * 45), 4, Green, 2);
                Diamond(c, x, BoresightY + Mathf.Clamp(m.Pfd.Glideslope.Value, -2.2f, 2.2f) * 45);
            }
        }

        private void Diamond(SSAGlCanvas c, float x, float y)
        {
            _pts[0] = P(x - 9, y);
            _pts[1] = P(x, y - 10);
            _pts[2] = P(x + 9, y);
            _pts[3] = P(x, y + 10);
            c.Polyline(_pts, 4, Magenta, 3, true);
        }

        private void AtmosphereData(SSAGlCanvas c, in SSAHudModel m)
        {
            ref readonly SSAPfdModel p = ref m.Pfd;
            // Keep the fixed labels under their own tape windows, clear of the deck and LOC.
            float left = SpeedX - 14, right = AltX + 16;
            const int f = 19;
            c.Number(left, 303, p.Mach, f, Dim, 1, 2, prefix: "M ");
            if (p.EntryActive)
                c.Number(left, 328, p.EntryBeta, f, Dim, 1, 1, prefix: "SLIP ", suffix: "°", sign: true);
            else if (p.GroundSpeed >= 10 && !float.IsNaN(m.AoA) && !float.IsInfinity(m.AoA))
                c.Number(left, 328, m.AoA, f, Dim, 1, 1, prefix: "A ", suffix: "°");
            c.Number(left, 353, m.GForce, f, Dim, 1, 2, prefix: "G ");
            if (p.Phase == SSAFlightPhase.Ascent && p.ApKm.HasValue)
            {
                c.Number(right, 303, p.ApKm.Value, f, Dim, -1, 1, prefix: "AP ", suffix: " KM");
                if (!p.EntryActive && p.TimeToAp.HasValue) c.Duration(right, 353, p.TimeToAp.Value, f, Dim, -1);
            }
            else if (p.RadioAltitude.HasValue) c.Number(right, 303, p.RadioAltitude.Value, f, Dim, -1, prefix: "R ", suffix: "m");
            c.Number(right, 328, p.VerticalSpeed, f, Dim, -1, 1, prefix: "V ", sign: true);
            if (p.Phase == SSAFlightPhase.Entry || p.EntryActive) c.Number(right, 353, p.DynamicPressure, f, Dim, -1, 1, prefix: "Q ", suffix: " KPA");
            if (p.IlsId == null) return;
            float y = 379;
            float x = SpeedX - 84;
            c.Text(x, y, p.RunwayId, f, Dim);
            x += c.Measure(p.RunwayId, f);
            c.Number(x, y, p.Frequency, f, Dim, -1, 2, prefix: "  ");
            if (m.GsReference.HasValue && !p.EntryActive && p.Phase != SSAFlightPhase.Ascent && p.Phase != SSAFlightPhase.Entry)
                c.Number(right, 353, m.SelectedGs ?? m.GsReference.Value, f, Dim, -1, 1, prefix: "GS ", suffix: "°");
            c.Number(right, y, p.Dme, f, Dim, -1, 1, suffix: " KM");
        }

        // ------------------------------------------------------------------------------------------ ORB symbols
        private void OrbitMarkers(SSAGlCanvas c, in SSAHudModel m, bool dclt)
        {
            ref readonly SSAPfdModel p = ref m.Pfd;
            Vector2? pro = null, retro = null;
            for (int i = 0; i < p.MarkerCount; i++)
            {
                if (p.Markers[i].Kind == SSAMarkerKind.Prograde) pro = p.Markers[i].Direction;
                if (p.Markers[i].Kind == SSAMarkerKind.Retrograde) retro = p.Markers[i].Direction;
            }
            if (p.Reference == SSAReference.Surface && !pro.HasValue && m.Fpv.HasValue)
            {   // surface reference: the FPV is the surface prograde
                pro = m.Fpv.Value;
                Vector2 d = m.Fpv.Value;
                float a = d.magnitude;
                retro = a > 1e-3f ? -d / a * (180 - a) : P(0, -180);
            }
            bool proNearer = pro.HasValue && (!retro.HasValue || pro.Value.magnitude <= retro.Value.magnitude);
            Color vel = m.TargetRelative ? Magenta : Green;
            string pre = m.TargetRelative ? "T-" : "";
            if (pro.HasValue) Marker(c, SSAMarkerKind.Prograde, pro.Value, vel, proNearer, !dclt || proNearer, pre + "PRO");
            if (retro.HasValue) Marker(c, SSAMarkerKind.Retrograde, retro.Value, vel, !proNearer, !dclt || !proNearer, pre + "RTR");
            for (int i = 0; i < p.MarkerCount; i++)
            {
                SSAPfdMarker k = p.Markers[i];
                switch (k.Kind)
                {
                    case SSAMarkerKind.Node:
                        Marker(c, k.Kind, k.Direction, Magenta, true, true, "NODE");
                        break;
                    case SSAMarkerKind.Target:
                        if (!dclt) Marker(c, k.Kind, k.Direction, Magenta, true, true, "TGT");
                        break;
                    case SSAMarkerKind.Normal:
                    case SSAMarkerKind.AntiNormal:
                    case SSAMarkerKind.RadialOut:
                    case SSAMarkerKind.RadialIn:
                        if (!dclt) Marker(c, k.Kind, k.Direction, Green, false, true, null);
                        break;
                }
            }
        }

        /// <summary>Navball-shaped marker; off the field it is pinned to the edge with an arrow (pinnable kinds) or hidden.</summary>
        private void Marker(SSAGlCanvas c, SSAMarkerKind kind, Vector2 deg, Color col, bool pinnable, bool show, string label)
        {
            if (!show) return;
            Vector2 p = Screen(deg);
            bool inside = InField(p) && deg.magnitude < 89;
            if (!inside && !pinnable) return;
            Vector2 u = Vector2.zero;
            if (!inside) p = Pin(p, out u);
            Symbol(c, kind, p, col);
            if (!inside) PinArrow(c, p, u, 15, col, label, deg.magnitude);
            else if (label != null && (kind == SSAMarkerKind.Node || kind == SSAMarkerKind.Target))
                c.Text(p.x + 26, p.y, label, 18, col, -1);
        }

        private static void Chevron(SSAGlCanvas c, Vector2 tip, Vector2 u, Color col)
        {
            Vector2 n = P(-u.y, u.x);
            c.Line(tip - u * 10 + n * 8, tip, col, 3.5f);
            c.Line(tip, tip - u * 10 - n * 8, col, 3.5f);
        }

        private void PinArrow(SSAGlCanvas c, Vector2 p, Vector2 u, float r, Color col, string label, float angle)
        {
            Chevron(c, p + u * (r + 22), u, col);
            if (label == null) return;
            Vector2 t = p - u * (r + 26);
            if (Mathf.Abs(u.x) > Mathf.Abs(u.y)) t = P(p.x - u.x * 30, p.y + (p.y > FieldBottom - 30 ? -30 : 30));
            float w = c.Measure(label, 18) + c.Measure(" 000°", 18);
            float x = t.x - w / 2;
            c.Text(x, t.y, label, 18, col, -1);
            c.Number(x + c.Measure(label, 18), t.y, Mathf.Round(angle), 18, col, -1, prefix: " ", suffix: "°");
        }

        private void Symbol(SSAGlCanvas c, SSAMarkerKind kind, Vector2 p, Color col)
        {
            const float r = 13, w = 3;
            switch (kind)
            {
                case SSAMarkerKind.Prograde:
                    c.Circle(p, r, col, w);
                    c.Sector(p, 2.5f, 0, 360, col, 10);
                    c.Line(p + P(0, -r), p + P(0, -r - 12), col, w);
                    c.Line(p + P(-r, 0), p + P(-r - 12, 0), col, w);
                    c.Line(p + P(r, 0), p + P(r + 12, 0), col, w);
                    break;
                case SSAMarkerKind.Retrograde:
                    c.Circle(p, r, col, w);
                    c.Line(p + P(-9, -9), p + P(9, 9), col, w);
                    c.Line(p + P(-9, 9), p + P(9, -9), col, w);
                    c.Line(p + P(0, r), p + P(0, r + 12), col, w);
                    c.Line(p + P(-11, -7), p + P(-21, -13), col, w);
                    c.Line(p + P(11, -7), p + P(21, -13), col, w);
                    break;
                case SSAMarkerKind.Normal:
                case SSAMarkerKind.AntiNormal:
                    _pts[0] = p + P(0, -14);
                    _pts[1] = p + P(13, 9);
                    _pts[2] = p + P(-13, 9);
                    c.Polyline(_pts, 3, col, w, true);
                    if (kind == SSAMarkerKind.Normal) c.Sector(p, 2.5f, 0, 360, col, 10);
                    else
                    {
                        c.Line(p + P(0, 9), p + P(0, 20), col, w);
                        c.Line(p + P(-8, -4), p + P(-16, -10), col, w);
                        c.Line(p + P(8, -4), p + P(16, -10), col, w);
                    }
                    break;
                case SSAMarkerKind.RadialOut:
                case SSAMarkerKind.RadialIn:
                    c.Circle(p, 12, col, w);
                    bool outward = kind == SSAMarkerKind.RadialOut;
                    for (int a = 45; a < 360; a += 90)
                        c.Line(Polar(p, outward ? 12 : 4, a), Polar(p, outward ? 22 : 12, a), col, w);
                    if (outward) c.Sector(p, 2.5f, 0, 360, col, 10);
                    break;
                case SSAMarkerKind.Node:
                    c.Circle(p, 15, col, 3.5f);
                    for (int a = 0; a < 360; a += 90) c.Line(Polar(p, 8, a), Polar(p, 15, a), col, 3.5f);
                    break;
                case SSAMarkerKind.Target:
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                        {
                            _pts[0] = p + P(sx * 15, sy * 8);
                            _pts[1] = p + P(sx * 15, sy * 15);
                            _pts[2] = p + P(sx * 8, sy * 15);
                            c.Polyline(_pts, 3, col, 3);
                        }
                    c.Sector(p, 2.5f, 0, 360, col, 10);
                    break;
            }
        }

        private void OrbitData(SSAGlCanvas c, in SSAHudModel m)
        {
            ref readonly SSAPfdModel p = ref m.Pfd;
            float y0 = Row1;
            if (p.ApKm.HasValue)
            {
                c.Number(LeftCol + 158, y0, p.ApKm.Value, 22, Dim, 1, 1, prefix: "AP ", suffix: " KM");
                if (p.TimeToAp.HasValue) c.Duration(LeftCol + 250, y0, p.TimeToAp.Value, 22, Dim, 1);
            }
            else c.Text(LeftCol, y0, "AP ---", 22, Dim);
            if (p.PeKm.HasValue)
            {
                Color pe = m.PeInAtmosphere ? Amber : Dim;
                c.Number(LeftCol + 158, Row2, p.PeKm.Value, 22, pe, 1, 1, prefix: "PE ", suffix: " KM");
                if (m.TimeToPe.HasValue) c.Duration(LeftCol + 250, Row2, m.TimeToPe.Value, 22, pe, 1);
            }
            c.Number(RightCol, y0, m.Inclination, 22, Dim, 1, 1, prefix: "I ", suffix: "°");
            c.Number(RightCol, Row2, p.VerticalSpeed, 22, Dim, 1, 1, prefix: "V ", sign: true);

            // node / target: one line across the bottom row (rows 1-2 carry AP/PE left and I/V right)
            float y = Row3;
            if (p.HasNode)
            {
                if (m.Burning)
                {
                    c.Number(PageCenter, y, p.NodeDeltaV, 30, Magenta, 0, prefix: "ΔV ", suffix: " M/S");
                    return;
                }
                const int f = 22;
                float w = c.Measure("NODE ΔV 0000   BURN 0:00   TIG -00:00", f), x = PageCenter - w / 2;
                c.Number(x, y, p.NodeDeltaV, f, Magenta, -1, prefix: "NODE ΔV ");
                c.Duration(x + w, y, p.Ignition, f, Magenta, 1, prefix: "TIG ", sign: true);
                if (!double.IsNaN(p.BurnSeconds))
                    c.Duration(x + c.Measure("NODE ΔV 0000   BURN 0:00", f), y, p.BurnSeconds, f, Magenta, 1, prefix: "BURN ");
            }
            else if (p.TargetKm.HasValue)
            {
                const int f = 20;
                float w = c.Measure("TGT 000.00 KM   CLOSING 00.0 M/S   CA 00.00 @ 00:00", f), x = PageCenter - w / 2;
                c.Number(x, y, p.TargetKm.Value, f, Magenta, -1, p.TargetKm.Value < 100 ? 2 : 0, prefix: "TGT ", suffix: " KM");
                float x1 = x + c.Measure("TGT 000.00 KM   ", f);
                if (m.ClosingSpeed.HasValue)
                    c.Number(x1, y, Mathf.Abs(m.ClosingSpeed.Value), f, Magenta, -1, 1,
                        prefix: m.ClosingSpeed.Value >= 0 ? "CLOSING " : "OPENING ", suffix: " M/S");
                if (m.ClosestKm.HasValue)
                {
                    float x2 = x1 + c.Measure("CLOSING 00.0 M/S   ", f);
                    c.Number(x2, y, m.ClosestKm.Value, f, Magenta, -1, m.ClosestKm.Value < 100 ? 2 : 0, prefix: "CA ");
                    c.Duration(x + w, y, m.ClosestIn, f, Magenta, 1, prefix: "@ ");
                }
            }
        }

        // ------------------------------------------------------------------------------------------ common data
        private void SpeedAltitude(SSAGlCanvas c, in SSAHudModel m, bool dclt)
        {
            ref readonly SSAPfdModel p = ref m.Pfd;
            float sx = SpeedX, ax = AltX, y = BoresightY;
            bool km = p.Kilometres;
            float alt = km ? p.Altitude / 1000 : p.Altitude;
            if (!dclt)
            {
                c.Line(sx, y - RailHalf, sx, y + RailHalf, Green, 2.5f);
                c.Line(ax, y - RailHalf, ax, y + RailHalf, Green, 2.5f);
                RailTicks(c, sx, -10, p.Speed, 10);                    // ticks scroll like a tape: 45 px per step
                RailTicks(c, ax, 10, alt, km ? 1 : 100);
                if (!m.Orbital) c.Line(sx + 8, y, sx + 8, y - Mathf.Clamp(m.SpeedTrend * 2, -140, 140), Green, 3.5f);
            }
            c.Box(sx - 92, y - 20, sx - 6, y + 20, Green, 0, 2.5f);
            c.Number(sx - 12, y, p.Speed, 30, Green, 1, m.TargetRelative && Mathf.Abs(p.Speed) < 100 ? 1 : 0);
            c.Box(ax + 6, y - 20, ax + 118, y + 20, Green, 0, 2.5f);
            c.Number(ax + 112, y, alt, 30, Green, 1, km ? 1 : 0);
            if (p.EntryActive)
            {
                // Keep the actual angle and signed correction in view even above
                // the atmosphere, with orbital markers or declutter selected.
                c.Number(sx - 8, y - 34, p.EntryAlpha, 19, Green, 1, 1, prefix: "A ", suffix: "°");
                c.Number(ax + 10, y - 34, p.EntryTarget - p.EntryAlpha, 19, p.EntryLimited ? Amber : Magenta,
                    -1, 1, prefix: "ERR ", suffix: "°", sign: true);
                if (km) c.Text(ax + 62, y + 34, "KM", 20, Dim, 0);
                if (m.SpeedLabel != null) c.Text(sx - 49, y + 34, m.SpeedLabel, 20, Dim, 0);
                return;
            }
            if (dclt) return;
            // Reserve the slot above the boxes for MCP selections.
            if (km) c.Text(ax + 62, m.Orbital ? y - 34 : y + 34, "KM", 20, Dim, 0);
            if (m.SpeedLabel != null) c.Text(sx - 49, m.Orbital ? y - 34 : y + 34, m.SpeedLabel, 20, Dim, 0);
            if (m.Orbital) return;
            if (p.SpeedTarget.HasValue)
            {
                // left-aligned on the box: from the CMD eye the HUD strut hides anything left of the box
                if (p.SpeedTargetMach) c.Number(sx - 92, y - 34, p.SpeedTarget.Value, 20, Magenta, -1, 2, prefix: "M ");
                else c.Number(sx - 92, y - 34, p.SpeedTarget.Value, 20, Magenta, -1, prefix: "SPD ");
            }
            if (p.AltitudeTarget.HasValue) c.Number(ax + 112, y - 34, p.AltitudeTarget.Value, 20, Magenta, 1, prefix: "ALT ");
        }

        private static void RailTicks(SSAGlCanvas c, float x, float dir, float value, float step)
        {
            const float spacing = 45;
            float phase = Mathf.Repeat(value / step, 1) * spacing;
            for (int i = -4; i <= 4; i++)
            {
                float y = BoresightY + i * spacing + phase;
                if (Mathf.Abs(y - BoresightY) > RailHalf || Mathf.Abs(y - BoresightY) < 24) continue;
                c.Line(x, y, x + dir, y, Green, 2.5f);
            }
        }

        private void Fma(SSAGlCanvas c, in SSAHudModel m)
        {
            ref readonly SSAPfdModel p = ref m.Pfd;
            // Keep the owner and active axes together. Armed modes stay on the PFD.
            string a = p.FmcSpeed ? "FMC SPD" : p.FmaSpeed.HasValue ? (p.FmaMach ? "MCP M" : "MCP SPD") :
                p.At == "ARM" ? null : p.At;
            string roll = p.GuidanceOnly ? null : p.RollMode;
            string pitch = p.GuidanceOnly ? null : p.PitchMode;
            int n = (string.IsNullOrEmpty(p.Ap) ? 0 : 1) + (string.IsNullOrEmpty(a) ? 0 : 1) +
                (string.IsNullOrEmpty(roll) ? 0 : 1) + (string.IsNullOrEmpty(pitch) ? 0 : 1);
            const float gap = 29;
            float Width(string label) => string.IsNullOrEmpty(label) ? 0 : c.Measure(label, 22);
            float w = Width(p.Ap) + Width(a) + Width(roll) + Width(pitch);
            int size = w > 0 ? Mathf.Clamp(Mathf.FloorToInt((472 - gap * (n - 1)) * 22 / w), 16, 22) : 22;
            float x = PageCenter - (w * size / 22 + gap * (n - 1)) * .5f;
            bool first = true;
            int boxes = p.FmaBoxes;
            void Item(string s, int mask, bool manual)
            {
                if (string.IsNullOrEmpty(s)) return;
                if (!first)
                {
                    c.Line(x + gap / 2, 33, x + gap / 2, 51, Dim, 2);
                    x += gap;
                }
                float right = x + c.Measure(s, size);
                if ((boxes & mask) != 0) c.Box(x - 6, 27, right + 6, 57, Green, 0, 2);
                c.Text(x, 42, s, size, manual ? Dim : Green);
                first = false;
                x = right;
            }
            Item(p.Ap, 8, p.Ap == "MAN" || p.Ap == "FBW" || p.Ap == "CMD ARM");
            Item(a, 1, false);
            Item(roll, p.CoupledAttitude ? 6 : 2, p.RollManual);
            Item(pitch, 4, p.PitchManual);
            float alertX = m.Side == 0 ? 218 : 614;
            if (p.ControlConflict || p.Unexpected || p.EntryLimited || p.Inhibited || p.AfNotice == "AP DISC")
                c.Text(alertX, 80, p.ControlConflict ? "CTL CONFLICT" : p.Unexpected ? "AP DISC" : p.AfNotice,
                    20, p.Unexpected && !p.ControlConflict ? Red : Amber, 0);
            else if (p.EntryActive && p.JetsActive) c.Text(alertX, 80, "RCS ACT", 20, Green, 0);
        }

        private void ModeLabel(SSAGlCanvas c, in SSAHudModel m)
        {
            // Captain: top right of the lens; F/O mirrored to the top left (the lens top corners are round).
            float x = m.Side == 0 ? PageCenter + 168 : PageCenter - 168;
            string s;
            switch (m.Mode)
            {
                case SSAHudMode.Auto: s = m.Orbital ? "AUTO ORB" : "AUTO ATM"; break;
                case SSAHudMode.Atm: s = "ATM"; break;
                case SSAHudMode.Orb: s = "ORB"; break;
                default: s = "DCLT"; break;
            }
            c.Text(x, 80, s, 22, Dim, 0);
            if (m.Mode != SSAHudMode.Auto || m.ModeBox)
            {
                float w = c.Measure(s, 22) / 2 + 12;
                c.Box(x - w, 64, x + w, 96, Dim, 0, 2);
            }
        }
    }
}
