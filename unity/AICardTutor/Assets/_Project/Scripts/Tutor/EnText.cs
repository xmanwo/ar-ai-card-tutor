using System.Collections.Generic;

/// <summary>
/// English text pack. This is the product default, so it must stay complete: every key used by
/// the rules, the tutor and the panel belongs here. Other packs may be partial.
///
/// Keys are grouped by prefix so it stays obvious which layer owns them:
///   colour.*  - a card colour
///   value.*   - a card value, including the ten digits
///   why.*     - one sentence explaining a play check
///   tutor.*   - the summary line above the list
/// </summary>
public static class EnText
{
    public static readonly Dictionary<string, string> Pack = new Dictionary<string, string>
    {
        // ---- Colours -----------------------------------------------------
        { "colour.red", "Red" },
        { "colour.green", "Green" },
        { "colour.blue", "Blue" },
        { "colour.yellow", "Yellow" },
        { "colour.wild", "Wild" },
        { "colour.unknown", "Unreadable" },

        // ---- Values ------------------------------------------------------
        { "value.0", "0" },
        { "value.1", "1" },
        { "value.2", "2" },
        { "value.3", "3" },
        { "value.4", "4" },
        { "value.5", "5" },
        { "value.6", "6" },
        { "value.7", "7" },
        { "value.8", "8" },
        { "value.9", "9" },
        { "value.skip", "Skip" },
        { "value.reverse", "Reverse" },
        { "value.drawTwo", "Draw Two" },
        { "value.wild", "Wild" },
        { "value.wildDrawFour", "Wild +4" },
        { "value.unknown", "Unknown" },

        // ---- Why a card is or is not playable ----------------------------
        { "why.sameColor",
          "{card} can be played: same colour as the top card ({colour})" },
        { "why.activeColourMatch", "{card} can be played: matches the active colour ({colour})." },
        { "why.activeColourMismatch", "{card} cannot be played: active colour is {colour}." },
        { "why.sameValue",
          "{card} can be played: same value as the top card ({value})" },
        { "why.wild",
          "{card} can be played on anything" },
        { "why.wildDrawFour",
          "{card} can be played: choose a colour" },
        { "why.wildDrawFourBlocked",
          "{card} cannot be played: you still hold a {colour} card" },
        { "why.noMatch",
          "{card} cannot be played: the top card is {top}, so neither colour nor value matches" },
        { "why.unknownCard",
          "{card} is unresolved - set its colour and value first" },
        { "why.noTopCard",
          "Scan the discard pile first" },
        { "why.notReady",
          "No hand confirmed yet" },
        { "why.uncertain",
          "{card} (low confidence - please check)" },

        // ---- Tutor summary ----------------------------------------------
        { "tutor.canPlay", "Can play ({n}): {list}" },
        { "tutor.turnSkipped", "Skip on top. You miss this turn." },
        { "tutor.playableOne", "Playable: 1 card (green border)" },
        { "tutor.playableMany", "Playable: {n} cards (green border)" },
        { "tutor.activeColourLabel", "ACTIVE: {colour}" },
        { "tutor.callUno", "CALL UNO!" },
        { "scan.rescan", "Rescan" },
        { "scan.waitingHand", "Waiting for hand..." },
        { "scan.startDiscard", "Scan Discard to start." },
        { "scan.showDiscard", "Show the top card to the camera." },
        { "scan.autoHand", "Auto {seconds}s · Hold 0.5s" },
        { "scan.holding", "Holding... {seconds}s" },
        { "scan.locked", "LOCKED · Hold 0.5s" },
        { "scan.handScanning", "Scanning hand..." },
        { "scan.detectedOne", "1 card detected" },
        { "scan.detectedMany", "{n} cards detected" },
        { "scan.confirmedOne", "Confirmed 1 card." },
        { "scan.confirmedMany", "Confirmed {n} cards." },
        { "scan.drewOne", "Drew 1 card" },
        { "scan.drewMany", "Drew {n} cards" },
        { "scan.played", "Played {card}" },
        { "scan.playedLabel", "Played" },
        { "scan.confirmWildDiscard", "Scan discard and confirm the Wild colour" },
        { "scan.startLive", "Start Live" },
        { "scan.stopLive", "Stop Live" },
        { "scan.liveLabel", "Live" },
        { "scan.liveSearching", "Live: show hand changes after three consecutive readings" },
        { "scan.livePlayRecovered", "Live: recovered a play from verified table and hand evidence" },
        { "scan.liveTopConflict", "Live: table/hand mismatch; verify your hand or use Sync hand" },
        { "scan.liveResynced", "Live: hand synchronized; table and play history kept" },
        { "scan.liveWaitTurn", "Live: waiting for a verified top change to start your turn" },
        { "scan.liveChooseColour", "Live: choose a colour, then press Confirm" },
        { "scan.liveChooseOwnColour", "Your Wild: choose a colour, then Confirm" },
        { "scan.liveOwnColourSelected", "Your Wild: {colour}. Press Confirm to save." },
        { "scan.liveConfirmYourTurn", "Press Confirm when it is your turn" },
        { "scan.liveYourTurnColour", "Your turn. Active colour: {colour}" },
        { "scan.liveOwnOnTable", "Your last play is still on the table" },
        { "scan.liveRecognising", "Live: scanning your hand..." },
        { "scan.liveVerifying", "Live: verifying; keeping your confirmed cards" },
        { "scan.liveOccluded", "Live: several cards obscured; keeping your hand" },
        { "scan.livePlayPending", "Live: checking the missing playable card again" },
        { "scan.liveNeedTop", "Live: show the discard for automatic verification" },
        { "scan.liveDrawBlocked", "Live: playable cards remain; verifying the extra card" },
        { "scan.liveDrawChecking", "Live: new card previewed; verifying its readings" },
        { "scan.liveDuplicateCorner", "Live: possible second index; spread the new card to verify" },
        { "scan.liveNeedZone", "Live: show the holding hand to restore its green zone" },
        { "scan.liveUpdateServer", "Restart the PC recognition service to enable Live table scans" },
        { "scan.liveTableSearching", "Show one discard outside the green box" },
        { "scan.liveTableLowConfidence", "Discard found. Move it closer or improve light." },
        { "scan.liveTableAligning", "Discard found. Hold still for the purple box." },
        { "scan.liveTableAmbiguous", "Several outside cards: keep the discard clearly visible" },
        { "scan.liveTableChecking", "Purple discard: checking {n}/3" },
        { "scan.liveTableConfirmed", "Purple discard: verified" },
        { "why.livePenalty", "{card} does not counter the unsettled draw penalty" },
        { "why.liveStack", "{card} can counter by stacking the same draw type" },
        { "tutor.livePenaltyDraw", "If due on your turn: draw {n} cards" },
        { "scan.liveEmpty", "No cards in the latest Live scan" },
        { "scan.liveRetry", "Live: retrying recognition..." },
        { "tutor.cannotPlay", "No playable cards - draw one" },
        { "tutor.notReady", "Confirm a hand and the discard card first" }
    };
}
