using System;
using System.Collections.Generic;
using UnityEngine;

public enum ScanTarget { Hand, Discard }

// Runtime snapshot. It does not reference a mutable CardEntry or a camera texture.
public sealed class ConfirmedCard
{
    public readonly string id;
    public readonly string color;
    public readonly string value;
    public readonly CardSource source;
    public readonly float confidence;
    public readonly bool uncertain;

    public ConfirmedCard(CardEntry card)
    {
        id = Guid.NewGuid().ToString("N");
        color = card.color;
        value = card.value;
        source = card.source;
        confidence = card.confidence;
        uncertain = card.uncertain;
    }

    public string DisplayName =>
        string.IsNullOrEmpty(color) ? value : $"{color} {value}";
}

public class GameSessionState : MonoBehaviour
{
    public const int LiveConfirmationVotes = 5;
    public IReadOnlyList<ConfirmedCard> Hand { get; private set; } =
        Array.AsReadOnly(new ConfirmedCard[0]);

    public ConfirmedCard Discard { get; private set; }
    public string ActiveColor { get; private set; }
    public bool HasHand { get; private set; }
    public ConfirmedCard LastPlayed { get; private set; }
    public bool WaitingForWildDiscard => wildAwaitingDiscard != null || liveUnresolvedWild;
    public bool IsLiveSession { get; private set; }
    public LiveRuleState LiveRules { get; } = new LiveRuleState();
    public int DrawVerificationRounds=>drawVerifier.Rounds;
    readonly LiveDrawVerifier drawVerifier=new LiveDrawVerifier();
    bool liveUnresolvedWild;
    RuleSet liveSettings;
    CardEntry pendingSceneTop;
    public string LiveNoticeKey { get; private set; } = "scan.liveRecognising";
    readonly HashSet<string> recentlyDrawn = new HashSet<string>();
    public bool IsRecentlyDrawn(string id) => id != null && recentlyDrawn.Contains(id);

    HashSet<ConfirmedCard> missingLastRound = new HashSet<ConfirmedCard>();
    ConfirmedCard wildAwaitingDiscard;

    public bool ReadyForTutor =>
        HasHand && Discard != null && !string.IsNullOrEmpty(ActiveColor);

