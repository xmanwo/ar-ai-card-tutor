using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// A short, skippable walkthrough shown once when the app starts. It walks the seven numbered
/// spots from the one-page guide: coach rail, table rail, scan, confirm, auto timer, rescan and
/// the placement toggle. Everything is built at runtime so there is nothing to wire in the scene.
/// </summary>
public class TutorialOverlay : MonoBehaviour
{
    const float CardWidth = 620f;
    const float CardHeight = 300f;
    const float StepSeconds = 3.4f;
    const float UnitsToMetres = .0007f;

    struct Step
    {
        public string Title;
        public string Body;
        public Func<Vector3> Anchor;
        public Vector3 Offset;
    }

    static readonly Color CardTint = new Color(0.08f, 0.10f, 0.14f, 0.94f);
    static readonly Color Accent = new Color(0.32f, 0.62f, 1f, 1f);
    static readonly Color Ink = new Color(0.93f, 0.95f, 0.98f, 1f);
    static readonly Color Muted = new Color(0.66f, 0.71f, 0.79f, 1f);

    ScanPanel panel;
    Camera cam;
    RectTransform card;
    TMP_Text stepNumber, stepTitle, stepBody, progress;
    Button nextButton, skipButton;
    RectTransform badge;
    TMP_Text badgeLabel;

    Step[] steps;
    int index = -1;
    Coroutine loop;
    bool finished;

    public static TutorialOverlay Show(ScanPanel panel)
    {
        var go = new GameObject("TutorialOverlay");
        var overlay = go.AddComponent<TutorialOverlay>();
        overlay.Begin(panel);
        return overlay;
    }

    void Begin(ScanPanel owner)
    {
        panel = owner;
        cam = ScanPanel.FindHeadCamera();
        steps = BuildSteps();

        BuildCard();
        BuildBadge();
        PlaceCard();

        loop = StartCoroutine(Run());
        RefreshPanelButtons();
    }

    Step[] BuildSteps()
    {
        var hud = FindFirstObjectByType<HandRescanHud>();
        return new[]
        {
            new Step
            {
                Title = "Coach",
                Body = "The left rail is the coach: which cards you can play, and why.\nGreen border means legal.",
                Anchor = () => panel != null && panel.CoachRoot != null ? panel.CoachRoot.position : Vector3.zero,
                Offset = new Vector3(0f, .30f, 0f)
            },
            new Step
            {
                Title = "Table",
                Body = "The right rail is the table: the discard pile on top, your hand below.",
                Anchor = () => panel != null ? panel.transform.position : Vector3.zero,
                Offset = new Vector3(0f, .30f, 0f)
            },
            new Step
            {
                Title = "Scan",
                Body = "Scan discard reads the pile, Scan hand reads your cards.\nBoth also start on their own.",
                Anchor = () => panel != null && panel.scanButton != null ? panel.scanButton.transform.position : Vector3.zero,
                Offset = new Vector3(0f, .06f, 0f)
            },
            new Step
            {
                Title = "Confirm",
                Body = "Check the cards first, then Confirm saves that round.\nWrong read? Rescan and confirm again.",
                Anchor = () => panel != null && panel.confirmButton != null ? panel.confirmButton.transform.position : Vector3.zero,
                Offset = new Vector3(0f, .06f, 0f)
            },
            new Step
            {
                Title = "Auto timer",
                Body = "This grey button counts down the automatic hand scan.\nHold it half a second to freeze or resume.",
                Anchor = () => panel != null && panel.rescanButton != null ? panel.rescanButton.transform.position : Vector3.zero,
                Offset = new Vector3(0f, .06f, 0f)
            },
            new Step
            {
                Title = "Rescan",
                Body = "The round button under the table rail re-reads your hand right now.",
                Anchor = () => hud != null ? hud.transform.position : Vector3.zero,
                Offset = new Vector3(0f, .05f, 0f)
            },
            new Step
            {
                Title = "Lock UI",
                Body = "Pins both panels in the room at 45 degrees.\nPress again (Move UI) to carry them with your view.",
                Anchor = () => hud != null && hud.PlacementAnchor != null ? hud.PlacementAnchor.position : Vector3.zero,
                Offset = new Vector3(0f, .05f, 0f)
            }
        };
    }

    void BuildCard()
    {
        var go = new GameObject("Card", typeof(RectTransform), typeof(Canvas),
            typeof(TrackedDeviceGraphicRaycaster));
        card = (RectTransform)go.transform;
        card.SetParent(transform, false);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 300;

        card.sizeDelta = new Vector2(CardWidth, CardHeight);
        card.localScale = Vector3.one * UnitsToMetres;
        card.pivot = new Vector2(.5f, .5f);

        var background = go.AddComponent<Image>();
        background.color = CardTint;
        background.raycastTarget = false;
        ScanPanel.StyleFloatingPanel(background);

        stepNumber = Label(card, "Number", new Vector2(70f, 46f), new Vector2(-250f, 96f), 40f, Accent);
        stepNumber.fontStyle = FontStyles.Bold;

        stepTitle = Label(card, "Title", new Vector2(440f, 46f), new Vector2(-20f, 96f), 30f, Ink);
        stepTitle.fontStyle = FontStyles.Bold;
        stepTitle.alignment = TextAlignmentOptions.Left;

        stepBody = Label(card, "Body", new Vector2(548f, 120f), new Vector2(0f, 12f), 21f, Muted);
        stepBody.alignment = TextAlignmentOptions.TopLeft;
        stepBody.lineSpacing = 8f;

        progress = Label(card, "Progress", new Vector2(120f, 30f), new Vector2(-232f, -104f), 18f, Muted);
        progress.alignment = TextAlignmentOptions.Left;

        nextButton = SmallButton(card, "Next", new Vector2(150f, 50f), new Vector2(150f, -104f), "Next");
        nextButton.onClick.AddListener(Advance);

        skipButton = SmallButton(card, "Skip", new Vector2(120f, 50f), new Vector2(30f, -104f), "Skip");
        skipButton.onClick.AddListener(Finish);
    }

