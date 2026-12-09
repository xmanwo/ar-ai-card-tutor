using System;
using System.Collections.Generic;

/// <summary>Geometry checks and optional repeated rounds for frame-qualified new cards.</summary>
public sealed class LiveDrawVerifier
{
    public const int RequiredRounds=3;
    readonly int requiredRounds;
    public LiveDrawVerifier(int rounds=RequiredRounds){requiredRounds=Math.Max(1,rounds);}
    public int Rounds { get; private set; }
    string signature;
    List<CardEntry> best;
    public void Reset(){Rounds=0;signature=null;best=null;}
    public bool Observe(List<CardEntry> added,IReadOnlyList<CardEntry> visible,out List<CardEntry> confirmed,out bool duplicate)
    {
        confirmed=null;duplicate=false;
        foreach(var card in added)
            if(LiveDrawGeometry.SuspiciousAddition(card,visible))
            {duplicate=true;Reset();return false;}
        added.Sort((a,b)=>string.CompareOrdinal(UnoCardKey.For(a.color,a.value),UnoCardKey.For(b.color,b.value)));
        string next=string.Join("|",added.ConvertAll(card=>UnoCardKey.For(card.color,card.value)));
        if(next!=signature)
        {Reset();signature=next;best=added.ConvertAll(CardEntry.Snapshot);}
        else for(int i=0;i<added.Count;i++)if(added[i].confidence>best[i].confidence)best[i]=CardEntry.Snapshot(added[i]);
        Rounds++;
        if(Rounds<requiredRounds)return false;
        confirmed=best;Reset();return true;
    }
}
