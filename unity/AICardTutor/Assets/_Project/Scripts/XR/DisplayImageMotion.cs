using System;
using UnityEngine;

/// <summary>Display-only patch matching in RGB image coordinates. Never changes card identities or game state.</summary>
internal static class DisplayImageMotion
{
    struct Candidate{public float Score;public int X,Y;}
    internal sealed class Image
    {
        public readonly int Width,Height;
        public readonly byte[] Pixels;
        public Image(int width,int height,byte[] pixels){Width=width;Height=height;Pixels=pixels;}
    }
    internal static Image Snapshot(Texture2D texture,int maxWidth=320)
    {
        if(texture==null)return null;
        int width=Mathf.Min(maxWidth,texture.width),height=Mathf.Max(1,texture.height*width/texture.width);
        var image=new Image(width,height,new byte[width*height]);Fill(texture,image);return image;
    }
    internal static Image UpdateSnapshot(Texture2D texture,Image previous)
    {
        if(previous==null || previous.Width!=texture.width || previous.Height!=texture.height)return Snapshot(texture);
        Fill(texture,previous);return previous;
    }
    static void Fill(Texture2D texture,Image image)
    {
        int width=image.Width,height=image.Height;var pixels=image.Pixels;
        var source=texture.GetRawTextureData<Color32>();
        // Keep Unity's bottom-left convention, exactly like the normalized rectangle bounds.
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            var c=source[Mathf.Min(texture.height-1,y*texture.height/height)*texture.width+Mathf.Min(texture.width-1,x*texture.width/width)];
            pixels[y*width+x]=(byte)((77*c.r+150*c.g+29*c.b)>>8);
        }
    }
    internal static bool Follow(Image reference,Image current,ImageSpaceRectangle.Bounds box,Vector2 prediction,out Vector2 offset)
    {
        offset=default;
        if(reference==null || current==null || reference.Width!=current.Width || reference.Height!=current.Height)return false;
        Vector2 centre=new Vector2((box.Left+box.Right)*.5f,(box.Bottom+box.Top)*.5f);
        float spread=Mathf.Max(4f/reference.Height,(box.Top-box.Bottom)*.23f);
        Vector2 sum=default,first=default;int count=0;
        // Require independent agreeing patches. A single attractive background patch must not drag a box.
        for(int i=-1;i<=1;i++)
        {
            var point=centre+new Vector2(0,i*spread);
            if(!Match(reference,current,point,prediction,out var match))continue;
            if(count>0 && Vector2.Scale(match-first,new Vector2(reference.Width,reference.Height)).sqrMagnitude>25)continue;
            if(count==0)first=match;
            sum+=match;count++;
        }
        if(count<2)return false;
        offset=sum/count;return true;
    }
    static bool Match(Image a,Image b,Vector2 point,Vector2 prediction,out Vector2 shift)
    {
        shift=default;const int radius=4;
        int x=Mathf.RoundToInt(point.x*a.Width),y=Mathf.RoundToInt(point.y*a.Height);
        if(x<radius*2 || y<radius*2 || x>=a.Width-radius*2 || y>=a.Height-radius*2)return false;
        double sum=0,squares=0,coarseSum=0,coarseSquares=0;
        for(int j=-radius;j<=radius;j++)for(int i=-radius;i<=radius;i++)
        {
            int v=a.Pixels[(y+j)*a.Width+x+i],coarse=a.Pixels[(y+j*2)*a.Width+x+i*2];
            sum+=v;squares+=v*v;coarseSum+=coarse;coarseSquares+=coarse*coarse;
        }
        const int n=81;double variance=squares-sum*sum/n;
        double coarseVariance=coarseSquares-coarseSum*coarseSum/n;
        if(variance<n*100)return false; // Uniform white/card/background is not a trackable feature.
        int px=Mathf.RoundToInt(prediction.x*a.Width),py=Mathf.RoundToInt(prediction.y*a.Height);
        float best=-1,second=-1;int bestX=0,bestY=0;
        var candidates=new Candidate[8];for(int i=0;i<candidates.Length;i++)candidates[i].Score=-1;
        // Coarse search, then refine at full sample resolution. Work stays on the small CPU image.
        for(int dy=py-30;dy<=py+30;dy+=3)for(int dx=px-30;dx<=px+30;dx+=3)
        {
            float score=Score(dx,dy,2);
            for(int i=0;i<candidates.Length;i++)if(score>candidates[i].Score)
            {
                for(int j=candidates.Length-1;j>i;j--)candidates[j]=candidates[j-1];
                candidates[i]=new Candidate{Score=score,X=dx,Y=dy};break;
            }
        }
        // Refine several candidates: the correct patch can lie between coarse grid points.
        for(int i=0;i<candidates.Length;i++)
        {
            var candidate=candidates[i];int coarseX=candidate.X,coarseY=candidate.Y;candidate.Score=-1;
            for(int dy=coarseY-2;dy<=coarseY+2;dy++)for(int dx=coarseX-2;dx<=coarseX+2;dx++)
            {float score=Score(dx,dy);if(score>candidate.Score)candidate=new Candidate{Score=score,X=dx,Y=dy};}
            candidates[i]=candidate;
            if(candidate.Score>best){best=candidate.Score;bestX=candidate.X;bestY=candidate.Y;}
        }
        foreach(var candidate in candidates)
            if((candidate.X-bestX)*(candidate.X-bestX)+(candidate.Y-bestY)*(candidate.Y-bestY)>25)second=Mathf.Max(second,candidate.Score);
        if(best<.82f || best-second<.015f)return false;
        shift=new Vector2((float)bestX/a.Width,(float)bestY/a.Height);return true;

        float Score(int dx,int dy,int step=1)
        {
            int bx=x+dx,by=y+dy;
            if(bx<radius*step || by<radius*step || bx>=b.Width-radius*step || by>=b.Height-radius*step)return -1;
            double s=0,ss=0,cross=0;
            for(int j=-radius;j<=radius;j++)for(int i=-radius;i<=radius;i++)
            {int av=a.Pixels[(y+j*step)*a.Width+x+i*step],bv=b.Pixels[(by+j*step)*b.Width+bx+i*step];s+=bv;ss+=bv*bv;cross+=av*bv;}
            double v=ss-s*s/n;if(v<n*100)return -1;
            return (float)((cross-(step==1 ? sum : coarseSum)*s/n)/Math.Sqrt((step==1 ? variance : coarseVariance)*v));
        }
    }
}
