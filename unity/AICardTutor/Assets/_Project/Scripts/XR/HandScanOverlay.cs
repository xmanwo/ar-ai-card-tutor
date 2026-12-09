using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Unity.Collections;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>The original image rectangles on a transparent 2D camera HUD.
/// No world-space card objects, wrist rotation, LineRenderer or spatial anchors.</summary>
internal sealed class HandScanOverlay:MonoBehaviour
{
    const int Capacity=64;
    internal readonly struct Frame
    {
        public readonly Camera Eye;
        public readonly int Width,Height,Id;
        public readonly HandCropGeometry.Crop Crop;
        public readonly bool Cropped,Calibrated;
        public readonly float CapturedAt;
        public readonly Vector2 Focal,Principal;
        public readonly Quaternion OpticalRotation;
        public readonly Vector3 LensPosition;
        public readonly float Depth;
        public readonly Quaternion CaptureRotation;
        public readonly Vector3 CapturePosition;
        public Frame(Camera eye,int width,int height,HandCropGeometry.Crop crop,bool cropped,int id,float time,
            Vector2 focal,Vector2 principal,Quaternion optical,bool calibrated,Vector3 lensPosition=default,float depth=.5f)
        {Eye=eye;Width=width;Height=height;Crop=crop;Cropped=cropped;Id=id;CapturedAt=time;
            Focal=focal;Principal=principal;OpticalRotation=optical;Calibrated=calibrated;LensPosition=lensPosition;Depth=depth;
            CaptureRotation=eye!=null?eye.transform.rotation:Quaternion.identity;CapturePosition=eye!=null?eye.transform.position:Vector3.zero;}
        Frame(Frame source,float depth)
        {Eye=source.Eye;Width=source.Width;Height=source.Height;Crop=source.Crop;Cropped=source.Cropped;Id=source.Id;
            CapturedAt=source.CapturedAt;Focal=source.Focal;Principal=source.Principal;OpticalRotation=source.OpticalRotation;
            Calibrated=source.Calibrated;LensPosition=source.LensPosition;Depth=depth;
            CaptureRotation=source.CaptureRotation;CapturePosition=source.CapturePosition;}
        public Frame AtDepth(float depth)=>new Frame(this,depth);
    }
    sealed class CardBox
    {
        public RectTransform Rect;public Frame Frame;public ImageSpaceRectangle.Bounds Bounds;
        public ImageSpaceRectangle.Bounds MotionBounds;
        public Vector2 Offset;public bool Matched=true,MotionMatched;
    }
    readonly List<CardBox> cards=new List<CardBox>();
    Canvas hud;
    RectTransform region;
    Frame regionFrame;
    int cardCount,lastReply=-1;
    float lastRegionAt=-999,lastCardsAt=-999;
    ARCameraManager cameraManager;
    HandRoiProvider handRoi;
    DisplayImageMotion.Image reference;
    DisplayImageMotion.Image motionImage;
    Texture2D motionTexture;
    double lastImageTime=-1;
    float nextMotionAt,displayDepth=.5f;
    Vector2 regionOffset;
    readonly List<float> offsetsX=new List<float>(),offsetsY=new List<float>();
    internal int ActiveCornerCount=>cardCount;
    internal Canvas Hud=>hud;
    Color cardTint=new Color(1f,.9f,.18f);
    bool drawRegion=true;
    internal void StyleAsTable(){cardTint=new Color(.72f,.28f,1f);drawRegion=false;}

    internal void Configure(ARCameraManager camera,HandRoiProvider roi){cameraManager=camera;handRoi=roi;}
    internal bool ShowFrame(Frame frame,IReadOnlyList<CardEntry> result,DisplayImageMotion.Image image)
    {
        // Commit crop and indices atomically, after the matching response has arrived.
        if(frame.Id<=lastReply || Time.unscaledTime-frame.CapturedAt>(drawRegion?1.5f:3f))return false;
        reference=image;regionOffset=default;displayDepth=frame.Depth;lastImageTime=-1;offsetsX.Clear();offsetsY.Clear();
        ShowRegion(frame);ShowCorners(frame,result);nextMotionAt=0;
        for (int i = 0; i < cardCount; i++)
            if (cards[i].Rect != null && cards[i].Rect.gameObject.activeInHierarchy) return true;
        return false;
    }

