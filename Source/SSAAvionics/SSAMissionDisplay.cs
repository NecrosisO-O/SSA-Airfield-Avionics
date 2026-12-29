using System;
using UnityEngine;
using Device = SSAAvionics.SSAMissionDevice;

namespace SSAAvionics
{
    /// <summary>MAS creates one module per prop. Only the active page reads flight data.</summary>
    public sealed class SSAMissionDisplay : SSADisplayModule
    {
        private enum Page { Orb, Dock, Sys, Life }
        private Page _page;
        internal void SillPageIndex(int index){_page=(Page)index;}
        private readonly SSAMissionRenderer _renderer = new SSAMissionRenderer();

        public bool RenderOrb(RenderTexture screen, float aspect) => Render(screen, Page.Orb);
        public bool RenderDock(RenderTexture screen, float aspect) => Render(screen, Page.Dock);
        public bool RenderSys(RenderTexture screen, float aspect) => Render(screen, Page.Sys);
        public bool RenderLife(RenderTexture screen, float aspect) => Render(screen, Page.Life);
        protected override Color ClearColor => _page == Page.Dock ? Color.clear : SSADisplayStyle.Background;

        private bool Render(RenderTexture screen, Page page)
        {
            if (_page != page) PageActive(true, 0); // invalidate the per-tick texture when the prop switches pages
            _page = page;
            return RenderPage(screen);
        }

        internal override void Draw(SSAGlCanvas canvas)
        {
            switch (_page)
            {
                case Page.Orb: _renderer.Orb(canvas, OrbitData()); break;
                case Page.Dock: _renderer.Dock(canvas, DockData()); break;
                case Page.Sys: _renderer.Sys(canvas, SystemData(), State.LifeSupport.Model); break;
                case Page.Life: _renderer.Life(canvas, State.LifeSupport.Model); break;
            }
        }

        private static double Available(Vessel v) => v.VesselDeltaV != null && v.VesselDeltaV.IsReady
            ? v.VesselDeltaV.TotalDeltaVActual : double.NaN;

        private static Vector2 Project(Vector3d r, Vector3d x, Vector3d y) =>
            new Vector2((float)Vector3d.Dot(r, x), (float)Vector3d.Dot(r, y));

        // The plot looks down on the current orbital plane, ship at the top, prograde to the right.
        private static SSAMissionConic Conic(Orbit o, double ut, Vector3d x, Vector3d y)
        {
            Vector3d r = o.getRelativePositionAtUT(ut), h = Vector3d.Cross(r, o.getOrbitalVelocityAtUT(ut));
            if (h.sqrMagnitude < 1e-6 || r.sqrMagnitude < 1) return default;
            double a = o.TrueAnomalyAtUT(ut);
            Vector3d radial = r.normalized, tangent = Vector3d.Cross(h, r).normalized;
            return new SSAMissionConic
            {
                P = Project(radial * Math.Cos(a) - tangent * Math.Sin(a), x, y),
                Q = Project(radial * Math.Sin(a) + tangent * Math.Cos(a), x, y),
                LatusKm = o.semiLatusRectum / 1000, E = o.eccentricity, Anomaly = a,
                LimitKm = o.referenceBody.sphereOfInfluence / 1000
            };
        }

        private static string Situation(Vessel.Situations s)
        {
            switch (s)
            {
                case Vessel.Situations.PRELAUNCH: return "PRELAUNCH";
                case Vessel.Situations.LANDED: return "LANDED";
                case Vessel.Situations.SPLASHED: return "SPLASHED";
                case Vessel.Situations.FLYING: return "FLIGHT";
                case Vessel.Situations.SUB_ORBITAL: return "SUBORBITAL";
                case Vessel.Situations.ORBITING: return "ORBIT";
                case Vessel.Situations.ESCAPING: return "ESCAPE";
                default: return "TRANSIT";
            }
        }

