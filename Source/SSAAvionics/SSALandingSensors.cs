using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ModuleWheels;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed class SSALandingSensors
    {
        private Part _deck;
        private Vector3 _design;
        private bool _registered;
        private readonly List<PartModule> _modules = new List<PartModule>();
        private int _count = -1;
        private double _nextScan, _recordUntil;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Cache the fixed design point on the part. The live camera is sampled
        // only for the recorder, never to set the path or control an axis.
        internal void Prepare(SSAVesselState state)
        {
            var r=state.Runway;
            var v=state.Vessel;
            r.EyeKnown=false;
            r.EyeUp=r.EyeForward=0;
            if (v!=FlightGlobals.ActiveVessel || v.mainBody==null || !r.ActiveTuned) return;
            Part deck=state.FcPart;
            if (deck==null || deck.vessel!=v) return;
            if (_deck!=deck) { _deck=deck; _registered=false; }
            var model=deck.internalModel;
            if (!_registered && model!=null && model.internalName=="SSA_Mk3SuperGlass_IVA" && InternalSpace.Instance!=null)
            {
                Vector3 eye=(SSAHudOptics.DesignEye(0)+SSAHudOptics.DesignEye(1))*.5f;
                var local=deck.transform.InverseTransformPoint(InternalSpace.InternalToWorld(model.transform.TransformPoint(eye)));
                if (local.sqrMagnitude<25) { _design=local; _registered=true; }
            }
            if (!_registered) return;
            Vector3d delta=(Vector3d)deck.transform.TransformPoint(_design)-v.CoMD;
            if (!(delta.sqrMagnitude<40000)) return;
            Components(v,r,delta,out r.EyeUp,out r.EyeForward);
            r.EyeKnown=true;
        }

        private static void Components(Vessel v, SSARunwayGuidance r, Vector3d delta, out double vertical, out double along)
        {
            Vector3d up=(v.CoMD-v.mainBody.position).normalized;
            Vector3d east=Vector3d.Cross(up,v.mainBody.transform.up).normalized;
            Vector3d north=Vector3d.Cross(east,up);
            double a=r.ActiveRunway.HeadingDeg*Math.PI/180;
            vertical=Vector3d.Dot(delta,up);
            along=Vector3d.Dot(delta,north*Math.Cos(a)+east*Math.Sin(a));
        }

        internal bool RecordFinal(SSAVesselState state, double ut)
        {
            var r=state.Runway;
            if (state.Afds.OnGlide && r.DmeKm<6 && r.LocValid) _recordUntil=ut+150;
            if (ut>=_recordUntil) return false;
            if (state.Vessel.Landed && state.Vessel.horizontalSrfSpeed<8 ||
                !state.Afds.OnGlide && !state.Vessel.Landed && state.Vessel.verticalSpeed>4 && state.RadarAltM>150)
                _recordUntil=0;
            return true;
        }

        private void Camera(SSAVesselState s)
        {
            var r=s.Runway;
            r.CameraAngle=double.NaN;
            var manager=CameraManager.Instance;
            if (r.Profile==null || manager==null || manager.currentCameraMode!=CameraManager.CameraMode.IVA ||
                InternalSpace.Instance==null || InternalCamera.Instance==null) return;
            Vector3d delta=(Vector3d)InternalSpace.InternalToWorld(InternalCamera.Instance.transform.position)-s.Vessel.CoMD;
            if (!(delta.sqrMagnitude<40000)) return;
            Components(s.Vessel,r,delta,out double up,out double along);
            double a=r.Profile.PlaneAngle(1000*r.AlongTrackKm)*Math.PI/180;
            r.CameraAngle=SSAGlidePath.Optical(r.Station+along*Math.Cos(a)-up*Math.Sin(a),
                r.DeckHeight+up*Math.Cos(a)+along*Math.Sin(a));
        }

        private static object Field(object o,string name) => SSAOverhead.ReadField(o,name);
        private static string Value(object value)
        {
            if (value is float f) return f.ToString("0.###",Inv);
            if (value is double d) return d.ToString("0.###",Inv);
            return value?.ToString() ?? "-";
        }
        private static void Wheel(StringBuilder b,Part p,string side,int index,object contact,object collider,bool kf)
        {
            if (b.Length>0) b.Append('|');
            b.AppendFormat(Inv,"{0}:{1}:{2}:{3}:{4}:{5}:{6}:{7}",p.flightID,side,index,Value(contact),
                Value(Field(collider,"rpm")), Value(Field(collider,"brakeTorque")),
                Value(Field(collider,kf ? "steeringAngle" : "steerAngle")),kf ? Value(Field(collider,"springForce")) : "-");
        }

        // Read the installed wheel implementations without binding the plugin to
        // KSPWheel or RealChute. A missing channel is distinct from a zero value.
        private string Ground(SSAVesselState s)
        {
            var v=s.Vessel;
            double now=Planetarium.GetUniversalTime();
            if (_count!=v.parts.Count || now>=_nextScan)
            {
                _modules.Clear(); _count=v.parts.Count; _nextScan=now+2;
                foreach (var p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleWheelBase || m is ModuleParachute ||
                            m.moduleName=="KSPWheelBase" || m.moduleName=="RealChuteModule") _modules.Add(m);
            }
            var wheels=new StringBuilder();
            var chutes=new StringBuilder();
            var reference=s.FcPart!=null ? s.FcPart.transform : v.ReferenceTransform;
            foreach (var m in _modules)
            {
                if (m==null || m.part==null || m.vessel!=v) continue;
                var p=m.part;
                if (m is ModuleParachute || m.moduleName=="RealChuteModule")
                {
                    if (chutes.Length>0) chutes.Append('|');
                    chutes.Append(p.flightID).Append(':').Append(m is ModuleParachute pc ?
                        pc.deploymentState.ToString() : Value(Field(m,"AnyDeployed")));
                    continue;
                }
                double x=Vector3.Dot(p.transform.position-reference.position,reference.right);
                string side=x<-.15 ? "L" : x>.15 ? "R" : "C";
                if (m is ModuleWheelBase stock)
                {
                    var vp=Field(Field(stock,"Wheel"),"wheelCollider");
                    Wheel(wheels,p,side,0,stock.isGrounded,Field(vp,"m_wheelCollider"),false);
                }
                else if (Field(m,"wheelData") is Array data)
                {
                    int i=0;
                    foreach (var unit in data)
                    {
                        var collider=Field(unit,"wheel");
                        Wheel(wheels,p,side,i++,Field(collider,"isGrounded"),collider,true);
                    }
                }
            }
            return chutes+","+wheels;
        }

        internal string Log(SSAVesselState s)
        {
            var v=s.Vessel;
            var r=s.Runway;
            var f=s.Afds.Landing;
            string ground=",";
            if (r.Profile!=null && Math.Abs(r.Station)<9000 || _recordUntil>Planetarium.GetUniversalTime())
            {
                try { Camera(s); ground=Ground(s); }
                catch (Exception) { ground="NA,NA"; } // optional mod introspection cannot stop the FDR
            }
            return string.Format(Inv,
                ",{0},{1:F2},{2:F2},{3:F2},{4:F2},{5},{6:F2},{7:F3},{8:F3},{9:F3},{10:F3},{11:F3},{12:F2},{13:F2},{14},{15},{16},{17},{18:F3},{19:F3},{20},{21},{22},{23}",
                r.SignalValid ? r.ActiveRunway.ShortId : "", r.Station,r.CrossTrackKm*1000,r.DeckHeight,r.WheelsHeight,
                r.GroundMeasured,r.DeckSink,r.EyeKnown ? r.EyeAngle : double.NaN,r.CameraAngle,r.TargetAngle,
                Math.Atan2(-v.verticalSpeed,v.horizontalSrfSpeed)*180/Math.PI,f.Command,r.PathError,f.Trigger,
                f.Advisory,v.Landed,v.ActionGroups[KSPActionGroup.Brakes],s.Autobrake.Position,
                FlightInputHandler.state.wheelSteer,v.ctrlState.wheelSteer,s.Gpws.Aural.Playing,
                s.Ovh.DisplayGear.Down,r.EyeKnown,ground);
        }
    }
}
