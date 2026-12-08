using System.Collections.Generic;
using UnityEngine;

/// <summary>One table location, five unique camera replies, no turn inference or spatial anchors.</summary>
internal sealed class LiveTableTracker
{
    internal const int RequiredVotes=5;
    internal int Votes { get; private set; }
    internal int Missing { get; private set; }
    internal CardEntry Candidate { get; private set; }
    internal bool Ambiguous { get; private set; }
    int lastFrame=-1;
    string key;
    float[] anchor;
    HandScanOverlay.Frame previous;
    float depth=.9f;
    internal void Reset()
    {lastFrame=-1;key=null;anchor=null;previous=default;depth=.9f;Votes=Missing=0;Candidate=null;Ambiguous=false;}
    internal void RestartVerification()
    {key=null;Votes=Missing=0;Candidate=null;Ambiguous=false;}
    static Vector2 Centre(float[] b)=>new Vector2((b[0]+b[2])*.5f,(b[1]+b[3])*.5f);
    static float Size(float[] b)=>Mathf.Max(b[2]-b[0],b[3]-b[1]);
    static float[] Body(CardEntry card)=>card.cardBounds!=null && card.cardBounds.Length>=4 ? card.cardBounds : card.bbox;
    internal CardEntry Observe(HandScanOverlay.Frame frame,IReadOnlyList<CardEntry> outside,ConfirmedCard seed)
    {
        if(frame.Id<=lastFrame)return Candidate;
        lastFrame=frame.Id;Ambiguous=false;
        var valid=new List<CardEntry>();
        if(outside!=null)foreach(var card in outside)
            if(LiveSceneZones.OutsideHand(card,frame.Crop) && !card.uncertain && card.confidence>=.45f && UnoCardKey.For(card.color,card.value)!=null)valid.Add(card);
        valid=LiveSceneZones.UniqueBodies(valid);
        CardEntry chosen=null;
        if(anchor!=null)
        {
            var predicted=Reproject(anchor,previous,frame,depth);float best=float.PositiveInfinity,second=float.PositiveInfinity;
            foreach(var card in valid)
            {
                var b=Body(card);float distance=Vector2.Distance(Centre(b),Centre(predicted))/Mathf.Max(24,Mathf.Max(Size(b),Size(predicted)));
                if(distance>.9f)continue;
                float score=distance-LiveSceneZones.Overlap(b,predicted);
                if(score<best){second=best;best=score;chosen=card;}else second=Mathf.Min(second,score);
            }
            if(chosen!=null && second-best<.15f){chosen=null;Ambiguous=true;}
            anchor=predicted;
        }
        else
        {
            var matches=valid.FindAll(c=>seed!=null && GameSessionState.SameFace(c.color,c.value,seed.color,seed.value));
            if(matches.Count==1)chosen=matches[0];else if(valid.Count==1)chosen=valid[0];else Ambiguous=valid.Count>1;
        }
        previous=frame;
        if(chosen==null)
        {Missing++;Votes=0;Candidate=null;key=null;if(Missing>30)anchor=null;return null;}
        string next=UnoCardKey.For(chosen.color,chosen.value);
        Votes=next==key ? Votes+1 : 1;key=next;Missing=0;
        float confidence=Candidate!=null && next==UnoCardKey.For(Candidate.color,Candidate.value) ? Mathf.Max(Candidate.confidence,chosen.confidence) : chosen.confidence;
        Candidate=CardEntry.Snapshot(chosen);Candidate.confidence=confidence;Candidate.matchingObservations=Votes;
        anchor=(float[])Body(chosen).Clone();depth=EstimateDepth(frame,chosen);
        return Candidate;
    }
    internal float Depth=>depth;
    internal static float EstimateDepth(HandScanOverlay.Frame frame,CardEntry card)
    {
        var q=card.cardQuad;float longest=0;
        if(q!=null && q.Length==8 && frame.Calibrated)
            for(int i=0;i<4;i++)
            {
                int j=(i+1)%4;float x=(q[j*2]-q[i*2])/frame.Focal.x,y=(q[j*2+1]-q[i*2+1])/frame.Focal.y;
                longest=Mathf.Max(longest,Mathf.Sqrt(x*x+y*y));
            }
        return longest>.01f ? Mathf.Clamp(.087f/longest,.25f,2.5f) : .9f;
    }
    internal static float[] Reproject(float[] box,HandScanOverlay.Frame old,HandScanOverlay.Frame next,float depth)
    {
        if(!old.Calibrated || !next.Calibrated)return (float[])box.Clone();
        float l=float.PositiveInfinity,t=float.PositiveInfinity,r=float.NegativeInfinity,b=float.NegativeInfinity;
        for(int i=0;i<4;i++)
        {
            float x=i%2==0?box[0]:box[2],y=i<2?box[1]:box[3];
            var ray=old.OpticalRotation*new Vector3((x-old.Principal.x)/old.Focal.x,-(y-old.Principal.y)/old.Focal.y,1);
            if(ray.z<=.01f)return (float[])box.Clone();
            var p=old.LensPosition+ray*((depth-old.LensPosition.z)/ray.z);
            p=Quaternion.Inverse(next.CaptureRotation)*(old.CapturePosition+old.CaptureRotation*p-next.CapturePosition);
            p=Quaternion.Inverse(next.OpticalRotation)*(p-next.LensPosition);
            if(p.z<=.05f)return (float[])box.Clone();
            float u=next.Principal.x+next.Focal.x*p.x/p.z,v=next.Principal.y-next.Focal.y*p.y/p.z;
            l=Mathf.Min(l,u);r=Mathf.Max(r,u);t=Mathf.Min(t,v);b=Mathf.Max(b,v);
        }
        return new[]{l,t,r,b};
    }
}
