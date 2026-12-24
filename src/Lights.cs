using System;
using System.Runtime.InteropServices;

// Small reusable textures keep the glow and highlights smooth at every highway depth.
internal sealed partial class Canvas
{
    uint glow;
    static readonly float[] arcX=new float[36],arcY=new float[36];
    void MakeLights()
    {
        PaintLandscape();
        for(int i=0;i<36;i++)
        {
            double a=(i/9+(i%9)/8.0)*Math.PI*.5;
            arcX[i]=(float)Math.Cos(a); arcY[i]=(float)Math.Sin(a);
        }
        byte[] radial=new byte[128*128*4];
        for(int p=0;p<128*128;p++)
        {
            double x=(p%128-63.5)/64, y=(p/128-63.5)/64;
            double f=Math.Max(0,1-x*x-y*y);
            radial[4*p]=radial[4*p+1]=radial[4*p+2]=255;
            radial[4*p+3]=(byte)(255*f*f*f);
        }
        glGenTextures(1,out glow);
        glBindTexture(Texture2D,glow);
        glTexParameteri(Texture2D,10241,9729);
        glTexParameteri(Texture2D,10240,9729);
        var pin=GCHandle.Alloc(radial,GCHandleType.Pinned);
        try { glTexImage2D(Texture2D,0,6408,128,128,0,6408,5121,pin.AddrOfPinnedObject()); }
        finally { pin.Free(); }
    }

    internal void Box(float x,float y,float w,float h,float r,int c,float opacity=1)
    {
        if(w<=0 || h<=0 || opacity<=0) return;
        r=Math.Min(r,Math.Min(w,h)*.5f);
        Tint(c,opacity);
        glBegin(6);
        for(int i=0;i<36;i++)
        {
            float cx=i<9 || i>=27 ? x+w-r : x+r;
            float cy=i<18 ? y+h-r : y+r;
            glVertex2f(cx+arcX[i]*r,cy+arcY[i]*r);
        }
        glEnd();
    }
    internal void Dot(float x,float y,float r,int c,float opacity=1)
    {
        Box(x-r,y-r,2*r,2*r,r,c,opacity);
    }

    static void Sprite(uint id,float x,float y,float w,float h,int c,float opacity)
    {
        if(opacity<=0) return;
        float l=x-w*.5f,t=y-h*.5f;
        glEnable(Texture2D); glBindTexture(Texture2D,id);
        Tint(c,opacity);
        glBegin(7);
        glTexCoord2f(0,0); glVertex2f(l,t); glTexCoord2f(1,0); glVertex2f(l+w,t);
        glTexCoord2f(1,1); glVertex2f(l+w,t+h); glTexCoord2f(0,1); glVertex2f(l,t+h);
        glEnd(); glDisable(Texture2D);
    }

    internal void Glow(float x,float y,float w,float h,int c,float opacity)
    {
        Sprite(glow,x,y,w,h,c,opacity);
    }
    internal const int Silver=0xd4dce6, SilverEdge=0x8493a5;
    internal void Gem(float x,float y,float w,float h,int side,bool socket,float opacity=1,bool silver=false)
    {
        float l=x-w*.5f,t=y-h*.5f,r=h*.33f;
        int color=silver ? Silver : side==0 ? 0x7adacb : 0xffaa70;
        int edge=silver ? SilverEdge : side==0 ? 0x30877f : 0xc6532f;
        if(socket)
        {
            Box(l,t,w,h,r,color,opacity);
            Box(l+2,t+2,w-4,h-4,r-1,0x1d2829,opacity);
            return;
        }
        Box(l,t+h*.17f,w,h,r,0x101c1c,opacity*.7f);
        Box(l,t,w,h,r,edge,opacity);
        Box(l,t,w,h*.81f,r,color,opacity);
        Box(l+2,t,w-4,Math.Max(1.4f,h*.12f),r,silver?0xffffff:0xfff7dd,opacity*.95f);
    }

    internal void Strip(float top,float bottom,float x1,float x2,float x3,float x4,int c,float alphaTop,float alphaBottom)
    {
        glBegin(7);
        Tint(c,alphaTop); glVertex2f(x1,top); glVertex2f(x2,top);
        Tint(c,alphaBottom); glVertex2f(x4,bottom); glVertex2f(x3,bottom);
        glEnd();
    }
}
