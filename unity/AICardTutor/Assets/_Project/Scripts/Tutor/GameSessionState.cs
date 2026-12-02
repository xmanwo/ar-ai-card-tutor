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
    public IReadOnlyList<ConfirmedCard> Hand { get; private set; } =
        Array.AsReadOnly(new ConfirmedCard[0]);

    public ConfirmedCard Discard { get; private set; }
    public string ActiveColor { get; private set; }
    public bool HasHand { get; private set; }
    public ConfirmedCard LastPlayed { get; private set; }
    public bool WaitingForWildDiscard => wildAwaitingDiscard != null;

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

    /// <summary>Called only by Live, with the result of a complete Scan Hand round.</summary>
    public bool TryApplyLiveHandScan(IReadOnlyList<CardEntry> cards, int previousObservedCount,
        RuleSet rules, out int drawn)
    {
        drawn = 0;
        if (cards == null)
        {
            BreakHandScanStreak();
            return false;
        }

        var missing = new List<ConfirmedCard>(Hand);
        var added = new List<CardEntry>();
        foreach (var card in cards)
        {
            if (card == null || !TryReadFace(card.color, card.value, out var face))
            {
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
            Hand = added.ConvertAll(card => new ConfirmedCard(card)).AsReadOnly();
            HasHand = true;
            return true;
        }

        if (wildAwaitingDiscard != null &&
            !missing.Contains(wildAwaitingDiscard))
            wildAwaitingDiscard = null;

        // Only a net increase in the observed fan may add newly recognised cards.
        drawn = Math.Min(added.Count, Math.Max(0, cards.Count - previousObservedCount));
        if (drawn > 0)
        {
            var updated = new List<ConfirmedCard>(Hand);
            for (int i = 0; i < drawn; i++)
                updated.Add(new ConfirmedCard(added[i]));
            Hand = updated.AsReadOnly();
        }
        if (cards.Count >= Hand.Count)
        {
            BreakHandScanStreak();
            return drawn > 0;
        }

        var previousMissing = missingLastRound;
        missingLastRound = new HashSet<ConfirmedCard>(missing);
        if (Discard == null || !IsValidColor(ActiveColor))
            return drawn > 0;

        var engine = new StandardUnoRules(rules);
        foreach (var candidate in missing)
        {
            if (!previousMissing.Contains(candidate) || !engine.Check(candidate, Hand, Discard, ActiveColor).Legal)
                continue;
            if (CardFaces.IsWild(CardFaces.ParseValue(candidate.value)))
            {
                wildAwaitingDiscard = candidate;
                return drawn > 0;
            }

            RemovePlayedCard(candidate);
            Discard = candidate;
            ActiveColor = candidate.color;
            return true;
        }
        return drawn > 0;
    }

    void RemovePlayedCard(ConfirmedCard card)
    {
        var updated = new List<ConfirmedCard>(Hand);
        updated.Remove(card);
        Hand = updated.AsReadOnly();
        LastPlayed = card;
        missingLastRound.Remove(card);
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
        BreakHandScanStreak();
        wildAwaitingDiscard = null;
        return true;
    }
}
