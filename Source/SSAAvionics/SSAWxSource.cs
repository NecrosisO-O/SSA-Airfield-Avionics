using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SSAAvionics
{
    // Bind once per loaded EVE layer. Never keep Unity world positions between
    // updates: KSP moves the floating origin while the aircraft is in flight.
    internal sealed class SSAWxSource
    {
        private delegate float SampleCoverage(Vector3 position,out float type,bool checkRadius);
        private readonly List<SSAWxVolume> _layers=new List<SSAWxVolume>();
        private readonly List<object> _objects=new List<object>();
        private CelestialBody _body;
        private MethodInfo _getList;
        private double _retry;
        private readonly double[] _notice = new double[2];
        private int _generation;
        private string _reason;

        private static object Read(object obj,string member) =>
            obj?.GetType().GetProperty(member,BindingFlags.Public|BindingFlags.Instance)?.GetValue(obj,null);

        private void Clear()
        {
            _objects.Clear(); _layers.Clear(); _generation++;
        }

        private void Bind(CelestialBody body,double now)
        {
            if (_body!=body)
            {
                _body=body; _retry=0; _notice[0]=_notice[1]=0; _reason=null;
                Clear();
            }
            if (now<_retry) return;
            _retry=now+5;
            if (_getList==null)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type mgr=assembly.GetType("Atmosphere.CloudsManager",false);
                    if (mgr==null) continue;
                    _getList=mgr.GetMethod("GetObjectList",BindingFlags.Public|BindingFlags.Static|
                        BindingFlags.FlattenHierarchy,null,Type.EmptyTypes,null);
                    if (_getList!=null) break;
                }
            }
            if (!(_getList?.Invoke(null,null) is IEnumerable clouds))
                throw new InvalidOperationException("EVE cloud manager unavailable");

            int seen=0;
            foreach (object cloud in clouds)
            {
                if (Read(cloud,"Body") as string !=body.bodyName) continue;
                object volume=Read(cloud,"LayerRaymarchedVolume");
                if (volume==null || !Equals(Read(volume,"enabled"),true)) continue;
                string name=Read(cloud,"Name") as string ?? "";
                if (!(Read(volume,"CloudTypes") is IList types) || types.Count==0) continue;
                float[] weights=new float[types.Count];
                bool weather=false;
                for (int i=0;i<types.Count;i++)
                {
                    var kind=Read(types[i],"TypeName") as string;
                    weights[i]=SSAWxVolume.Weight(name,kind);
                    weather |= weights[i]>0;
                }
                if (!weather) continue;
                double radius=Convert.ToDouble(Read(volume,"PlanetRadius"));
                double lo=Math.Max(1,Convert.ToDouble(Read(volume,"InnerSphereRadius"))-radius);
                double hi=Convert.ToDouble(Read(volume,"OuterSphereRadius"))-radius;
                if (!(Math.Abs(radius-body.Radius)<100 && hi>lo && hi<body.Radius))
                    throw new InvalidOperationException(name+" has invalid cloud bounds");
                if (seen<_objects.Count && ReferenceEquals(volume,_objects[seen]) &&
                    lo==_layers[seen].Bottom && hi==_layers[seen].Top)
                {
                    _layers[seen++].Weights=weights;
                    continue;
                }
                if (seen<_objects.Count)
                {
                    _objects.RemoveRange(seen,_objects.Count-seen);
                    _layers.RemoveRange(seen,_layers.Count-seen);
                }
                var sample=(SampleCoverage)Delegate.CreateDelegate(typeof(SampleCoverage),volume,"SampleCoverage");
                var layer=new SSAWxVolume {Name=name,Bottom=lo,Top=hi,Weights=weights};
                layer.Sample=(double lat,double lon,double height,out float type) =>
                    sample((Vector3)body.GetWorldSurfacePosition(lat,lon,height),out type,true);
                _objects.Add(volume); _layers.Add(layer);
                _generation++; seen++;
                Debug.Log($"[SSA WXR] {body.bodyName} {name} {lo:F0}..{hi:F0} m types={types.Count}");
            }
            if (seen<_layers.Count)
            {
                _objects.RemoveRange(seen,_objects.Count-seen);
                _layers.RemoveRange(seen,_layers.Count-seen);
                _generation++;
            }
            if (seen==0) throw new InvalidOperationException("No supported precipitation layers on "+body.bodyName);
            _reason=null;
        }

        internal void Update(SSANdWeather wx,SSANdNavInput n,CelestialBody body,int side)
        {
            double now=Time.realtimeSinceStartup;
            try
            {
                Bind(body,now);
                if (_layers.Count==0) { wx.Fail(); return; }
                int count=wx.Sweeps;
                wx.Update(n,_layers,_generation,Time.frameCount,now,.40);
                if (count!=wx.Sweeps && (count==0 || now>=_notice[side]))
                {
                    _notice[side]=now+30;
                    Debug.Log($"[SSA WXR] side={side} {body.bodyName} range={n.RangeKm:F0} km tilt={wx.Tilt:F1} gain={wx.Gain} layers={_layers.Count} sweep={wx.Seconds:F2}s samples={wx.Calls} echoCells={wx.Hits} peak={wx.PeakMs:F3}ms");
                }
            }
            catch (Exception e)
            {
                Clear(); wx.Fail(); _retry=now+5;
                if (_reason==e.Message) return;
                _reason=e.Message;
                Debug.LogWarning("[SSA WXR] INOP: "+_reason);
            }
        }
    }
}
