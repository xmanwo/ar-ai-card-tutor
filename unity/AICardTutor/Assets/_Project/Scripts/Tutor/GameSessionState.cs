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
    public const int LiveConfirmationVotes = 3;
    public IReadOnlyList<ConfirmedCard> Hand { get; private set; } =
        Array.AsReadOnly(new ConfirmedCard[0]);

    public ConfirmedCard Discard { get; private set; }
    public string ActiveColor { get; private set; }
    public bool HasHand { get; private set; }
    public ConfirmedCard LastPlayed { get; private set; }
    readonly List<ConfirmedCard> livePlayed = new List<ConfirmedCard>(3);
    public IReadOnlyList<ConfirmedCard> LivePlayed => livePlayed.AsReadOnly();
    public bool LiveUserTurn { get; private set; }
    public CardEntry LiveTopPreview { get; private set; }
    string liveConfirmedTableKey, ignoredPreviousTopKey, livePreviewColor;
    bool awaitingOwnTableVerification;
    public string LiveWildColourToken => !IsLiveSession ? null : LiveTopPreview!=null && IsWild(LiveTopPreview) && !IsValidColor(livePreviewColor)
        ? "preview:"+UnoCardKey.For(LiveTopPreview.color,LiveTopPreview.value) : liveUnresolvedWild && Discard!=null
        ? "top:"+Discard.id : null;
    public bool NeedsLiveWildColour => LiveWildColourToken!=null;
    public string LiveDisplayedColour => LiveTopPreview!=null ? (IsWild(LiveTopPreview) ? livePreviewColor : LiveTopPreview.color) : ActiveColor;
    public bool WaitingForWildDiscard => wildAwaitingDiscard != null || liveUnresolvedWild;
    public bool IsLiveSession { get; private set; }
    public LiveRuleState LiveRules { get; } = new LiveRuleState();
    public int DrawVerificationRounds=>drawVerifier.Rounds;
    readonly LiveDrawVerifier drawVerifier=new LiveDrawVerifier(1);
    bool liveUnresolvedWild;
    RuleSet liveSettings;
    sealed class TablePlayEvidence
    {
        public string Key;
        public float Started,ConfirmedAt;
        public bool Consumed;
        public int VisibleReplies;
        public readonly List<ConfirmedCard> Matching=new List<ConfirmedCard>();
        public readonly HashSet<string> LegalIds=new HashSet<string>();
    }
    TablePlayEvidence stagedTablePlay;
    readonly List<TablePlayEvidence> tablePlays=new List<TablePlayEvidence>();
    readonly Dictionary<string,int> liveAbsentReplies=new Dictionary<string,int>();
    readonly Dictionary<string,int> liveAbsenceEpoch=new Dictionary<string,int>();
    int liveRuleEpoch;
    readonly Dictionary<string,float> livePlayedTimes=new Dictionary<string,float>();
    public bool AwaitingLiveTableVerification=>awaitingOwnTableVerification;
    public string LiveNoticeKey { get; private set; } = "scan.liveRecognising";
    public string LiveDecisionDetail { get; private set; }
    readonly HashSet<string> recentlyDrawn = new HashSet<string>();
    public bool IsRecentlyDrawn(string id) => id != null && recentlyDrawn.Contains(id);

    HashSet<ConfirmedCard> missingLastRound = new HashSet<ConfirmedCard>();
    int liveMissingVotes;
    ConfirmedCard wildAwaitingDiscard;

    public bool ReadyForTutor =>
        HasHand && Discard != null && !string.IsNullOrEmpty(ActiveColor) &&
        (!IsLiveSession || LiveUserTurn && !NeedsLiveWildColour);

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
        liveMissingVotes=0;
    }

    internal void BeginLiveHand()
    {
        BreakLiveVerification();
        if(!HasHand)recentlyDrawn.Clear();
    }
    void BreakLiveRuleVerification(){BreakHandScanStreak();drawVerifier.Reset();}
    internal void BreakLiveVerification(){BreakLiveRuleVerification();liveAbsentReplies.Clear();}
    internal void ConfigureLiveRules(RuleSet settings){liveSettings=settings;IsLiveSession=true;}
    internal void ResetLiveRecognition()
    {
        Hand=Array.AsReadOnly(new ConfirmedCard[0]);HasHand=false;Discard=LastPlayed=null;ActiveColor=null;
        LiveTopPreview=null;livePreviewColor=liveConfirmedTableKey=ignoredPreviousTopKey=null;
        wildAwaitingDiscard=null;liveUnresolvedWild=false;stagedTablePlay=null;LiveUserTurn=false;
        awaitingOwnTableVerification=false;
        livePlayed.Clear();livePlayedTimes.Clear();tablePlays.Clear();liveAbsenceEpoch.Clear();recentlyDrawn.Clear();LiveRules.Settle();BreakLiveVerification();LiveNoticeKey="scan.liveSearching";
    }
    internal void PreviewLiveTop(CardEntry card)
    {
        if(card==null)return;
        string key=UnoCardKey.For(card.color,card.value);
        if(key==null || key==ignoredPreviousTopKey)return;
        if(LastPlayed==Discard && Discard!=null && key==UnoCardKey.For(Discard.color,Discard.value) && card.matchingObservations>=3)
            ignoredPreviousTopKey=null;
        bool same=LiveTopPreview!=null && SameFace(card.color,card.value,LiveTopPreview.color,LiveTopPreview.value);
        if(!same)stagedTablePlay=CaptureTablePlay(card);
        if(!same)livePreviewColor=Discard!=null && SameFace(card.color,card.value,Discard.color,Discard.value) ? ActiveColor : null;
        LiveTopPreview=CardEntry.Snapshot(card);
    }
    internal bool ConfirmLiveWildColour(string colour)
    {
        if(!IsValidColor(colour) || !NeedsLiveWildColour)return false;
        if(wildAwaitingDiscard!=null)
        {ActiveColor=colour;wildAwaitingDiscard=null;liveUnresolvedWild=false;livePreviewColor=colour;LiveUserTurn=true;}
        else if(LiveTopPreview!=null && IsWild(LiveTopPreview))
        {
            livePreviewColor=colour;
            if(Discard!=null && SameFace(Discard.color,Discard.value,LiveTopPreview.color,LiveTopPreview.value))
            {ActiveColor=colour;liveUnresolvedWild=false;}
        }
        else{ActiveColor=colour;liveUnresolvedWild=false;}
        BreakLiveRuleVerification();return true;
    }
    internal bool ConfirmLiveSameStack()
    {
        if(!LiveRules.ConfirmSameStack(liveSettings))return false;
        if(LiveRules.PenaltyKind==CardValue.WildDrawFour){ActiveColor=null;livePreviewColor=null;liveUnresolvedWild=true;}
        LiveUserTurn=true;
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
        ActiveColor=source.ActiveColor;wildAwaitingDiscard=null;liveUnresolvedWild=false;stagedTablePlay=null;BreakLiveVerification();
        if(changed){liveRuleEpoch++;tablePlays.Clear();LiveTopPreview=null;livePreviewColor=null;LiveUserTurn=false;liveConfirmedTableKey=null;}
    }

    public static bool SameFace(string aColor,string aValue,string bColor,string bValue)=>
        TryReadFace(aColor,aValue,out var a) && TryReadFace(bColor,bValue,out var b) && a==b;

    internal bool TryApplyLiveTop(CardEntry card,IReadOnlyList<CardEntry> observedHand)
    {
        if(card==null || card.uncertain || !TryReadFace(card.color,card.value,out _))return false;
        string key=UnoCardKey.For(card.color,card.value);
        if(key==ignoredPreviousTopKey)return false;
        if(Discard!=null && SameFace(Discard.color,Discard.value,card.color,card.value))
        {
            // Sensor confirmation is separate from the top predicted by a hand play.
            // Every verified table change, including our own play, starts a user turn.
            if(liveConfirmedTableKey==key && !awaitingOwnTableVerification)return false;
            liveConfirmedTableKey=key;awaitingOwnTableVerification=false;
            LiveUserTurn=true;BreakLiveRuleVerification();return true;
        }
        // Freeze legality BEFORE advancing the table. A later hand reply must not test
        // this card against itself, or against an even newer table card.
        if(liveConfirmedTableKey!=key)
        {
            var evidence=stagedTablePlay!=null && stagedTablePlay.Key==key && Time.unscaledTime-stagedTablePlay.Started<12f
                ? stagedTablePlay : CaptureTablePlay(card);
            if(evidence!=null && evidence.Matching.Count>0)
            {
                evidence.ConfirmedAt=Time.unscaledTime;tablePlays.Add(evidence);
                if(tablePlays.Count>8)tablePlays.RemoveAt(0);
            }
        }
        CommitLiveTop(card);return true;
    }
    void CommitLiveTop(CardEntry card)
    {
        stagedTablePlay=null;ignoredPreviousTopKey=null;
        Discard=new ConfirmedCard(card);IsLiveSession=true;
        liveRuleEpoch++;
        awaitingOwnTableVerification=false;
        LiveUserTurn=true;liveConfirmedTableKey=UnoCardKey.For(card.color,card.value);
        LiveRules.ObserveNewTop(Discard,liveSettings);
        bool wild=CardFaces.IsWild(CardFaces.ParseValue(card.value));
        ActiveColor=wild ? (LiveTopPreview!=null && SameFace(card.color,card.value,LiveTopPreview.color,LiveTopPreview.value) ? livePreviewColor : null) : card.color;
        wildAwaitingDiscard=null;liveUnresolvedWild=wild && !IsValidColor(ActiveColor);
        // A table update resets rule-dependent voting, but not physical hand-absence evidence.
        BreakLiveRuleVerification();
    }

    TablePlayEvidence CaptureTablePlay(CardEntry top)
    {
        if(!HasHand || Discard==null || !IsValidColor(ActiveColor) || SameFace(top.color,top.value,Discard.color,Discard.value))return null;
        var result=new TablePlayEvidence{Key=UnoCardKey.For(top.color,top.value),Started=Time.unscaledTime};
        var engine=new LiveRuleEngine(liveSettings,LiveRules);
        foreach(var held in Hand)
            if(SameFace(held.color,held.value,top.color,top.value))
            {result.Matching.Add(held);if(engine.Check(held,Hand,Discard,ActiveColor).Legal)result.LegalIds.Add(held.id);}
        return result;
    }

    bool HasHeldCard(ConfirmedCard card)
    {foreach(var held in Hand)if(held.id==card.id)return true;return false;}

    void RecordLivePlay(ConfirmedCard card,float at)
    {
        livePlayedTimes[card.id]=at;livePlayed.Add(card);
        livePlayed.Sort((a,b)=>livePlayedTimes[a.id].CompareTo(livePlayedTimes[b.id]));
        while(livePlayed.Count>3){livePlayedTimes.Remove(livePlayed[0].id);livePlayed.RemoveAt(0);}
        LastPlayed=livePlayed[livePlayed.Count-1];
    }

    bool ReconcileTablePlays(List<ConfirmedCard> missing)
    {
        foreach(var held in Hand)
        {
            liveAbsentReplies.TryGetValue(held.id,out int count);
            if(missing.Contains(held))
            {
                if(!liveAbsenceEpoch.ContainsKey(held.id))liveAbsenceEpoch[held.id]=liveRuleEpoch;
                liveAbsentReplies[held.id]=Math.Min(LiveConfirmationVotes,count+1);
            }
            else{liveAbsentReplies[held.id]=0;liveAbsenceEpoch.Remove(held.id);}
        }
        bool changed=false;
        foreach(var evidence in tablePlays)
        {
            if(evidence.Consumed)continue;
            bool allPresent=true;
            foreach(var held in evidence.Matching)
                if(HasHeldCard(held) && missing.Contains(held)){allPresent=false;break;}
            evidence.VisibleReplies=allPresent?evidence.VisibleReplies+1:0;
            // Same face still in hand after three fresh replies: this was an external copy.
            if(evidence.VisibleReplies>=LiveConfirmationVotes){evidence.Consumed=true;continue;}
            if(Time.unscaledTime-evidence.ConfirmedAt>12f && evidence.Key!=liveConfirmedTableKey)continue;
            foreach(var held in evidence.Matching)
            {
                if(!HasHeldCard(held) || !evidence.LegalIds.Contains(held.id) ||
                    !liveAbsentReplies.TryGetValue(held.id,out int count) || count<LiveConfirmationVotes)continue;
                RemovePlayedCard(held);RecordLivePlay(held,evidence.Started);
                // The sensor already advanced the rule state. Never apply +2/+4 twice,
                // and never replace a newer table top when recovering an older event.
                if(Discard!=null && SameFace(held.color,held.value,Discard.color,Discard.value))Discard=held;
                changed=true; // Each held identity needs its own three-reply absence; no event-wide quota.
            }
        }
        foreach(var evidence in tablePlays)
            if(!evidence.Matching.Exists(HasHeldCard))evidence.Consumed=true;
        tablePlays.RemoveAll(e=>e.Consumed || Time.unscaledTime-e.ConfirmedAt>12f && e.Key!=liveConfirmedTableKey);
        if(changed)LiveNoticeKey="scan.livePlayRecovered";
        return changed;
    }

    bool TableEvidencePending(ConfirmedCard card)
    {
        foreach(var evidence in tablePlays)
            if(!evidence.Consumed && evidence.Key==liveConfirmedTableKey && evidence.Matching.Exists(c=>c.id==card.id))return true;
        return false;
    }

    public bool RealignLiveHand(IReadOnlyList<CardEntry> cards)
    {
        if(!IsLiveSession || cards==null)return false;
        var available=new List<ConfirmedCard>(Hand);var updated=new List<ConfirmedCard>();
        foreach(var card in cards)
        {
            if(card==null || card.uncertain || card.duplicateSuspect || card.matchingObservations<LiveConfirmationVotes || !TryReadFace(card.color,card.value,out var face))return false;
            int index=available.FindIndex(c=>MatchesFace(c,face));
            if(index<0)updated.Add(new ConfirmedCard(card));
            else{updated.Add(available[index]);available.RemoveAt(index);}
        }
        Hand=updated.AsReadOnly();HasHand=true;tablePlays.Clear();liveAbsenceEpoch.Clear();stagedTablePlay=null;BreakLiveVerification();
        ignoredPreviousTopKey=null;awaitingOwnTableVerification=false;liveConfirmedTableKey=null;LiveUserTurn=false;
        var retainedIds=new HashSet<string>();foreach(var c in Hand)retainedIds.Add(c.id);
        recentlyDrawn.RemoveWhere(id=>!retainedIds.Contains(id));
        LiveNoticeKey="scan.liveResynced";return true;
    }

    /// <summary>Called only by Live, once per unique valid reply with consecutive face evidence.</summary>
    public bool TryApplyLiveHandScan(IReadOnlyList<CardEntry> cards, int previousObservedCount,
        RuleSet rules, out int drawn)
    {
        drawn = 0;
        LiveDecisionDetail=null;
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

        LiveDecisionDetail="missing=["+string.Join(",",missing.ConvertAll(c=>c.DisplayName))+"] added=["+
            string.Join(",",added.ConvertAll(c=>c.DisplayName))+"] top="+(Discard?.DisplayName??"none")+
            " active="+(ActiveColor??"none")+" turn="+LiveUserTurn+" penalty="+LiveRules.PendingPenalty;
        if (!HasHand)
        {
            if (added.Count == 0) return false;
            var established=new List<CardEntry>();
            foreach(var card in added)
                if(card.matchingObservations>=LiveConfirmationVotes && !card.uncertain &&
                    !LiveDrawGeometry.SuspiciousAddition(card,established))established.Add(card);
            if(established.Count==0){LiveNoticeKey="scan.liveVerifying";return false;}
            Hand = established.ConvertAll(card => new ConfirmedCard(card)).AsReadOnly();
            HasHand = true;
            return true;
        }
        // Strong joint evidence is evaluated BEFORE the broad-loss guard. An older
        // unresolved missing card must not veto an independently observed later play.
        if(unreadable>0)liveAbsentReplies.Clear();
        else if(ReconcileTablePlays(missing))return true;

        // Guard broad occlusions. Extra detections are independent observations and must
        // not veto the disappearance of exactly one previously verified playable card.
        if (missing.Count >= 2 || unreadable>0 && missing.Count==Hand.Count)
        {
            LiveNoticeKey = missing.Count >= 2 ? "scan.liveOccluded" : "scan.liveVerifying";
            BreakLiveRuleVerification();return false;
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
            // Only NEW cards require three replies. A retained face has already passed this
            // check; a low-confidence sighting still prevents a false absence.
            added.RemoveAll(card=>card.matchingObservations<LiveConfirmationVotes || card.uncertain);
            if(added.Count==0){drawVerifier.Reset();return false;}
            if (LiveRules.PendingPenalty>0 && added.Count>LiveRules.PendingPenalty)
            {
                drawVerifier.Reset();LiveNoticeKey = "scan.liveVerifying";return false;
            }
            if(!drawVerifier.Observe(added,cards,out var verified,out bool duplicate))
            {LiveNoticeKey=duplicate ? "scan.liveDuplicateCorner" : "scan.liveDrawChecking";return false;}
            var updated = new List<ConfirmedCard>(Hand);recentlyDrawn.Clear();
            foreach(var entry in verified){var fresh=new ConfirmedCard(entry);updated.Add(fresh);recentlyDrawn.Add(fresh.id);}
            Hand = updated.AsReadOnly();drawn = verified.Count;LiveRules.RecordDraw(drawn);
            return true;
        }
        drawVerifier.Reset();
        // A pending Wild seen on the table may be this very hand play. Its colour
        // prompt must not prevent registering the legal disappearance against the old top.
        // A replacement or an extra corner is not a one-card reduction of the hand.
        if(added.Count!=0 || unreadable!=0 || cards.Count!=Hand.Count-1)
        {LiveNoticeKey="scan.liveVerifying";BreakHandScanStreak();return false;}
        // Turn is advisory. Waiting for the camera to confirm our last top must not block a later legal play.
        if(!IsValidColor(ActiveColor)){LiveNoticeKey="scan.confirmWildDiscard";BreakHandScanStreak();return false;}
        var candidate = missing[0];
        if(!liveAbsenceEpoch.TryGetValue(candidate.id,out int epoch) || epoch!=liveRuleEpoch)
        {LiveNoticeKey="scan.liveTopConflict";BreakHandScanStreak();return false;}
        if(TableEvidencePending(candidate))
        {LiveNoticeKey="scan.liveTopConflict";BreakHandScanStreak();return false;}
        var verdict=engine.Check(candidate,Hand,Discard,ActiveColor);
        if (!verdict.Legal)
        { LiveDecisionDetail+=" blocked="+verdict.Reason;LiveNoticeKey = "scan.liveVerifying";BreakHandScanStreak();return false; }
        bool seenMissing = missingLastRound.Contains(candidate);
        liveMissingVotes=seenMissing ? liveMissingVotes+1 : 1;
        missingLastRound.Clear();missingLastRound.Add(candidate);
        if (liveMissingVotes<LiveConfirmationVotes)
        { LiveNoticeKey = "scan.livePlayPending";return false; }
        bool wild = CardFaces.IsWild(CardFaces.ParseValue(candidate.value));
        bool tableAlreadyVisible=LiveTopPreview!=null && SameFace(candidate.color,candidate.value,LiveTopPreview.color,LiveTopPreview.value);
        string playedColour=wild && LiveTopPreview!=null && SameFace(candidate.color,candidate.value,LiveTopPreview.color,LiveTopPreview.value)
            ? livePreviewColor : null;
        ignoredPreviousTopKey=SameFace(Discard.color,Discard.value,candidate.color,candidate.value) ? null : UnoCardKey.For(Discard.color,Discard.value);
        RemovePlayedCard(candidate);Discard = candidate;LiveRules.ObserveNewTop(candidate,rules);stagedTablePlay=null;
        liveRuleEpoch++;
        LiveUserTurn=false;awaitingOwnTableVerification=true;
        if(!tableAlreadyVisible){LiveTopPreview=null;livePreviewColor=null;}
        liveUnresolvedWild=false;
        RecordLivePlay(candidate,Time.unscaledTime);
        if(wild)
        {
            wildAwaitingDiscard=candidate;ActiveColor=null;liveUnresolvedWild=true;LiveNoticeKey="scan.liveChooseColour";
        }
        else ActiveColor=candidate.color;
        return true;
    }

    void RemovePlayedCard(ConfirmedCard card)
    {
        var updated = new List<ConfirmedCard>(Hand);
        updated.Remove(card);
        Hand = updated.AsReadOnly();
        LastPlayed = card;
        liveAbsentReplies.Remove(card.id);
        liveAbsenceEpoch.Remove(card.id);
        BreakHandScanStreak();recentlyDrawn.Clear();drawVerifier.Reset();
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
