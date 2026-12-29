using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    internal sealed partial class SillDesk
    {
        static readonly string[] Places={"MAIN","2","3","CHART"};
        /// <summary>The window a page is in, as printed on its header.</summary>
        internal string Place(int pane){int w=Current.WindowOf(pane);return w<0?"--":Places[w];}
        internal static readonly string[] Titles={
            "AIRPORT","CHARTS","TAKEOFF","LANDING","AFDS","AOA / BANK","MJ PLAN","NODES","DEORBIT","ORBIT","CAMERA",
            "ALARMS","FLIGHT LOG","CREW","RESOURCES","SCIENCE","PFD","ND","EICAS","ORB","DOCK","SYS","LIFE",
            "FUEL QTY","FEED","BURN PLAN","BALANCE","THERMAL","ELECTRICAL","FLT CONTROLS","ENTRY",
            "NAV MAP","TERR / VSD","WXR","GROUND TRACK","DATA","TREND","PROFILE"
        };
        static readonly string[] Groups={"FLIGHT","AIRPORT","SYSTEMS","MISSION","MIRROR","DATA"};
        static readonly int[][] Catalog={
            new[]{2,3,4,5,31,32,33,34},new[]{0,1},new[]{23,24,25,26,27,28,29,30,11,12},
            new[]{6,7,8,9,10,13,14,15},new[]{16,17,18,19,20,21,22},new[]{35,36,37}
        };
        internal enum Menu{None,Library,Pages,Settings,Presets,Recall,Save,Manage,Edit,Confirm,Cell,Source,Charts}
        internal Menu Panel;
        internal int Cursor;
        internal string Title,Note;
        internal readonly List<string> Options=new List<string>();
        int group,slot,bind=-1,cell;
        string pending,name,label;
        bool shortText,rename;
        internal SillPane Target=>Current.Panes[Focus];
        internal string Active=>Current.Id<0?"CUSTOM":Slots[Current.Id]?.Name??"CUSTOM";
        internal void Close(){
            Panel=Menu.None;Cursor=0;bind=-1;pending=null;Options.Clear();
        }
        internal void Dismiss(){Close();Revision++;}
        string Detail(int id)
        {
            var layout=id<0?Current:Slots[id]?.Layout;
            if(layout==null)return "EMPTY";
            var p=layout.Panes;
            return Titles[(int)p[0].Page]+"   /   "+Titles[(int)p[1].Page]+"   /   "+Titles[(int)p[2].Page];
        }
        void Open(Menu menu)
        {
            Panel=menu;Cursor=0;Options.Clear();Note="";Title="";
            var o=Options;var p=Target;
            switch(menu){
                case Menu.Library:Title="SELECT PAGE";o.AddRange(Groups);o.AddRange(new[]{"VIEW SETUP","PRESETS","UNDO",p.Blank==0?"BLANK":"WAKE"});
                    Note=Detail(-1);break;
                case Menu.Charts:
                    Title="SELECT CHART";p.Screen.Charts.Discover();
                    for(int i=0;i<p.Screen.Charts.Files.Count&&i<16;i++)
                        o.Add(i<SSAChartView.Plates.Length?SSAChartView.Plates[i].Number+"   "+SSAChartView.Plates[i].Title.Replace("   "," "):p.Screen.Charts.Files[i]);
                    Cursor=Math.Min(p.Screen.Charts.Index,o.Count-1);break;
                case Menu.Pages:
                    Title=Groups[group];foreach(int id in Catalog[group])o.Add(Titles[id]);
                    Note="CURRENT   /   "+Place(Focus)+"    "+Titles[(int)p.Page]+"       >       SELECT A PAGE";break;
                case Menu.Presets:Title="LAYOUT   /   "+Active;o.AddRange(new[]{"RECALL","SAVE AS","MANAGE","COPY ACROSS",Advice?"HINTS ON":"HINTS OFF"});Note=Detail(-1);break;
                case Menu.Recall:case Menu.Save:case Menu.Manage:
                    Title=menu==Menu.Save?"SAVE CURRENT":menu==Menu.Manage?"EDIT USER SLOT":"RECALL LAYOUT";
                    for(int i=menu==Menu.Recall?0:8;i<16;i++)o.Add(i<8?Slots[i].Name:"U"+(i-7)+"   "+(Slots[i]?.Name??"EMPTY"));
                    break;
                case Menu.Settings:
                    Title="VIEW   /   "+Titles[(int)p.Page];
                    o.AddRange(new[]{"DIM -","BRT +",p.Screen.Night?"DAY":"NIGHT","PAGE"});
                    if(p.IsChart)o.Add(p.Link?"UNLINK":"LINK");
                    if(p.IsNav&&p.Page!=SillPage.Track)o.AddRange(new[]{"RANGE -","RANGE +","CTR","TERR","WXR","VSD","MODE"});
                    if(p.Page==SillPage.Data)o.AddRange(new[]{"1 CELL","2 CELLS","4 CELLS","6 CELLS"});
                    if(p.Page==SillPage.Trend)o.Add("SIGNAL");
                    if(p.Page==SillPage.Airport)o.AddRange(new[]{"ZOOM -","ZOOM +","CENTER","NORTH / TRK"});
                    if(p.IsNav)Note="LOCAL    /    "+new[]{"APP","VOR","MAP","PLN"}[p.Mode]+"   RNG "+(p.Range+1)+(p.Ctr?"   CTR":"")+(p.Terr?"   TERR":"")+(p.Wx?"   WXR":"")+(p.Vsd?"   VSD":"");
                    else Note=p.IsMirror?"MIRROR    /    MAIN DISPLAY SETTINGS":"LOCAL    /    BRT "+p.Screen.Brightness+"    GLASS "+Light;
                    break;
                case Menu.Cell:
                    Title="CELL "+(cell+1)+"    /    "+SillHistory.Names[p.Sources[cell]];
                    o.AddRange(new[]{"SIGNAL","UNITS","NUMBER","BAR","DIAL","TREND"});
                    Note=SillHistory.Unit(p.Sources[cell],p.Units[cell])+"    /    "+o[2+p.Styles[cell]];break;
                case Menu.Source:Title="SELECT SIGNAL";o.AddRange(SillHistory.Names);break;
                case Menu.Edit:
                    Title=(shortText?"KEY LABEL  /  5":"LAYOUT NAME  /  12")+"    "+(shortText?label:name)+"_";
                    foreach(char ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789")o.Add(ch.ToString());
                    o.AddRange(new[]{"SPACE","DEL","CLEAR","NEXT"});
                    Note="U"+(slot-7)+"   "+name+"   /   "+label;break;
                case Menu.Confirm:
                    Title=pending;
                    if(pending=="BIND KEY"){
                        Note="KEY "+(bind+1)+"    "+Label(bind)+"  >  "+Slots[Current.Id].Label+"    /    "+Active;
                        int old=Array.IndexOf(Bindings,Current.Id);
                        if(old>=0&&old!=bind)Note+="    CLEAR KEY "+(old+1);
                    }
                    else if(pending=="COPY ACROSS")Note=Active+"   >   "+(Side==0?"F/O":"CAPT")+"    /    REPLACE "+Other.Active;
                    else if(pending=="DELETE"){
                        Note=Slots[slot].Name+"   /   CLEAR KEYS";for(int j=0;j<4;j++)if(Bindings[j]==slot)Note+="   "+(j+1);
                    }else if(pending=="MANAGE"){
                        Title=Slots[slot].Name;Note=Detail(slot);o.Add("RENAME");o.Add("DELETE");break;
                    }else{
                        Note=(Slots[slot]?.Name??"EMPTY")+"  >  "+name+"   /   "+label;
                        if(bind>=0)Note+="    KEY "+(bind+1)+"   "+Label(bind)+" > "+label;
                    }
                    o.Add("CANCEL");o.Add("CONFIRM");break;
            }
            Revision++;
        }
        void Confirm(string action){pending=action;Open(Menu.Confirm);}
        internal void Cell(int index){cell=index;Open(Menu.Cell);}
        internal void LinkChart(int index)
        {
            var source=Current.Panes[index];
            if(!source.Link||!source.IsChart||source.Screen.Charts.Catalog)return;
            foreach(var other in Current.Panes){
                if(other==source||!other.Link||!other.IsChart)continue;
                var c=other.Screen.Charts;int id=source.Screen.Charts.Index;
                if(id==c.Index&&!c.Catalog)continue;
                int section=c.Section;c.Open(id);c.Section=section<0?2:section;
            }
        }
        void Setup(string op)
        {
            var p=Target;var s=p.Screen;var v=s.MapView;
            switch(op){
                case "DIM -":case "BRT +":s.Brightness=Mathf.Clamp(s.Brightness+(op=="DIM -"?-1:1),1,5);break;
                case "NIGHT":case "DAY":s.Night=!s.Night;s.Charts.Dark=s.Night;break;
                case "PAGE":Open(Menu.Library);return;
                case "UNLINK":case "LINK":Mark();p.Link=!p.Link;LinkChart(Focus);break;
                case "RANGE -":case "RANGE +":p.Range=Mathf.Clamp(p.Range+(op=="RANGE -"?-1:1),0,8);break;
                case "CTR":p.Ctr=!p.Ctr;break;
                case "MODE":p.Mode=(p.Mode+1)%4;break;
                case "TERR":p.Terr=!p.Terr;if(p.Terr)p.Wx=false;break;
                case "WXR":p.Wx=!p.Wx;if(p.Wx)p.Terr=false;break;
                case "VSD":p.Vsd=!p.Vsd;break;
                case "ZOOM -":case "ZOOM +":float scale=v.Scale;v.Step(op=="ZOOM -"?1:-1);v.Pan*=v.Scale/scale;break;
                case "CENTER":v.Free=v.Fit=false;break;
                case "NORTH / TRK":v.Fit=false;v.North=!v.North;break;
                case "SIGNAL":cell=0;Open(Menu.Source);return;
                default:Mark();p.Cells=op[0]-'0';Close();Changed();return;
            }
            Changed();int old=Cursor;Open(Menu.Settings);Cursor=Math.Min(old,Options.Count-1);
        }
        bool Duplicate(string text,int except)
        {
            for(int j=0;j<4;j++)if(Bindings[j]!=except&&j!=bind&&Label(j)==text)return true;
            return false;
        }
        void EditName(string op)
        {
            string x=shortText?label:name;
            if(op=="NEXT"){
                x=x.Trim();if(x.Length==0){Note="ENTER TEXT";return;}
                if(!shortText){name=x;shortText=true;if(!rename)label=name.Substring(0,Math.Min(name.Length,5)).Trim();}
                else{
                    label=x;if(Duplicate(label,slot)){Note="DUPLICATE KEY LABEL";return;}
                    Confirm(rename?"RENAME":Slots[slot]!=null?"REPLACE U"+(slot-7):"SAVE");return;
                }
            }else{
                if(op=="CLEAR")x="";
                else if(op=="DEL"){if(x.Length>0)x=x.Substring(0,x.Length-1);}
                else if(x.Length<(shortText?5:12))x+=op=="SPACE"?" ":op;
                if(shortText)label=x;else name=x;
            }
            Open(Menu.Edit);
        }
        void Apply(string op)
        {
            if(op=="CANCEL"){Close();Revision++;return;}
            if(pending=="MANAGE"){
                if(op=="DELETE"){Confirm("DELETE");return;}
                rename=true;name=Slots[slot].Name;label=Slots[slot].Label;shortText=false;Open(Menu.Edit);return;
            }
            if(pending=="COPY ACROSS"){
                // User slot numbers are private to the originating seat.
                var copied=Current.Clone();if(copied.Id>=8)copied.Id=-1;
                Other.Restore(copied);
            }
            else if(pending=="BIND KEY"){
                int old=Array.IndexOf(Bindings,Current.Id);
                if(old>=0&&old!=bind)Bindings[old]=-1;
                Bindings[bind]=Current.Id;
            }
            else if(pending=="DELETE"){
                for(int j=0;j<4;j++)if(Bindings[j]==slot)Bindings[j]=-1;
                Slots[slot]=null;if(Current.Id==slot)Current.Id=-1;if(Undo?.Id==slot)Undo.Id=-1;
            }else{
                var l=rename?Slots[slot].Layout:Current.Clone();l.Id=slot;
                Slots[slot]=new SillSlot{Name=name,Label=label,Layout=l};
                if(!rename){Current.Id=slot;if(Undo?.Id==slot)Undo.Id=-1;}
                if(bind>=0){
                    for(int j=0;j<4;j++)if(Bindings[j]==slot)Bindings[j]=-1;
                    Bindings[bind]=slot;
                }
            }
            Close();Changed();
        }
        void Recall(int id)
        {
            var l=Slots[id].Layout;
            if(id==6&&Arrival?.Invoke()=="SS09L"){
                l=l.Clone();
                for(int j=0;j<3;j++){
                    var c=l.Panes[j].Screen.Charts;c.Open(1);c.Section=2+j;
                }
            }
            Restore(l);
        }
        internal void Choose(int i)
        {
            if(!Powered||i<0||i>=Options.Count)return;
            string op=Options[i];Cursor=i;
            switch(Panel){
                case Menu.Library:
                    if(i<Groups.Length){group=i;Open(Menu.Pages);}
                    else if(op=="UNDO")Back();
                    else if(op=="BLANK"||op=="WAKE"){Close();Blank();}
                    else Open(op=="PRESETS"?Menu.Presets:Menu.Settings);
                    return;
                case Menu.Charts:
                    Target.Screen.Charts.Open(i);LinkChart(Focus);break;
                case Menu.Pages:
                    Mark();Current.Panes[Focus]=new SillPane((SillPage)Catalog[group][i]);break;
                case Menu.Presets:
                    if(i<3)Open(new[]{Menu.Recall,Menu.Save,Menu.Manage}[i]);
                    else if(i==3)Confirm("COPY ACROSS");else{Advice=!Advice;Changed();Open(Menu.Presets);}
                    return;
                case Menu.Recall:if(Slots[i]!=null)Recall(i);return;
                case Menu.Manage:slot=i+8;if(Slots[slot]!=null)Confirm("MANAGE");return;
                case Menu.Save:slot=i+8;rename=shortText=false;name=Slots[slot]?.Name??"";label="";Open(Menu.Edit);return;
                case Menu.Edit:EditName(op);return;
                case Menu.Confirm:Apply(op);return;
                case Menu.Settings:Setup(op);return;
                case Menu.Cell:
                    if(i==0){Open(Menu.Source);return;}
                    Mark();if(i==1)Target.Units[cell]^=1;else Target.Styles[cell]=i-2;break;
                case Menu.Source:Mark();Target.Sources[cell]=i;Target.Units[cell]=0;break;
                default:return;
            }
            Close();Changed();
        }
        internal void Browse(){if(Powered){Close();Open(Menu.Library);}}
        internal void Setup(){if(Powered){Close();Open(Menu.Settings);}}
        internal void PickChart(int pane){if(Powered){Focus=pane;Close();Open(Menu.Charts);}}
        /// <summary>Takes back the last change of pages or layout.</summary>
        internal void Back()
        {
            if(!Powered)return;
            Close();
            if(Undo==null){Revision++;return;}
            Current=Undo;Undo=null;Focus=Current.Shown(SillGlass.Main);Changed();
        }
        internal void Blank()
        {
            if(!Powered)return;
            Mark();Target.Blank=Target.Blank==0?1:0;Changed();
        }
        /// <summary>A touched small window changes places with the main one.</summary>
        internal void Bring(int window)
        {
            int pane=Current.Shown(window);
            if(!Powered||pane<0)return;
            Close();Current.Bring(pane);Focus=pane;Changed();
        }
        internal void Divide(int split)
        {
            if(!Powered)return;
            Close();
            if(split==SillGlass.Chart&&Current.Sheet<0){
                // No chart on the glass: the lower small page becomes one, UNDO brings it back.
                Mark();
                var p=new SillPane(SillPage.Charts);string runway=Arrival?.Invoke();
                p.Screen.Charts.Open(runway=="SS09L"?1:runway=="SS27R"?2:0);
                Current.Panes[Current.Order[2]]=p;
            }
            Current.Split=split;Focus=Current.Shown(SillGlass.Main);Changed();
        }
        internal void Dim(int step){if(Powered){Light=Mathf.Clamp(Light+step,1,5);Changed();}}
        /// <summary>One of the four layout keys: a tap recalls, holding it offers to bind the present layout.</summary>
        internal void LayoutKey(int j,bool held)
        {
            if(!Powered)return;
            Close();
            if(!held){if(Bindings[j]>=0)Recall(Bindings[j]);else Revision++;return;}
            bind=j;
            if(Current.Id<0){Open(Menu.Save);Note="SAVE TO BIND KEY "+(j+1)+"    /    "+Label(j);return;}
            if(Duplicate(Slots[Current.Id].Label,Current.Id)){Open(Menu.Save);Note="DUPLICATE LABEL   /   SAVE WITH NEW LABEL";return;}
            Confirm("BIND KEY");
        }
        /// <summary>The keys along the glass.</summary>
        internal void Press(int key,bool held)
        {
            if(key==SillGlass.MenuKey){if(Panel!=Menu.None)Dismiss();else Browse();}
            else if(key<SillGlass.Splits)LayoutKey(key-SillGlass.Layouts,held);
            else if(key<SillGlass.Dim)Divide(key-SillGlass.Splits);
            else if(key<SillGlass.Keys)Dim(key==SillGlass.Dim?-1:1);
        }
        internal string Subtitle=>Panel==Menu.Recall?Detail(Cursor):Panel==Menu.Save||Panel==Menu.Manage?
            (bind>=0?"KEY "+(bind+1)+"   "+Label(bind)+"    /    ":"")+Detail(Cursor+8):Note;
    }
}
