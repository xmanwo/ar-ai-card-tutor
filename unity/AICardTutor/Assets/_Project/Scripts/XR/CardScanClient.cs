using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// Owns the scan state machine: when to look, how many frames to average over, and when a result
/// is allowed to become visible. Recognition itself is delegated to an <see cref="ICardScanSource"/>,
/// so the server path and an on-device path stay interchangeable.
///
/// A round looks like this:
///   Seeking   - only the frame difference runs. Nothing is uploaded.
///   Scanning  - one request every <see cref="requestInterval"/>; every reply is folded into a
///               track table instead of being shown.
///   Reviewing - the tracks satisfied the freeze rules and became the visible list. Nothing is
///               requested any more, so a manual edit can never be overwritten.
///   Failed    - the round ended with zero detections.
///   Error     - a request itself failed: no server, bad URL, timeout.
///
/// The panel is only re-rendered on state changes, which is what keeps a round from flickering:
/// intermediate detections never reach it. The rules are in the handover doc, section 2.
/// </summary>
public class CardScanClient : MonoBehaviour
{
    [Header("Wiring")]
    [Tooltip("Leave empty to find the FrameCapture component automatically.")]
    public FrameCapture capture;

    [Tooltip("Where recognition happens: HttpCardScanSource for the PC service, or the " +
             "on-device source. Leave empty to use a source on this same GameObject.")]
    public MonoBehaviour scanSource;

    [Tooltip("Optional result panel. Any component implementing IScanView.")]
    public MonoBehaviour viewBehaviour;

    public bool scanEnabled = true;

    [Header("Round timing")]
    [Tooltip("Seconds between requests while scanning. 300 ms is the default from the doc.")]
    public float requestInterval = 0.3f;

    [Tooltip("A round always runs at least this long, so the first, worst frame never decides.")]
    public float minScanSeconds = 1.5f;

    [Tooltip("A round never runs longer than this.")]
    public float maxScanSeconds = 8f;

    [Tooltip("Hard cap on requests per round, in case the network is slower than the timer.")]
    public int maxRequestsPerRound = 25;

    [Tooltip("Seconds before another rescan is accepted. Swallows the OpenXR button bounce.")]
    public float rescanCooldownSeconds = 1f;

    [Header("Freeze rules")]
    [Tooltip("How many recent requests must agree on the track count.")]
    public int stableWindow = 4;

    [Tooltip("A track must have been seen at least this many times.")]
    public int minTrackHits = 3;

    [Tooltip("Track association radius, as a fraction of the image diagonal. Centres only: the " +
             "same card produces boxes 20x apart in size, so IoU would shatter the track.")]
    public float trackMatchFraction = 0.08f;

    [Tooltip("Requests a track may be missing before it is dropped.")]
    public int trackExpiryMisses = 3;

    [Header("Wake on frame change")]
    [Tooltip("Leave Seeking when the picture changes. Turn off to start a round immediately.")]
    public bool wakeOnFrameChange = true;

    [Tooltip("Fraction of pixels that must change to wake the scanner. 1.5% by default.")]
    public float changedPixelFraction = 0.015f;

    [Tooltip("Seconds after a wake before another wake is allowed.")]
    public float wakeCooldownSeconds = 0.5f;

    [Tooltip("How often the frame difference is sampled. 10 Hz is plenty.")]
    public float sampleIntervalSeconds = 0.1f;

    [Header("Uncertain flags")]
    [Tooltip("Below this best confidence the card is shown as uncertain.")]
    public float uncertainConfidence = 0.45f;

    [Tooltip("Below this share of the votes the card is shown as uncertain.")]
    public float uncertainVoteShare = 0.6f;

    public ScanState State { get; private set; } = ScanState.Seeking;
    public ScanTarget ActiveTarget { get; private set; } = ScanTarget.Discard;
    public bool CanRescanCurrent => !LiveTracking && (view is not ScanPanel panel || panel.CanRescanCurrent);
    internal bool StartupDiscardPending => view is ScanPanel panel &&
        !LiveTracking && ShouldAutoStartDiscard(panel.automaticHandScan, State, ActiveTarget,
            resumeStartupDiscard ? 0 : roundVersion);
    public bool AutomaticHandRound { get; private set; }
    public bool RetainingHandDraft => AutomaticHandRound && handStateBeforeRound == ScanState.Reviewing;
    public bool CanFocusHand => capture != null && capture.handRoi != null &&
        capture.handRoi.CanFocusHand(capture.cameraManager);
    public List<CardEntry> Cards { get; } = new List<CardEntry>();
    public bool LiveTracking { get; private set; }
    public IReadOnlyList<CardEntry> LiveCards { get; private set; }
    List<string> liveDisplayOrder;
    public string LiveStatus { get; private set; }
    public GameSessionState LiveSession { get; private set; }
    public TutorService LiveTutor { get; private set; }
    public RuleSet liveRuleSet;
    public string LiveTableStatus { get; private set; }
    readonly LiveTableTracker tableTracker=new LiveTableTracker();
    HandScanOverlay tableOverlay;
    string lastTableDiagnostic;
    float nextTableDiagnosticAt;
    RuleSet defaultLiveRules;
    public bool CanToggleLive => LiveTracking ||
        (view is ScanPanel panel && panel.session != null && capture != null && source != null &&
         State != ScanState.Scanning && !IsBusy);

    /// <summary>Why the last request failed. Only meaningful in <see cref="ScanState.Error"/>.</summary>
    public string LastError { get; private set; }

    /// <summary>A short remark shown under the result, e.g. an unstable scan warning.</summary>
    public string Notice { get; private set; }

    public bool IsBusy { get; private set; }
    public float LastLatencyMs { get; private set; }
    public string LastNote { get; private set; }
    public int LastCapturedFrameId { get; private set; }

    /// <summary>Seconds the current round has been running. The panel ticks this while scanning.</summary>
    public float ScanElapsedSeconds =>
        State == ScanState.Scanning ? Time.unscaledTime - scanStartedAt : 0f;

    IScanView view;
    ICardScanSource source;
    FrameDiffWatcher watcher;
    Texture2D lastFrame;
    Texture2D retainedManualFrame;

    readonly List<Track> tracks = new List<Track>();
    readonly List<int> activeCountHistory = new List<int>();
    readonly Dictionary<string,List<int>> liveMultiplicityVotes=new Dictionary<string,List<int>>();
    readonly Dictionary<string,List<int>> liveAppearanceStreaks=new Dictionary<string,List<int>>();
    int lastLiveInventoryFrame=-1;
    float lastLiveInventoryAt=-999;
    string liveSyncSignature;
    int liveSyncReplies;
    List<CardEntry> liveSyncCards;
    public int LiveSyncCardCount=>liveSyncCards?.Count??0;
    public bool CanSyncLiveHand=>LiveTracking && liveSyncReplies>=GameSessionState.LiveConfirmationVotes &&
        liveSyncCards!=null && Time.unscaledTime-lastLiveInventoryAt<2f;

