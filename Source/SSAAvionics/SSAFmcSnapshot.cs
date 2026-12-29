using System;
using System.IO;
using System.Text;

namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        partial void BindArrivalStore();
        partial void SyncArrivalStore();

        // Stored with the aircraft in the actual save/quickload snapshot.
        // Never persist MOD, actuator ownership, CMD, A/T or an armed approach.
        internal string ArrivalSnapshot()
        {
            var vn=_state.Afds.Vnav;
            if (!ArrivalActive && vn.VappIas==0) return null;
            using (var bytes=new MemoryStream())
            using (var w=new BinaryWriter(bytes,Encoding.UTF8))
            {
                w.Write((byte)1);
                w.Write(vn.VappIas);
                w.Write(vn.ManagedSpeed && !vn.SpeedIntervention);
                w.Write(ArrivalActive);
                if (ArrivalActive)
                {
                    var a=_active;
                    w.Write(Body.name);
                    w.Write(a.Destination.Name);
                    w.Write(a.Arrival);
                    w.Write(a.CruiseM);
                    w.Write(a.DirectFrom.Latitude);
                    w.Write(a.DirectFrom.Longitude);
                    w.Write(a.DirectIndex);
                    w.Write(ActiveLegIndex);
                    w.Write(a.ManualCount);
                    for (int i=0;i<a.ManualCount;i++)
                    {
                        var f=a.Fixes[i];
                        w.Write(f.Name);
                        w.Write(f.Latitude); w.Write(f.Longitude);
                        w.Write(f.ProcedurePoint); w.Write(f.ArcRadiusKm);
                    }
                    foreach (var f in a.Fixes) w.Write(Restriction(f));
                }
                w.Flush();
                return Convert.ToBase64String(bytes.ToArray()).Replace('/','_').Replace('+','-');
            }
        }

        internal bool RestoreArrival(string snapshot)
        {
            if (HasActiveRoute || Modified || string.IsNullOrEmpty(snapshot) || snapshot.Length>16384) return false;
            try
            {
                using (var bytes=new MemoryStream(Convert.FromBase64String(snapshot.Replace('_','/').Replace('-','+'))))
                using (var reader=new BinaryReader(bytes,Encoding.UTF8))
                {
                    if (reader.ReadByte()!=1) return false;
                    int vapp=reader.ReadInt32();
                    bool managed=reader.ReadBoolean();
                    FmcRoute route=null;
                    int leg=0;
                    if (reader.ReadBoolean())
                    {
                        if (!_returnAvailable || reader.ReadString()!=Body.name) return false;
                        var r=FindRunway(reader.ReadString());
                        if (!IsSsaArrival(r)) return false;
                        string type=reader.ReadString();
                        if (type!="DIRECT" && type!="DOWNWIND" && type!="SOUTH" && !(type=="NORTH" && r.Name=="SS27R")) return false;
                        route=new FmcRoute { Arrival=type,IsReturn=true,CruiseM=reader.ReadDouble(),
                            DirectFrom=new SSAFmcFix { Name="PPOS",BodyName=Body.name,Latitude=reader.ReadDouble(),
                            Longitude=reader.ReadDouble() }, DirectIndex=reader.ReadInt32() };
                        leg=reader.ReadInt32();
                        int n=reader.ReadInt32();
                        if (n<0 || n>MaxFixes-2 || leg<route.DirectIndex || leg>=n+2 ||
                            !(route.CruiseM>0 && route.CruiseM<Body.atmosphereDepth)) return false;
                        for (int i=0;i<n;i++)
                        {
                            var p=new SSAFmcFix { BodyName=Body.name,Name=reader.ReadString(),
                                Latitude=reader.ReadDouble(), Longitude=reader.ReadDouble(),
                                ProcedurePoint=reader.ReadBoolean(), ArcRadiusKm=reader.ReadDouble() };
                            if (string.IsNullOrEmpty(p.Name) || p.Name.Length>Columns || p.Name.IndexOfAny(new[]{'[',']','\r','\n'})>=0 ||
                                !(p.ArcRadiusKm>=0 && p.ArcRadiusKm<1000)) return false;
                            route.Fixes.Add(NewOccurrence(p));
                        }
                        AddArrival(route,r);
                        foreach (var f in route.Fixes)
                            if (!ParseRestriction(f,reader.ReadString())) return false;
                        if (!ValidRoute(route,true)) return false;
                    }
                    if (bytes.Position!=bytes.Length) return false;
                    if (route!=null)
                    {
                        _active=route;
                        ActiveLegIndex=leg;
                        _finalPassed=false;
                        _returnId=_arrivalId=route.Destination.Name;
                        _entry=route.Arrival;
                        RouteRevision++;
                        ClearJoin();
                        _state.Runway.TuneFrequency(route.Destination.Runway.FrequencyMHz);
                    }
                    _state.Afds.Vnav.SetPerformance(vapp,managed);
                    return true;
                }
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException)
            {
                return false;
            }
        }
    }
}
