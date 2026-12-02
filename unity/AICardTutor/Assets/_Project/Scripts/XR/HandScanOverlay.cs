using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Projects the scan's pixel boxes into passthrough at the holding hand's depth.</summary>
internal sealed class HandScanOverlay : MonoBehaviour
{
    const float MaxFrameAge = 1.5f;
    const int MaxCorners = 32;
    static readonly Color RegionColour = new Color(.15f, 1f, .43f);
    static readonly Color CornerColour = new Color(.75f, 1f, .4f);

    internal readonly struct Frame
    {
        public readonly Camera Camera;
        public readonly Pose Head, Palm;
        public readonly int Hand;
        public readonly Vector2 FocalLength, PrincipalPoint;
        public readonly HandCropGeometry.Crop Crop;
        public readonly IReadOnlyList<Pose> Lenses;
        public readonly float CapturedAt;

        public Frame(Camera camera, Pose head, Pose palm, int hand, Vector2 focalLength, Vector2 principalPoint,
            HandCropGeometry.Crop crop, IReadOnlyList<Pose> lenses, float capturedAt)
        {
            Camera = camera;
            Head = head;
            Palm = palm;
            Hand = hand;
            FocalLength = focalLength;
            PrincipalPoint = principalPoint;
            Crop = crop;
            Lenses = lenses;
            CapturedAt = capturedAt;
        }
    }

    sealed class Outline
    {
        public LineRenderer Line;
        public readonly Vector3[] Points = new Vector3[4];
    }

    readonly List<Outline> outlines = new List<Outline>();
    readonly Vector3[] worldPoints = new Vector3[4];
    HandRoiProvider hands;
    Frame shown;
    Material material;
    int count;

    internal void ShowRegion(HandRoiProvider source, Frame frame)
    {
        // Keep the last acknowledged crop and its corners together until the next reply.
        if (count == 0 || shown.Hand != frame.Hand || Time.unscaledTime - shown.CapturedAt > MaxFrameAge)
            ShowCorners(source, frame, null);
    }

    internal void ShowCorners(HandRoiProvider source, Frame frame, IReadOnlyList<CardEntry> cards)
    {
        Hide();
        if (Time.unscaledTime - frame.CapturedAt > MaxFrameAge || !EnsureMaterial()) return;

        shown = frame;
        hands = source;
        var crop = frame.Crop;
        if (!AddOutline(crop.X, crop.Y, crop.X + crop.Width, crop.Y + crop.Height, true)) return;
        if (cards == null) return;

        foreach (var card in cards)
        {
            if (count > MaxCorners) break;
            var box = card?.bbox;
            if (box == null || box.Length < 4 ||
                !crop.Contains((box[0] + box[2]) * .5f, (box[1] + box[3]) * .5f))
                continue;
            AddOutline(Mathf.Max(crop.X, box[0]), Mathf.Max(crop.Y, box[1]),
                Mathf.Min(crop.X + crop.Width, box[2]), Mathf.Min(crop.Y + crop.Height, box[3]), false);
        }
    }

    bool AddOutline(float left, float top, float right, float bottom, bool region)
    {
        if (right <= left || bottom <= top) return false;
        if (count == outlines.Count) outlines.Add(CreateOutline(region));
        var outline = outlines[count];
        if (!TryProject(shown, new Vector2(left, top), out outline.Points[0]) ||
            !TryProject(shown, new Vector2(right, top), out outline.Points[1]) ||
            !TryProject(shown, new Vector2(right, bottom), out outline.Points[2]) ||
            !TryProject(shown, new Vector2(left, bottom), out outline.Points[3]))
            return false;
        count++;
        return true;
    }

    internal static bool TryProject(Frame frame, Vector2 pixel, out Vector3 palmLocal)
    {
        palmLocal = default;
        if (frame.Lenses == null || frame.Lenses.Count == 0 ||
            frame.FocalLength.x <= 0 || frame.FocalLength.y <= 0)
            return false;

        // AR Foundation doesn't expose the active lens ID. Use the same calibrated
        // optical centre as the ROI and intersect the rays at the tracked palm depth.
        float depth = (Quaternion.Inverse(frame.Head.rotation) * (frame.Palm.position - frame.Head.position)).z;
        var opticalRay = new Vector3((pixel.x - frame.PrincipalPoint.x) / frame.FocalLength.x,
            (pixel.y - frame.PrincipalPoint.y) / frame.FocalLength.y, 1f);
        Vector3 point = Vector3.zero;
        int samples = 0;
        foreach (var lens in frame.Lenses)
        {
            Vector3 ray = lens.rotation * opticalRay;
            if (ray.z <= .01f || depth <= lens.position.z) continue;
            point += lens.position + ray * ((depth - lens.position.z) / ray.z);
            samples++;
        }
        if (samples == 0) return false;

        var trackingPoint = frame.Head.position + frame.Head.rotation * (point / samples);
        palmLocal = Quaternion.Inverse(frame.Palm.rotation) * (trackingPoint - frame.Palm.position);
        return HandCropGeometry.Finite(palmLocal.sqrMagnitude);
    }

    void LateUpdate()
    {
        if (count == 0) return;
        if (shown.Camera == null || hands == null || Time.unscaledTime - shown.CapturedAt > MaxFrameAge ||
            !hands.TryGetPalmPose(shown.Hand, out var palm) || !HandRoiProvider.TryGetTrackedHead(out var head) ||
            (palm.position - shown.Palm.position).sqrMagnitude > .04f ||
            Quaternion.Angle(palm.rotation, shown.Palm.rotation) > 40f)
        {
            Hide();
            return;
        }

        var cameraTransform = shown.Camera.transform;
        Quaternion trackingToWorld = cameraTransform.rotation * Quaternion.Inverse(head.rotation);
        Vector3 origin = cameraTransform.position - trackingToWorld * head.position;
        Vector3 palmWorld = origin + trackingToWorld * palm.position;
        Quaternion palmRotation = trackingToWorld * palm.rotation;
        for (int i = 0; i < count; i++)
        {
            var outline = outlines[i];
            for (int corner = 0; corner < 4; corner++)
                worldPoints[corner] = palmWorld + palmRotation * outline.Points[corner];
            outline.Line.SetPositions(worldPoints);
            outline.Line.enabled = true;
        }
    }

    Outline CreateOutline(bool region)
    {
        var box = new GameObject(region ? "Hand recognition region" : "UNO corner");
        box.transform.SetParent(transform, false);
        var line = box.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = true;
        line.positionCount = 4;
        line.widthMultiplier = region ? .0025f : .0015f;
        line.startColor = line.endColor = region ? RegionColour : CornerColour;
        line.sharedMaterial = material;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.enabled = false;
        return new Outline { Line = line };
    }

    bool EnsureMaterial()
    {
        if (material != null) return true;
        var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
        if (shader == null) return false;
        material = new Material(shader) { hideFlags = HideFlags.DontSave };
        return true;
    }

    internal void Hide()
    {
        for (int i = 0; i < count; i++) outlines[i].Line.enabled = false;
        count = 0;
    }

    void OnDisable() => Hide();

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }
}
