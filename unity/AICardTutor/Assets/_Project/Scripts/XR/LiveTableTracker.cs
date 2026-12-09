using System.Collections.Generic;
using UnityEngine;

/// <summary>One table location and a three-reply verification threshold.</summary>
internal sealed class LiveTableTracker
{
    internal const int RequiredVotes = 3;
    const int ReacquireAfterMisses = 3;
    const float ConfirmConfidence = .45f;
    internal int Votes { get; private set; }
    internal int Missing { get; private set; }
    internal CardEntry Candidate { get; private set; }
    internal CardEntry LowConfidencePreview { get; private set; }
    internal bool Ambiguous { get; private set; }
    int lastFrame=-1;
    string key;
    float[] anchor;
    HandScanOverlay.Frame previous;
    float depth=.9f;
    internal void Reset()
    {
        lastFrame = -1;
        anchor = null;
        previous = default;
        depth = .9f;
        Missing = 0;
        PauseEvidence();
    }

    internal void PauseEvidence()
    {
        key = null;
        Votes = 0;
        Candidate = LowConfidencePreview = null;
        Ambiguous = false;
    }
    static Vector2 Centre(float[] b)=>new Vector2((b[0]+b[2])*.5f,(b[1]+b[3])*.5f);
    static float Size(float[] b)=>Mathf.Max(b[2]-b[0],b[3]-b[1]);
    static float[] Body(CardEntry card)=>card?.bbox; // Anchor by the printed corner, never the estimated whole-card body.
    internal CardEntry Observe(HandScanOverlay.Frame frame,IReadOnlyList<CardEntry> outside,ConfirmedCard seed)
    {
        if(frame.Id<=lastFrame)return Candidate;
        lastFrame = frame.Id;
        Ambiguous = false;
        LowConfidencePreview = null;
        var visible = new List<CardEntry>();
        if (outside != null)
            foreach (var card in outside)
                if (LiveSceneZones.OutsideHand(card, frame.Crop) && UnoCardKey.For(card.color, card.value) != null)
                    visible.Add(card);
        visible = LiveSceneZones.UniqueBodies(visible);
        var valid = visible.FindAll(card => !card.uncertain && card.confidence >= ConfirmConfidence);
        CardEntry chosen = null;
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
        // A new top may be deliberately placed far from a stale anchor. After three
        // misses, a unique (or uniquely matching) outside card can start a fresh vote.
        if (chosen == null && !Ambiguous && (anchor == null || Missing + 1 >= ReacquireAfterMisses))
        {
            chosen = ChooseSingle(valid, seed, out bool ambiguous);
            Ambiguous = ambiguous;
        }
        previous = frame;
        if (chosen == null)
        {
            Missing++;
            Votes = 0;
            Candidate = null;
            key = null;
            if (Missing >= ReacquireAfterMisses) anchor = null;
            if (valid.Count == 0)
            {
                LowConfidencePreview = ChooseSingle(visible, seed, out bool ambiguous);
                Ambiguous = ambiguous;
            }
            return null;
        }
        string next=UnoCardKey.For(chosen.color,chosen.value);
        Votes=next==key ? Votes+1 : 1;key=next;Missing=0;
        float confidence=Candidate!=null && next==UnoCardKey.For(Candidate.color,Candidate.value) ? Mathf.Max(Candidate.confidence,chosen.confidence) : chosen.confidence;
        Candidate=CardEntry.Snapshot(chosen);Candidate.confidence=confidence;Candidate.matchingObservations=Votes;
        anchor=(float[])chosen.bbox.Clone();depth=EstimateDepth(frame,chosen);
        return Candidate;
    }
    static CardEntry ChooseSingle(List<CardEntry> cards, ConfirmedCard seed, out bool ambiguous)
    {
        ambiguous = false;
        if (cards.Count == 1) return cards[0];
        var matching = cards.FindAll(card => seed != null && GameSessionState.SameFace(card.color, card.value, seed.color, seed.value));
        if (matching.Count == 1) return matching[0];
        ambiguous = cards.Count > 1;
        return null;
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