    void BuildBadge()
    {
        var go = new GameObject("Badge", typeof(RectTransform), typeof(Canvas));
        badge = (RectTransform)go.transform;
        badge.SetParent(transform, false);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 301;

        badge.sizeDelta = new Vector2(64f, 64f);
        badge.localScale = Vector3.one * UnitsToMetres;

        var background = go.AddComponent<Image>();
        background.color = Accent;
        background.raycastTarget = false;

        badgeLabel = Label(badge, "Label", new Vector2(64f, 64f), Vector2.zero, 34f, Color.white);
        badgeLabel.fontStyle = FontStyles.Bold;
        badgeLabel.alignment = TextAlignmentOptions.Center;
    }

    void PlaceCard()
    {
        // Keep the card in view: a learner turning to a 45-degree rail should not lose the guide.
        if (cam != null)
        {
            transform.SetParent(cam.transform, false);
            transform.localPosition = new Vector3(0f, -0.02f, 1.05f);
            transform.localRotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            return;
        }

        Vector3 head = panel != null ? panel.RailHead : Vector3.zero;
        Vector3 forward = panel != null ? panel.RailForward : Vector3.forward;
        Vector3 pos = head + forward * 1.05f + Vector3.up * (-0.02f);
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head, Vector3.up));
    }

    IEnumerator Run()
    {
        yield return null;
        for (int i = 0; i < steps.Length; i++)
        {
            GoTo(i);
            float until = Time.unscaledTime + StepSeconds;
            while (Time.unscaledTime < until && !finished)
                yield return null;
            if (finished) yield break;
        }

        Finish();
    }

    void Advance()
    {
        if (finished) return;
        if (loop != null) StopCoroutine(loop);

        if (index >= steps.Length - 1)
        {
            Finish();
            return;
        }

        loop = StartCoroutine(RunFrom(index + 1));
    }

    IEnumerator RunFrom(int start)
    {
        for (int i = start; i < steps.Length; i++)
        {
            GoTo(i);
            float until = Time.unscaledTime + StepSeconds;
            while (Time.unscaledTime < until && !finished)
                yield return null;
            if (finished) yield break;
        }

        Finish();
    }

    void GoTo(int i)
    {
        index = i;
        var step = steps[i];

        stepNumber.text = (i + 1).ToString();
        stepTitle.text = step.Title;
        stepBody.text = step.Body;
        progress.text = $"{i + 1} / {steps.Length}";
        badgeLabel.text = (i + 1).ToString();

        StartCoroutine(PopBadge(step));
    }

    IEnumerator PopBadge(Step step)
    {
        badge.gameObject.SetActive(true);

        float until = Time.unscaledTime + .28f;
        while (Time.unscaledTime < until)
        {
            float t = Mathf.Clamp01(1f - (until - Time.unscaledTime) / .28f);
            badge.localScale = Vector3.one * UnitsToMetres * Mathf.Lerp(.55f, 1f, t);
            yield return null;
        }
        badge.localScale = Vector3.one * UnitsToMetres;
    }

    void LateUpdate()
    {
        if (finished || index < 0 || index >= steps.Length) return;

        var step = steps[index];
        Vector3 anchor = step.Anchor != null ? step.Anchor() : Vector3.zero;
        if (anchor == Vector3.zero) return;

        // The badge hovers just above the part it points at and always faces the wearer.
        Vector3 pos = anchor + step.Offset;
        Vector3 look = cam != null ? pos - cam.transform.position : Vector3.forward;
        if (look.sqrMagnitude < .0001f) look = Vector3.forward;
        badge.SetPositionAndRotation(pos, Quaternion.LookRotation(look, Vector3.up));
    }

    void Finish()
    {
        if (finished) return;
        finished = true;

        if (loop != null) StopCoroutine(loop);
        RefreshPanelButtons();
        Destroy(gameObject);
    }

    void RefreshPanelButtons()
    {
        var hud = FindFirstObjectByType<HandRescanHud>();
        if (hud != null) hud.RefreshPanelButtons();
    }

    static TMP_Text Label(RectTransform parent, string name, Vector2 size, Vector2 pos,
        float fontSize, Color colour)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = pos;

        var text = go.GetComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.color = colour;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.text = string.Empty;
        return text;
    }

    Button SmallButton(RectTransform parent, string name, Vector2 size, Vector2 pos, string caption)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        rect.anchoredPosition = pos;

        var image = go.GetComponent<Image>();
        image.color = new Color32(48, 56, 70, 255);

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var colours = button.colors;
        colours.highlightedColor = new Color32(70, 82, 102, 255);
        colours.pressedColor = new Color32(36, 42, 54, 255);
        colours.selectedColor = colours.highlightedColor;
        button.colors = colours;

        var label = Label(rect, "Label", size, Vector2.zero, 20f, Ink);
        label.text = caption;
        return button;
    }
}
