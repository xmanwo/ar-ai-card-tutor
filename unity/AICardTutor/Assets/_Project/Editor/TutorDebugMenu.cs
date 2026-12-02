using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor-only checks for the rules and for the tutor chain.
///
/// Debug menus:
///
///   Run Rule Tests   - builds card lists in memory and calls the rule engine directly. Touches no
///                      scene object, needs no Play mode, writes no file. Use it to answer "is the
///                      rule right?".
///
///   Fill Sample Hand - runs only in Play mode and writes a fixed position into the live
///                      GameSessionState, then asks TutorService to evaluate. Use it to answer
///                      "is the whole chain wired?" - the panel should print English sentences.
///
/// Nothing here ships: the file lives under Editor/, so Unity keeps it out of player builds.
/// </summary>
public static class TutorDebugMenu
{
    const string Menu = "Tools/AI Card Tutor/Debug/";

    // ---- Fill a position into the running scene -------------------------

    [MenuItem(Menu + "Fill Sample Hand", priority = 10)]
    public static void FillSampleHand()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("[Debug] Enter Play mode first. The session and the tutor only " +
                             "exist at runtime, and editing them outside Play mode would dirty " +
                             "the scene.");
            return;
        }

        var session = UnityEngine.Object.FindFirstObjectByType<GameSessionState>();

        if (session == null)
        {
            Debug.LogError("[Debug] No GameSessionState in the scene. Add one or check that " +
                           "the GameSession object is active.");
            return;
        }

        // A position with three playable cards and two dead ones, so the panel has something to
        // say in every list.
        var hand = new List<CardEntry>
        {
            CardEntry.FromUser("Red", "7"),
            CardEntry.FromUser("Red", "Skip"),
            CardEntry.FromUser("Blue", "5"),
            CardEntry.FromUser("", "Wild"),
            CardEntry.FromUser("Green", "3")
        };

        if (!session.TrySave(ScanTarget.Hand, hand, null, out string error))
        {
            Debug.LogError($"[Debug] hand rejected: {error}");
            return;
        }

        var top = new List<CardEntry> { CardEntry.FromUser("Red", "3") };

        if (!session.TrySave(ScanTarget.Discard, top, null, out error))
        {
            Debug.LogError($"[Debug] discard rejected: {error}");
            return;
        }

        Debug.Log($"[Debug] position set - hand {session.Hand.Count}, " +
                  $"top {session.Discard.DisplayName}, colour {session.ActiveColor}");

        var tutor = UnityEngine.Object.FindFirstObjectByType<TutorService>();

        if (tutor == null)
        {
            Debug.LogWarning("[Debug] No TutorService in the scene. The session is filled but " +
                             "nothing will be evaluated.");
            return;
        }

        tutor.Evaluate();
    }

    // ---- Rule tests -----------------------------------------------------

    [MenuItem(Menu + "Run Rule Tests", priority = 20)]
    public static void RunRuleTests()
    {
        var rules = new StandardUnoRules(null);
        var cases = BuildCases();
        var report = new StringBuilder();
        int passed = 0;

        for (int i = 0; i < cases.Length; i++)
        {
            RuleCase c = cases[i];
            PlayCheck check = rules.Check(c.Card, c.Hand, c.Top, c.ActiveColor);

            bool ok = check.Legal == c.ExpectedLegal && check.Reason == c.ExpectedReason;

            if (ok)
                passed++;

            report.AppendLine($"[Rules] {(ok ? "PASS" : "FAIL")} {i + 1:00} " +
                              $"{c.Name} -> {check}");

            if (!ok)
            {
                report.AppendLine($"        expected: {(c.ExpectedLegal ? "playable" : "blocked")}" +
                                  $"/{c.ExpectedReason}");
            }
        }

        string summary = $"[Rules] {passed}/{cases.Length} passed";
        report.AppendLine(summary);

        if (passed == cases.Length)
            Debug.Log(report.ToString());
        else
            Debug.LogError(report.ToString());
    }

    [MenuItem(Menu + "Run Hand Scan Tests", priority = 21)]
    public static void RunHandScanTests()
    {
        var fixture = new GameObject("Hand Scan Test");
        try
        {
            var session = fixture.AddComponent<GameSessionState>();
            CardEntry[] Cards(params string[] labels) =>
                System.Array.ConvertAll(labels, label => CardEntry.FromLabel(label, .9f, null));
            int previousCount = 0;
            bool Apply(IReadOnlyList<CardEntry> cards, out int drew)
            {
                bool changed = session.TryApplyLiveHandScan(cards, previousCount, null, out drew);
                if (cards != null) previousCount = cards.Count;
                return changed;
            }
            int passed = 0;
            void Expect(bool valid, string description)
            {
                if (!valid) throw new System.InvalidOperationException(description);
                passed++;
                Debug.Log("[HandScanTests] PASS " + description);
            }

            void SetPosition(string top, params string[] hand)
            {
                if (!session.TrySave(ScanTarget.Hand, Cards(hand), null, out var error) ||
                    !session.TrySave(ScanTarget.Discard, Cards(top), null, out error))
                    throw new System.InvalidOperationException(error);
                previousCount = session.Hand.Count;
            }

            var client = fixture.AddComponent<CardScanClient>();
            var scan = fixture.AddComponent<ScanPanel>();
            scan.session = session;
            scan.client = client;
            client.capture = fixture.AddComponent<FrameCapture>();
            const System.Reflection.BindingFlags Hidden =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(CardScanClient).GetField("view", Hidden).SetValue(client, scan);
            typeof(CardScanClient).GetField("source", Hidden).SetValue(client, new HandScanSourceProbe());
            typeof(CardScanClient).GetMethod("SetState", Hidden).Invoke(client, new object[] { ScanState.Reviewing });
            typeof(CardScanClient).GetProperty("ActiveTarget").SetValue(client, ScanTarget.Hand);
            client.Cards.AddRange(Cards("Red 2"));
            Expect(!session.HasHand && !client.LiveTracking && client.Cards.Count == 1,
                "The main manual path leaves recognised cards in review");
            Expect(client.ToggleLive() && client.LiveTracking && client.State == ScanState.Scanning &&
                client.ActiveTarget == ScanTarget.Hand, "Start Live runs Scan Hand directly");
            client.Confirm();
            Expect(!session.HasHand && !client.TryRescan(), "Manual confirmation and rescans do not apply during Live");
            client.StopLive();
            Expect(!client.LiveTracking && client.State == ScanState.Reviewing && client.Cards[0].DisplayName == "Red 2",
                "Stopping Live restores the pending manual review");
            typeof(ScanPanel).GetMethod("OnConfirm", Hidden).Invoke(scan, null);
            Expect(session.HasHand && session.Hand[0].DisplayName == "Red 2" && client.State == ScanState.Confirmed,
                "Manual Confirm still saves the reviewed hand");

            var unconfirmed = new GameObject("Live Initial Hand Probe");
            try
            {
                var liveSession = unconfirmed.AddComponent<GameSessionState>();
                scan.session = liveSession;
                Expect(client.ToggleLive(), "Live can start with an unconfirmed hand");
                var complete = typeof(CardScanClient).GetMethod("CompleteLiveRound", Hidden);
                complete.Invoke(client, new object[] { new List<CardEntry>(Cards("Yellow 7", "Blue 3")), true });
                Expect(liveSession.HasHand && liveSession.Hand.Count == 2 && client.LiveCards.Count == 2,
                    "The first complete Live round publishes and seeds its hand without Confirm");
                complete.Invoke(client, new object[] { new List<CardEntry>(Cards("Blue 3")), true });
                Expect(client.LiveCards.Count == 1 && liveSession.Hand.Count == 2,
                    "The Live fan updates on the first miss while inventory waits for proof");
                client.StopLive();
            }
            finally
            {
                Object.DestroyImmediate(unconfirmed);
                scan.session = session;
            }

            SetPosition("Yellow 2", "Yellow 7", "Blue 3");
            string existing = session.Hand[0].id;
            Expect(Apply(Cards("Blue 3", "Yellow 7", "Blue 3"), out int drew) &&
                drew == 1 && session.Hand.Count == 3 && session.Hand[0].id == existing,
                "A duplicate draw adds one card and retains existing IDs");
            Expect(!Apply(Cards("Blue 3", "Yellow 7", "Blue 3"), out _) &&
                session.Hand.Count == 3, "Seeing the same cards again does not draw them again");
            var bluePair = Cards("Blue 3", "Blue 3");
            Expect(!Apply(bluePair, out _) &&
                session.Discard.value == "2" && session.Hand.Count == 3,
                "The first missed round cannot play a card");
            Apply(Cards("Yellow 7", "Blue 3", "Blue 3"), out _);
            Expect(!Apply(bluePair, out _), "Reappearance breaks the streak");
            Expect(Apply(bluePair, out drew) && drew == 0 &&
                session.Hand.Count == 2 && session.Discard.id == existing && session.LastPlayed == session.Discard &&
                session.ActiveColor == "Yellow", "The second legal miss moves exactly one card to the discard");

            SetPosition("Yellow 2", "Green 7", "Blue 3");
            var onlyBlue = Cards("Blue 3");
            Expect(!Apply(Cards("Green 7", "Yellow 9"), out _) &&
                session.Hand[1].DisplayName == "Blue 3", "A same-size label replacement is not a draw or play");
            Apply(onlyBlue, out _);
            Expect(!Apply(onlyBlue, out _) && session.Hand.Count == 2 &&
                session.Discard.value == "2", "Illegal disappearances leave the hand and discard intact");

            SetPosition("Yellow 2", "Yellow 7");
            var empty = Cards();
            Apply(empty, out _);
            Apply(null, out _);
            Expect(!Apply(empty, out _) && session.Hand.Count == 1,
                "An interrupted scan clears missing-round evidence");
            Expect(Apply(empty, out _) && session.Hand.Count == 0 &&
                session.Discard.value == "7", "Two complete empty rounds can play the final legal card");

            SetPosition("Yellow 2", "Wild", "Blue 3");
            Apply(onlyBlue, out _);
            Expect(!Apply(onlyBlue, out _) && session.WaitingForWildDiscard &&
                session.Discard.color == "Yellow" && session.Hand.Count == 2, "Wild waits for Scan Discard");
            Expect(!session.TrySave(ScanTarget.Discard, Cards("Wild"), null, out _) &&
                session.Hand.Count == 2, "Confirm still requires a valid Wild colour");
            Expect(session.TrySave(ScanTarget.Discard, Cards("Wild"), "Red", out _) &&
                session.ActiveColor == "Red" && session.Hand.Count == 1 && session.LastPlayed == session.Discard,
                "Confirming the Wild sets its colour and removes the identified card");

            var overlay = typeof(CardScanClient).Assembly.GetType("HandScanOverlay", true);
            var frameType = overlay.GetNestedType("Frame", System.Reflection.BindingFlags.NonPublic);
            var frame = System.Activator.CreateInstance(frameType, null, Pose.identity,
                new Pose(new Vector3(0, 0, .6f), Quaternion.identity), 0,
                new Vector2(800, 800), new Vector2(320, 240), new HandCropGeometry.Crop(0, 0, 640, 480),
                new Pose(new Vector3(-.032f, 0, .074f), Quaternion.identity), 0f);
            var project = overlay.GetMethod("TryProject",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var args = new object[] { frame, new Vector2(400, 200), Vector3.zero };
            Expect((bool)project.Invoke(null, args) &&
                Vector3.Distance((Vector3)args[2], new Vector3(.0206f, -.0263f, 0)) < .0001f,
                "Pixel projection follows the capture lens offset, axes and palm depth");
            Debug.Log($"[HandScanTests] {passed}/{passed} passed");
        }
        finally
        {
            Object.DestroyImmediate(fixture);
        }
    }

    sealed class HandScanSourceProbe : ICardScanSource
    {
        public string DisplayName => "Editor hand scan probe";
        public bool IsAvailable => true;
        public System.Collections.IEnumerator Scan(ScanFrame frame, System.Action<CardScanResult> success,
            System.Action<string> failure) { yield break; }
    }

    /// <summary>
    /// The same ten positions written down in the P0 plan. Kept here rather than in a test
    /// assembly so the project does not need an asmdef split, which would break the assembly name
    /// recorded in the scene and prefab files.
    /// </summary>
    static RuleCase[] BuildCases()
    {
        return new[]
        {
            new RuleCase
            {
                Name = "red 7 vs red 3",
                Card = MakeCard("Red", "7"),
                Hand = new[] { MakeCard("Red", "7") },
                Top = MakeCard("Red", "3"),
                ActiveColor = "Red",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.SameColor
            },
            new RuleCase
            {
                Name = "blue 7 vs red 3",
                Card = MakeCard("Blue", "7"),
                Hand = new[] { MakeCard("Blue", "7") },
                Top = MakeCard("Red", "3"),
                ActiveColor = "Red",
                ExpectedLegal = false,
                ExpectedReason = PlayReason.NoMatch
            },
            new RuleCase
            {
                Name = "red 7 vs blue 7",
                Card = MakeCard("Red", "7"),
                Hand = new[] { MakeCard("Red", "7") },
                Top = MakeCard("Blue", "7"),
                ActiveColor = "Blue",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.SameValue
            },
            new RuleCase
            {
                Name = "red skip vs blue skip",
                Card = MakeCard("Red", "Skip"),
                Hand = new[] { MakeCard("Red", "Skip") },
                Top = MakeCard("Blue", "Skip"),
                ActiveColor = "Blue",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.SameValue
            },
            new RuleCase
            {
                Name = "green skip vs green 3",
                Card = MakeCard("Green", "Skip"),
                Hand = new[] { MakeCard("Green", "Skip") },
                Top = MakeCard("Green", "3"),
                ActiveColor = "Green",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.SameColor
            },
            new RuleCase
            {
                Name = "wild vs red 3",
                Card = MakeCard("", "Wild"),
                Hand = new[] { MakeCard("", "Wild") },
                Top = MakeCard("Red", "3"),
                ActiveColor = "Red",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.WildCard
            },
            new RuleCase
            {
                Name = "+4 vs red 3, red still held",
                Card = MakeCard("Wild", "Draw 4"),
                Hand = new[] { MakeCard("Wild", "Draw 4"), MakeCard("Red", "9") },
                Top = MakeCard("Red", "3"),
                ActiveColor = "Red",
                ExpectedLegal = false,
                ExpectedReason = PlayReason.WildDrawFourBlocked
            },
            new RuleCase
            {
                Name = "+4 vs red 3, no red held",
                Card = MakeCard("Wild", "Draw 4"),
                Hand = new[] { MakeCard("Wild", "Draw 4"), MakeCard("Blue", "9") },
                Top = MakeCard("Red", "3"),
                ActiveColor = "Red",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.WildDrawFour
            },
            new RuleCase
            {
                Name = "blue 5 vs wild top, colour blue",
                Card = MakeCard("Blue", "5"),
                Hand = new[] { MakeCard("Blue", "5") },
                Top = MakeCard("", "Wild"),
                ActiveColor = "Blue",
                ExpectedLegal = true,
                ExpectedReason = PlayReason.SameColor
            },
            new RuleCase
            {
                Name = "red 5 vs wild top, colour blue",
                Card = MakeCard("Red", "5"),
                Hand = new[] { MakeCard("Red", "5") },
                Top = MakeCard("", "Wild"),
                ActiveColor = "Blue",
                ExpectedLegal = false,
                ExpectedReason = PlayReason.NoMatch
            }
        };
    }

    static ConfirmedCard MakeCard(string color, string value)
    {
        return new ConfirmedCard(CardEntry.FromUser(color, value));
    }

    sealed class RuleCase
    {
        public string Name;
        public ConfirmedCard Card;
        public ConfirmedCard[] Hand;
        public ConfirmedCard Top;
        public string ActiveColor;
        public bool ExpectedLegal;
        public PlayReason ExpectedReason;
    }
}
