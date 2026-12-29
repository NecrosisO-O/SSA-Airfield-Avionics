using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAFmcFix
    {
        // Arc samples carry a physical radius, not a pilot-entered IAS restriction.
        internal double ArcRadiusKm;
        internal bool ProcedurePoint;
        internal bool ShapeOnly => ProcedurePoint && Name != null && Name.StartsWith("~", StringComparison.Ordinal);
    }

    public sealed partial class SSAFmc
    {
        internal bool ArrivalActive => HasActiveRoute && !_finalPassed && _active.IsReturn &&
            _active.Arrival != null && IsSsaArrival(ActiveDestination) && OnBody(ActiveDestination, Body?.name);
        internal bool ArrivalTurning => ArrivalActive && ActiveLegIndex < _active.ManualCount;
        internal string ArrivalName => ArrivalActive ? _active.Arrival : "";
        private static bool IsSsaArrival(SSAFmcFix r) => r?.Runway != null &&
            (r.Name == "SS09L" || r.Name == "SS27R") && r.Runway.AirportId == "SSA";
        private bool HasArrivalTrack => _state.Vessel != null && !_state.Vessel.Landed &&
            _state.Vessel.horizontalSrfSpeed > 10 && _state.Vessel.srf_velocity.sqrMagnitude > 1;
        private string _arrivalId, _entry = "AUTO", _arrivalReason;
        private float _arrivalTime = float.NegativeInfinity;
        private ReturnOption _proposal;
        private int _arrivalBank;
        private void ResetArrivals()
        {
            _arrivalId = _arrivalReason = null;
            _entry = "AUTO";
            _arrivalTime = float.NegativeInfinity;
            _proposal = null;
        }

        private void ArrivalOptions()
        {
            if (_arrivalId == null)
                _arrivalId = _returnId == "SS27R" || _returnId == "SS09L" ? _returnId :
                    IsSsaArrival(ActiveDestination) ? ActiveDestination.Name : "SS09L";
            var r = FindRunway(_arrivalId);
            float now = Time.realtimeSinceStartup;
            if (!_returnAvailable || r == null)
            {
                _proposal = null;
                _arrivalReason = "NO ARRIVAL DATA";
                _arrivalTime = float.NegativeInfinity;
                return;
            }
            if (_arrivalBank == _state.Afds.BankIndex && now >= _arrivalTime && now-_arrivalTime < 1) return;
            _arrivalBank = _state.Afds.BankIndex;
            _arrivalTime = now;
            _proposal = PlanReturn(PresentPosition(), r, _entry);
        }

        private double ArrivalSelect(int line, bool right)
        {
            if (_delete || _input.Length > 0) return Error();
            if (line == 6 && right)
            {
                if (_proposal == null) return Error(_arrivalReason ?? "NO ENTRY");
                return PreviewReturn(_proposal);
            }
            if (line == 1)
            {
                _arrivalId = right ? "SS27R" : "SS09L";
                _entry = "AUTO";
            }
            else if (line == 2) _entry = right ? "DIRECT" : "AUTO";
            else if (line == 3) _entry = right ? "SOUTH" : "NORTH";
            else if (line == 4 && !right) _entry = "DOWNWIND";
            else return 0;
            _arrivalTime = float.NegativeInfinity;
            ResetInput();
            return 1;
        }

        private Row ArrivalRow(int n)
        {
            ArrivalOptions();
            bool west = _arrivalId == "SS09L";
            var o = _proposal;
            string Mark(string type) => _entry == type ? type+"*" : type;
            switch (n)
            {
                case 1: return new Row(Pair(" SSA ILS","RWY"), Pair(west ? "<09L*" : "<09L",west ? "27R>" : "27R*>"),
                    Key.ArrivalSelect,Key.ArrivalSelect);
                case 2: return new Row(" TRANSITION", Pair("<"+Mark("AUTO"),Mark("DIRECT")+">"),
                    Key.ArrivalSelect,Key.ArrivalSelect);
                case 3: return new Row(o!=null && o.TurnGs>0 ? Pair(" TURN IN KM",ReturnValue(o.TurnAt)) : "",
                    Pair(west ? "" : "<"+Mark("NORTH"),Mark("SOUTH")+">"),
                    west ? Key.None : Key.ArrivalSelect,Key.ArrivalSelect);
                case 4: return new Row(Pair("","ROUTE KM"),Pair("<"+Mark("DOWNWIND"),o==null?"----":ReturnValue(o.Km)),Key.ArrivalSelect);
                case 5:
                    if (o == null) return new Row(" LIMIT", _arrivalReason ?? "NO ENTRY");
                    return new Row(Pair(" VIA","TURN GS M/S"),Pair(o.Transition,o.TurnGs>0?ReturnValue(o.TurnGs,"0"):"----"));
                case 6: return new Row(Rule,Pair("<MENU",o==null?"":"PREVIEW>"),Key.Menu,o==null?Key.None:Key.ArrivalSelect);
                default: return default;
            }
        }

        // Along and north are surface distances in km in the same frame as the PQS survey.
        private SSAFmcFix Station(SSAFmcFix r, double along, double north, string name, double arc = 0)
        {
            var a = Project(r, r.Runway.HeadingDeg+180, along, name);
            if (north != 0)
            {
                double axis = along == 0 ? r.Runway.HeadingDeg : Track(a,r)+(along < 0 ? 180 : 0);
                a = Project(a,axis+(r.Name=="SS09L" ? -90 : 90),north,name);
            }
            a.ProcedurePoint = true;
            a.ArcRadiusKm = arc;
            return a;
        }

        private bool ArrivalStillFeasible(SSAFmcFix start, FmcRoute draft)
        {
            int n=draft.ManualCount;
            var basis=new ReturnOption { Runway=draft.Destination, Iaf=draft.Fixes[n], Faf=draft.Fixes[n+1] };
            return PlanArrival(start,basis,draft.Arrival,draft)!=null;
        }

        private ReturnOption PlanArrival(SSAFmcFix start, ReturnOption basis, string mode, FmcRoute draft=null)
        {
            _arrivalReason = "NO ENTRY";
            var v = _state.Vessel;
            var r = basis.Runway;
            bool west = r.Name=="SS09L";
            if (!_returnAvailable || start == null || !OnBody(r, Body.name) ||
                Math.Abs(Body.Radius-600000) > .1 || !Finite(v.horizontalSrfSpeed)) return null;
            double speed = Math.Max(0,v.horizontalSrfSpeed);
            double track = HasArrivalTrack ? SSAAfdsController.GroundTrack(v) : double.NaN;
            double g = Gravity(v);
            if (g<=0) return null;
            int bank = _state.Afds.BankIndex==0 ? 15 : _state.Afds.PlanningBankDeg;
            double accel = g*Math.Tan(bank*Rad);
            double firstAccel = g*Math.Tan((_state.Afds.BankIndex==0 && SegmentKm(Body,start,r)>45 ?
                (speed>280 ? 20 : 25) : bank)*Rad);
            double firstRadius = Math.Max(2,1.15*.001*speed*speed/firstAccel);
            double range = SegmentKm(Body,start,r);
            double bearing = Track(start,r);
            double heading = r.Runway.HeadingDeg;
            double alongAngle = SSARunwayGuidance.Normalize180(Track(r,start)-heading-180)*Rad;
            double cross = Math.Abs(range*Math.Sin(alongAngle));
            if (range<=11 && !v.Landed && cross<1.5 && Math.Abs(alongAngle)<15*Rad &&
                (!Finite(track) || Math.Abs(Norm(track-heading))<25))
            {
                _arrivalReason="INSIDE FAF / USE APP";
                return null;
            }
            var options = new List<ReturnOption>();
            bool high = false, fast = false, terrain = false;
            var vn = _state.Afds.Vnav;
            double slope = Math.Tan(r.Runway.DefaultGsDeg * Rad);
            double lag = Math.Max(2,Math.Min(20,vn.ResponseSeconds));
            double needed = 25+Math.Max(0, v.altitude-basis.Iaf.AltitudeM)*.001/slope;
            if (v.altitude>basis.Iaf.AltitudeM+50) needed += speed*lag*.001;
            double approachRadius = Math.Max(14,Math.Min(32,1.15*.001*speed*speed/accel));
            double turnLimit = Math.Floor(.94*Math.Sqrt(1000*approachRadius*accel));
            double turnIas = vn.IasForGs(turnLimit,speed);
            double decelKm = .001*(turnIas>0 ? vn.BrakingDistance(turnIas,speed) :
                SSAVnav.Brake(speed,turnLimit,speed,vn.Deceleration,lag));

            void Offer(string type, List<SSAFmcFix> via, bool skipIaf=false)
            {
                if (via.Count > MaxFixes-2) return;
                var prev = start;
                double km = 0, limit = 0, at = 0, firstBrake=double.PositiveInfinity;
                foreach (var point in via)
                {
                    double ds=SegmentKm(Body,prev,point);
                    if (ds<.001) return;
                    km += ds;
                    if (point.ArcRadiusKm>0)
                    {
                        bool entry=point.ProcedurePoint && point.Name.StartsWith("~E",StringComparison.Ordinal);
                        double lateral = entry && SegmentKm(Body,point,r)>45 ? firstAccel : accel;
                        double cap = Math.Floor(.94*Math.Sqrt(1000*point.ArcRadiusKm*lateral));
                        // PPOS to the first sample is already on the arc. The
                        // chord length cannot be spent slowing for that turn.
                        double turnKm=entry && prev==start ? 0 : km;
                        double brake=0;
                        if (speed>cap+1 && !v.Landed)
                        {
                            double ias=vn.IasForGs(cap,speed);
                            brake=ias>0 ? vn.BrakingDistance(ias,speed) :
                                SSAVnav.Brake(speed,cap,speed,vn.Deceleration,lag);
                            if (!Finite(brake) || brake>1000*turnKm) { fast=true; return; }
                        }
                        double begin=Math.Max(0,1000*turnKm-brake-7*speed);
                        if (begin<firstBrake || (begin==firstBrake && cap<limit))
                        {
                            limit=cap; at=turnKm; firstBrake=begin;
                        }
                    }
                    prev=point;
                }
                var end=skipIaf ? basis.Faf : basis.Iaf;
                if (!ValidSegment(prev,end)) return;
                km += SegmentKm(Body,prev,end)+SegmentKm(Body,basis.Faf,r);
                if (!skipIaf) km+=SegmentKm(Body,basis.Iaf,basis.Faf);
                if (!v.Landed && km+.05<needed && (via.Count!=0 || v.altitude>basis.Iaf.AltitudeM+50))
                { high=true; return; }
                if (Finite(_cruiseOverride) && _cruiseOverride > basis.Iaf.AltitudeM + (km-25)*1000*slope+10)
                { high=true; return; }
                options.Add(new ReturnOption { Runway=r,Iaf=basis.Iaf,Faf=basis.Faf,Via=via.ToArray(),
                    SkipIaf=skipIaf, Km=km,Transition=type,TurnGs=limit,TurnAt=at });
            }

            // Recheck the exact MOD geometry at EXEC. A fresh search could
            // silently substitute a different turn from the one shown on ND.
            if (draft!=null)
            {
                if (draft.ManualCount==0 && range<=30 &&
                    v.altitude>SSAGlidePath.For(r.Name,3,Body.Radius).Height(range*1000)+45) return null;
                Offer(mode,draft.Fixes.GetRange(0,draft.ManualCount),draft.DirectIndex>draft.ManualCount);
                return options.Count==1 && ArrivalClear(start,options[0]) ? options[0] : null;
            }

            // Join a published tangent without circling back to a gate behind the aircraft.
            void Connect(string type, List<SSAFmcFix> tail, double inbound, double maxAngle=145)
            {
                if (mode!="AUTO" && mode!=type) return;
                var goal=tail[0];
                void JoinAt(SSAFmcFix origin,double course,double radius,double entrySpeed)
                {
                    // Each candidate owns its endpoint. The connection can make
                    // the gate the last sample of its own arc.
                    var end=goal.Clone();
                    var prefix=ArrivalConnection(origin,course,end,inbound,radius,approachRadius,maxAngle,entrySpeed);
                    if (prefix==null) return;
                    if (origin!=start)
                    {
                        origin.ArcRadiusKm=radius;
                        origin.ProcedurePoint=true;
                        prefix.Insert(0,origin);
                    }
                    prefix.Add(end);
                    for(int index=1;index<tail.Count;index++) prefix.Add(tail[index]);
                    if (SegmentKm(Body,start,prefix[0])<.15) prefix.RemoveAt(0);
                    Offer(type,prefix);
                }
                JoinAt(start,track,firstRadius,speed);
                // At high speed a few seconds of straight deceleration can
                // eliminate a very wide reversal. Include that run in the
                // preview and expose the required speed before its first arc.
                if (Finite(track) && speed>300 && Math.Abs(Norm(track-bearing))>70)
                {
                    // At high Mach the original .68 floor produced a 180 km
                    // radius even when the crew slowed to 375 m/s before turning.
                    foreach(double target in speed>520
                        ? new[]{speed*.85,speed*.68,speed*.55,Math.Min(390,speed*.48),320}
                        : new[]{speed*.85,speed*.68})
                    {
                        double cap=Math.Floor(.94*target);
                        double ias=vn.IasForGs(cap,speed);
                        double braking=ias>0 ? vn.BrakingDistance(ias,speed) :
                            SSAVnav.Brake(speed,cap,speed,vn.Deceleration,lag);
                        double d=.001*(braking+speed*8);
                        if (!(d>0 && d<300)) continue;
                        var slower=Project(start,track,d,"DECEL");
                        double radius=.001*target*target/accel;
                        JoinAt(slower,Track(slower,start)+180,radius,cap);
                    }
                }
            }

            if (mode=="AUTO" || mode=="DIRECT")
            {
                // An established inbound inside IAF can go straight to FAF. Never turn
                // back to an IAF that the airplane has already passed.
                if (range>11 && Math.Abs(alongAngle)<8*Rad && cross<Math.Max(.15,(range-10)*.10) &&
                    (!Finite(track) || Math.Abs(Norm(track-bearing))<14))
                {
                    bool skip=range<=25.8;
                    var end=skip?basis.Faf:basis.Iaf;
                    double course=Track(start,end);
                    double h=SSAGlidePath.For(r.Name,3,Body.Radius).Height(range*1000);
                    if (Math.Abs(Norm(course-heading))<=9 && (range>30 || v.altitude<=h+45))
                        Offer("DIRECT",new List<SSAFmcFix>(),skip);
                    else if (range<=30 && v.altitude>h+45) high=true;
                }
                if (range>30 && Math.Abs(alongAngle)<52*Rad &&
                    (!Finite(track) || Math.Abs(Norm(track-bearing))<85))
                {
                    foreach(double d in west ? new[]{29d,35d} : new[]{34d,43d})
                    {
                        if (d+2>=range) continue;
                        var join=Station(r,d,0,"JOIN");
                        Connect("DIRECT",new List<SSAFmcFix>{ join },Track(join,r),27);
                    }
                }
            }

            if (west)
            {
                List<SSAFmcFix> SouthArc(int steps)
                {
                    var arc=new List<SSAFmcFix>();
                    for (int i=steps;i>=0;i--)
                    {
                        double a=i*Math.PI/24;
                        string name=i==0 ? "JOIN" : i==12 ? "09S" : i==24 ? "09DW" : "~S"+i;
                        arc.Add(Station(r,29+14*Math.Sin(a),14*(Math.Cos(a)-1),name,14));
                    }
                    return arc;
                }
                var south=SouthArc(12);
                double north=Track(Station(r,43,-28,"BASE"),south[0]);
                Connect("SOUTH",south,north,115);
                var baseLeg=SouthArc(12);
                baseLeg.Insert(0,Station(r,43,-28,"BASE"));
                Connect("SOUTH",baseLeg,north);
                var dw=SouthArc(24);
                double outbound=Track(Station(r,0,-28,"DW"),dw[0]);
                Connect("DOWNWIND",dw,outbound);
                if (needed>range || mode=="DOWNWIND")
                {
                    foreach(double offset in new[]{30d,Math.Max(60,Math.Min(250,(needed-range)*.55+25))})
                    {
                        var extended=SouthArc(24);
                        extended.Insert(0,Station(r,29-offset,-28,"DWN"));
                        Connect("DOWNWIND",extended,Track(extended[0],extended[1]));
                    }
                }
            }
            else
            {
                foreach(int side in new[]{1,-1})
                {
                    string type=side>0 ? "NORTH" : "SOUTH";
                    double angle=Math.Atan2(15,33), lead=approachRadius*Math.Tan(angle/2);
                    double roll=43-lead;
                    var branch=new List<SSAFmcFix>();
                    for(int i=4;i>=0;i--)
                    {
                        double a=i*angle/4;
                        branch.Add(Station(r,roll+approachRadius*Math.Sin(a),
                            side*approachRadius*(1-Math.Cos(a)),i==0?"JOIN":i==4?"BASE":"~B"+i,approachRadius));
                    }
                    var entry=Station(r,76,side*15,side>0?"27N":"27S");
                    double inbound=Track(entry,branch[0]);
                    Connect(type,branch,inbound,90);
                    branch.Insert(0,entry);
                    Connect(type,branch,inbound);
                    // When already outbound over the ocean, both fixed base
                    // turns can be behind the aircraft. Continue on a forward
                    // tangent long enough to shed speed before reversing.
                    double extension=Math.Max(0,(needed-range)*.5);
                    double ahead=Math.Max(55,range*Math.Cos(alongAngle)+decelKm+speed*.009);
                    foreach(double end in new[]{36d,Math.Max(55,Math.Min(300,48+extension)),
                        Math.Min(300,ahead+20), Math.Min(350,ahead+Math.Max(60,1.5*firstRadius))})
                    {
                        var arc=new List<SSAFmcFix>();
                        for(int i=24;i>=0;i--)
                        {
                            double a=i*Math.PI/24;
                            arc.Add(Station(r,end+approachRadius*Math.Sin(a),side*approachRadius*(1-Math.Cos(a)),
                                i==24?(side>0?"27DN":"27DS"):i==12?"BASE":i==0?"JOIN":"~D"+i,approachRadius));
                        }
                        Connect("DOWNWIND",arc,Track(Station(r,0,2*side*approachRadius,"DW"),arc[0]));
                    }
                }
            }
            options.Sort((a,b)=>a.Km.CompareTo(b.Km));
            foreach(var candidate in options)
            {
                if (ArrivalClear(start,candidate)) { _arrivalReason=null; return candidate; }
                terrain=true;
            }
            _arrivalReason=terrain?"TERRAIN / NO ENTRY":fast?"SLOW FOR TURN":high?"ALT / EXTEND":"NO ENTRY";
            return null;
        }
    }
}
