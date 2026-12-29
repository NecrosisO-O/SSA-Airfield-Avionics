using System;
using System.Globalization;
using UnityEngine;

namespace SSAAvionics
{
    // Screen-local draft. Changing a page never selects a different node for EXEC.
    internal sealed class ManeuverView
    {
        internal static readonly string[] Jobs = { "CIRCULARIZE", "SET APOAPSIS", "SET PERIAPSIS", "ELLIPTICIZE",
            "INCLINATION", "MATCH PLANES", "HOHMANN", "RENDEZVOUS", "INTERCEPT", "MATCH SPEED", "COURSE CORR",
            "INTERPLANETARY", "MOON RETURN", "ECCENTRICITY", "SEMI MAJOR" };
        internal static readonly string[] Tabs = { "PLAN", "PREVIEW", "NODES", "EXEC" };
        internal int Tab, Job, When, Edit = -1, Sel, Count, Field, Leg, Legs, Step = 2;
        internal string OrbitNow, Target, Candidate, Phase, Note, Result, Event = "APOAPSIS", Source, Burn, Mass, Point, Pending, Warp;
        internal bool Available, Auto, Rcs, Running, Valid;
        internal double Lead, Dv, Dt, Total;
        internal readonly string[] Labels = new string[4];
        internal readonly double[] Values = new double[4];
        internal static readonly double[] Steps = { .01, .1, 1, 10, 100, 1000, 10000 };
        internal string Number(double x) => x.ToString("0.##", CultureInfo.InvariantCulture);
    }