    float scanStartedAt;
    float lastRequestAt = -999f;
    float lastWakeAt = -999f;
    float lastRescanAt = -999f;
    int requestCount;
    int lastNewTrackRequest = -999;
    int nextTrackId = 1;
    int roundVersion;
    int emptyHandReplies;
    bool emptyFullFrameSeen;
    HandScanOverlay handOverlay;
    ScanState stateBeforeLive;
    ScanTarget targetBeforeLive;
    bool scanEnabledBeforeLive, resumeStartupDiscard;
    GameObject liveContext;
    ConfirmedCard seededManualDiscard;
    string noticeBeforeLive,errorBeforeLive;
    int liveReplies, liveFailures;
    float lastLiveReply, nextLiveRetry;
    readonly Dictionary<string, int> liveFocusReference = new Dictionary<string, int>();
    ScanState handStateBeforeRound;

    /// <summary>One physical card, followed across the frames of a round.</summary>
    class Track
    {
        public int id;
        public int hits;
        public int lastSeenRequest;
        public float cx;
        public float cy;
        public string bestLabel = "Unknown";
        public float bestConf = -1f;
        public float[] bestBbox;
        public CardEntry latestSample;
        public readonly Dictionary<string, int> votes = new Dictionary<string, int>();
        public readonly Dictionary<string, float> labelConfidence = new Dictionary<string, float>();
        public readonly Dictionary<string, float[]> labelBoxes = new Dictionary<string, float[]>();
        public readonly Dictionary<string, CardEntry> labelSamples = new Dictionary<string, CardEntry>();
        public readonly HashSet<string> duplicateLabels = new HashSet<string>();
    }

    void Awake()
    {
        if (capture == null)
            capture = FindFirstObjectByType<FrameCapture>();

        view = viewBehaviour as IScanView;

        // Dragging a GameObject onto a MonoBehaviour field picks the first MonoBehaviour on it,
        // which is usually the GraphicRaycaster rather than the view. Look one level deeper.
        if (view == null && viewBehaviour != null)
            view = viewBehaviour.GetComponent<IScanView>();

        if (viewBehaviour != null && view == null)
            Debug.LogError("[Scan] viewBehaviour has no component implementing IScanView.");

        if (scanSource != null)
            source = scanSource as ICardScanSource;

        if (source == null)
            source = GetComponent<ICardScanSource>();

        if (scanSource != null && source == null)
            Debug.LogError("[Scan] scanSource does not implement ICardScanSource.");
    }

    void Start()
    {
        var cameraManager = capture != null ? capture.cameraManager : null;

        if (cameraManager == null)
            cameraManager = FindFirstObjectByType<ARCameraManager>();

        watcher = new FrameDiffWatcher(cameraManager, sampleIntervalSeconds);

        Debug.Log($"[Scan] ready. capture={(capture != null ? capture.name : "NULL")}, " +
                  $"source={(source != null ? source.DisplayName : "NONE")}, " +
                  $"view={(view != null ? view.GetType().Name : "NONE")}, " +
                  $"wake={(wakeOnFrameChange ? "frame diff" : "off")}");

        Render();
    }

    void OnDestroy()
    {
        if (watcher != null)
            watcher.Dispose();
        if (liveContext != null)
        {if(Application.isPlaying)Destroy(liveContext);else DestroyImmediate(liveContext);}
        ReleaseManualFrame();
        if(defaultLiveRules!=null){if(Application.isPlaying)Destroy(defaultLiveRules);else DestroyImmediate(defaultLiveRules);}
    }

    void Update()
    {
        if (!scanEnabled || capture == null || source == null)
            return;

        if (LiveTracking)
        {
            if (!IsBusy && Time.unscaledTime >= nextLiveRetry)
            {
                if (State != ScanState.Scanning) BeginRound();
                TickScanning();
            }
            return;
        }

        switch (State)
        {
            case ScanState.Seeking:
            case ScanState.Failed:
                if (StartupDiscardPending && watcher != null && watcher.TrySample(out _))
                {
                    Debug.Log("[Scan] camera ready: starting the initial discard round");
                    BeginRound();
                }
                else if (view is not ScanPanel)
                    TickWake();
                break;

            case ScanState.Scanning:
                TickScanning();
                break;

            // Reviewing and Confirmed are frozen. Only Rescan may leave them, otherwise a result
            // the user is reading (or editing) would be replaced under their hands.
        }
    }

    internal static bool ShouldAutoStartDiscard(bool automatic, ScanState state, ScanTarget target, int version)
        => automatic && state == ScanState.Seeking && target == ScanTarget.Discard && version == 0;

    // ------------------------------------------------------------------ L0 wake

    void TickWake()
    {
        if (!wakeOnFrameChange)
        {
            // Without the frame difference a round restarts as soon as it ends. Keep the same
            // cooldown, otherwise a failing camera would spin rounds back to back.
            if (Time.unscaledTime - lastWakeAt < wakeCooldownSeconds)
                return;

            lastWakeAt = Time.unscaledTime;
            BeginRound();
            return;
        }

        if (watcher == null || !watcher.IsAvailable)
            return;

        if (Time.unscaledTime - lastWakeAt < wakeCooldownSeconds)
            return;

        if (!watcher.TrySample(out float changedFraction))
            return;

        if (changedFraction < changedPixelFraction)
            return;

        Debug.Log($"[Scan] woke: {changedFraction:P1} of the picture changed");
        lastWakeAt = Time.unscaledTime;
        BeginRound();
    }

    // ------------------------------------------------------------------ L1 loop

    void TickScanning()
    {
        if (IsBusy)
            return;

        if (AutomaticHandRound && !CanFocusHand)
        {
            CancelAutomaticHandRound();
            return;
        }

        // Camera unavailability must also end a round, even when no frame was captured.
        if (Time.unscaledTime - scanStartedAt >= maxScanSeconds || requestCount >= maxRequestsPerRound)
        {
            Freeze(unstable: true);
            LogRound();
            return;
        }

        if (Time.unscaledTime - lastRequestAt < requestInterval)
            return;

        StartCoroutine(ScanOneFrame());
    }