        private SSAMissionOrbit OrbitData()
        {
            Vessel v = State.Vessel;
            CelestialBody b = v.mainBody;
            Orbit o = v.orbit;
            double ut = Planetarium.GetUniversalTime();
            var m = new SSAMissionOrbit
            {
                Body = b.bodyName, RadiusKm = b.Radius / 1000, AtmKm = b.atmosphere ? b.atmosphereDepth / 1000 : 0,
                Situation = Situation(v.situation), AltKm = v.altitude / 1000, Speed = v.obt_speed,
                Sas = v.ActionGroups[KSPActionGroup.SAS], SasMode = v.Autopilot == null ? -1 : (int)v.Autopilot.Mode,
                Available = Available(v), Distance = double.NaN, RelativeSpeed = double.NaN, Closing = double.NaN,
                Trajectories = State.TrajectoriesAvailable, Impact = State.TrajImpactValid,
                Lat = State.TrajImpactLat, Lon = State.TrajImpactLon,
                ToImpact = State.TrajImpactTime > 0 ? State.TrajImpactTime : double.NaN,
                Flying = o != null && o.referenceBody == b && !v.Landed && !v.Splashed && v.situation != Vessel.Situations.PRELAUNCH,
                Ap = double.NaN, Pe = double.NaN, ToAp = double.NaN, ToPe = double.NaN, Period = double.NaN,
                Inclination = double.NaN, Eccentricity = double.NaN, NewAp = double.NaN, NewPe = double.NaN
            };
            ITargetable t = v.targetObject;
            if (t != null)
            {
                var tv = t.GetVessel();
                m.Target = tv != null ? tv.vesselName : t is CelestialBody body ? body.bodyName : t.GetName();
                var transform = t.GetTransform();
                if (transform != null)
                {
                    Vector3d rel = t is CelestialBody cb ? cb.position - v.CoMD :
                        tv != null && tv.packed ? tv.CoMD - v.CoMD : (Vector3d)transform.position - v.CoMD;
                    m.Distance = rel.magnitude;
                    if (t.GetOrbit()?.referenceBody == b)
                    {
                        Vector3d dv = v.obt_velocity - t.GetObtVelocity();
                        m.RelativeSpeed = dv.magnitude;
                        if (m.Distance > .01) m.Closing = Vector3d.Dot(dv, rel.normalized);
                    }
                }
            }
            if (!m.Flying) return m;

            m.Inclination = o.inclination;
            m.Eccentricity = o.eccentricity;
            m.Pe = o.PeA / 1000;
            if (o.timeToPe >= 0) m.ToPe = o.timeToPe;
            if (o.eccentricity < 1)
            {
                m.Ap = o.ApA / 1000;
                if (o.timeToAp >= 0) m.ToAp = o.timeToAp;
                m.Period = o.period;
            }
            Vector3d r = o.getRelativePositionAtUT(ut);
            Vector3d x = Vector3d.Cross(Vector3d.Cross(r, o.getOrbitalVelocityAtUT(ut)), r).normalized, y = -r.normalized;
            m.Orbit = Conic(o, ut, x, y);
            if (!SSAFlightDisplayState.HasNode(v)) return m;
            var nodes = v.patchedConicSolver.maneuverNodes;
            var node = nodes[0];
            if (node == null) return m;
            Orbit patch = node.patch ?? o;
            m.Node = true;
            m.NodeCount = nodes.Count;
            m.Dv = node.GetBurnVector(patch).magnitude;
            m.NodeIn = node.UT - ut;
            State.Deck.Update(State);
            m.Burn = State.Efb.Setup.Rcs ? double.NaN : State.DisplayEngines.EstimateBurn(m.Dv);
            m.Radial = node.DeltaV.x;
            m.Normal = node.DeltaV.y;
            m.Prograde = node.DeltaV.z;
            if (patch.referenceBody == b) m.NodeKm = Project(patch.getRelativePositionAtUT(node.UT) / 1000, x, y);
            Orbit after = node.nextPatch;
            if (after != null && after.referenceBody != null)
            {
                m.NextBody = after.referenceBody.bodyName;
                m.NewPe = after.PeA / 1000;
                if (after.eccentricity < 1) m.NewAp = after.ApA / 1000;
                if (after.referenceBody == b) m.Planned = Conic(after, node.UT, x, y);
            }
            return m;
        }

