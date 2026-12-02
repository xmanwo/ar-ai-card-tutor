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

    ConfirmedCard missingLastRound;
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
        missingLastRound = null;
    }

    /// <summary>Apply a complete hand observation to an already confirmed position.</summary>
    public bool TryApplyHandScan(IReadOnlyList<CardEntry> cards, RuleSet rules, out int drawn)
    {
        drawn = 0;
        if (!ReadyForTutor || cards == null)
        {
            BreakHandScanStreak();
            return false;
        }

        var missing = new List<ConfirmedCard>(Hand);
        var added = new List<CardEntry>();
        foreach (var card in cards)
        {
            if (card == null || card.uncertain || !TryReadFace(card.color, card.value, out var face))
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

        if (wildAwaitingDiscard != null &&
            (missing.Count != 1 || added.Count != 0 || !missing.Contains(wildAwaitingDiscard)))
            wildAwaitingDiscard = null;

        if (missing.Count == 0 && added.Count > 0)
        {
            var updated = new List<ConfirmedCard>(Hand);
            foreach (var card in added)
                updated.Add(new ConfirmedCard(card));
            Hand = updated.AsReadOnly();
            BreakHandScanStreak();
            drawn = added.Count;
            return true;
        }

        // A replacement label or several missing cards can't identify a single physical play.
        ConfirmedCard candidate = missing.Count == 1 && added.Count == 0 ? missing[0] : null;
        bool seenMissingTwice = candidate != null && candidate == missingLastRound;
        missingLastRound = candidate;
        if (!seenMissingTwice ||
            !new StandardUnoRules(rules).Check(candidate, Hand, Discard, ActiveColor).Legal)
            return false;

        if (CardFaces.IsWild(CardFaces.ParseValue(candidate.value)))
        {
            wildAwaitingDiscard = candidate;
            return false;
        }

        RemovePlayedCard(candidate);
        Discard = candidate;
        ActiveColor = candidate.color;
        return true;
    }

    void RemovePlayedCard(ConfirmedCard card)
    {
        var updated = new List<ConfirmedCard>(Hand);
        updated.Remove(card);
        Hand = updated.AsReadOnly();
        LastPlayed = card;
        BreakHandScanStreak();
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