    internal void ShowRegion(Frame frame)
    {
        if(frame.Id<regionFrame.Id || !EnsureHud(frame.Eye))return;
        regionFrame=frame;lastRegionAt=frame.CapturedAt;
        region.gameObject.SetActive(frame.Cropped && drawRegion);
        ImageSpaceRectangle.Colour(region,ScanCropOverlay.Focused);
        RefreshRegion();
    }
    internal void ShowCorners(Frame frame,IReadOnlyList<CardEntry> result)
    {
        if(frame.Id<=lastReply || !EnsureHud(frame.Eye))return;
        lastReply=frame.Id;lastCardsAt=drawRegion?frame.CapturedAt:Time.unscaledTime;cardCount=0;
        if(result!=null)foreach(var card in result)
        {
            var box=card?.bbox;
            if(cardCount>=Capacity)break;
            if(box==null || box.Length<4 || (!drawRegion && !LiveSceneZones.OutsideHand(card,frame.Crop)) ||
                !ImageSpaceRectangle.Normalize(box[0],box[1],box[2],box[3],frame.Width,frame.Height,out var bounds))continue;
            if(cardCount==cards.Count)cards.Add(new CardBox{Rect=ImageSpaceRectangle.Create(hud.transform,"CardBox",cardTint,drawRegion?3:5)});
            // Table mode anchors the purple overlay to the detected printed corner glyph.
            // Whole-card bounds are association evidence only and are too unstable to draw.
            var item=cards[cardCount++];item.Frame=frame;item.Bounds=bounds;item.MotionBounds=bounds;
            item.Offset=default;item.Matched=true;item.MotionMatched=false;item.Rect.gameObject.SetActive(true);
        }
        for(int i=cardCount;i<cards.Count;i++)cards[i].Rect.gameObject.SetActive(false);
        RefreshCards();
    }
    bool EnsureHud(Camera eye)
    {
        if(eye==null)return false;
        if(hud==null)
        {
            cards.Clear();
            cardCount = 0;
            var root=new GameObject("Recognition boxes 2D",typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup));
            // Screen Space - Camera renders to the XR eyes. Screen Space - Overlay is not
            // rendered by URP to XR. Rectangles remain 2D; plane distance only corrects binocular disparity.
            root.transform.SetParent(eye.transform,false);hud=root.GetComponent<Canvas>();
            hud.renderMode=RenderMode.ScreenSpaceCamera;hud.sortingOrder=drawRegion?20000:20010;hud.pixelPerfect=false;
            var group=root.GetComponent<CanvasGroup>();group.blocksRaycasts=false;group.interactable=false;
            region=ImageSpaceRectangle.Create(root.transform,"RecognitionCrop",ScanCropOverlay.Focused,3);
        }
        hud.worldCamera=eye;hud.planeDistance=Mathf.Max(eye.nearClipPlane+.05f,displayDepth);
        hud.gameObject.SetActive(true);return true;
    }
    // The rectangle is identical to the photo overlay. Only the image-to-eye 2D mapping changes:
    // account for the RGB camera FOV instead of stretching its pixels across the whole eye view.
    internal static bool ToViewport(Frame frame,ImageSpaceRectangle.Bounds image,Matrix4x4 projection,out ImageSpaceRectangle.Bounds output)
    {
        output=default;
        if(!frame.Calibrated){output=image;return true;}
        if(frame.Focal.x<=0 || frame.Focal.y<=0 || !Finite(frame.Focal.sqrMagnitude) || !Finite(frame.Principal.sqrMagnitude) ||
            !Finite(Quaternion.Dot(frame.OpticalRotation,frame.OpticalRotation)))return false;
        float left=1,bottom=1,right=0,top=0;
        for(int i=0;i<4;i++)
        {
            float x=(i==0 || i==3 ? image.Left : image.Right)*frame.Width;
            float y=(i<2 ? image.Top : image.Bottom)*frame.Height;
            // The JPEG is top-left; normalized UI is bottom-left. Transform the principal point too.
            var ray=frame.OpticalRotation*new Vector3((x-frame.Principal.x)/frame.Focal.x,(y-(frame.Height-frame.Principal.y))/frame.Focal.y,1);
            if(ray.z<=.01f)return false;
            if(!Finite(frame.Depth) || frame.Depth<=frame.LensPosition.z+.05f || !Finite(frame.LensPosition.sqrMagnitude))return false;
            // The lens is not located at the eye centre. A direction-only projection discards this
            // translation and visibly offsets nearby hands even while the head and cards are still.
            var point=frame.LensPosition+ray*((frame.Depth-frame.LensPosition.z)/ray.z);
            Vector4 clip=projection*new Vector4(point.x,point.y,-point.z,1);
            if(!Finite(clip.w) || Mathf.Abs(clip.w)<.00001f)return false;
            float u=.5f+.5f*clip.x/clip.w,v=.5f+.5f*clip.y/clip.w;
            if(!Finite(u) || !Finite(v))return false;
            left=Mathf.Min(left,u);right=Mathf.Max(right,u);bottom=Mathf.Min(bottom,v);top=Mathf.Max(top,v);
        }
        left=Mathf.Clamp01(left);right=Mathf.Clamp01(right);bottom=Mathf.Clamp01(bottom);top=Mathf.Clamp01(top);
        if(right<=left || top<=bottom)return false;
        output=new ImageSpaceRectangle.Bounds(left,bottom,right,top);return true;
    }
    void RefreshRegion()
    {
        if(region==null)return;
        if(!drawRegion){region.gameObject.SetActive(false);return;}
        if(!regionFrame.Cropped || regionFrame.Eye==null)return;
        var crop=regionFrame.Crop;
        bool visible=ImageSpaceRectangle.Normalize(crop.X,crop.Y,crop.X+crop.Width,crop.Y+crop.Height,regionFrame.Width,regionFrame.Height,out var normalized) &&
            ToViewport(regionFrame.AtDepth(displayDepth),Shift(normalized,regionOffset),regionFrame.Eye.projectionMatrix,out normalized);
        region.gameObject.SetActive(visible);if(visible)ImageSpaceRectangle.Place(region,normalized);
    }
    void RefreshCards()
    {
        for(int i=0;i<cardCount;i++)
        {
            var item=cards[i];
            bool visible=false;ImageSpaceRectangle.Bounds mapped=default;
            if(item.Matched && item.Frame.Eye!=null)
            {
                if(!drawRegion && !item.MotionMatched)
                    visible=ProjectTableFallback(item,out mapped);
                else visible=ToViewport(item.Frame.AtDepth(displayDepth),Shift(item.Bounds,item.Offset),item.Frame.Eye.projectionMatrix,out mapped);
            }
            item.Rect.gameObject.SetActive(visible);
            if(visible)ImageSpaceRectangle.Place(item.Rect,mapped);
        }
    }
    bool ProjectTableFallback(CardBox item,out ImageSpaceRectangle.Bounds mapped)
    {
        var old=item.Frame;var eye=old.Eye;var b=item.Bounds;mapped=default;
        var now=new Frame(eye,old.Width,old.Height,old.Crop,old.Cropped,old.Id,Time.unscaledTime,
            old.Focal,old.Principal,old.OpticalRotation,old.Calibrated,old.LensPosition,displayDepth);
        var pixels=new[]{b.Left*old.Width,(1-b.Top)*old.Height,b.Right*old.Width,(1-b.Bottom)*old.Height};
        var predicted=LiveTableTracker.Reproject(pixels,old,now,displayDepth);
        return ImageSpaceRectangle.Normalize(predicted[0],predicted[1],predicted[2],predicted[3],old.Width,old.Height,out var normalized) &&
            ToViewport(now,normalized,eye.projectionMatrix,out mapped);
    }
    static ImageSpaceRectangle.Bounds Shift(ImageSpaceRectangle.Bounds box,Vector2 offset)=>
        new ImageSpaceRectangle.Bounds(box.Left+offset.x,box.Bottom+offset.y,box.Right+offset.x,box.Top+offset.y);

    void FollowImage()
    {
        // The purple table marker is anchored to the last detected corner glyph and
        // reprojected from camera pose. Image correlation can drift onto card artwork.
        if(!drawRegion)return;
        if(reference==null || cameraManager==null || cardCount==0 || Time.unscaledTime<nextMotionAt)return;
        nextMotionAt=Time.unscaledTime+1f/12;
        if(!cameraManager.TryAcquireLatestCpuImage(out var image))return;
        using(image)
        {
            if(image.timestamp==lastImageTime)return;
            lastImageTime=image.timestamp;
            if(motionTexture==null || motionTexture.width!=reference.Width || motionTexture.height!=reference.Height)
            {
                if(motionTexture!=null)Destroy(motionTexture);
                motionTexture=new Texture2D(reference.Width,reference.Height,TextureFormat.RGBA32,false);
            }
            // Same conversion as FrameCapture, at a small size. No JPEG, inference or server request.
            var conversion=new XRCpuImage.ConversionParams{inputRect=new RectInt(0,0,image.width,image.height),
                outputDimensions=new Vector2Int(reference.Width,reference.Height),outputFormat=TextureFormat.RGBA32,
                transformation=XRCpuImage.Transformation.MirrorX};
            image.Convert(conversion,new NativeSlice<byte>(motionTexture.GetRawTextureData<byte>()));
        }
        motionImage=DisplayImageMotion.UpdateSnapshot(motionTexture,motionImage);
        offsetsX.Clear();offsetsY.Clear();
        for(int i=0;i<cardCount;i++)
        {
            var item=cards[i];
            // Track the printed index, whose texture is much stronger than a plain card centre.
            item.MotionMatched=DisplayImageMotion.Follow(reference,motionImage,item.MotionBounds,item.Offset,out var offset);
            item.Matched=item.MotionMatched || !drawRegion;
            if(!item.MotionMatched)continue;
            item.Offset=offset;offsetsX.Add(offset.x);offsetsY.Add(offset.y);
        }
        if(offsetsX.Count>0)
        {offsetsX.Sort();offsetsY.Sort();regionOffset=new Vector2(offsetsX[offsetsX.Count/2],offsetsY[offsetsY.Count/2]);}
        else region.gameObject.SetActive(false);
    }
    void LateUpdate()
    {
        if(hud==null || hud.worldCamera==null || !hud.gameObject.activeSelf)return;
        if(handRoi!=null && handRoi.TryGetDisplayDepth(out float depth))displayDepth=depth;
        hud.planeDistance=Mathf.Max(hud.worldCamera.nearClipPlane+.05f,displayDepth);
        FollowImage();RefreshRegion();RefreshCards();
        if(Time.unscaledTime-lastRegionAt>1.5f || reference!=null && offsetsX.Count==0 && lastImageTime>=0)region.gameObject.SetActive(false);
        // Keep a brief table marker through misses without showing an old location indefinitely.
        if (Time.unscaledTime - lastCardsAt > (drawRegion ? 1.5f : 2f))
            for (int i = 0; i < cardCount; i++)
                if (cards[i].Rect != null) cards[i].Rect.gameObject.SetActive(false);
    }
    static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
    internal void Hide()
    {
        if(hud!=null)hud.gameObject.SetActive(false);
        cardCount=0;lastReply=-1;regionFrame=default;lastRegionAt=lastCardsAt=-999;
        reference=null;regionOffset=default;lastImageTime=-1;offsetsX.Clear();offsetsY.Clear();
        foreach (var item in cards)
            if (item.Rect != null) item.Rect.gameObject.SetActive(false);
    }
    void OnDisable()=>Hide();
    void OnDestroy()
    {
        if(motionTexture!=null){if(Application.isPlaying)Destroy(motionTexture);else DestroyImmediate(motionTexture);}
        if(hud!=null){if(Application.isPlaying)Destroy(hud.gameObject);else DestroyImmediate(hud.gameObject);}
    }
}
