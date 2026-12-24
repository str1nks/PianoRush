using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// A printed mountain landscape for audio-only tracks. Rasterize the fine
// ridges, trees and paper texture once, not in the gameplay loop.
internal sealed partial class Canvas
{
    uint landscape;
    static Color Paint(int c,int a=255) { return Color.FromArgb(a,(c>>16)&255,(c>>8)&255,c&255); }

    static void Mountain(Graphics g,Random rng,int fill,int facet,float rough,params int[] peaks)
    {
        float[] ridge=new float[1281];
        for(int p=2;p<peaks.Length;p+=2)
        {
            int start=peaks[p-2],end=peaks[p];
            for(int x=start;x<=end;x++)
                ridge[x]=peaks[p-1]+(peaks[p+1]-peaks[p-1])*(x-start)/(float)(end-start);
            for(int span=32;span>=1;span/=2)
            {
                for(int x=start;x<end;x+=span)
                {
                    float d=(float)(rng.NextDouble()-.5)*rough*(float)Math.Pow(span,.71);
                    for(int j=0;j<span && x+j<end;j++)
                        ridge[x+j]+=d*(1-Math.Abs(j*2f/span-1));
                }
            }
        }
        var shape=new PointF[1283];
        for(int x=0;x<=1280;x++) shape[x]=new PointF(x,ridge[x]);
        shape[1281]=new PointF(1280,720); shape[1282]=new PointF(0,720);
        using(var path=new GraphicsPath())
        using(var paint=new SolidBrush(Paint(fill)))
        using(var slope=new SolidBrush(Paint(facet,158)))
        {
            path.AddPolygon(shape);
            g.FillPath(paint,path);
            var state=g.Save();
            g.SetClip(path);
            for(int x=3;x<1279;x+=rng.Next(3,14))
            {
                if(ridge[x+1]<ridge[x-3] && rng.Next(4)>0) continue;
                float length=rng.Next(12,115);
                float y=ridge[x]-1;
                g.FillPolygon(slope,new[]{new PointF(x,y),new PointF(x+11,y-5),
                    new PointF(x+length*.31f,y+length*.44f),new PointF(x+length*.23f,y+length*.4f),
                    new PointF(x+length*.64f,y+length),new PointF(x+length*.1f,y+length*.38f)});
            }
            g.Restore(state);
        }
    }

    static void Pine(Graphics g,Random rng,SolidBrush ink,float x,float y,float height)
    {
        float w=height*.14f;
        g.FillRectangle(ink,x-w*.055f,y-height*.76f,w*.11f,height*.76f);
        int n=height>62?17:8;
        var pts=new PointF[4*n+2];
        for(int side=-1;side<=1;side+=2)
        {
            int j=side==-1?0:pts.Length-1;
            pts[j]=new PointF(x,y-height);
            for(int i=1;i<=n;i++)
            {
                float f=(float)i/n;
                float b=w*(float)(.45+rng.NextDouble()*.65)*f*side;
                float h=y-height+height*.92f*f;
                pts[j+=side*-1]=new PointF(x+b,h);
                pts[j+=side*-1]=new PointF(x+b*.38f,h-height*.029f);
            }
        }
        g.FillPolygon(ink,pts);
    }

    static void Forest(Graphics g,Random rng,int color,int baseY,int rise,int scale)
    {
        using(var brush=new SolidBrush(Paint(color)))
        {
            for(int x=-30;x<1320;x+=Math.Max(1,scale/30))
            {
                float y=(float)(baseY-rise*Math.Pow(Math.Abs(x-657)/647.0,1.7)+15*Math.Sin(x*.018)+21*Math.Cos(x*.009));
                g.FillRectangle(brush,x,y-2,scale*.6f,735-y);
                Pine(g,rng,brush,x,y+4,scale*(.17f+(float)rng.NextDouble()*.84f));
            }
        }
    }

