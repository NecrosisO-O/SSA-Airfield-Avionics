using System;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAEfbSystem
    {
        internal readonly SSAGroundMap Airport=new SSAGroundMap();
        internal readonly SSAMapView[] NdMaps={new SSAMapView(),new SSAMapView()};
        int _lastAirportFrame=-1;
        float _nextAircraftCheck, _nextEnergyCheck;
        string _energyRunway;
        internal SSAGroundMap SampleAirport()
        {
            var g=Airport;
            if(_lastAirportFrame==Time.frameCount)return g;
            _lastAirportFrame=Time.frameCount;
            var v=V;
            g.Ground=v!=null && v.Landed;
            g.Kerbin=v?.mainBody!=null && v.mainBody.bodyName=="Kerbin" && Math.Abs(v.mainBody.Radius-600000)<.1;
            if(!g.Kerbin){g.C6=false;g.Speed=g.Heading=0;g.Update();g.Preferred=null;return g;}
            g.Lat=v.latitude;g.Lon=v.longitude;g.Altitude=(float)v.altitude;
            SSAGlidePath.Local(g.Lat,g.Lon,g.Altitude,out double east,out _,out double north);
            g.Position=new Vector2((float)east,(float)north);
            g.Speed=(float)v.horizontalSrfSpeed;
            g.Heading=Mathf.Repeat((float)SSAAfdsController.GetVesselHeading(v)-.4f,360);
            double trk=SSAAfdsController.GroundTrack(v);
            g.Track=double.IsNaN(trk)?g.Heading:(float)trk-.4f;
            g.Preferred=_s.Fmc.RouteDestination?.Runway?.ShortId;
            // The FMC route ends at the GS station, 500.55 m beyond threshold.
            // Restrict energy display to a committed KSAA route, never NAV receiver range.
            bool energy=false;
            for(int side=0;side<_screens.Length;side++)
            {
                var screen=_screens[side];
                if(screen.App==SSAEfbApp.Home && screen.AirportTab==2 && !screen.Charts.Catalog &&
                    screen.Charts.Energy && screen.Charts.Live)energy=true;
            }
            if(!energy || g.Ground || !SSAField.Known(g.Preferred) || !_s.Fmc.HasActiveRoute || _s.Fmc.EndPassed)
            {
                g.ThresholdTrackKm=double.NaN;
                _energyRunway=null;
            }
            else if(_energyRunway!=g.Preferred || Time.realtimeSinceStartup>=_nextEnergyCheck)
            {
                _energyRunway=g.Preferred;
                _nextEnergyCheck=Time.realtimeSinceStartup+.25f;
                g.ThresholdTrackKm=_s.Fmc.TryGetProgress(out var progress)
                    ? progress.RemainingKm-SSAChartView.ThresholdOffsetKm : double.NaN;
            }
            if(!SSAField.Known(g.Preferred))g.Preferred=_s.Runway.ActiveTuned?_s.Runway.ActiveRunway.ShortId:null;
            if(Time.realtimeSinceStartup>=_nextAircraftCheck)
            {
                _nextAircraftCheck=Time.realtimeSinceStartup+1;
                g.C6=SSADeorbitSystem.Match(v) && v.parts.Count==170;
            }
            if(g.Ground && g.C6 && v.rootPart!=null)
            {
                // SPH geometry is centred on the cockpit root, independent of payload/CoM.
                Vector3d origin=v.rootPart.transform.position;
                SSAGlidePath.Local(v.mainBody.GetLatitude(origin),v.mainBody.GetLongitude(origin),
                    v.mainBody.GetAltitude(origin),out east,out _,out north);
                g.Position=new Vector2((float)east,(float)north);
            }
            g.Update();
            return g;
        }

        internal bool MapAvailable => V!=null && V.Landed && SampleAirport().Local;
        internal bool OnMap(int side) => NdMaps[side].Active && MapAvailable;
        void AirportKey(int i,int id)
        {
            var s=_screens[i];
            if(s.App!=SSAEfbApp.Home || !_s.Ovh.PoweredBus)return;
            if(id==0){s.AirportTab=1;s.PerfTab=0;return;}
            if(s.AirportTab!=1)return;
            var v=s.MapView;
            var g=SampleAirport();
            switch(id)
            {
                case 1: v.Fit=true;v.Free=false;break;
                case 2: v.Fit=false;v.Free=false;break;
                case 3: v.Fit=v.Free=false;v.North=!v.North;break;
                case 4: case 8:
                    float before=v.Scale;v.Step(id==4?1:-1);v.Pan*=v.Scale/before;break;
                case 5: g.Plan(g.Target);break;
                case 9: v.Info=!v.Info;break;
                case 6: g.Clear();break;
                case 7:
                    if(!MapAvailable)return;
                    foreach(var map in NdMaps){map.Active=true;map.Zoom=v.Zoom;map.North=v.North;map.Fit=v.Fit;}
                    break;
                default:
                    if(id>=10 && id<10+SSAGroundMap.Targets.Length)
                    {
                        g.Plan(id-10);v.Free=v.Fit=v.Info=false;
                        if(g.Goal!=null)v.Zoom=g.Remaining>1600?4:g.Remaining>500?3:1;
                    }
                    break;
            }
        }
        void ChartKey(int i,int id)
        {
            var s=_screens[i];
            if(s.App!=SSAEfbApp.Home || !_s.Ovh.PoweredBus)return;
            if(id==0){s.AirportTab=2;s.PerfTab=0;s.Charts.Catalog=true;return;}
            if(s.AirportTab==2)s.Charts.Press(id);
        }
    }
}
