using System;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SSAEfbRenderer
    {
        static string Geo(double lat,double lon) =>
            $"{Math.Abs(lat):0.0}°{(lat<0?"S":"N")}   {Math.Abs(lon):0.0}°{(lon<0?"W":"E")}";

        static string Until(double t)
        {
            int seconds=(int)Math.Max(0,Math.Round(t));
            return $"{seconds/60:00}:{seconds%60:00}";
        }

        private void ReturnPage(SSAGlCanvas c,SSAEfbModel m)
        {
            var d=m.Return;
            Page(c,m,"DEORBIT   /   "+d.Runway);
            BarButton(c,190,"‹ ORBIT",SSAEfbAction.ReturnPage,0,156);
            BarButton(c,838,"ENTRY  ›",SSAEfbAction.ReturnPage,4,156);
            for(int i=1;i<=3;i++)
            {
                float x=24+220*(i-1);
                bool on=i==_s.ReturnTab;
                Button(c,x,81,x+204,149,i==1?"PLAN":i==2?"ENERGY":"THERMAL",
                    SSAEfbAction.ReturnPage,i,26,on?Cyan:Txt,on?Cyan:Ln,true,on?Panel:Panel2);
            }
            string phase=d.Live?"ATMOSPHERE":d.Coast?"COAST":d.Pinned?"NODE SET":"PLANNING";
            if(m.StowNote!=null && d.Ready)c.Text(1254,115,m.StowNote,24,Amb,1,541);
            else c.Text(1254,115,d.Ready?$"C6   /   {d.Mass:0.0} t   /   {phase}":d.Message,26,
                d.Ready?Txt:d.Low?Dim:Amb,1,546);
            if(_s.ReturnTab==3) { ReturnHeat(c,d); return; }
            if(_s.ReturnTab==2) { ReturnEnergy(c,d,m.Ut); return; }

            Card(c,24,168,466,777);
            c.Text(49,220,"RUNWAY",24,Dim,-1);
            Button(c,217,185,445,256,d.Runway+"   ►",SSAEfbAction.ReturnEdit,3,28,Cyan);
            void Step(int y,string label,string value,int minus,int plus,bool lower,bool upper)
            {
                c.Text(49,y,label,23,Dim,-1,393);
                Button(c,44,y+21,144,y+93,"−",SSAEfbAction.ReturnEdit,minus,36,Cyan,Ln,lower);
                c.Text(245,y+57,value,33,Txt,0,180);
                Button(c,346,y+21,446,y+93,"+",SSAEfbAction.ReturnEdit,plus,34,Cyan,Ln,upper);
            }
            bool inbound=d.Live || d.Coast, lockPe=inbound || d.Pinned;
            Step(287,inbound?"CURRENT Pe":"TARGET Pe",inbound?$"{d.ActualPe:0.0} km":$"{d.Pe} km",4,5,
                 !lockPe && d.Pe>15,!lockPe && d.Pe<40);
            Step(419,"PROFILE   /   AOA  TO  10°",d.Alpha+"°",6,7,d.Alpha>14,d.Alpha<20);
            Step(550,"FIELD RESERVE",d.Reserve+" km",11,12,d.Reserve>100,d.Reserve<900);
            Button(c,44,673,446,753,d.Power?"AIR  AT  22 km":"GLIDE  TO  M2.5",SSAEfbAction.ReturnEdit,8,27,Cyan);

            if(!d.Ready)
            {
                Card(c,486,168,1256,777);
                c.Text(871,344,d.Message,34,Amb,0,710);
                c.Text(871,420,d.Low?"See ENERGY for a clean glide estimate":"C6   /   KERBIN   /   FAR",27,Txt,0);
                c.Text(871,490,"Profile settings only.  No flight commands.",25,Dim,0);
                return;
            }
            Card(c,486,168,1256,399);
            if(!inbound)
            {
                c.Text(513,207,"NODE  T−",23,Dim,-1);
                c.Text(756,207,"RETROGRADE",23,Dim,-1);
                c.Text(1024,207,"BURN  /  ENG 2",23,Dim,-1);
                c.Text(513,257,Until(d.BurnUT-m.Ut),40,Cyan,-1,220);
                c.Text(756,257,$"{d.Dv:0.0} m/s",37,Txt,-1,241);
                c.Text(1024,257,$"{d.BurnSeconds:0.0} s",37,Txt,-1,200);
                c.Line(511,294,1230,294,Ln,2);
                c.Text(513,328,Geo(d.BurnLat,d.BurnLon),27,Txt,-1,355);
                c.Text(1229,328,$"UT  {d.BurnUT:0.0}",27,Txt,1,350);
                c.Text(513,368,$"CENTRED BURN   /   START IN  {Until(d.BurnUT-m.Ut-d.BurnSeconds*.5)}",23,Dim,-1,703);
            }
            else
            {
                c.Text(513,207,d.Coast?"70 km  IN  "+Until(d.InterfaceUT-m.Ut):"CURRENT ENTRY",26,Cyan,-1,450);
                c.Text(1229,207,$"{d.CurrentKm:0.0} km",28,Txt,1);
                c.Text(513,265,$"M {d.Mach:0.00}      AOA {d.AlphaNow:0.0}°      BANK {d.BankNow:+0.0;-0.0;0}°",30,Txt,-1,710);
                c.Line(511,302,1230,302,Ln,2);
                double goal=d.Coast?d.Alpha:d.Goal;
                c.Text(513,348,$"PROFILE   {goal:0.0}°     /     WINGS LEVEL",28,Math.Abs(d.AlphaNow-goal)>3 && d.Live?Amb:Grn,-1,705);
            }
            Card(c,486,416,1256,666);
            c.Text(513,450,d.Live?"FROM HERE":"70 km  IN  "+Until(d.InterfaceUT-m.Ut),24,Dim,-1);
            c.Text(1229,450,Geo(d.EntryLat,d.EntryLon),26,Txt,1,418);
            c.Text(513,503,$"{d.EntrySpeed:0} m/s    γ {d.Gamma:0.00}°",27,Txt,-1,420);
            c.Text(1229,503,d.Power?(d.AirUT<=m.Ut?"AIR  NOW":"AIR  IN  "+Until(d.AirUT-m.Ut)):"NO POWER",26,Cyan,1,300);
            c.Line(511,543,1230,543,Ln,2);
            c.Text(513,579,d.Power?"LEVEL RECOVERY":"GLIDE GATE",23,Dim,-1);
            c.Text(1229,579,$"M {d.EndMach:0.00}   /   {d.Alt:0.0} km",26,Txt,1);
            c.Text(513,627,Geo(d.EndLat,d.EndLon),26,Txt,-1,367);
            c.Text(1229,627,$"TO FIELD   {d.ToField:0} km",26,d.Turn>90 || d.Along<0 || (!d.Power && d.ToField>d.GlideHigh) ? Amb:Txt,1,340);

            bool confirm=d.ConfirmStation==_s.StationIndex;
            string hint=confirm?"CREATE STOCK NODE?":d.Along<0?"FIELD BEHIND":d.Turn>90?"REVERSAL REQUIRED":
                !d.Power && d.ToField>d.GlideHigh?"OUT OF GLIDE RANGE":
                d.Live || d.Coast?"CHECK ENERGY":"PILOT EXECUTES BURN";
            c.Text(501,729,hint,26,confirm || d.Turn>90 || d.Along<0 || (!d.Power && d.ToField>d.GlideHigh)?Amb:Dim,-1,364);
            if(inbound) Button(c,877,688,1256,772,"ENERGY  ›",SSAEfbAction.ReturnPage,2,27,Cyan);
            else Button(c,877,688,1256,772,confirm?"CONFIRM":d.Node,SSAEfbAction.ReturnEdit,
                confirm?10:9,27,confirm?Amb:Cyan,confirm?Amb:d.CanAdd?Cyan:Ln,d.CanAdd);
        }

        private void ReturnHeat(SSAGlCanvas c,SSADeorbitModel d)
        {
            Card(c,24,168,1256,777);
            string[] labels={"MAX SKIN","MAX CORE","NOSE","FWD RCS","FIN","WING","ENGINE","INTAKE"};
            c.Text(48,207,"LIVE",23,Cyan,-1);
            c.Text(258,207,"HOT SPOT",23,Dim,-1);
            c.Text(524,207,"LIMIT USED",23,Dim,-1);
            c.Text(1228,207,"K   /   LIMIT",23,Dim,1);
            for(int i=0;i<8;i++)
            {
                var p=d.Heat[i];
                float y=262+i*60;
                bool valid=p.Limit>0;
                float fraction=valid?(float)(p.Temp/p.Limit):0;
                Color color=fraction>=.95f?Red:fraction>=.85f?Amb:Grn;
                c.Text(48,y,labels[i],25,Txt,-1,188);
                c.Text(258,y,valid?p.Label:"—",24,valid?Txt:Grey,-1,248);
                Gauge(c,524,y-7,310,14,fraction,color);
                c.Text(962,y,valid?$"{fraction*100:0.0}%":"—",25,valid?color:Grey,1,113);
                c.Text(1228,y,valid?$"{p.Temp:0}  /  {p.Limit:0}":"—",25,Txt,1,245);
            }
            c.Line(48,717,1228,717,Ln,2);
            c.Text(48,745,"SKIN EXCEPT MAX CORE",22,Dim,-1);
            c.Text(1228,745,d.Ready?$"PREDICTED  /  300 K     {d.PeakFlux:0} kW/m²    {d.HeatLoad:0} MJ/m²":"LIVE SENSORS",23,Cyan,1,813);
        }

        private void ReturnEnergy(SSAGlCanvas c,SSADeorbitModel d,double now)
        {
            if(!d.Ready && !d.Low)
            {
                Card(c,24,168,1256,777);
                c.Text(640,420,d.Message,34,Amb,0);
                c.Text(640,494,"Check PLAN settings",26,Dim,0);
                return;
            }
            Card(c,24,168,1256,463);
            if(d.Ready)
            {
                c.Text(49,205,$"ALT  {d.StartKm:0.0} → {d.Alt:0.0} km",24,Cyan,-1,363);
                c.Text(436,205,$"300 K   /   {d.PeakFlux:0} kW/m²",24,Amb,-1,401);
                c.Text(1228,205,$"PEAK  AT  {d.FluxAltitude:0.0} km",24,Txt,1,382);
                for(int j=0;j<=2;j++) c.Line(54,247+j*76,1226,247+j*76,Ln,1);
                for(int i=1;i<d.Count;i++)
                {
                    float dx=1172f/(d.Count-1),x=54+i*dx;
                    float scale=152/Mathf.Max(1,(float)d.PeakFlux);
                    c.Line(x-dx,399-d.Heights[i-1]*152/70,x,399-d.Heights[i]*152/70,Cyan,3);
                    c.Line(x-dx,399-d.Fluxes[i-1]*scale,x,399-d.Fluxes[i]*scale,Amb,3);
                }
                c.Text(49,430,d.Band?$"DRAG ±5%   {d.ShortKm:+0;-0;0} / {d.LongKm:+0;-0;0} km":"DRAG CASES N/A",22,Dim,-1,411);
                c.Text(640,430,$"{d.Range:0} km     /     {Until(d.EndUT-d.InterfaceUT)}",23,Txt,0,370);
                c.Text(1228,430,(d.Power?"LEVEL":"M2.5")+"   IN   "+Until(d.EndUT-now),22,Dim,1);
            }
            else
            {
                c.Text(49,237,"CLEAN GLIDE   /   FROM HERE",26,Cyan,-1);
                c.Text(49,322,$"{d.GlideLow:0} – {d.GlideHigh:0} km",43,Txt,-1);
                c.Text(49,404,"Wings level   /   Gear up   /   No wind or terrain allowance",24,Dim,-1,1162);
            }
            Card(c,24,481,617,777);
            Card(c,634,481,1256,777);
            void Row(float x,float y,string text,string value,Color col)
            {
                c.Text(x,y,text,22,Dim,-1,206);
                c.Text(x+537,y,value,25,col,1,328);
            }
            c.Text(48,518,d.Low?"CURRENT ENERGY":"PREDICTED PEAKS",23,Cyan,-1);
            if(d.Ready)
            {
                Row(48,570,"Q  /  NORMAL",$"{d.PeakQ:0.0} kPa    {d.PeakG:0.00} g",Txt);
                Row(48,624,"LIFT  /  DRAG",$"{d.Lift:0}  /  {d.Drag:0} kN",Txt);
                Row(48,678,"HEAT LOAD",$"{d.HeatLoad:0} MJ/m²",Txt);
            }
            else
            {
                Row(48,570,"ALTITUDE",$"{d.CurrentKm:0.00} km",Txt);
                Row(48,624,"MACH",$"{d.Mach:0.00}",Txt);
                Row(48,678,"Q",$"{d.Q:0.0} kPa",Txt);
            }
            Row(48,732,d.Low?"ENERGY HT":"END ENERGY",$"{d.EnergyKm:0.0} km",Txt);
            c.Text(661,518,d.Low?"FIELD   /   NOW":"FIELD   /   AT "+(d.Power?"LEVEL":"M2.5"),23,Cyan,-1,312);
            string verdict=d.Along<0?"PASSED":d.Turn>90?"REVERSE":d.ToField>d.GlideHigh?"POWER NEEDED":
                d.ToField>d.GlideLow?"CHECK GLIDE":"GLIDE RANGE";
            c.Text(1228,518,verdict,23,verdict=="GLIDE RANGE"?Txt:Amb,1,250);
            Row(661,570,"TO FIELD",$"{d.ToField:0} km   /   {d.Turn:0}° turn",Txt);
            Row(661,624,"CROSS TRACK",$"{(d.Right<0?"L":"R")}  {Math.Abs(d.Right):0.0} km",Txt);
            if(!d.Low) Row(661,678,"25° BANK",d.Wings?$"L {d.LeftReach:0}   R {d.RightReach:0} km":"UNAVAILABLE",
                !d.Wings || Math.Abs(d.Right)>(d.Right<0?d.LeftReach:d.RightReach)?Amb:Txt);
            else Row(661,678,"ALONG",$"{d.Along:+0.0;-0.0;0} km",Txt);
            Row(661,732,"CLEAN GLIDE",$"{d.GlideLow:0} – {d.GlideHigh:0} km",Txt);
        }
    }
}
