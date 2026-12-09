using System.Collections.Generic;
using UnityEngine;

public static class LiveSceneZones
{
    public static bool Intersects(float[] box,HandCropGeometry.Crop crop,float margin=0)=>box!=null && box.Length>=4 &&
        Mathf.Min(box[2],crop.X+crop.Width+margin)>Mathf.Max(box[0],crop.X-margin) &&
        Mathf.Min(box[3],crop.Y+crop.Height+margin)>Mathf.Max(box[1],crop.Y-margin);
    public static bool OutsideHand(CardEntry card,HandCropGeometry.Crop crop)
    {
        if(card==null || card.bbox==null || card.bbox.Length<4)return false;
        // A corner can sit outside the green hand crop while its physical card extends
        // inside it. When no reliable owner quad exists, reserve about one card-corner
        // radius around the glyph so a held +4 cannot masquerade as the table top.
        float glyph=Mathf.Max(card.bbox[2]-card.bbox[0],card.bbox[3]-card.bbox[1]);
        float margin=card.cardBounds!=null && card.cardBounds.Length>=4 && card.ownershipConfidence>=.55f ? 2f : Mathf.Max(4f,glyph*2.5f);
        return !Intersects(card.bbox,crop,margin) &&
            (card.cardBounds==null || !Intersects(card.cardBounds,crop,2));
    }
    public static List<CardEntry> HandOnly(IReadOnlyList<CardEntry> cards,HandCropGeometry.Crop crop)
    {
        var result=new List<CardEntry>();if(cards==null)return result;
        foreach(var card in cards)
        {
            var b=card?.bbox;if(b==null || b.Length<4)continue;
            float x=(b[0]+b[2])*.5f,y=(b[1]+b[3])*.5f;
            if(crop.Contains(x,y))result.Add(card);
        }
        return LiveDrawGeometry.UniqueFrameCorners(UniqueBodies(result));
    }
    public static float Overlap(float[] a,float[] b)
    {
        if(a==null || b==null || a.Length<4 || b.Length<4)return 0;
        float inter=Mathf.Max(0,Mathf.Min(a[2],b[2])-Mathf.Max(a[0],b[0]))*Mathf.Max(0,Mathf.Min(a[3],b[3])-Mathf.Max(a[1],b[1]));
        return inter/Mathf.Max(1,(a[2]-a[0])*(a[3]-a[1])+(b[2]-b[0])*(b[3]-b[1])-inter);
    }
    public static List<CardEntry> UniqueBodies(IReadOnlyList<CardEntry> input)
    {
        var ordered=new List<CardEntry>(input);ordered.Sort((a,b)=>b.confidence.CompareTo(a.confidence));var result=new List<CardEntry>();
        foreach(var card in ordered)
        {
            bool duplicate=false;
            foreach(var kept in result)if(card.ownershipConfidence>=.55f && kept.ownershipConfidence>=.55f && Overlap(card.cardBounds,kept.cardBounds)>.72f){duplicate=true;break;}
            if(!duplicate)
            {
                var accepted=CardEntry.Snapshot(card);
                // Multiple indices have just been coalesced into one measured card body.
                if(accepted.cardBounds!=null && accepted.ownershipConfidence>=.75f)accepted.duplicateSuspect=false;
                result.Add(accepted);
            }
        }
        return result;
    }
}
