using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Projects the scan's pixel boxes into passthrough at the holding hand's depth.</summary>
internal sealed class HandScanOverlay : MonoBehaviour
{
    const float CornerMaxAge = .9f;
    const float RegionMaxAge = 1.8f;
    const int MaxCorners = 32;
    static readonly Color RegionColour = new Color(.15f, 1f, .43f);
    static readonly Color CornerColour = new Color(.75f, 1f, .4f);

    internal readonly struct Frame
    {
        public readonly Transform TrackingOrigin;
        public readonly Pose Head, Palm;
        public readonly int Hand;
        public readonly Vector2 FocalLength, PrincipalPoint;
        public readonly HandCropGeometry.Crop Crop;
        public readonly Pose Lens;
        public readonly float CapturedAt;

        public Frame(Transform trackingOrigin, Pose head, Pose palm, int hand, Vector2 focalLength, Vector2 principalPoint,
            HandCropGeometry.Crop crop, Pose lens, float capturedAt)
        {
            TrackingOrigin = trackingOrigin;
            Head = head;
            Palm = palm;
            Hand = hand;
            FocalLength = focalLength;
            PrincipalPoint = principalPoint;
            Crop = crop;
            Lens = lens;
            CapturedAt = capturedAt;
        }
    }

    sealed class Outline
    {
        public LineRenderer Line;
        public readonly Vector3[] Points = new Vector3[4];
    }

    readonly List<Outline> corners = new List<Outline>();
    readonly Vector3[] worldPoints = new Vector3[4];
    HandRoiProvider hands;
    Frame regionFrame, cornerFrame;
    Outline region;
    bool regionReady;
    Material material;
    int count;

    internal void ShowRegion(HandRoiProvider source, Frame frame)
    {
        if (!EnsureMaterial()) return;
        if (region == null) region = CreateOutline(true);
        if (regionReady && regionFrame.Hand != frame.Hand) HideCorners();
        hands = source;
        regionFrame = frame;
        var crop = frame.Crop;
        regionReady = ProjectBox(frame, region, crop.X, crop.Y, crop.X + crop.Width, crop.Y + crop.Height);
    }

    internal void ShowCorners(HandRoiProvider source, Frame frame, IReadOnlyList<CardEntry> cards)
    {
        HideCorners();
        if (Time.unscaledTime - frame.CapturedAt > CornerMaxAge || !EnsureMaterial()) return;

        cornerFrame = frame;
        hands = source;
        var crop = frame.Crop;
        if (cards == null) return;

        foreach (var card in cards)
        {
            if (count >= MaxCorners) break;
            var box = card?.bbox;
            if (box == null || box.Length < 4 ||
                !crop.Contains((box[0] + box[2]) * .5f, (box[1] + box[3]) * .5f))
                continue;
            if (count == corners.Count) corners.Add(CreateOutline(false));
            if (ProjectBox(frame, corners[count], Mathf.Max(crop.X, box[0]), Mathf.Max(crop.Y, box[1]),
                Mathf.Min(crop.X + crop.Width, box[2]), Mathf.Min(crop.Y + crop.Height, box[3])))
                count++;
        }
    }

    static bool ProjectBox(Frame frame, Outline outline, float left, float top, float right, float bottom)
    {
        if (right <= left || bottom <= top) return false;
        return TryProject(frame, new Vector2(left, top), out outline.Points[0]) &&
            TryProject(frame, new Vector2(right, top), out outline.Points[1]) &&
            TryProject(frame, new Vector2(right, bottom), out outline.Points[2]) &&
            TryProject(frame, new Vector2(left, bottom), out outline.Points[3]);
    }

    internal static bool TryProject(Frame frame, Vector2 pixel, out Vector3 palmLocal)
    {
        palmLocal = default;
        if (frame.FocalLength.x <= 0 || frame.FocalLength.y <= 0)
            return false;

        // Use the actual capture lens and its captured head pose, at the captured palm depth.
        float depth = (Quaternion.Inverse(frame.Head.rotation) * (frame.Palm.position - frame.Head.position)).z;
        var opticalRay = new Vector3((pixel.x - frame.PrincipalPoint.x) / frame.FocalLength.x,
            (pixel.y - frame.PrincipalPoint.y) / frame.FocalLength.y, 1f);
        Vector3 ray = frame.Lens.rotation * opticalRay;
        if (ray.z <= .01f || depth <= frame.Lens.position.z) return false;
        Vector3 point = frame.Lens.position + ray * ((depth - frame.Lens.position.z) / ray.z);
        var trackingPoint = frame.Head.position + frame.Head.rotation * point;
        palmLocal = Quaternion.Inverse(frame.Palm.rotation) * (trackingPoint - frame.Palm.position);
        return HandCropGeometry.Finite(palmLocal.sqrMagnitude);
    }

    void LateUpdate()
    {
        if (regionReady)
        {
            if (TryGetCurrentPalm(regionFrame, RegionMaxAge, out var palm))
                Draw(region, regionFrame, palm);
            else
                region.Line.enabled = regionReady = false;
        }
        if (count > 0)
        {
            if (TryGetCurrentPalm(cornerFrame, CornerMaxAge, out var palm) &&
                Quaternion.Angle(palm.rotation, cornerFrame.Palm.rotation) < 55f)
            {
                for (int i = 0; i < count; i++)
                    Draw(corners[i], cornerFrame, palm);
            }
            else HideCorners();
        }
    }

    bool TryGetCurrentPalm(Frame frame, float maxAge, out Pose palm)
    {
        palm = default;
        return frame.TrackingOrigin != null && hands != null && Time.unscaledTime - frame.CapturedAt <= maxAge &&
            hands.TryGetPalmPose(frame.Hand, out palm);
    }

    void Draw(Outline outline, Frame frame, Pose palm)
    {
        for (int corner = 0; corner < 4; corner++)
            worldPoints[corner] = frame.TrackingOrigin.TransformPoint(palm.position + palm.rotation * outline.Points[corner]);
        outline.Line.SetPositions(worldPoints);
        outline.Line.enabled = true;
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
        if (region != null) region.Line.enabled = false;
        regionReady = false;
        HideCorners();
    }

    void HideCorners()
    {
        for (int i = 0; i < count; i++) corners[i].Line.enabled = false;
        count = 0;
    }

    void OnDisable() => Hide();

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }
}