    IEnumerator ScanOneFrame()
    {
        IsBusy = true;
        lastRequestAt = Time.unscaledTime;

        int version = roundVersion;
        ScanTarget target = view is ScanPanel ? ActiveTarget : ScanTarget.Hand;
        if (!capture.CaptureForScan(target))
        {
            // The camera has not produced an image yet. Not a request, just wait for the next tick.
            if (LiveTracking) ReportLiveTable("camera-frame-unavailable", LastCapturedFrameId, 0, false);
            IsBusy = false;
            yield break;
        }

        var frame = new ScanFrame
        {
            frameId = capture.LastFrameId,
            texture = capture.LastTexture,
            jpeg = capture.LastJpeg,
            target = target,
            crop = capture.LastScanCrop,
            fullWidth = capture.LastTexture.width,
            fullHeight = capture.LastTexture.height,
            cropped = capture.LastScanCropped
        };
        if(LiveTracking && frame.cropped)frame.sceneJpeg=capture.LastSceneJpeg;
        LastCapturedFrameId = frame.frameId;
        HandScanOverlay.Frame tableFrame = default, handFrame = default;
        DisplayImageMotion.Image handOverlayImage = null;
        if (LiveTracking && frame.cropped && capture.handRoi != null)
        {
            var roi = capture.handRoi;
            tableFrame = roi.GetOverlayFrame(capture.cameraManager, frame.crop, frame.fullWidth, frame.fullHeight,
                frame.frameId, capture.LastCapturedAt);
            if (tableFrame.Calibrated && roi.TryGetDisplayDepth(out float handDepth))
            {
                handFrame = tableFrame.AtDepth(handDepth);
                if (handOverlay == null) handOverlay = gameObject.AddComponent<HandScanOverlay>();
                handOverlay.Configure(capture.cameraManager, roi);
                handOverlayImage = DisplayImageMotion.Snapshot(frame.texture);
            }
        }

        requestCount++;

        CardScanResult result = default;
        bool succeeded = false;
        string failure = null;

        try
        {
            yield return source.Scan(
                frame,
                value => { result = value; succeeded = true; },
                error => { failure = error; });
        }
        finally
        {
            // A source that throws must not leave the loop stuck for the rest of the session.
            IsBusy = false;
        }

        if (version != roundVersion)
            yield break;

        if (AutomaticHandRound && !CanFocusHand)
        {
            CancelAutomaticHandRound();
            yield break;
        }

        if (!succeeded || result.frameId != frame.frameId)
        {
            LastError = failure ?? (succeeded ? "Recognition frame ID mismatch." : "Unknown error");
            if (LiveTracking)
            {
                ReportLiveTable("request-failed", frame.frameId, 0, false, LastError);
                InterruptLive();
                yield break;
            }
            if (RestoreHandDraft()) yield break;
            SetState(ScanState.Error);
            Render();
            yield break;
        }

        LastLatencyMs = result.latencyMs;
        LastNote = result.note;
        if (LiveTracking)
        {
            liveReplies++;
            lastLiveReply = Time.unscaledTime;
            liveFailures = 0;
        }
        if(LiveTracking && !frame.cropped)
        {
            // Full-frame recovery may locate the holding hand, but cannot enroll table cards
            // into it or interpret loss while the hand zone is unavailable.
            if(capture.handRoi!=null)capture.handRoi.RecordResult(result.cards);
            tableTracker.PauseEvidence();
            LiveSession.TryApplyLiveTop(null, null);
            LiveSession.BreakLiveVerification();liveAppearanceStreaks.Clear();ResetLiveSync();
            LiveTableStatus = new TextRef("scan.liveNeedZone").Resolve();
            ReportLiveTable("hand-zone-unavailable", frame.frameId, 0, false, capture.LastCropNote);
            LiveStatus=LiveTableStatus;Render();yield break;
        }
        var handCards=LiveTracking ? LiveSceneZones.HandOnly(result.cards,frame.crop) : result.cards;

        int detected = handCards != null ? handCards.Count : 0;
        if (LiveTracking)
        {
            if (detected == 0)
            {
                emptyHandReplies++;
                emptyFullFrameSeen |= !frame.cropped;
            }
            else
            {
                emptyHandReplies = 0;
                emptyFullFrameSeen = false;
            }
        }
        if (handFrame.Calibrated) handOverlay.ShowFrame(handFrame, result.cards, handOverlayImage);
        if (LiveTracking) ObserveLiveTable(result, handCards, tableFrame);
        if (target == ScanTarget.Hand && capture.handRoi != null)
            capture.handRoi.RecordResult(handCards,LiveTracking && LiveSession.HasHand && LiveSession.Hand.Count<=1);
        ApplyDetections(handCards, capture.LastTexture);
        if(LiveTracking)
        {
            ObserveLiveInventory(handCards,frame.frameId);
            Render();
        }

        if (TryFreeze(detected))
            LogRound();
    }

    // ------------------------------------------------------------------ tracks

    void ApplyDetections(List<CardEntry> cards, Texture2D frame)
    {
        if(LiveTracking)
        {
            // Two tracks collected at different times are not proof of two physical copies.
            var counts=new Dictionary<string,int>();
            if(cards!=null)foreach(var card in cards)
            {
                if(card==null)continue;string key=UnoCardKey.For(card.color,card.value);if(key==null)continue;
                counts.TryGetValue(key,out int n);counts[key]=n+1;
            }
            foreach(var pair in counts)
            {
                if(!liveMultiplicityVotes.TryGetValue(pair.Key,out var votes))
                {votes=new List<int>();liveMultiplicityVotes[pair.Key]=votes;}
                while(votes.Count<pair.Value)votes.Add(0);
                for(int i=0;i<pair.Value;i++)votes[i]++;
            }
        }
        float diagonal = frame != null
            ? Mathf.Sqrt(frame.width * frame.width + frame.height * frame.height)
            : 1000f;

        float matchRadius = diagonal * trackMatchFraction;

        if (cards != null)
        {
            var valid = new List<CardEntry>();
            foreach (var card in cards)
            {
                if (card != null && card.bbox != null && card.bbox.Length >= 4)
                    valid.Add(card);
            }
            var points = new CornerTrackMatcher.Point[valid.Count];
            for (int i = 0; i < valid.Count; i++)
                points[i] = new CornerTrackMatcher.Point(
                    (valid[i].bbox[0] + valid[i].bbox[2]) * 0.5f,
                    (valid[i].bbox[1] + valid[i].bbox[3]) * 0.5f);
            var previous = new CornerTrackMatcher.Point[tracks.Count];
            for (int i = 0; i < tracks.Count; i++)
                previous[i] = new CornerTrackMatcher.Point(tracks[i].cx, tracks[i].cy);
            int[] matches = CornerTrackMatcher.Match(points, previous, matchRadius);

            for (int i = 0; i < valid.Count; i++)
            {
                CardEntry card = valid[i];

                float cx = (card.bbox[0] + card.bbox[2]) * 0.5f;
                float cy = (card.bbox[1] + card.bbox[3]) * 0.5f;

                Track track = matches[i] >= 0 ? tracks[matches[i]] : null;

                if (track == null)
                {
                    track = new Track { id = nextTrackId++ };
                    tracks.Add(track);
                    lastNewTrackRequest = requestCount;
                }

                track.hits++;
                track.lastSeenRequest = requestCount;
                track.cx = cx;
                track.cy = cy;
                if(LiveTracking)track.latestSample=CardEntry.Snapshot(card);

                string label = card.DisplayName;
                track.votes.TryGetValue(label, out int votes);
                track.votes[label] = votes + 1;
                if (!track.labelConfidence.TryGetValue(label, out float score) || card.confidence > score)
                {
                    track.labelConfidence[label] = card.confidence;
                    track.labelBoxes[label] = card.bbox;
                    track.labelSamples[label]=CardEntry.Snapshot(card);
                }
                if(card.duplicateSuspect)track.duplicateLabels.Add(label);

                // Keep the best frame, not the latest: the last frame of a round is usually the
                // one with a hand across it.
                if (card.confidence > track.bestConf)
                {
                    track.bestConf = card.confidence;
                    track.bestLabel = label;
                    track.bestBbox = card.bbox;
                }
            }
        }

        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            if (requestCount - tracks[i].lastSeenRequest >= trackExpiryMisses)
                tracks.RemoveAt(i);
        }

