using System.Collections.Generic;
using UnityEngine;

/// <summary>Conservative hand-only evidence. Never removes cards already in the retained inventory.</summary>
public static class LiveDrawGeometry
{
    static Vector2 Centre(float[] b)=>new Vector2((b[0]+b[2])*.5f,(b[1]+b[3])*.5f);
    static float Size(float[] b)=>Mathf.Max(b[2]-b[0],b[3]-b[1]);
    static bool Box(float[] b)=>b!=null && b.Length>=4 && b[2]>b[0] && b[3]>b[1];
    static float Overlap(float[] a,float[] b)
    {
        float inter=Mathf.Max(0,Mathf.Min(a[2],b[2])-Mathf.Max(a[0],b[0]))*Mathf.Max(0,Mathf.Min(a[3],b[3])-Mathf.Max(a[1],b[1]));
        return inter/Mathf.Max(1,(a[2]-a[0])*(a[3]-a[1])+(b[2]-b[0])*(b[3]-b[1])-inter);
    }
    /// <summary>Same-frame evidence only; never merge solely because the face names match.</summary>
    public static bool SameExposedCard(CardEntry candidate,CardEntry other,IReadOnlyList<CardEntry> visible)
    {
        if(candidate==null || other==null || ReferenceEquals(candidate,other))return false;
        bool bodies=Box(candidate.cardBounds) && Box(other.cardBounds);
        float overlap=bodies?Overlap(candidate.cardBounds,other.cardBounds):0;
        if(bodies && overlap>.72f)return true;
        bool sixNine=candidate.color==other.color &&
            (candidate.value=="6" && other.value=="9" || candidate.value=="9" && other.value=="6");
        if(!sixNine && UnoCardKey.For(candidate.color,candidate.value)!=UnoCardKey.For(other.color,other.value))return false;
        if(!Box(candidate.bbox) || !Box(other.bbox))return false;
        if(Overlap(candidate.bbox,other.bbox)>.6f)return true; // Same printed index detected twice.
        if(bodies && candidate.ownershipConfidence>=.75f && other.ownershipConfidence>=.75f && overlap<.2f)return false;
        Vector2 a=Centre(candidate.bbox),b=Centre(other.bbox),delta=b-a;
        float distance=delta.magnitude,scale=Mathf.Max(8,Mathf.Min(Size(candidate.bbox),Size(other.bbox)));
        if(distance<=2.4f*scale)return false; // Two adjacent copies remain valid.
        foreach(var middle in visible)
        {
            if(middle==null || ReferenceEquals(middle,candidate) || ReferenceEquals(middle,other) || !Box(middle.bbox))continue;
            Vector2 v=Centre(middle.bbox)-a;float t=Vector2.Dot(v,delta)/Mathf.Max(1,delta.sqrMagnitude);
            float perpendicular=(v-delta*t).magnitude;
            if(t>.12f && t<.88f && perpendicular<Mathf.Max(scale*1.5f,distance*.4f))return false;
        }
        return true;
    }

    public static List<CardEntry> UniqueFrameCorners(IReadOnlyList<CardEntry> visible)
    {
        var ordered=new List<CardEntry>(visible);ordered.Sort((a,b)=>b.confidence.CompareTo(a.confidence));
        var result=new List<CardEntry>();
        foreach(var card in ordered)
        {
            bool duplicate=false;
            foreach(var kept in result)if(SameExposedCard(card,kept,visible)){duplicate=true;break;}
            if(!duplicate)result.Add(card);
        }
        return result;
    }
    public static bool SuspiciousAddition(CardEntry candidate,IReadOnlyList<CardEntry> visible)
    {
        if(candidate.duplicateSuspect)return true;
        string key=UnoCardKey.For(candidate.color,candidate.value);
        foreach(var other in visible)
        {
            if(other==null || ReferenceEquals(candidate,other))continue;
            if(SameExposedCard(candidate,other,visible))return true;
            if(UnoCardKey.For(other.color,other.value)!=key)continue;
            bool separate=Box(candidate.cardBounds) && Box(other.cardBounds) &&
                candidate.ownershipConfidence>=.75f && other.ownershipConfidence>=.75f &&
                Overlap(candidate.cardBounds,other.cardBounds)<.2f;
            if(!separate && (!Box(candidate.bbox) || !Box(other.bbox)))return true;
        }
        return false;
    }
}