    public static bool IsWild(CardEntry card)
    {
        return card != null &&
            (string.Equals(card.color, "Wild", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(card.value, "Wild", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(card.DisplayName, "Draw 4", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsValidColor(string color)
    {
        return color == "Red" || color == "Yellow" || color == "Green" || color == "Blue";
    }

    internal void BreakHandScanStreak()
    {
        missingLastRound.Clear();
    }

    internal void BeginLiveHand()
    {
        BreakLiveVerification();
        if(!HasHand)recentlyDrawn.Clear();
    }
    internal void BreakLiveVerification(){BreakHandScanStreak();drawVerifier.Reset();}
    internal void ConfigureLiveRules(RuleSet settings){liveSettings=settings;IsLiveSession=true;}
    internal bool ConfirmLiveSameStack()
    {
        if(!LiveRules.ConfirmSameStack(liveSettings))return false;
        if(LiveRules.PenaltyKind==CardValue.WildDrawFour){ActiveColor=null;liveUnresolvedWild=true;}
        BreakLiveVerification();return true;
    }

    /// <summary>Read-only seed for a separate Live instance; never copies or writes the manual hand.</summary>
    internal void SeedLiveDiscard(GameSessionState source)
    {
        if (source == null) return;
        var top=source.Discard;
        bool confirmsPlayedWild=wildAwaitingDiscard!=null && top!=null &&
            TryReadFace(top.color,top.value,out var face) && MatchesFace(wildAwaitingDiscard,face);
        bool changed=Discard==null || top==null || !SameFace(Discard.color,Discard.value,top.color,top.value);
        Discard=confirmsPlayedWild ? wildAwaitingDiscard : top;
        IsLiveSession=true;
        if(changed)LiveRules.ObserveNewTop(Discard,liveSettings);
        ActiveColor=source.ActiveColor;wildAwaitingDiscard=null;liveUnresolvedWild=false;pendingSceneTop=null;BreakLiveVerification();
    }

    public static bool SameFace(string aColor,string aValue,string bColor,string bValue)=>
        TryReadFace(aColor,aValue,out var a) && TryReadFace(bColor,bValue,out var b) && a==b;

    internal bool TryApplyLiveTop(CardEntry card,IReadOnlyList<CardEntry> observedHand)
    {
        if(card==null || card.uncertain || !TryReadFace(card.color,card.value,out _))return false;
        if(Discard!=null && SameFace(Discard.color,Discard.value,card.color,card.value))return false;
        // A newly visible table card that just left this hand is confirmed through the
        // established two-round play path, using the previous top as its rule basis.
        bool held=false;
        foreach(var old in Hand)held|=SameFace(old.color,old.value,card.color,card.value);
        if(held){pendingSceneTop=CardEntry.Snapshot(card);LiveNoticeKey="scan.livePlayPending";return false;}
        CommitLiveTop(card);return true;
    }
    void CommitLiveTop(CardEntry card)
    {
        pendingSceneTop=null;
        Discard=new ConfirmedCard(card);IsLiveSession=true;
        LiveRules.ObserveNewTop(Discard,liveSettings);
        bool wild=CardFaces.IsWild(CardFaces.ParseValue(card.value));
        ActiveColor=wild ? null : card.color;wildAwaitingDiscard=null;liveUnresolvedWild=wild;
        BreakLiveVerification();
    }

    /// <summary>Called only by Live, with the result of a complete Scan Hand round.</summary>
    public bool TryApplyLiveHandScan(IReadOnlyList<CardEntry> cards, int previousObservedCount,
        RuleSet rules, out int drawn)
    {
        drawn = 0;
        IsLiveSession=true;liveSettings=rules;
        LiveNoticeKey = "scan.liveRecognising";
        if (cards == null)
        {
            BreakLiveVerification();
            return false;
        }

        var missing = new List<ConfirmedCard>(Hand);
        var added = new List<CardEntry>();
        int unreadable=0;
        foreach (var card in cards)
        {
            if (card == null || !TryReadFace(card.color, card.value, out var face))
            {
                if(HasHand){unreadable++;continue;}
                LiveNoticeKey = "scan.liveVerifying";
                BreakHandScanStreak();
                return false;
            }

            int index = missing.FindIndex(held => MatchesFace(held, face));
            if (index >= 0)
                missing.RemoveAt(index);
            else
                added.Add(card);
        }

        if (!HasHand)
        {
            if (added.Count == 0) return false;
            foreach(var card in added)
                if(card.matchingObservations<LiveConfirmationVotes || card.uncertain)
                {LiveNoticeKey="scan.liveVerifying";BreakHandScanStreak();return false;}
            Hand = added.ConvertAll(card => new ConfirmedCard(card)).AsReadOnly();
            HasHand = true;
            return true;
        }
        if(pendingSceneTop!=null && !missing.Exists(c=>SameFace(c.color,c.value,pendingSceneTop.color,pendingSceneTop.value)))
            foreach(var visible in cards)
                if(visible!=null && visible.matchingObservations>=3 && SameFace(visible.color,visible.value,pendingSceneTop.color,pendingSceneTop.value))
                {CommitLiveTop(pendingSceneTop);break;}

        // Guard broad occlusions. Extra detections are independent observations and must
        // not veto the disappearance of exactly one previously verified playable card.
        if (missing.Count >= 2 || unreadable>0 && missing.Count==Hand.Count)
        {
            LiveNoticeKey = missing.Count >= 2 ? "scan.liveOccluded" : "scan.liveVerifying";
            BreakLiveVerification();return false;
        }
        if (WaitingForWildDiscard && LiveRules.PendingPenalty==0)
        {
            LiveNoticeKey = "scan.confirmWildDiscard";BreakHandScanStreak();return false;
        }
        if (Discard == null || !IsValidColor(ActiveColor) && LiveRules.PendingPenalty==0)
        {
            LiveNoticeKey = "scan.liveNeedTop";BreakHandScanStreak();return false;
        }

        var engine = new LiveRuleEngine(rules,LiveRules);
        if (missing.Count == 0)
        {
            BreakHandScanStreak();
            // Only NEW cards require five replies. A retained face has already passed this
            // check; a low-confidence sighting still prevents a false absence.
            added.RemoveAll(card=>card.matchingObservations<LiveConfirmationVotes || card.uncertain);
            if(added.Count==0){drawVerifier.Reset();return false;}
            // This Live policy records a draw only when the old hand has no legal play.
            // Include the complete retained hand when checking the Wild Draw Four restriction.
            int allowed=LiveRules.PendingPenalty>0 ? LiveRules.PendingPenalty : 1;
            if (added.Count > allowed)
            {
                drawVerifier.Reset();LiveNoticeKey = "scan.liveVerifying";return false;
            }
            if(LiveRules.PendingPenalty==0)foreach (var held in Hand)
                if (engine.Check(held,Hand,Discard,ActiveColor).Legal)
                { drawVerifier.Reset();LiveNoticeKey = "scan.liveDrawBlocked";return false; }
            if(!drawVerifier.Observe(added,cards,out var verified,out bool duplicate))
            {LiveNoticeKey=duplicate ? "scan.liveDuplicateCorner" : "scan.liveDrawChecking";return false;}
            var updated = new List<ConfirmedCard>(Hand);recentlyDrawn.Clear();
            foreach(var entry in verified){var fresh=new ConfirmedCard(entry);updated.Add(fresh);recentlyDrawn.Add(fresh.id);}
            Hand = updated.AsReadOnly();drawn = verified.Count;LiveRules.RecordDraw(drawn);
            return true;
        }
        drawVerifier.Reset();
        if(!IsValidColor(ActiveColor)){LiveNoticeKey="scan.confirmWildDiscard";BreakHandScanStreak();return false;}
        var candidate = missing[0];
        if (!engine.Check(candidate,Hand,Discard,ActiveColor).Legal)
        { LiveNoticeKey = "scan.liveVerifying";BreakHandScanStreak();return false; }
        bool seenMissing = missingLastRound.Contains(candidate);
        missingLastRound.Clear();missingLastRound.Add(candidate);
        if (!seenMissing)
        { LiveNoticeKey = "scan.livePlayPending";return false; }
        bool wild = CardFaces.IsWild(CardFaces.ParseValue(candidate.value));
        RemovePlayedCard(candidate);Discard = candidate;LiveRules.ObserveNewTop(candidate,rules);pendingSceneTop=null;
        ActiveColor = wild ? null : candidate.color;
        if (wild) { wildAwaitingDiscard = candidate;LiveNoticeKey = "scan.confirmWildDiscard"; }
        return true;
    }

    void RemovePlayedCard(ConfirmedCard card)
    {
        var updated = new List<ConfirmedCard>(Hand);
        updated.Remove(card);
        Hand = updated.AsReadOnly();
        LastPlayed = card;
        missingLastRound.Clear();recentlyDrawn.Clear();drawVerifier.Reset();
        wildAwaitingDiscard = null;
    }

    static bool MatchesFace(ConfirmedCard card, (CardColor colour, CardValue value) face)
    {
        return TryReadFace(card.color, card.value, out var held) && held == face;
    }

    static bool TryReadFace(string colour, string value, out (CardColor colour, CardValue value) face)
    {
        CardValue rank = CardFaces.ParseValue(value);
        CardColor suit = CardFaces.IsWild(rank) ? CardColor.Wild : CardFaces.ParseColor(colour);
        face = (suit, rank);
        return rank != CardValue.Unknown && suit != CardColor.Unknown &&
            (suit != CardColor.Wild || CardFaces.IsWild(rank));
    }

    public bool TrySave(ScanTarget target, IReadOnlyList<CardEntry> cards,
        string wildColor, out string error)
    {
        error = null;

        if (cards == null || cards.Count == 0)
        {
            error = "No cards to save.";
            return false;
        }

        foreach (var card in cards)
        {
            if (card == null || string.IsNullOrWhiteSpace(card.value) ||
                string.Equals(card.value, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                error = "Resolve unknown cards before confirming.";
                return false;
            }

            if (!IsWild(card) && !IsValidColor(card.color))
            {
                error = "Resolve unknown card colours before confirming.";
                return false;
            }
        }

        if (target == ScanTarget.Hand)
        {
            var snapshot = new ConfirmedCard[cards.Count];
            for (int i = 0; i < cards.Count; i++)
                snapshot[i] = new ConfirmedCard(cards[i]);

            Hand = Array.AsReadOnly(snapshot);
            HasHand = true;
            recentlyDrawn.Clear();
            drawVerifier.Reset();
            BreakHandScanStreak();
            wildAwaitingDiscard = null;
            return true;
        }

        if (cards.Count != 1)
        {
            error = "Scan exactly one discard card.";
            return false;
        }

        var top = cards[0];
        string activeColor = IsWild(top) ? wildColor : top.color;
        if (!IsValidColor(activeColor))
        {
            error = "Choose a valid active colour before confirming.";
            return false;
        }

        if (wildAwaitingDiscard != null && IsWild(top) &&
            TryReadFace(top.color, top.value, out var face) && MatchesFace(wildAwaitingDiscard, face))
        {
            var played = wildAwaitingDiscard;
            RemovePlayedCard(played);
            Discard = played;
        }
        else
        {
            Discard = new ConfirmedCard(top);
        }
        ActiveColor = activeColor;
        liveUnresolvedWild=false;
        BreakHandScanStreak();
        wildAwaitingDiscard = null;
        return true;
    }
}
