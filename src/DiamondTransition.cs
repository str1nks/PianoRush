using System;
using System.Runtime.InteropServices;

internal sealed partial class Game
{
    void DrawDiamondTransition(float width,double t,float opened)
    {
        // Reveal the normal live playfield, including its beat grid, buttons,
        // transparency over video and overdrive rails. No replacement texture.
        var road=new Highway {Center=640, Top=126, Hit=570, Width=width, Step=width/lanes};
        view.BeginLaneMask();
        try
        {
            DiamondRows(road,opened,false);
            view.ApplyLaneMask();
            DrawLanes(road.Center-width/2,road.Top,width,road.Hit,t,false);
            DiamondRows(road,opened,true);
        }
        finally { view.EndLaneMask(); }
    }

    // Stagger the centres by half a lane. A diamond's four tips land exactly
    // on its neighbours' tips, even as the highway widens towards the player.
    const int TileRows=14;
    static float TileY(Highway road,float row)
    {
        float v=row/TileRows;
        return road.Top+(720-road.Top)*v/(1+.5f*(1-v));
    }

    void DiamondRows(Highway road,float opened,bool accent)
    {
        float step=road.Step;
        for(int row=0;row<=TileRows;row++)
        {
            float y=TileY(road,row);
            float wave=.49f*row/TileRows;
            for(int col=row%2;col<=lanes*2;col+=2)
            {
                float offset=(col-lanes)*step*.5f;
                float delay=wave+.12f*Math.Abs(col-lanes)/lanes;
                float size=Smooth((opened-delay)/.39f);
                if(size<=0 || (accent && size>=1)) continue;

                float x=road.X(offset,y);
                float rx=step*.5f*road.Scale(y)*size;
                float ty=TileY(road,row-size),by=TileY(road,row+size);
                float tx=road.X(offset,ty),bx=road.X(offset,by);
                if(!accent)
                {
                    view.MaskDiamond(tx,ty,x+rx,y,bx,by,x-rx);
                    continue;
                }

                // Only the moving edge catches light. Once joined, the tiles
                // leave no lines or tint behind on the playable highway.
                float shine=4*size*(1-size);
                int color=run.Boosting?Gold:handLight[col<chart.Split*2?0:1];
                float left=col==0?x:x-rx, right=col==lanes*2?x:x+rx;
                if(row>0)
                {
                    view.Strip(ty,y,tx,tx,left,right,color,.34f*shine,.08f*shine);
                    if(col>0) view.Line(left,y,tx,ty,1.7f,color,.78f*shine);
                    if(col<lanes*2) view.Line(tx,ty,right,y,1.7f,color,.78f*shine);
                }
                if(row<TileRows)
                    view.Strip(y,by,left,right,bx,bx,color,.08f*shine,0);
            }
        }
    }
}

internal sealed partial class Canvas
{
    // All game geometry is drawn at z=0. Write that depth only in the open
    // diamonds, then allow lane pixels through wherever the depth matches.
    const int DepthTest=0x0B71;
    internal void BeginLaneMask()
    {
        glClear(0x0100); // GL_DEPTH_BUFFER_BIT
        glEnable(DepthTest);
        glDepthFunc(0x0207); // GL_ALWAYS
        glColorMask(0,0,0,0);
    }
    internal void MaskDiamond(float tx,float ty,float right,float y,float bx,float by,float left)
    {
        glBegin(7);
        glVertex2f(tx,ty); glVertex2f(right,y);
        glVertex2f(bx,by); glVertex2f(left,y);
        glEnd();
    }
    internal void ApplyLaneMask()
    {
        glColorMask(1,1,1,1);
        glDepthFunc(0x0202); // GL_EQUAL
    }
    internal void EndLaneMask()
    {
        glColorMask(1,1,1,1);
        glDisable(DepthTest);
        glDepthFunc(0x0201); // GL_LESS
    }
    [DllImport(GL)] static extern void glDepthFunc(int function);
    [DllImport(GL)] static extern void glColorMask(byte r,byte g,byte b,byte a);
}
