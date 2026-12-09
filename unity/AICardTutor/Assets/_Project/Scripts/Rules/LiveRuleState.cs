using System.Collections.Generic;

/// <summary>Conditional Live advice only. It never infers who owns a turn.</summary>
public sealed class LiveRuleState
{
    public int PendingPenalty { get; private set; }
    public CardValue PenaltyKind { get; private set; } = CardValue.Unknown;
    public int Revision { get; private set; }
    public bool SameCardStackLatched { get; private set; }
    public bool CanStack(RuleSet rules)=>PendingPenalty>0 && rules!=null &&
        (PenaltyKind==CardValue.DrawTwo ? rules.drawTwoStacking : PenaltyKind==CardValue.WildDrawFour && rules.wildDrawFourStacking);
    public void ObserveNewTop(ConfirmedCard card,RuleSet rules)
    {
        CardValue value=card==null ? CardValue.Unknown : CardFaces.ParseValue(card.value);
        int amount=value==CardValue.DrawTwo ? 2 : value==CardValue.WildDrawFour ? 4 : 0;
        bool continuing=amount>0 && PenaltyKind==value && CanStack(rules);
        PendingPenalty=amount==0 ? 0 : continuing ? PendingPenalty+amount : amount;
        PenaltyKind=amount>0 ? value : CardValue.Unknown;SameCardStackLatched=false;Revision++;
    }
    public bool ConfirmSameStack(RuleSet rules)
    {
        if(!CanStack(rules) || SameCardStackLatched)return false;
        PendingPenalty+=PenaltyKind==CardValue.DrawTwo ? 2 : 4;SameCardStackLatched=true;Revision++;return true;
    }
    public void AllowNextStackConfirmation()=>SameCardStackLatched=false;
    public void Settle(){PendingPenalty=0;PenaltyKind=CardValue.Unknown;SameCardStackLatched=false;Revision++;}
    public void RecordDraw(int count)
    {
        if(PendingPenalty<=0)return;
        PendingPenalty=System.Math.Max(0,PendingPenalty-count);
        if(PendingPenalty==0)PenaltyKind=CardValue.Unknown;Revision++;
    }
    public int SuggestedDraw(IReadOnlyList<ConfirmedCard> hand, ConfirmedCard top, string activeColor, RuleSet rules, bool honorSkip = true)
    {
        if (honorSkip && StandardUnoRules.IsSkippingTop(top?.value)) return 0;
        if(PendingPenalty>0)return PendingPenalty;
        if(top==null || !GameSessionState.IsValidColor(activeColor))return 0;
        var engine=new StandardUnoRules(rules, honorSkip);
        foreach(var card in hand)if(engine.Check(card,hand,top,activeColor).Legal)return 0;
        return hand.Count>0 ? 1 : 0;
    }
}

public sealed class LiveRuleEngine:IRuleEngine
{
    readonly RuleSet settings;
    readonly LiveRuleState state;
    readonly StandardUnoRules standard;
    public LiveRuleEngine(RuleSet rules, LiveRuleState live, bool honorSkip = true)
    {
        settings = rules;
        state = live;
        standard = new StandardUnoRules(rules, honorSkip);
    }
    public PlayCheck Check(ConfirmedCard card,IReadOnlyList<ConfirmedCard> hand,ConfirmedCard top,string activeColor)
    {
        var original=standard.Check(card,hand,top,activeColor);
        if(state.PendingPenalty<=0 || top==null || card==null || original.Reason==PlayReason.TurnSkipped)return original;
        var value=CardFaces.ParseValue(card.value);
        if(value==state.PenaltyKind && state.CanStack(settings) && original.Legal)
            return PlayCheck.Playable(value==CardValue.DrawTwo ? PlayReason.StackDrawTwo : PlayReason.StackDrawFour,original.ActiveColor,original.TopName);
        return PlayCheck.Blocked(PlayReason.DrawPenalty,original.ActiveColor,original.TopName);
    }
    public void CollectLegal(IReadOnlyList<ConfirmedCard> hand,ConfirmedCard top,string activeColor,List<ConfirmedCard> into)
    {if(hand==null || into==null)return;foreach(var card in hand)if(Check(card,hand,top,activeColor).Legal)into.Add(card);}
}