        // Once the Live inventory is verified, unrelated extra boxes must not keep
        // changing its stability count (e.g. the second index of the front Red 3).
        activeCountHistory.Add(LiveTracking && LiveSession!=null && LiveSession.HasHand
            ? RetainedLivePresenceCount() : tracks.Count);

        if (activeCountHistory.Count > stableWindow)
            activeCountHistory.RemoveAt(0);
    }

    // ------------------------------------------------------------------ freeze

    bool TryFreeze(int lastDetected)
    {
        float elapsed = Time.unscaledTime - scanStartedAt;
        bool timedOut = elapsed >= maxScanSeconds || requestCount >= maxRequestsPerRound;

        if (timedOut)
        {
            Debug.Log($"[Scan] round timed out after {requestCount} requests / {elapsed:F1}s");
            Freeze(unstable: true);
            return true;
        }

        bool stableEmptyHand = LiveTracking &&
            LiveSession!=null && LiveSession.HasHand && tracks.Count == 0 && emptyHandReplies >= stableWindow;
        if (lastDetected < 1 && !stableEmptyHand)
            return false;

        if (elapsed < minScanSeconds)
            return false;                                 // F4

        if (activeCountHistory.Count < stableWindow)
            return false;                                 // F1 needs a full window

        if (!AllSame(activeCountHistory))
            return false;                                 // F1

        if ((!LiveTracking || LiveSession==null || !LiveSession.HasHand) &&
            requestCount - lastNewTrackRequest < stableWindow)
            return false;                                 // F2: something new just appeared

        if (!AllTracksMature())
            return false;                                 // F3

        Freeze(unstable: false);
        return true;
    }

    static bool AllSame(List<int> values)
    {
        for (int i = 1; i < values.Count; i++)
        {
            if (values[i] != values[0])
                return false;
        }

        return true;
    }

    bool AllTracksMature()
    {
        // Three replies establish a face, not a new identity for every scan round.
        // Existing Live cards are retained; draw admission checks the new face's votes.
        if(LiveTracking && LiveSession!=null && LiveSession.HasHand)
        {
            // A missing retained card must keep the fast two-round play path. Only an
            // eligible addition with every retained card present waits for its own three replies.
            if(RetainedLivePresenceCount()<LiveSession.Hand.Count)return true;
            var remaining=new Dictionary<string,int>();
            foreach(var held in LiveSession.Hand)
            {string key=UnoCardKey.For(held.color,held.value);remaining.TryGetValue(key,out int n);remaining[key]=n+1;}
            var visible=BuildResultCards();
            foreach(var card in visible)
            {
                string key=UnoCardKey.For(card.color,card.value);
                if(key!=null && remaining.TryGetValue(key,out int n) && n>0){remaining[key]=n-1;continue;}
                if(!card.uncertain && !LiveDrawGeometry.SuspiciousAddition(card,visible) &&
                    card.matchingObservations<GameSessionState.LiveConfirmationVotes)return false;
            }
            return true;
        }
        foreach (var track in tracks)
        {
            if (track.hits < minTrackHits)
                return false;
            if (LiveTracking)
            {
                string label = WinningLabel(track,out int votes,out int total);
                float confidence = track.labelConfidence.TryGetValue(label,out float score) ? score : track.bestConf;
                if (votes < GameSessionState.LiveConfirmationVotes || total == 0 ||
                    (float)votes/total < uncertainVoteShare || confidence < uncertainConfidence)
                    return false;
            }
        }

        return true;
    }

    int RetainedLivePresenceCount()
    {
        var remaining=new Dictionary<string,int>();
        foreach(var card in LiveSession.Hand)
        {
            string key=UnoCardKey.For(card.color,card.value);
            if(key==null)continue;remaining.TryGetValue(key,out int n);remaining[key]=n+1;
        }
        int present=0;
        foreach(var track in tracks)
        {
            var card=CardEntry.FromLabel(WinningLabel(track,out _,out _),track.bestConf,null);
            string key=UnoCardKey.For(card.color,card.value);
            if(key!=null && remaining.TryGetValue(key,out int n) && n>0)
            {present++;remaining[key]=n-1;}
        }
        return present;
    }

    void Freeze(bool unstable)
    {
        // The frame difference was not sampled during the round, so its baseline is now several
        // seconds old. Without this reset a failed round would immediately wake itself again.
        if (watcher != null)
            watcher.Reset();

        var frozen = BuildResultCards();
        if (LiveTracking)
        {
            if (liveReplies == 0 || Time.unscaledTime - lastLiveReply > 3f)
                InterruptLive();
            else
                CompleteLiveRound(frozen, !unstable);
            return;
        }

        if (frozen.Count == 0)
        {
            if (RestoreHandDraft()) return;
            Notice = null;
            SetState(ScanState.Failed);
            Render();
            return;
        }

        Cards.Clear();
        Cards.AddRange(frozen);
        ReleaseManualFrame();
        lastFrame = capture != null ? capture.LastTexture : null;
        Notice = unstable ? "Stopped early - the picture never settled." : null;

        SetState(ScanState.Reviewing);
        Render();
    }

    List<CardEntry> BuildResultCards()
    {
        var result = new List<CardEntry>(tracks.Count);

        foreach (var track in tracks)
        {
            string label = WinningLabel(track,out int bestVotes,out int totalVotes);

            float share = totalVotes > 0 ? (float)bestVotes / totalVotes : 0f;

            float confidence = track.labelConfidence.TryGetValue(label, out float score) ? score : track.bestConf;
            float[] box = track.labelBoxes.TryGetValue(label, out float[] bestBox) ? bestBox : track.bestBbox;
            var entry = CardEntry.FromLabel(label, confidence, box);
            entry.uncertain = confidence < uncertainConfidence || share < uncertainVoteShare;
            entry.matchingObservations = bestVotes;
            entry.liveCardId="live-track-"+track.id;
            if(track.labelSamples.TryGetValue(label,out var sample))
            {
                var saved=CardEntry.Snapshot(sample);entry.cardBounds=saved.cardBounds;entry.cardQuad=saved.cardQuad;
                entry.ownershipConfidence=saved.ownershipConfidence;entry.duplicateSuspect=saved.duplicateSuspect;
            }
            entry.duplicateSuspect|=track.duplicateLabels.Contains(label);
            if(LiveTracking && track.latestSample!=null)
            {
                // Face/confidence voting keeps its best observation, but geometry must
                // follow the latest sample, not a mixture of high-score past frames.
                var latest=track.latestSample;
                entry.bbox=latest.bbox;entry.cardBounds=latest.cardBounds;entry.cardQuad=latest.cardQuad;
                entry.ownershipConfidence=latest.ownershipConfidence;
            }
            result.Add(entry);
        }

        // Left to right, so the list reads the same way every time.
        result.Sort((a, b) => CenterX(a).CompareTo(CenterX(b)));
        if(LiveTracking)
        {
            var ordinals=new Dictionary<string,int>();
            for(int i=0;i<result.Count;i++)
            {
                var card=result[i];string key=UnoCardKey.For(card.color,card.value);if(key==null)continue;
                ordinals.TryGetValue(key,out int ordinal);ordinals[key]=ordinal+1;
                int votes=liveMultiplicityVotes.TryGetValue(key,out var support) && ordinal<support.Count ? support[ordinal] : 0;
                if(votes==0){result.RemoveAt(i--);continue;}
                card.matchingObservations=Mathf.Min(card.matchingObservations,votes);
                card.uncertain|=card.matchingObservations<GameSessionState.LiveConfirmationVotes;
            }
        }
        return result;
    }

    static string WinningLabel(Track track,out int bestVotes,out int totalVotes)
    {
        string label=track.bestLabel;bestVotes=totalVotes=0;float bestConfidence=-1;
        foreach (var vote in track.votes)
        {
            totalVotes+=vote.Value;
            float confidence=track.labelConfidence.TryGetValue(vote.Key,out float score) ? score : -1;
            if (vote.Value>bestVotes || vote.Value==bestVotes && confidence>bestConfidence)
            {label=vote.Key;bestVotes=vote.Value;bestConfidence=confidence;}
        }
        return label;
    }

    static float CenterX(CardEntry card)
    {
        if (card.bbox == null || card.bbox.Length < 4)
            return float.MaxValue;

        return (card.bbox[0] + card.bbox[2]) * 0.5f;
    }

    public bool ToggleLive()
    {
        if (LiveTracking)
        {
            StopLive();
            return true;
        }
        if (!CanToggleLive || view is not ScanPanel panel) return false;

        stateBeforeLive = State;
        targetBeforeLive = ActiveTarget;
        scanEnabledBeforeLive = scanEnabled;
        resumeStartupDiscard = StartupDiscardPending;
        noticeBeforeLive=Notice;errorBeforeLive=LastError;
        if(lastFrame!=null && lastFrame!=retainedManualFrame)
        {
            ReleaseManualFrame();retainedManualFrame=Instantiate(lastFrame);
            lastFrame=retainedManualFrame;
        }
        PrepareLiveContext(panel);
        LiveTracking = scanEnabled = true;
        ActiveTarget = ScanTarget.Hand;
        RefreshLiveCards();
        LiveStatus = new TextRef("scan.liveSearching").Resolve();
        LiveTableStatus = null;
        lastTableDiagnostic = null;
        liveFailures = 0;
        nextLiveRetry = 0f;
        liveFocusReference.Clear();
        LiveSession.BeginLiveHand();LiveTutor.Evaluate();
        liveAppearanceStreaks.Clear();lastLiveInventoryAt=-999;
        ResetLiveSync();
        if (capture.handRoi != null) capture.handRoi.SetLive(true);
        BeginRound();
        Render();
        return true;
    }

    void PrepareLiveContext(ScanPanel panel)
    {
        if(liveContext==null)
        {
            liveContext=new GameObject("Live session (independent)");liveContext.SetActive(false);
            liveContext.transform.SetParent(transform,false);liveContext.hideFlags=HideFlags.DontSave;
            LiveSession=liveContext.AddComponent<GameSessionState>();
            LiveTutor=liveContext.AddComponent<TutorService>();LiveTutor.session=LiveSession;
            var chosen=liveRuleSet!=null ? liveRuleSet : panel.tutor!=null ? panel.tutor.ruleSet : null;
            if(chosen==null){defaultLiveRules=ScriptableObject.CreateInstance<RuleSet>();chosen=defaultLiveRules;chosen.hideFlags=HideFlags.DontSave;}
            LiveTutor.ruleSet=chosen;LiveTutor.logEvaluations=false;LiveSession.ConfigureLiveRules(chosen);
            LiveSession.SeedLiveDiscard(panel.session);seededManualDiscard=panel.session.Discard;
        }
        else if(seededManualDiscard!=panel.session.Discard)
        {
            // An explicit new manual discard scan supplies table input; the two hands stay separate.
            LiveSession.SeedLiveDiscard(panel.session);seededManualDiscard=panel.session.Discard;
        }
        liveContext.SetActive(true);
    }

    void ReleaseManualFrame()
    {
        if(retainedManualFrame==null)return;
        if(Application.isPlaying)Destroy(retainedManualFrame);else DestroyImmediate(retainedManualFrame);
        retainedManualFrame=null;
    }

    public void StopLive()
    {
        if (!LiveTracking) return;
        roundVersion++;
        LiveTracking = false;
        scanEnabled = scanEnabledBeforeLive;
        ActiveTarget = targetBeforeLive;
        if (capture != null && capture.handRoi != null) capture.handRoi.SetLive(false);
        if (handOverlay != null) handOverlay.Hide();
        if(LiveSession!=null)LiveSession.BreakLiveVerification();
        liveAppearanceStreaks.Clear();
        ResetLiveSync();
        if(tableOverlay!=null)tableOverlay.Hide();
        if(liveContext!=null)liveContext.SetActive(false);
        LiveCards = null;
        LiveStatus = null;
        LastError=errorBeforeLive;Notice=noticeBeforeLive;
        SetState(stateBeforeLive);
        Render();
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) StopLive();
    }

    void CompleteLiveRound(List<CardEntry> result, bool stable)
    {
        // Inventory has already consumed each unique HTTP reply exactly once. Ending a
        // scan round must never count its final reply again toward a three-reply change.
        RefreshLiveCards(result);
        Debug.Log($"[LiveScan] stable={stable} observed={result.Count} held={LiveSession.Hand.Count} " +
            $"decision={LiveSession.LiveNoticeKey} played={LiveSession.LastPlayed?.DisplayName ?? "none"} {LiveSession.LiveDecisionDetail}");
        UpdateLiveFocus(result, stable);
        SetState(ScanState.Confirmed);
        Render();
    }

    static IReadOnlyList<CardEntry> SavedLiveCards(GameSessionState session,IReadOnlyList<CardEntry> visualOrder=null)
    {
        var remaining=new List<ConfirmedCard>(session.Hand);var result=new List<CardEntry>(remaining.Count);
        if(visualOrder!=null)foreach(var seen in visualOrder)
        {
            int i=remaining.FindIndex(c=>GameSessionState.SameFace(c.color,c.value,seen.color,seen.value));
            if(i<0)continue;var held=remaining[i];remaining.RemoveAt(i);
            result.Add(new CardEntry{color=held.color,value=held.value,source=held.source,confidence=held.confidence,
                uncertain=held.uncertain,matchingObservations=GameSessionState.LiveConfirmationVotes,liveCardId=held.id,bbox=seen.bbox==null?null:(float[])seen.bbox.Clone()});
        }
        foreach(var held in remaining)result.Add(new CardEntry{color=held.color,value=held.value,source=held.source,confidence=held.confidence,
            uncertain=held.uncertain,matchingObservations=GameSessionState.LiveConfirmationVotes,liveCardId=held.id});
        return result.AsReadOnly();
    }

    void RefreshLiveCards(IReadOnlyList<CardEntry> visualOrder = null, List<CardEntry> observations = null)
    {
        if (!LiveSession.HasHand)
        {
            liveDisplayOrder = null;
            LiveCards = null;
            return;
        }

        var cards = SavedLiveCards(LiveSession, visualOrder);
        if (cards.Count == 0) liveDisplayOrder = null;
        // Establish physical order once, with a reliable position for every confirmed card.
        if (liveDisplayOrder == null && cards.Count > 0 && observations != null)
        {
            var positioned = observations.FindAll(card => card.bbox != null && card.bbox.Length >= 4 &&
                card.matchingObservations >= GameSessionState.LiveConfirmationVotes);
            positioned.Sort((a, b) => CenterX(a).CompareTo(CenterX(b)));
            var initial = SavedLiveCards(LiveSession, positioned);
            if (initial.All(card => card.bbox != null))
                liveDisplayOrder = initial.Select(card => card.liveCardId).ToList();
        }

        var order = liveDisplayOrder ?? LiveSession.Hand.Select(card => card.id).ToList();
        var displayed = cards.OrderBy(card =>
        {
            int index = order.IndexOf(card.liveCardId);
            return index < 0 ? int.MaxValue : index;
        }).ToList();
        if (liveDisplayOrder != null)
            liveDisplayOrder = displayed.Select(card => card.liveCardId).ToList();
        LiveCards = displayed.AsReadOnly();
    }

    void ObserveLiveInventory(IReadOnlyList<CardEntry> observed,int frameId)
    {
        if(frameId<=lastLiveInventoryFrame)return;
        if(Time.unscaledTime-lastLiveInventoryAt>3f)
        {liveAppearanceStreaks.Clear();ResetLiveSync();LiveSession.BreakLiveVerification();}
        lastLiveInventoryFrame=frameId;lastLiveInventoryAt=Time.unscaledTime;
        var current=observed!=null ? new List<CardEntry>(observed) : new List<CardEntry>();
        current.Sort((a,b)=>b.confidence.CompareTo(a.confidence));
        var remaining=new Dictionary<string,int>();
        foreach(var held in LiveSession.Hand)
        {string key=UnoCardKey.For(held.color,held.value);remaining.TryGetValue(key,out int n);remaining[key]=n+1;}
        foreach(var entry in current)
        {
            string key=UnoCardKey.For(entry.color,entry.value);
            if(key!=null && remaining.TryGetValue(key,out int n) && n>0)remaining[key]=n-1;
        }
        int missing=0;foreach(int count in remaining.Values)missing+=count;
        if(missing>=2)liveAppearanceStreaks.Clear();
        var next=new Dictionary<string,List<int>>();var cards=new List<CardEntry>(current.Count);
        foreach(var entry in current)
        {
            string key=UnoCardKey.For(entry.color,entry.value);
            if(key==null){cards.Add(CardEntry.Snapshot(entry));continue;}
            if(!next.TryGetValue(key,out var streaks)){streaks=new List<int>();next[key]=streaks;}
            int ordinal=streaks.Count;
            int previous=liveAppearanceStreaks.TryGetValue(key,out var old) && ordinal<old.Count ? old[ordinal] : 0;
            int streak=!entry.uncertain && !entry.duplicateSuspect && entry.confidence>=uncertainConfidence
                ? Mathf.Min(GameSessionState.LiveConfirmationVotes,previous+1) : 0;
            streaks.Add(streak);
            var sample=CardEntry.Snapshot(entry);sample.matchingObservations=streak;cards.Add(sample);
        }
        liveAppearanceStreaks.Clear();foreach(var pair in next)liveAppearanceStreaks[pair.Key]=pair.Value;
        UpdateLiveSync(cards);
        ((ScanPanel)view).TryApplyLiveHandRound(cards, LiveSession.Hand.Count, out string update);
        RefreshLiveCards(observations: cards);
        LiveStatus = update ?? new TextRef(LiveSession.NeedsLiveWildColour ? LiveSession.LiveColourPromptKey :
            LiveSession.LiveNoticeKey == "scan.liveRecognising" && !LiveSession.LiveUserTurn && LiveSession.Discard != null
                ? LiveSession.LiveTurnMessageKey : LiveSession.LiveNoticeKey).Resolve();
    }

    public void ResetLiveRecognition()
    {
        if(!LiveTracking || LiveSession==null)return;
        roundVersion++;LiveSession.ResetLiveRecognition();tableTracker.Reset();
        tracks.Clear();liveMultiplicityVotes.Clear();liveAppearanceStreaks.Clear();activeCountHistory.Clear();liveFocusReference.Clear();
        lastLiveInventoryFrame=-1;lastLiveInventoryAt=-999;
        ResetLiveSync();
        liveDisplayOrder = null;
        LiveCards=null;LiveTableStatus=null;LiveStatus=new TextRef("scan.liveSearching").Resolve();
        liveFailures=0;nextLiveRetry=0;LastError=null;
        if(handOverlay!=null)handOverlay.Hide();if(tableOverlay!=null)tableOverlay.Hide();
        if(capture!=null && capture.handRoi!=null)capture.handRoi.ReacquireLiveFocus();
        LiveTutor.Evaluate();SetState(ScanState.Confirmed);Render();
    }

    void ResetLiveSync(){liveSyncSignature=null;liveSyncReplies=0;liveSyncCards=null;}

    void UpdateLiveSync(IReadOnlyList<CardEntry> cards)
    {
        var keys=new List<string>();
        foreach(var card in cards)
        {
            string key=UnoCardKey.For(card.color,card.value);
            if(key==null || card.uncertain || card.duplicateSuspect || card.confidence<uncertainConfidence)
            {ResetLiveSync();return;}
            keys.Add(key);
        }
        keys.Sort(System.StringComparer.Ordinal);string signature=keys.Count+":"+string.Join("|",keys);
        liveSyncReplies=signature==liveSyncSignature?Mathf.Min(GameSessionState.LiveConfirmationVotes,liveSyncReplies+1):1;
        liveSyncSignature=signature;liveSyncCards=new List<CardEntry>(cards.Count);
        foreach(var card in cards)
        {
            var snapshot=CardEntry.Snapshot(card);
            snapshot.matchingObservations=liveSyncReplies;liveSyncCards.Add(snapshot);
        }
    }

    public void SyncLiveHand()
    {
        if(!CanSyncLiveHand || !LiveSession.RealignLiveHand(liveSyncCards))return;
        // Discard any older in-flight reply; retain the table, history and hand location.
        roundVersion++;liveAppearanceStreaks.Clear();ResetLiveSync();
        RefreshLiveCards();LiveStatus=new TextRef("scan.liveResynced").Resolve();
        LiveTutor.Evaluate();SetState(ScanState.Confirmed);Render();
    }

    public bool ConfirmLiveWildColour(string colour)
    {
        if(!LiveTracking || !LiveSession.ConfirmLiveWildColour(colour))return false;
        LiveStatus = new TextRef("scan.liveRecognising").Resolve();
        LiveTutor.Evaluate();Render();return true;
    }

    internal void ConfirmLiveTurn()
    {
        if (!LiveTracking || !LiveSession.ResumeLiveTurn()) return;
        LiveStatus = new TextRef("scan.liveRecognising").Resolve();
        LiveTutor.Evaluate();
        Render();
    }

    void ObserveLiveTable(CardScanResult result, List<CardEntry> hand, HandScanOverlay.Frame frame)
    {
        if (!result.sceneSupported)
        {
            tableTracker.PauseEvidence();
            LiveSession.TryApplyLiveTop(null, null);
            LiveTableStatus = new TextRef("scan.liveUpdateServer").Resolve();
            ReportLiveTable("scene-reply-unavailable", result.frameId, 0, false);
            return;
        }

        var candidate = tableTracker.Observe(frame, result.tableCards, LiveSession.TableTrackingSeed);
        bool incomingChanged = LiveSession.TryApplyLiveTop(candidate, hand);
        if (incomingChanged) LiveTutor.Evaluate();
        if (tableTracker.Missing == 3) LiveSession.LiveRules.AllowNextStackConfirmation();

        var visible = candidate ?? tableTracker.LowConfidencePreview;
        bool boxVisible = false;
        string status;
        if (visible == null)
            status = tableTracker.Ambiguous ? "scan.liveTableAmbiguous" : "scan.liveTableSearching";
        else if (!frame.Calibrated)
            status = "scan.liveTableAligning";
        else
        {
            if (tableOverlay == null)
            {
                tableOverlay = gameObject.AddComponent<HandScanOverlay>();
                tableOverlay.StyleAsTable();
                tableOverlay.Configure(capture.cameraManager, null);
            }
            float depth = candidate != null ? tableTracker.Depth : LiveTableTracker.EstimateDepth(frame, visible);
            boxVisible = tableOverlay.ShowFrame(frame.AtDepth(depth), new[] { visible }, null);
            status = !boxVisible ? "scan.liveTableAligning" : candidate == null ? "scan.liveTableLowConfidence" :
                LiveSession.IsOwnLiveTop(candidate) ? "scan.liveOwnOnTable" :
                tableTracker.Votes >= LiveTableTracker.RequiredVotes &&
                (incomingChanged || GameSessionState.SameFace(candidate.color, candidate.value, LiveSession.Discard?.color, LiveSession.Discard?.value))
                    ? "scan.liveTableConfirmed" : "scan.liveTableChecking";
        }
        LiveTableStatus = new TextRef(status, new TextVar("n", Mathf.Min(tableTracker.Votes, LiveTableTracker.RequiredVotes).ToString())).Resolve();
        string info = visible == null ? null : $"candidate={visible.confidence:F2} votes={tableTracker.Votes}";
        ReportLiveTable(status, frame.Id, result.tableCards?.Count ?? 0, boxVisible, info);
    }

    void ReportLiveTable(string status, int frameId, int outside, bool drawn, string details = null)
    {
        if (lastTableDiagnostic == status && Time.unscaledTime < nextTableDiagnosticAt) return;
        lastTableDiagnostic = status;
        nextTableDiagnosticAt = Time.unscaledTime + 2f;
        Debug.Log($"[LiveTable] {status} frame={frameId} outside={outside} purple={drawn} {details?.Replace('\n', ' ')}");
    }
    public bool CanConfirmSameStack=>LiveTracking && tableTracker.Votes>=LiveTableTracker.RequiredVotes &&
        LiveSession.MatchesLiveStackTop(tableTracker.Candidate) &&
        LiveSession.LiveRules.CanStack(LiveTutor.ruleSet) && !LiveSession.LiveRules.SameCardStackLatched;
    public void ConfirmSameStack()
    {if(CanConfirmSameStack && LiveSession.ConfirmLiveSameStack(tableTracker.Candidate)){LiveTutor.Evaluate();Render();}}
    public void SettleLivePenalty()
    {if(LiveTracking){LiveSession.LiveRules.Settle();LiveSession.BreakLiveVerification();LiveTutor.Evaluate();Render();}}

    void UpdateLiveFocus(List<CardEntry> result, bool stable)
    {
        var observed = new Dictionary<string, int>();
        int certain = 0;
        foreach (var card in result)
        {
            string key = card.DisplayName;
            observed.TryGetValue(key, out int seen);
            observed[key] = seen + 1;
            if (!card.uncertain) certain++;
        }
        int lost = 0;
        foreach (var previous in liveFocusReference)
        {
            observed.TryGetValue(previous.Key, out int seen);
            lost += Mathf.Max(0, previous.Value - seen);
        }
        if (lost >= 2)
        {
            liveFocusReference.Clear();
            if (capture.handRoi != null) capture.handRoi.ReacquireLiveFocus();
        }
        else if (stable && result.Count > 0 && certain * 5 >= result.Count * 4)
        {
            foreach (var pair in observed)
                liveFocusReference[pair.Key] = pair.Value;
        }
    }

    void InterruptLive()
    {
        liveAppearanceStreaks.Clear();lastLiveInventoryAt=-999;
        ResetLiveSync();
        ((ScanPanel)view).BreakHandScanStreak();
        if (handOverlay != null) handOverlay.Hide();
        float delay = Mathf.Min(5f, Mathf.Pow(2f, liveFailures));
        liveFailures = Mathf.Min(3, liveFailures + 1);
        nextLiveRetry = Time.unscaledTime + delay;
        LiveStatus = new TextRef("scan.liveRetry").Resolve();
        SetState(ScanState.Error);
        Render();
    }

    // ------------------------------------------------------------------ public API

    /// <summary>
    /// Starts a new round. The single entry point for the A button, the hand HUD button and the
    /// panel's Scan/Rescan buttons - three callers, one cooldown, one track reset.
    /// </summary>
    public void Rescan()
    {
        TryRescan();
    }

    /// <summary>True only when a new round was accepted. Rejected requests leave the draft intact.</summary>
    public bool TryRescan()
    {
        return CanRescanCurrent && TryRescan(view is ScanPanel panel ? panel.RescanTarget : ActiveTarget);
    }

    public bool TryRescan(ScanTarget target, bool automaticHand = false)
    {
        if (LiveTracking || State == ScanState.Scanning || IsBusy)
            return false;

        if (!automaticHand && Time.unscaledTime - lastRescanAt < rescanCooldownSeconds)
            return false;
        if (automaticHand && (target != ScanTarget.Hand || !CanFocusHand))
            return false;

        if (!automaticHand) lastRescanAt = Time.unscaledTime;
        scanEnabled = true;
        if (automaticHand)
        {
            handStateBeforeRound = ActiveTarget == ScanTarget.Hand ? State : ScanState.Seeking;
            if (ActiveTarget != ScanTarget.Hand) { Cards.Clear(); lastFrame = null; }
        }
        ActiveTarget = target;
        AutomaticHandRound = automaticHand;
        Debug.Log($"[Scan] {target} round requested (automatic={automaticHand})");
        BeginRound();
        return true;
    }

    public void CancelAutomaticHandRound()
    {
        if (!AutomaticHandRound || State != ScanState.Scanning) return;
        roundVersion++;
        AutomaticHandRound = false;
        SetState(handStateBeforeRound);
        Render();
    }

    bool RestoreHandDraft()
    {
        if (!AutomaticHandRound || Cards.Count == 0) return false;
        AutomaticHandRound = false;
        SetState(handStateBeforeRound);
        Render();
        return true;
    }

    /// <summary>Kept for the panel's Scan button; same thing as <see cref="Rescan"/>.</summary>
    public void RequestScan()
    {
        Rescan();
    }

    /// <summary>Freezes the current list for good.</summary>
    public void Confirm()
    {
        if (LiveTracking || State != ScanState.Reviewing || Cards.Count == 0)
            return;

        SetState(ScanState.Confirmed);
        Notice = null;
        Debug.Log($"[Scan] confirmed {Cards.Count} cards");
        Render();
    }

    void BeginRound()
    {
        roundVersion++;
        if (!LiveTracking)
        {
            resumeStartupDiscard = false;
            if (capture != null && capture.handRoi != null) capture.handRoi.ResetRound();
        }
        // Confirmed session data is stored independently; this list is only the new draft.
        if (!LiveTracking && !AutomaticHandRound) { Cards.Clear(); lastFrame = null; ReleaseManualFrame(); }
        LastCapturedFrameId = 0;
        tracks.Clear();
        liveMultiplicityVotes.Clear();
        activeCountHistory.Clear();
        requestCount = 0;
        emptyHandReplies = 0;
        emptyFullFrameSeen = false;
        liveReplies = 0;
        lastLiveReply = 0f;
        lastNewTrackRequest = -999;
        lastRequestAt = -999f;
        scanStartedAt = Time.unscaledTime;
        IsBusy = false;
        LastError = null;
        Notice = null;

        if (watcher != null)
            watcher.Reset();

        SetState(ScanState.Scanning);
        if (!LiveTracking) Render();
    }

    void SetState(ScanState next)
    {
        if (State == next)
            return;

        Debug.Log($"[Scan] {State} -> {next}");
        State = next;
        if (next != ScanState.Scanning)
        {
            AutomaticHandRound = false;
        }
    }

    void Render()
    {
        if (view == null)
            return;

        string message = State == ScanState.Error
            ? LastError ?? string.Empty
            : Notice ?? string.Empty;

        view.Render(State, LiveTracking ? null : lastFrame,
            LiveTracking ? LiveCards ?? System.Array.Empty<CardEntry>() : Cards,
            LiveTracking ? LiveStatus : message);
    }

    // ------------------------------------------------------------------ logging

    void LogRound()
    {
        string timing = $"{requestCount} requests, {Time.unscaledTime - scanStartedAt:F1}s";
        string via = source != null ? source.DisplayName : "?";

        if (Cards.Count == 0)
        {
            Debug.Log($"[Scan] round via {via} ({timing}) | no cards");
            return;
        }

        var sb = new StringBuilder();

        for (int i = 0; i < Cards.Count; i++)
        {
            if (i > 0)
                sb.Append(", ");

            var card = Cards[i];
            sb.Append(card.uncertain ? $"{card.DisplayName}?" : card.DisplayName);
            sb.Append($" ({card.confidence:F2})");
        }

        Debug.Log($"[Scan] round via {via} ({timing}) | {Cards.Count} cards: {sb}");
    }
}