    void PaintLandscape()
    {
        var rng=new Random(710);
        const int w=1920,h=1080;
        using(var art=new Bitmap(w,h,PixelFormat.Format32bppArgb))
        {
            using(var g=Graphics.FromImage(art))
            {
                g.ScaleTransform(1.5f,1.5f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var sky=new LinearGradientBrush(new Rectangle(0,0,1280,720),Paint(0xf6e6c6),Paint(0xe98a5b),90f))
                    g.FillRectangle(sky,0,0,1280,720);
                using(var disk=new LinearGradientBrush(new Rectangle(0,47,1280,190),Paint(0xdf5134),Paint(0xf88f48),90f))
                    g.FillEllipse(disk,1024,55,164,164);
                using(var cloud=new SolidBrush(Paint(0xffefd0,115)))
                {
                    for(int i=0;i<36;i++)
                    {
                        float x=rng.Next(-90,1310),y=rng.Next(54,283);
                        if(x>930 && x<1190 && y<138) continue;
                        for(int j=0;j<5;j++)
                        {
                            float wide=rng.Next(35,210);
                            g.FillEllipse(cloud,x+j*13-wide*.5f,y+j*1.6f,wide,rng.Next(1,4));
                        }
                    }
                    g.FillEllipse(cloud,1081,161,290,5);
                    g.FillEllipse(cloud,1018,174,225,2);
                }
                Mountain(g,rng,0xedb175,0xf5c587,1.1f, 0,185,158,270,258,237,366,302,535,238,652,287,760,182,900,251,945,216,1040,270,1160,210,1280,232);
                Mountain(g,rng,0xd58455,0xedaa6e,1.75f, 0,248,112,179,174,231,237,219,420,345,534,298,678,363,832,223,890,266,930,248,1052,316,1147,273,1242,182,1280,200);
                Mountain(g,rng,0xb65f42,0xd5794e,1.2f, 0,180,118,288,219,328,258,306,416,387,540,332,703,297,860,394,1031,358,1122,375,1280,251);
                Mountain(g,rng,0x844b3c,0x99533c,.95f, 0,287,159,338,304,423,468,376,621,409,731,335,895,430,1090,466,1237,343,1280,323);
                Forest(g,rng,0x54413a,496,126,26);
                Forest(g,rng,0x343b36,554,123,53);
                Forest(g,rng,0x202e2b,609,112,98);
                Forest(g,rng,0x132321,675,95,170);
                using(var ink=new SolidBrush(Paint(0x132321)))
                {
                    Pine(g,rng,ink,23,691,364);
                    Pine(g,rng,ink,1258,676,336);
                    Pine(g,rng,ink,1204,663,239);
                    Pine(g,rng,ink,689,721,225);
                }
            }
            var data=art.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            unsafe
            {
                byte* p=(byte*)data.Scan0;
                for(int i=0;i<w*h;i++,p+=4)
                {
                    int grain=rng.Next(-10,11);
                    for(int j=0;j<3;j++) p[j]=(byte)Math.Max(0,Math.Min(255,p[j]+grain));
                }
            }
            glGenTextures(1,out landscape);
            glBindTexture(Texture2D,landscape);
            glTexParameteri(Texture2D,10241,9729);
            glTexParameteri(Texture2D,10240,9729);
            glTexImage2D(Texture2D,0,6407,w,h,0,32993,5121,data.Scan0);
            art.UnlockBits(data);
        }
    }
    internal void Landscape(double time)
    {
        Sprite(landscape,640,360,1280,720,0xffffff,1);
        for(int j=0;j<7;j++)
        {
            float x=844+j*19+(float)Math.Sin(time*.13)*30;
            float y=111-5*j+14*(float)Math.Sin(3.76*j+time*.13);
            float span=4+(j*19)%5;
            float flap=span*(float)(.36+.19*Math.Sin(time*2.7+j));
            Line(x-span,y-flap,x,y,1.55f,0x46382a);
            Line(x,y,x+span,y-flap*1.3f,1.55f,0x46382a);
        }
    }
}
