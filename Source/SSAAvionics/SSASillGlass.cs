using UnityEngine;

namespace SSAAvionics
{
    /// <summary>
    /// The one curved glass per pilot: how it is divided and where a touch lands. Lengths are tenths of a millimetre from
    /// the upper left corner as the pilot sees it. The main window lies at the forward end on both sides.
    /// Physical numbers match the model of the display.
    /// </summary>
    internal static class SillGlass
    {
        internal const float W=3460,H=1788;
        internal const int PixelsWide=2048,PixelsHigh=1058;
        // Ways to divide the glass, stored with every layout.
        internal const int Three=0,Chart=1,Full=2;
        // Windows. Sheet is the upright chart beside a page.
        internal const int Main=0,Upper=1,Lower=2,Sheet=3,Windows=4;
        // Keys on the glass.
        internal const int MenuKey=0,Layouts=1,Splits=5,Dim=8,Bright=9,Keys=10;
        internal const float SheetBar=85;
        const float Edge=40,Gap=40,High=H-2*Edge,SmallWide=1092,SmallHigh=682.5f,BarTop=1510,BarHigh=238;
        const float SheetWide=(High-SheetBar)/1.41421f;

        static Rect Side(Rect r,int side)=>side==0?r:new Rect(W-r.xMax,r.y,r.width,r.height);

        internal static Rect Area(int split,int window,int side)
        {
            float page=W-2*Edge-Gap-SheetWide;
            Rect r=window==Sheet?new Rect(W-Edge-SheetWide,Edge,SheetWide,High):
                window==Upper||window==Lower?new Rect(Edge,window==Upper?Edge:Edge+SmallHigh+Gap,SmallWide,SmallHigh):
                split==Three?new Rect(Edge+SmallWide+Gap,Edge,W-2*Edge-SmallWide-Gap,2*SmallHigh+Gap):
                split==Chart?new Rect(Edge,Edge,page,page/1.6f):
                new Rect(W-Edge-High*1.6f,Edge,High*1.6f,High);
            return Side(r,side);
        }

        /// <summary>The strip (below the pages) or column (beside a full page) that holds the keys.</summary>
        internal static Rect Bar(int split,int side)=>Side(split==Full?
            new Rect(Edge,Edge,W-3*Edge-High*1.6f,High):
            new Rect(Edge,BarTop,split==Three?W-2*Edge:Area(Chart,Main,0).width,BarHigh),side);

        /// <summary>A key inside its bar. Keys keep their reading order on both sides.</summary>
        internal static Rect Key(int split,int side,int key)
        {
            var b=Bar(split,side);
            if(split==Full)
            {
                float third=(b.width-40)/3;
                Rect Row(float y,float h,float x=0,float w=0)=>new Rect(b.x+x,b.y+y,w>0?w:b.width,h);
                if(key==MenuKey)return Row(0,240);
                if(key<Splits)return Row(290+(key-Layouts)*235,215);
                if(key<Dim)return Row(1260,200,(key-Splits)*(third+20),third);
                return Row(1510,198,key==Dim?0:b.width-180,180);
            }
            float menu=split==Three?360:270,gap=split==Three?60:40,layout=split==Three?360:280;
            float icon=split==Three?260:(b.width-menu-2*gap-4*layout-100)/3;
            float x0=menu+gap,x1=x0+4*layout+60+gap;
            Rect At(float x,float w)=>new Rect(b.x+x,b.y,w,b.height);
            if(key==MenuKey)return At(0,menu);
            if(key<Splits)return At(x0+(key-Layouts)*(layout+20),layout);
            if(key<Dim)return At(x1+(key-Splits)*(icon+20),icon);
            // Beside a chart there is no room for the brightness pair; it is in the view menu.
            if(split==Chart)return new Rect();
            float x2=x1+3*icon+40+gap;
            return At(key==Dim?x2:b.width-170,170);
        }

        internal static int KeyAt(int split,int side,Vector2 p)
        {
            for(int k=0;k<Keys;k++)if(Key(split,side,k).Contains(p))return k;
            return -1;
        }

        // ---- physical glass: a cone band round the eye, touched through flat boxes tangential to it
        internal const int Chords=12;
        internal const float Radius=6765.67f,Slope=.418660f;       // plan radius at mid height, sine of the look-down angle
        internal const float Step=W/Chords,BoxWide=Step*1.06f+4;

        /// <summary>x, y: fractions of a touch box from its lower corner. Boxes count from the forward end; their x axis
        /// points to the pilot's left, and the band is wider at the top than at the bottom.</summary>
        internal static Vector2 Point(int side,int chord,float x,float y)
        {
            float across=(x-.5f)*BoxWide,up=(y-.5f)*H;
            float along=Radius*Mathf.Atan(across/(Radius+up*Slope));
            float s=(chord+.5f)*Step+(side==0?along:-along);
            return new Vector2(side==0?W-s:s,H/2-up);
        }

        /// <summary>Texture copies count rows from the bottom edge here (Direct3D 11, checked by the offline preview).</summary>
        internal const bool FromBottom=true;

        /// <summary>Whole pixels of the display texture, y from the top.</summary>
        internal static RectInt Pixels(Rect r)
        {
            const float k=PixelsWide/W;
            int x=Mathf.RoundToInt(r.x*k),y=Mathf.RoundToInt(r.y*k);
            return new RectInt(x,y,Mathf.RoundToInt(r.xMax*k)-x,Mathf.RoundToInt(r.yMax*k)-y);
        }
    }
}