    internal sealed partial class SSAEfbRenderer
    {
        private void Maneuver(SSAGlCanvas c, SSAEfbModel m)
        {
            var p = m.Maneuver;
            Page(c, m, "MANEUVER   /   MJ");
            BarButton(c, 186, "‹ ORBIT", SSAEfbAction.ReturnPage, 0, 154);
            void Key(float x, float y, float w, string name, int code, bool lit=false, bool ok=true, float h=66) =>
                Button(c,x,y,x+w,y+h,name,SSAEfbAction.Maneuver,code,code>=100?(name.Length>12?18:20):24,lit?Cyan:Txt,lit?Cyan:Ln,ok);
            void Line(float x, float y, string label, string value, float width, bool warn=false)
            {
                c.Text(x,y,label,21,Dim,-1,width);
                c.Text(x,y+39,value??"—",29,warn?Amb:Txt,-1,width);
            }
            for(int k=0;k<4;k++) Key(24+k*213,83,200,ManeuverView.Tabs[k],k,k==p.Tab,k!=1 || p.Valid);
            c.Text(1248,115,p.Phase??"MJ OFFLINE",24,p.Running?Grn:Cyan,1,360);
            if(p.Tab==0)
            {
                Card(c,24,169,618,690);
                for(int k=0;k<ManeuverView.Jobs.Length;k++)
                    Key(38+k%3*191,188+k/3*78,181,ManeuverView.Jobs[k],100+k,k==p.Job);
                Key(38,602,370,p.Candidate??"SELECT TARGET  ›",40);
                Key(421,602,180,"SET TGT",41,false,p.Candidate!=null);
                Card(c,637,169,1256,690);
                Key(652,184,590,"WHEN    "+p.Event+"   ›",10,true);
                Line(662,280,"ACTIVE TARGET",p.Target??"NONE",564);
                for(int k=0;k<3;k++)
                    if(p.Labels[k]!=null) Key(652,354+k*77,590,p.Labels[k]+"      "+p.Number(p.Values[k]),20+k,p.Field==k);
                if(p.Labels[0]==null)
                {
                    Line(662,394,"ORBIT   /   AP × PE",p.OrbitNow,557);
                    Line(662,502,"INSERT",p.Count==0?"NEW PLAN":"AFTER NODE "+p.Count,557);
                    c.Text(662,632,p.Job==6||p.Job==7?"TRANSFER    /    CHECK ARRIVAL BURN":"SELECT EVENT AND CALCULATE",21,Cyan,-1,542);
                }
                else Adjust(652,602,590);
                Key(943,708,312,"CALCULATE  ›",11,true,p.Available&&!p.Running);
            }
            if(p.Tab==1 || p.Tab==2)
            {
                bool draft=p.Tab==1, editing=p.Edit>=0;
                Card(c,24,170,1256,683);
                int index=draft?p.Leg:p.Sel, count=draft?p.Legs:p.Count;
                Key(46,193,87,"‹",12,false,!editing&&index>0);
                Key(386,193,87,"›",13,false,!editing&&index+1<count);
                c.Text(260,227,(draft?"BURN ":"NODE ")+(count==0?"—":(index+1)+" / "+count),27,Cyan,0);
                if(editing || (!draft&&count>0))
                {
                    for(int k=0;k<4;k++)
                        Key(46,279+k*75,427,p.Labels[k]+"    "+p.Number(p.Values[k]),20+k,editing&&p.Field==k,editing);
                    if(editing) Adjust(46,592,427);
                }
                else if(draft)
                {
                    Line(49,316,"OPERATION",p.Edit>=0?"EDIT NODE "+(p.Edit+1):ManeuverView.Jobs[p.Job],410);
                    Line(49,428,"TOTAL ΔV",p.Number(p.Total)+" m/s",410);
                    Line(49,540,"PROP EST  /  ALL BURNS",p.Mass,410);
                }
                else c.Text(258,390,"NO NODES",30,Dim,0);
                if(count>0)
                {
                    Line(537,217,"TIME TO BURN CENTRE",TimeTo(p.Dt),324);
                    Line(886,217,"ΔV",p.Number(p.Dv)+" m/s",311);
                    Line(537,337,"BURN EST",p.Burn,305);
                    Line(886,337,"SOURCE",p.Source,325);
                    Line(537,456,"LOCAL ORBIT AFTER BURN",p.Result,683);
                    Line(537,565,"NODE UT",p.Point,675);
                }
                if(draft) Key(942,708,313,p.Edit>=0?"CONFIRM EDIT":p.Count>0?"APPEND":"ADD NODE",14,true,p.Valid&&!p.Running);
                else if(editing){ Key(710,708,219,"CANCEL",2);Key(943,708,312,"PREVIEW EDIT",17,true); }
                else if(count>0){Key(710,708,219,"EDIT",15,false,!p.Running);Key(943,708,312,p.Pending??"DELETE",16,p.Pending!=null,!p.Running);}
            }
            if(p.Tab==3)
            {
                Card(c,24,170,662,684); Card(c,681,170,1256,684);
                Line(55,222,"EXECUTOR",p.Phase,560);
                Line(55,350,"NEXT",p.Count==0?"NO NODE":"1 / "+p.Count,228);
                Line(339,350,"CENTRE IN",p.Count==0?"—":TimeTo(p.Dt),300);
                Line(55,478,"ΔV",p.Count==0?"—":p.Number(p.Dv)+" m/s",228);
                Line(339,478,"BURN EST",p.Burn,290);
                c.Text(55,624,"EXEC / ABORT    •    CENTRE POST",24,Cyan,-1,573);
                Key(706,203,525,"AUTO WARP     "+(p.Auto?"ON":"OFF"),30,p.Auto,p.Available);
                Key(706,292,525,"RETURN TO 1×",31);
                Key(706,381,525,"LEAD     "+p.Number(p.Lead)+" s   ›",32,false,p.Available&&!p.Running);
                Key(706,470,525,"RCS ONLY     "+(p.Rcs?"ON":"OFF"),33,p.Rcs,p.Available&&!p.Running);
                Line(722,581,"CURRENT TIME RATE",p.Warp,477);
            }
            string msg=p.Note??"";
            int noteWidth=p.Tab==2?651:881;
            int split=Math.Min(msg.Length,noteWidth/14);
            if(split<msg.Length)
            {
                int word=msg.LastIndexOf(' ',split);
                if(word>split/2)split=word;
                c.Text(29,725,msg.Substring(0,split),20,Amb,-1,noteWidth);
                c.Text(29,759,msg.Substring(split).Trim(),20,Amb,-1,noteWidth);
            }
            else c.Text(29,741,msg,21,Amb,-1,noteWidth);
            void Adjust(float x,float y,float w)
            {
                double step=ManeuverView.Steps[p.Step];
                Key(x,y,w*.23f,"−",24);
                Key(x+w*.25f,y,w*.5f,"STEP  "+p.Number(step)+"  ›",25,true);
                Key(x+w*.77f,y,w*.23f,"+",26);
            }
        }
    }
}
