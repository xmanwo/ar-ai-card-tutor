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
    string liveConfirmedTableKey, pendingIncomingKey;
    int matchingHandReplies;
    ConfirmedCard ownLiveTop;
    string ownLiveColour;
    bool sawOwnTableTop, useOwnTopForAdvice, liveUnresolvedWild;
    int liveRuleEpoch;
    RuleSet liveSettings;
    readonly LiveDrawVerifier drawVerifier = new LiveDrawVerifier(1);
    readonly Dictionary<string, int> liveAbsenceEpoch = new Dictionary<string, int>();

    internal ConfirmedCard RuleDiscard => useOwnTopForAdvice ? ownLiveTop : Discard;
    internal ConfirmedCard TableTrackingSeed => ownLiveTop ?? Discard;
    internal string RuleActiveColour => useOwnTopForAdvice ? ownLiveColour : ActiveColor;
    internal bool UsingOwnTopForAdvice => useOwnTopForAdvice;
    internal bool ChoosingOwnLiveWildColour => ownLiveTop != null &&
        CardFaces.IsWild(CardFaces.ParseValue(ownLiveTop.value)) && !IsValidColor(ownLiveColour);
    public bool NeedsLiveWildColour => IsLiveSession && (ChoosingOwnLiveWildColour || liveUnresolvedWild);
    public bool WaitingForWildDiscard => liveUnresolvedWild;
    public string LiveWildColourToken => !NeedsLiveWildColour ? null : ChoosingOwnLiveWildColour
        ? "own:" + ownLiveTop.id : "top:" + Discard.id;
    internal string LiveColourPromptKey => ChoosingOwnLiveWildColour ? "scan.liveChooseOwnColour" : "scan.liveChooseColour";
    internal bool CanResumeLiveTurn => IsLiveSession && ownLiveTop != null && !LiveUserTurn &&
        !NeedsLiveWildColour && HasHand && Hand.Count > 0;
    internal string LiveTurnMessageKey => CanResumeLiveTurn ? "scan.liveConfirmYourTurn" : "scan.liveWaitTurn";
    public string LiveDisplayedColour => LiveTopPreview == null ? ActiveColor : !IsWild(LiveTopPreview)
        ? LiveTopPreview.color : Discard != null && SameFace(LiveTopPreview.color, LiveTopPreview.value, Discard.color, Discard.value)
            ? ActiveColor : null;
    internal bool TurnSkipped => !useOwnTopForAdvice && StandardUnoRules.IsSkippingTop(Discard?.value);
    public bool IsLiveSession { get; private set; }
    public LiveRuleState LiveRules { get; } = new LiveRuleState();
    public int DrawVerificationRounds => drawVerifier.Rounds;
    public string LiveNoticeKey { get; private set; } = "scan.liveRecognising";
    public string LiveDecisionDetail { get; private set; }
    readonly HashSet<string> recentlyDrawn = new HashSet<string>();
    public bool IsRecentlyDrawn(string id) => id != null && recentlyDrawn.Contains(id);

    HashSet<ConfirmedCard> missingLastRound = new HashSet<ConfirmedCard>();
    int liveMissingVotes;

    public bool ReadyForTutor =>
        HasHand && RuleDiscard != null && !TurnSkipped && IsValidColor(RuleActiveColour) &&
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
    internal void BreakLiveVerification()
    {
        BreakLiveRuleVerification();
        liveAbsenceEpoch.Clear();
        pendingIncomingKey = null;
        matchingHandReplies = 0;
    }

    internal void ConfigureLiveRules(RuleSet settings){liveSettings=settings;IsLiveSession=true;}

    internal void ResetLiveRecognition()
    {
        Hand = Array.AsReadOnly(new ConfirmedCard[0]);
        HasHand = false;
        Discard = LastPlayed = null;
        ActiveColor = null;
        LiveTopPreview = null;
        liveConfirmedTableKey = null;
        liveUnresolvedWild = LiveUserTurn = false;
        ClearOwnLiveTop();
        livePlayed.Clear();
        recentlyDrawn.Clear();
        LiveRules.Settle();
        BreakLiveVerification();
        LiveNoticeKey = "scan.liveSearching";
    }

    internal bool ConfirmLiveWildColour(string colour)
    {
        if (!IsValidColor(colour) || !NeedsLiveWildColour) return false;
        if (ChoosingOwnLiveWildColour)
            ownLiveColour = colour;
        else
        {
            ActiveColor = colour;
            liveUnresolvedWild = false;
        }
        BreakLiveRuleVerification();
        return true;
    }

    internal bool ResumeLiveTurn()
    {
        if (!CanResumeLiveTurn) return false;
        useOwnTopForAdvice = true;
        LiveUserTurn = true;
        // The player confirms that the intervening turns (including a draw penalty) have ended.
        LiveRules.Settle();
        liveRuleEpoch++;
        BreakLiveVerification();
        return true;
    }

    internal bool MatchesLiveStackTop(CardEntry card) =>
        card != null && MatchesPlay(card, ownLiveTop ?? Discard);

    internal bool ConfirmLiveSameStack(CardEntry observed)
    {
        if (!MatchesLiveStackTop(observed) || !LiveRules.ConfirmSameStack(liveSettings)) return false;
        if (ownLiveTop != null)
        {
            // Identical physical cards cannot be distinguished by their face. The button confirms a new incoming copy.
            SetIncomingTop(observed);
        }
        else if (LiveRules.PenaltyKind == CardValue.WildDrawFour)
        {
            ActiveColor = null;
            liveUnresolvedWild = true;
        }
        LiveUserTurn = true;
        BreakLiveVerification();
        return true;
    }

    /// <summary>Read-only seed for a separate Live instance; never copies or writes the manual hand.</summary>
    internal void SeedLiveDiscard(GameSessionState source)
    {
        if (source == null) return;
        bool changed = Discard == null || source.Discard == null ||
            !SameFace(Discard.color, Discard.value, source.Discard.color, source.Discard.value);
        Discard = source.Discard;
        ActiveColor = source.ActiveColor;
        IsLiveSession = true;
        liveUnresolvedWild = false;
        ClearOwnLiveTop();
        BreakLiveVerification();
        if (changed)
        {
            LiveRules.ObserveNewTop(Discard, liveSettings);
            liveRuleEpoch++;
            LiveTopPreview = null;
            LiveUserTurn = false;
            liveConfirmedTableKey = null;
        }
    }

    public static bool SameFace(string aColor,string aValue,string bColor,string bValue)=>
        TryReadFace(aColor,aValue,out var a) && TryReadFace(bColor,bValue,out var b) && a==b;

    static bool MatchesPlay(CardEntry observed, ConfirmedCard card) =>
        card != null && SameFace(observed.color, observed.value, card.color, card.value);

    internal bool IsOwnLiveTop(CardEntry observed) => observed != null && MatchesPlay(observed, ownLiveTop);

    internal bool TryApplyLiveTop(CardEntry card, IReadOnlyList<CardEntry> observedHand)
    {
        if (card == null || card.uncertain || !TryReadFace(card.color, card.value, out _))
        {
            LiveTopPreview = null;
            pendingIncomingKey = null;
            matchingHandReplies = 0;
            return false;
        }

        bool verified = card.matchingObservations >= LiveConfirmationVotes;
        if (IsOwnLiveTop(card))
        {
            sawOwnTableTop |= verified;
            LiveTopPreview = null;
            pendingIncomingKey = null;
            matchingHandReplies = 0;
            return false;
        }

        string key = UnoCardKey.For(card.color, card.value);
        bool matchesDiscard = MatchesPlay(card, Discard);
        bool returnedToSameFace = matchesDiscard && sawOwnTableTop;
        if (matchesDiscard && !returnedToSameFace && liveConfirmedTableKey == key)
        {
            LiveTopPreview = null;
            pendingIncomingKey = null;
            matchingHandReplies = 0;
            return false;
        }
        if (MightBeOurPlay(card, key, observedHand))
        {
            LiveTopPreview = null;
            return false;
        }

        LiveTopPreview = CardEntry.Snapshot(card);
        if (!verified) return false;
        if (matchesDiscard && !returnedToSameFace)
        {
            liveConfirmedTableKey = key;
            liveUnresolvedWild = IsWild(card) && !IsValidColor(ActiveColor);
            LiveUserTurn = !TurnSkipped;
            BreakLiveRuleVerification();
            return true;
        }

        SetIncomingTop(card);
        LiveRules.ObserveNewTop(Discard, liveSettings);
        return true;
    }

    bool MightBeOurPlay(CardEntry card, string key, IReadOnlyList<CardEntry> observedHand)
    {
        int matching = 0;
        if (LiveUserTurn && RuleDiscard != null && !NeedsLiveWildColour)
        {
            var engine = CreateLiveRuleEngine(liveSettings);
            foreach (var held in Hand)
                if (MatchesPlay(card, held) && engine.Check(held, Hand, RuleDiscard, RuleActiveColour).Legal)
                    matching++;
        }
        if (matching == 0)
        {
            pendingIncomingKey = null;
            matchingHandReplies = 0;
            return false;
        }

        // The table may see our card before the hand scan settles. Only publish an incoming
        // copy once the matching cards are still visible in the hand for consecutive replies.
        if (pendingIncomingKey != key)
        {
            pendingIncomingKey = key;
            matchingHandReplies = 0;
        }
        int visible = 0;
        if (observedHand != null)
            foreach (var held in observedHand)
                if (held != null && !held.uncertain && !held.duplicateSuspect &&
                    SameFace(held.color, held.value, card.color, card.value))
                    visible++;
        matchingHandReplies = visible >= matching ? matchingHandReplies + 1 : 0;
        return matchingHandReplies < LiveConfirmationVotes;
    }

    void SetIncomingTop(CardEntry card)
    {
        ClearOwnLiveTop();
        Discard = new ConfirmedCard(card);
        IsLiveSession = true;
        liveRuleEpoch++;
        LiveUserTurn = !TurnSkipped;
        liveConfirmedTableKey = UnoCardKey.For(card.color, card.value);
        liveUnresolvedWild = IsWild(card);
        ActiveColor = liveUnresolvedWild ? null : card.color;
        BreakLiveRuleVerification();
    }

    void ClearOwnLiveTop()
    {
        ownLiveTop = null;
        ownLiveColour = null;
        sawOwnTableTop = useOwnTopForAdvice = false;
    }

    internal LiveRuleEngine CreateLiveRuleEngine(RuleSet rules) => new LiveRuleEngine(rules, LiveRules, !useOwnTopForAdvice);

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
        Hand=updated.AsReadOnly();HasHand=true;BreakLiveVerification();
        if (ownLiveTop == null) liveConfirmedTableKey = null;
        useOwnTopForAdvice = LiveUserTurn = false;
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
            string.Join(",",added.ConvertAll(c=>c.DisplayName))+"] top="+(RuleDiscard?.DisplayName??"none")+
            " active="+(RuleActiveColour??"none")+" turn="+LiveUserTurn+" penalty="+LiveRules.PendingPenalty;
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
        if (unreadable == 0)
        {
            foreach (var held in Hand)
            {
                if (!missing.Contains(held)) liveAbsenceEpoch.Remove(held.id);
                else if (!liveAbsenceEpoch.ContainsKey(held.id)) liveAbsenceEpoch[held.id] = liveRuleEpoch;
            }
        }

        // Guard broad occlusions. Extra detections are independent observations and must
        // not veto the disappearance of exactly one previously verified playable card.
        if (missing.Count >= 2 || unreadable>0 && missing.Count==Hand.Count)
        {
            LiveNoticeKey = missing.Count >= 2 ? "scan.liveOccluded" : "scan.liveVerifying";
            BreakLiveRuleVerification();return false;
        }
        if (ChoosingOwnLiveWildColour || liveUnresolvedWild && (LiveRules.PendingPenalty == 0 || missing.Count > 0))
        {
            LiveNoticeKey = LiveColourPromptKey;
            BreakHandScanStreak();
            return false;
        }
        if (RuleDiscard == null || !IsValidColor(RuleActiveColour) && LiveRules.PendingPenalty == 0)
        {
            LiveNoticeKey = "scan.liveNeedTop";
            BreakHandScanStreak();
            return false;
        }

        if (missing.Count == 0)
        {
            BreakHandScanStreak();
            // Only NEW cards require three replies. A retained face has already passed this
            // check; a low-confidence sighting still prevents a false absence.
            added.RemoveAll(card=>card.matchingObservations<LiveConfirmationVotes || card.uncertain);
            if(added.Count==0){drawVerifier.Reset();return false;}
            bool outgoingPenalty = ownLiveTop != null && !LiveUserTurn;
            if (!outgoingPenalty && LiveRules.PendingPenalty>0 && added.Count>LiveRules.PendingPenalty)
            {
                drawVerifier.Reset();LiveNoticeKey = "scan.liveVerifying";return false;
            }
            if(!drawVerifier.Observe(added,cards,out var verified,out bool duplicate))
            {LiveNoticeKey=duplicate ? "scan.liveDuplicateCorner" : "scan.liveDrawChecking";return false;}
            var updated = new List<ConfirmedCard>(Hand);recentlyDrawn.Clear();
            foreach(var entry in verified){var fresh=new ConfirmedCard(entry);updated.Add(fresh);recentlyDrawn.Add(fresh.id);}
            Hand = updated.AsReadOnly();drawn = verified.Count;
            if (!outgoingPenalty) LiveRules.RecordDraw(drawn);
            return true;
        }
        drawVerifier.Reset();
        // A replacement or an extra corner is not a one-card reduction of the hand.
        if(added.Count!=0 || unreadable!=0 || cards.Count!=Hand.Count-1)
        {LiveNoticeKey="scan.liveVerifying";BreakHandScanStreak();return false;}
        if (!LiveUserTurn)
        {
            LiveNoticeKey = TurnSkipped ? "tutor.turnSkipped" : LiveTurnMessageKey;
            BreakHandScanStreak();
            return false;
        }
        var candidate = missing[0];
        if(!liveAbsenceEpoch.TryGetValue(candidate.id,out int epoch) || epoch!=liveRuleEpoch)
        {LiveNoticeKey="scan.liveTopConflict";BreakHandScanStreak();return false;}
        if (!IsValidColor(RuleActiveColour))
        {
            LiveNoticeKey = LiveColourPromptKey;
            BreakHandScanStreak();
            return false;
        }
        var verdict = CreateLiveRuleEngine(rules).Check(candidate, Hand, RuleDiscard, RuleActiveColour);
        if (!verdict.Legal)
        { LiveDecisionDetail+=" blocked="+verdict.Reason;LiveNoticeKey = "scan.liveVerifying";BreakHandScanStreak();return false; }
        bool seenMissing = missingLastRound.Contains(candidate);
        liveMissingVotes=seenMissing ? liveMissingVotes+1 : 1;
        missingLastRound.Clear();missingLastRound.Add(candidate);
        if (liveMissingVotes<LiveConfirmationVotes)
        { LiveNoticeKey = "scan.livePlayPending";return false; }
        RemovePlayedCard(candidate);
        ownLiveTop = LastPlayed = candidate;
        ownLiveColour = CardFaces.IsWild(CardFaces.ParseValue(candidate.value)) ? null : candidate.color;
        sawOwnTableTop = useOwnTopForAdvice = LiveUserTurn = false;
        liveUnresolvedWild = false;
        livePlayed.Add(candidate);
        if (livePlayed.Count > 3) livePlayed.RemoveAt(0);
        LiveRules.ObserveNewTop(candidate, rules);
        liveRuleEpoch++;
        LiveTopPreview = null;
        return true;
    }

    void RemovePlayedCard(ConfirmedCard card)
    {
        var updated = new List<ConfirmedCard>(Hand);
        updated.Remove(card);
        Hand = updated.AsReadOnly();
        liveAbsenceEpoch.Remove(card.id);
        BreakHandScanStreak();recentlyDrawn.Clear();drawVerifier.Reset();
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

        Discard = new ConfirmedCard(top);
        ActiveColor = activeColor;
        liveUnresolvedWild = false;
        BreakHandScanStreak();
        return true;
    }
}