        private SSAMissionDock DockData()
        {
            var s = State;
            Vessel v = s.Vessel;
            var cameras = s.Efb.CameraNames();
            int index = s.Ovh.CameraIndex;
            ModuleDockingNode port = s.FindActiveDockingNode();
            ITargetable target = v.targetObject;
            Vessel ship = target?.GetVessel();
            var m = new SSAMissionDock
            {
                Overlay = s.DockOverlay, Power = s.Ovh.CameraPower, Index = index, CameraCount = cameras.Count,
                Camera = index >= 0 && index < cameras.Count ? cameras[index] : null,
                Rcs = v.ActionGroups[KSPActionGroup.RCS], Lights = v.ActionGroups[KSPActionGroup.Light],
                Precision = FlightInputHandler.fetch != null && FlightInputHandler.fetch.precisionMode, Bay = s.CargoBaysOpen,
                HasPort = port != null && port.nodeTransform != null, Reference = s.DockRefName,
                Control = port != null && v.GetReferenceTransformPart() == port.part,
                Ship = ship?.vesselName, Target = s.DockTargetName
            };
            if (!m.HasPort || ship == null || ship == v || ship.mainBody != v.mainBody || !s.DockHasTarget) return m;
            ModuleDockingNode other = target as ModuleDockingNode;
            Transform end = other != null ? other.nodeTransform : target.GetTransform();
            if (end == null) return m;

            // Target position and its time derivative both use right, up, out of the reference port.
            // Keep the legacy sign of Vz (negative on approach). Vx and Vy in the old proxy have the opposite sign.
            m.HasTarget = true;
            m.TargetPort = other != null;
            m.X = s.DockOffsetX; m.Y = s.DockOffsetY; m.Z = s.DockDistZ;
            m.Vx = -s.DockVelX; m.Vy = -s.DockVelY; m.Vz = s.DockVelZ;
            if (m.TargetPort)
            {
                Transform local = port.nodeTransform;
                Vector3 pos = local.InverseTransformDirection(end.position - local.position);
                Vector3 axis = local.InverseTransformDirection(-end.forward);
                Vector3 up = local.InverseTransformDirection(end.up);
                m.X = pos.x; m.Y = pos.y; m.Z = pos.z;
                // Subtract the velocity of the same point in our rotating frame, including both port lever arms.
                // Packed targets have no active physics, so retain the vessel velocity difference above.
                var ownBody = port.part.Rigidbody;
                var targetBody = other.part.Rigidbody;
                if (!ship.packed && !v.packed && ownBody != null && targetBody != null &&
                    !ownBody.isKinematic && !targetBody.isKinematic)
                {
                    var rate = local.InverseTransformDirection(targetBody.GetPointVelocity(end.position) -
                        ownBody.GetPointVelocity(end.position));
                    m.Vx = rate.x; m.Vy = rate.y; m.Vz = rate.z;
                }
                m.Pitch = Math.Atan2(axis.y, Math.Sqrt(axis.x * axis.x + axis.z * axis.z)) * Mathf.Rad2Deg;
                m.Yaw = Math.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
                m.Roll = Math.Atan2(up.x, up.y) * Mathf.Rad2Deg;
            }
            return m;
        }

        private Device Status(string id, string second = null)
        {
            var o = State.Ovh;
            if (!o.PoweredBus || State.LampTestActive) return Device.Unknown;
            if (o.IsFaultLit(id) || second != null && o.IsFaultLit(second)) return Device.Fault;
            if (o.IsOnLit(id) || second != null && o.IsOnLit(second)) return Device.On;
            if (o.IsOffLit(id) || second != null && o.IsOffLit(second)) return Device.Off;
            return Device.Absent;
        }

        private SSAMissionSystems SystemData()
        {
            var s = State;
            Vessel v = s.Vessel;
            var c = v.Connection;
            bool comm = CommNet.CommNetScenario.CommNetEnabled && c != null;
            return new SSAMissionSystems
            {
                Vessel = v.vesselName, Eicas = s.DisplayEngines.Read(s), Dv = Available(v),
                Ec = s.Ovh.EcAmount, Capacity = s.Ovh.EcMax, Thrust = s.TotalThrustPct,
                Bridge = s.Afds.AtmosphereAutopilotAvailable, Test = s.LampTestActive, Bus = s.Ovh.PoweredBus,
                Brakes = s.AirbrakesDeployed, Rcs = v.ActionGroups[KSPActionGroup.RCS], Sas = v.ActionGroups[KSPActionGroup.SAS],
                Comm = comm, Connected = comm && c.IsConnected, Home = comm && c.IsConnectedHome,
                Signal = comm ? 100 * c.SignalStrength : double.NaN,
                Solar = Status("Sw_Solar"), Cells = Status("Sw_FuelCell", "Sw_FuelCell2"), Apu = Status("Sw_Apu"),
                Battery = Status("Sw_Batt"), Radiator = Status("Sw_Rad"), Cooling = Status("Sw_RadAct"),
                Bay = Status("Sw_Bay"), Antenna = Status("Sw_Ant", "Sw_Relay"), Gimbal = Status("Sw_Gimbal"), Tx = Status("Sw_Data")
            };
        }
    }
}
