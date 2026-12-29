using System;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAEfbRenderer
    {
        void Performance(SSAGlCanvas c, SSAEfbModel m)
        {
            var p=m.Perf;
            bool to=_s.PerfTab==1;
            Page(c,m,"PERFORMANCE");
            BarButton(c,10,"‹ HOME",SSAEfbAction.Home,0,170);
            Button(c,193,8,328,56,"TAKEOFF",SSAEfbAction.PerfTab,1,22,to?Cyan:Dim,to?Cyan:Ln);
            Button(c,340,8,474,56,"LANDING",SSAEfbAction.PerfTab,2,22,to?Dim:Cyan,to?Ln:Cyan);
            string ship = p.C6 ? p.Kerbin ? "HF1-C6" : "OFF WORLD" : "MANUAL";
            void Metric(float x, string name, string value, Color col)
            {
                c.Text(x,96,name,19,Dim,-1,185);
                c.Text(x,132,value,29,col,-1,185);
            }
            Metric(32,"PROFILE",ship,p.Profile?Grn:Amb);
            Metric(235,"MASS   t",p.Mass.ToString("0.0"),Txt);
            Metric(420,"CG FWD   m",double.IsNaN(p.Cg)?"--":p.Cg.ToString("+0.00;-0.00;0"),Txt);
            Metric(619,"T / W   LIVE",p.Twr.ToString("0.00"),Txt);
            Metric(824,"FLAP   LIVE",p.ActualFlap<0?"--":p.ActualFlap.ToString(),Txt);
            Metric(1026,"NAV 1",p.Runway??"--",p.Field?Cyan:Dim);

            int flap=to?_s.TakeoffFlap:_s.LandingFlap;
            int app=_s.ManualVapp>0?_s.ManualVapp:p.Vapp(flap);
            int vr=p.Vr(flap), vref=p.Vref(flap);
            double touchdown=p.TouchIas(flap,app);
            int brake=p.Rollout ? p.ActualBrake : _s.PlanBrake;
            double end=p.End(brake,touchdown);
            int suggest=p.Recommend(touchdown);

            Card(c,24,166,603,584);
            c.Text(46,207,"PLAN FLAP",23,Dim,-1);
            for(int j=0;j<(to?2:4);j++)
            {
                float x=205+j*95;
                Button(c,x,179,x+87,237,j.ToString(),SSAEfbAction.PerfInput,j,28,
                    j==flap?Cyan:Txt,j==flap?Cyan:Ln,!p.Rollout);
            }
            void Speed(float x,string label,int v,Color col)
            {
                c.Text(x,278,label,22,Dim,-1,235);
                c.Text(x,331,v==0?"---":v.ToString(),62,v==0?Grey:col,-1,196);
            }
            void Row(float y,string title,string value,Color color)
            {
                c.Text(649,y,title,23,Dim,-1,248);
                c.Text(1231,y,value,25,color,1,331);
            }
            Card(c,624,166,1256,584);
            double pitchLimit=p.PitchLimit();
            bool caution= !double.IsNaN(pitchLimit) && p.Pitch+2 >= pitchLimit;
            string pitch=double.IsNaN(pitchLimit)?"--":pitchLimit.ToString("0.0")+"°";
            if (to)
            {
                Speed(48,"VR   IAS  m/s",vr,Cyan);
                c.Text(315,278,"IAS   LIVE",22,Dim,-1);
                c.Text(315,331,p.Ias.ToString("0"),62,Txt,-1,235);
                c.Line(46,388,580,388,Ln,2);
                c.Text(48,425,!p.Profile?"NO AIRFRAME DATA":!p.TakeoffData?"OUTSIDE T/O DATA":"TRIAL   /   FLAP 1 PREFERRED",26,vr==0?Amb:Grn,-1,535);
                c.Text(48,476,"155 t reference  /  three airbreathers",23,Dim,-1,528);
                c.Text(48,522,vr>0?"Rotate smoothly to 10–12°":"Manual speeds  /  check loading",24,Txt,-1,528);
                Row(208,"ENGINES ON",p.Engines+" / 3",p.Engines==3?Grn:Amb);
                Row(263,"FLAP CHECK",flap==p.ActualFlap?"SET":"CHECK FLAPS",flap==p.ActualFlap?Grn:Amb);
                Row(318,"SPEED BRAKE",p.Spoilers?"EXTENDED":p.Armed?"ARMED":"DOWN",p.Spoilers?Red:p.Armed?Amb:Grn);
                Row(373,"PITCH  /  BANK",$"{p.Pitch:0.0}°   /   {p.Bank:0.0}°",Txt);
                Row(428,"CLEARANCE EST",pitch,caution?Amb:Txt);
                c.Line(649,465,1231,465,Ln,2);
                c.Text(649,505,caution?"PITCH MARGIN LOW":p.Profile && Math.Abs(p.Bank)>5?"BANK OUTSIDE DATA":"TAIL / FLAP CLEARANCE",26,caution?Amb:Dim,-1,570);
                c.Text(649,547,p.Profile?"Conservative envelope  /  0.20 m stroke":"No geometry model for this aircraft",22,Dim,-1,572);
            }
            else
            {
                Speed(48,"VREF   IAS  m/s",vref,Txt);
                Speed(315,_s.ManualVapp>0?"VAPP   MANUAL":"VAPP   TRIAL",app,_s.ManualVapp>0?Mag:Cyan);
                for(int j=0;j<5;j++)
                {
                    float x=44+109*j;
                    Button(c,x,382,x+100,439,j==0?"−5":j==1?"−1":j==2?"REF":j==3?"+1":"+5",
                        SSAEfbAction.PerfInput,j==2?20:j<2?21+j:20+j,24,j==2?Cyan:Txt,null,!p.Rollout);
                }
                bool send=p.CanSend(flap,_s.ManualVapp,app);
                Button(c,44,457,580,518,p.Rollout?"ROLLOUT":p.Managed?"FMC ACTIVE  /  SELECT MCP":"SEND VAPP TO FMC",
                    SSAEfbAction.PerfSend,app,26,Cyan,send?Cyan:Ln,send);
                c.Text(47,551,"FMC  "+(p.Stored==0?"---":p.Stored.ToString())+"   /   "+
                    (p.Rollout?"ROLLOUT":p.Managed?"MANAGED":vref!=0 && app<vref?"BELOW REF":p.Stored!=app?"NOT SENT":app==0?"MANUAL ENTRY":"PERF 2R TO MANAGE"),22,
                    vref==0 || app<vref?Amb:Dim,-1,526);
                c.Text(649,208,p.Rollout?"BRAKE LIVE":"PLAN BRAKE",22,Dim,-1,165);
                for(int j=2;j<=5;j++)
                {
                    float x=827+(j-2)*103;
                    Button(c,x,179,x+94,237,SSAEfbPerf.BrakeLabels[j],SSAEfbAction.PerfInput,10+j,24,
                        j==brake?Cyan:Txt,j==brake?Cyan:Ln,!p.Rollout);
                }
                string live=p.Disarm?"DISARM":p.Brakes?SSAEfbPerf.BrakeLabels[p.ActualBrake]:"--";
                Row(272,"SUGGEST / LIVE",(suggest==0?"--":SSAEfbPerf.BrakeLabels[suggest])+"   /   "+live,p.Engaged?Grn:Txt);
                Row(320,p.Rollout?"GROUND SPEED":"TOUCHDOWN IAS",p.Rollout?$"{p.Gs:0} m/s":double.IsNaN(touchdown)?"--":$"~ {touchdown:0} m/s",Txt);
                Row(368,"SPOILERS",p.Spoilers?"OUT":p.Armed?"ARMED":"DOWN",p.Spoilers||p.Armed?Grn:Dim);
                Row(416,p.Asym?"DRAG ASYM":"DRAG CHUTES",p.Left=="-"&&p.Right=="-"?"CTR  "+p.Center:"L  "+p.Left+"     R  "+p.Right,
                    p.Asym || p.Left=="OFF" || p.Right=="OFF" || p.Left=="CUT" || p.Right=="CUT" || (p.Left=="-")!=(p.Right=="-")?Amb:p.Left=="OUT"&&p.Right=="OUT"?Grn:Txt);
                c.Line(649,446,1231,446,Ln,2);
                if(p.Rollout)
                {
                    Row(489,"CROSS CHECK",p.Asym?"CHECK DRAG":p.Engaged?"BRAKE ACTIVE":"CHECK BRAKES",
                        p.Asym || !p.Engaged ? Amb:Grn);
                    Row(541,"PITCH / BANK",$"{p.Pitch:0.0}°   /   {p.Bank:0.0}°",caution?Amb:Txt);
                }
                else
                {
                    bool go=p.Profile && Math.Abs(p.Mass-104.4)<5 && flap==3;
                    c.Text(649,479,go?"GO-AROUND   /   104 t  ·  F3  ·  3°":"GO-AROUND   /   NO MATCHING DATA",21,Dim,-1,565);
                    c.Text(649,519,go?"Level ~4–8 s   /   Loss ~19–42 m":"Verify thrust before descent",25,go?Txt:Dim,-1,569);
                    c.Text(649,557,p.Profile?"50% thrust ref   ·   CTR 2.5 s   /   L + R 6 s":"Manual VAPP available  /  IAS in m/s",21,Dim,-1,573);
                }
            }
            double start=to ? (p.OnDeck?p.Station:0) : p.Rollout?p.Station:500;
            if(to) end=start+p.TakeoffRun(flap);
            string error=!p.Profile?"NO C6 DISTANCE MODEL":!p.Field?"SELECT SS09L / SS27R ON NAV 1":
                p.OnDeck && p.HeadingError>35?"CHECK RUNWAY DIRECTION":to&&p.Ground&&!p.OnDeck?"NOT ON RUNWAY":
                to&&(!p.Ground || p.Gs>5)?"STATIC T/O PLAN ONLY":
                !to&&!p.Brakes?"CHECK WHEEL BRAKES":!to&&p.Rollout&&(!p.Engaged||p.Disarm)?"AUTO BRAKE NOT ACTIVE":double.IsNaN(end)?"OUTSIDE MODEL RANGE":null;
            if(error!=null)end=double.NaN;
            PerfRunway(c,p,start,end,to,error);
        }

        void PerfRunway(SSAGlCanvas c,SSAEfbPerf p,double start,double end,bool takeoff,string error)
        {
            double length=p.Length, first=takeoff?p.From:0;
            float X(double m) => 48+1180*(float)Math.Min(1,Math.Max(0,(m-first)/(length-first)));
            Card(c,24,600,1256,783,Panel3);
            bool valid=error==null;
            double spare=length-end;
            Color ink=spare<0?Red:spare<(length-first)*.15?Amb:Cyan;
            c.Text(48,636,valid?(takeoff?"GROUND RUN":"STOP FROM "+(p.Rollout?"HERE":"TD"))+"   ~ "+Math.Max(0,end-start).ToString("0")+" m":error,25,valid?Txt:Amb,-1,716);
            c.Text(1228,636,valid?(spare>=0?"REMAIN  ":"OVER  ")+Math.Abs(spare).ToString("0")+" m":p.Runway??"--",27,valid?ink:Dim,1);
            c.Rect(48,670,1228,708,Trk);
            if(valid)c.Rect(X(start),670,X(end),708,Col(new Color(.08f,.35f,.42f)));
            for(int j=0;j<34;j++)c.Rect(61+34*j,687,80+34*j,691,Dim);
            if(valid)
            {
                c.Rect(X(start)-3,663,X(start)+3,715,Txt);
                c.Rect(X(end)-4,661,X(end)+4,717,ink);
            }
            string note=takeoff?(valid?$"FROM HERE  {length-start:0} m   /   ASDA {SSAField.AsdaEnd(p.Runway)-start:0} m   /   3 ENG   /   NO WIND":"3 engines  /  static estimate  /  no wind"):p.Rollout?"Live brake target  /  no chute credit":"TD 500 m  /  brake target  /  no chute credit";
            c.Text(48,749,p.Field?(takeoff?"TORA ":"LDA ")+(length-first).ToString("0")+" m    "+note:"Runway distance unavailable",22,Dim,-1,1155);
        }
    }
}
