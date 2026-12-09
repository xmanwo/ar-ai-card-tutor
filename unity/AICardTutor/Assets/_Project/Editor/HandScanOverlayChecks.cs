using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Actual Unity 2D photo/HUD parity checks. No camera device, server, paid API or APK build.</summary>
public static class HandScanOverlayChecks
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Type Overlay=typeof(HandRoiProvider).Assembly.GetType("HandScanOverlay");
    static readonly Type FrameType=Overlay.GetNestedType("Frame",BindingFlags.Public|BindingFlags.NonPublic);
    static readonly Type Geometry=typeof(HandRoiProvider).Assembly.GetType("ImageSpaceRectangle");
    static readonly Type Motion=typeof(HandRoiProvider).Assembly.GetType("DisplayImageMotion");
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Flags).Invoke(target,args);
    static void Set(object target,string name,object value)
    {
        var field=target.GetType().GetField(name,Flags);if(field!=null)field.SetValue(target,value);
        else target.GetType().GetProperty(name,Flags).SetValue(target,value);
    }
    static object Get(object target,string name)=>target.GetType().GetField(name,Flags).GetValue(target);
    static object Frame(Camera eye,int id,HandCropGeometry.Crop crop,bool calibrated=false,Vector3 lens=default,float depth=.5f,float? time=null)=>
        Activator.CreateInstance(FrameType,Flags,null,new object[]{eye,1728,1728,crop,true,id,time??Time.unscaledTime,
            new Vector2(864,864),new Vector2(864,864),Quaternion.identity,calibrated,lens,depth},null);
    static object Normalize(float l,float t,float r,float b)
    {
        object[] args={l,t,r,b,1728,1728,Activator.CreateInstance(Geometry.GetNestedType("Bounds",BindingFlags.NonPublic))};
        Check((bool)Geometry.GetMethod("Normalize",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args),"Valid image rectangle rejected.");return args[6];
    }
    static object Map(object frame,object bounds,Matrix4x4 projection)
    {
        object[] args={frame,bounds,projection,Activator.CreateInstance(bounds.GetType())};
        Check((bool)Overlay.GetMethod("ToViewport",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args),"Valid image-to-HUD conversion rejected.");return args[3];
    }
    static void BoundsNear(object a,object b,string message)
    {foreach(string field in new[]{"Left","Bottom","Right","Top"})Check(Mathf.Abs((float)Get(a,field)-(float)Get(b,field))<.0001f,message+" "+field);}
    [MenuItem("Tools/AR AI Card Tutor/Check 2D recognition boxes")]
    public static void Run()
    {
        checks=0;var scene=EditorSceneManager.NewPreviewScene();Texture2D texture=null;
        try
        {
            var cameraObject=new GameObject("Eye",typeof(Camera));SceneManager.MoveGameObjectToScene(cameraObject,scene);var eye=cameraObject.GetComponent<Camera>();
            eye.fieldOfView=90;eye.aspect=1;eye.nearClipPlane=.05f;
            var owner=new GameObject("BoxFixture");SceneManager.MoveGameObjectToScene(owner,scene);
            var overlay=owner.AddComponent(Overlay);
            var crop=new HandCropGeometry.Crop(350,800,900,700);var frame=Frame(eye,1,crop);
            Call(overlay,"ShowRegion",frame);
            var canvas=(Canvas)Overlay.GetProperty("Hud",Flags).GetValue(overlay);
            Check(canvas!=null && canvas.renderMode==RenderMode.ScreenSpaceCamera && canvas.worldCamera==eye,
                "Recognition boxes are not drawn as a 2D camera HUD visible to XR.");
            Check(canvas.GetComponentsInChildren<LineRenderer>(true).Length==0,"A spatial LineRenderer remains in the 2D overlay.");
            Check(canvas.GetComponent<GraphicRaycaster>()==null && !canvas.GetComponent<CanvasGroup>().blocksRaycasts,
                "The transparent recognition HUD blocks normal UI/hand rays.");
            var region=canvas.transform.Find("RecognitionCrop").GetComponent<RectTransform>();
            var expected=Normalize(crop.X,crop.Y,crop.X+crop.Width,crop.Y+crop.Height);
            Check(Vector2.Distance(region.anchorMin,new Vector2((float)Get(expected,"Left"),(float)Get(expected,"Bottom")))<.0001f &&
                Vector2.Distance(region.anchorMax,new Vector2((float)Get(expected,"Right"),(float)Get(expected,"Top")))<.0001f,
                "The HUD's green rectangle differs from the original photo rectangle.");
            var capture=owner.AddComponent<FrameCapture>();texture=new Texture2D(1728,1728,TextureFormat.RGBA32,false);
            Set(capture,"LastTexture",texture);Set(capture,"LastScanCrop",crop);Set(capture,"LastScanCropped",true);
            var photoObject=new GameObject("Photo",typeof(RectTransform),typeof(RawImage));SceneManager.MoveGameObjectToScene(photoObject,scene);
            var photo=photoObject.GetComponent<RawImage>();photo.texture=texture;
            var photoBox=photoObject.AddComponent<ScanCropOverlay>();photoBox.Show(capture,photo);
            var original=photoObject.transform.Find("RecognitionCrop").GetComponent<RectTransform>();
            Check(original.anchorMin==region.anchorMin && original.anchorMax==region.anchorMax,"Old photo overlay and new HUD do not share identical rectangle coordinates.");
            var cards=new List<CardEntry>{CardEntry.FromLabel("Blue 5",.9f,new float[]{400,1000,470,1090}),
                CardEntry.FromLabel("Blue 5",.9f,new float[]{500,1010,570,1100}),CardEntry.FromLabel("Green 4",.3f,new float[]{700,1050,770,1140})};
            Call(overlay,"ShowCorners",frame,cards);
            Check((int)Overlay.GetProperty("ActiveCornerCount",Flags).GetValue(overlay)==3,"Duplicate faces or low-confidence raw boxes were filtered out of the display.");
            Check(canvas.GetComponentsInChildren<Image>(true).Length==16,"Green region and three card boxes must each contain four 2D edges.");
            var first=canvas.transform.Find("CardBox").GetComponent<RectTransform>();
            Check(first.anchorMax.y<.5f,"A lower-half image box was drawn above the hand in the HUD.");
            foreach(var image in canvas.GetComponentsInChildren<Image>(true))Check(!image.raycastTarget,"A rectangle edge intercepted input.");
            float depth=canvas.planeDistance;Vector2 min=first.anchorMin,max=first.anchorMax;
            eye.transform.SetPositionAndRotation(new Vector3(3,2,1),Quaternion.Euler(25,60,30));Call(overlay,"LateUpdate");
            Check(first.anchorMin==min && first.anchorMax==max && canvas.planeDistance==depth,
                "Head/world motion changed 2D box coordinates or inferred a new card depth.");
            var normalized=Normalize(432,864,864,1296);var calibrated=Frame(eye,2,crop,true);
            var mapped=Map(calibrated,normalized,Matrix4x4.Perspective(90,1,.1f,100));BoundsNear(normalized,mapped,"Matched camera FOV changed a photo rectangle.");
            var narrower=Map(calibrated,normalized,Matrix4x4.Perspective(110,1,.1f,100));
            Check((float)Get(narrower,"Left")>(float)Get(normalized,"Left"),"Different RGB/eye FOV was stretched over the full eye image.");
            var lensFrame=Frame(eye,2,crop,true,new Vector3(.04f,0,0),.4f);
            var translated=Map(lensFrame,normalized,Matrix4x4.Perspective(90,1,.1f,100));
            Check(Mathf.Abs((float)Get(translated,"Left")-(float)Get(normalized,"Left")-.05f)<.0001f,
                "A near-hand RGB lens offset was ignored; direction-only projection regressed.");
            var farLens=Map(Frame(eye,2,crop,true,new Vector3(.04f,0,0),.8f),normalized,Matrix4x4.Perspective(90,1,.1f,100));
            Check(Mathf.Abs((float)Get(farLens,"Left")-(float)Get(normalized,"Left")-.025f)<.0001f,
                "The image translation does not account for hand distance.");
            Call(overlay,"ShowFrame",Frame(eye,4,crop,true,default,.32f),cards,null);
            Check(Mathf.Abs(canvas.planeDistance-.32f)<.0001f,"The binocular display plane is still fixed at 0.5 m.");
            Call(overlay,"ShowFrame",Frame(eye,5,new HandCropGeometry.Crop(0,0,400,400),true,default,.32f,Time.unscaledTime-2),new List<CardEntry>(),null);
            Check((int)Overlay.GetProperty("ActiveCornerCount",Flags).GetValue(overlay)==3,
                "A response already stale at arrival replaced a recent display frame.");
            Check((int)Get(Get(overlay,"regionFrame"),"Id")==4,"A stale response updated the green crop independently of its card boxes.");
            CheckMotion();
            CheckPhysicalProjection(eye,crop);
            Call(overlay,"ShowCorners",Frame(eye,6,crop),new List<CardEntry>());
            Check((int)Overlay.GetProperty("ActiveCornerCount",Flags).GetValue(overlay)==0 && !first.gameObject.activeSelf,
                "The display invented retained card boxes instead of showing the latest raw result.");
            Call(overlay,"ShowCorners",frame,cards);Check((int)Overlay.GetProperty("ActiveCornerCount",Flags).GetValue(overlay)==0,"An old reply rolled the card boxes backwards.");
            Call(overlay,"Hide");Check(!canvas.gameObject.activeSelf,"Stopping Live did not hide both green and card boxes.");
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../output/scene_overlay"));Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"checks_2d.json"),"{\"checks_passed\":"+checks+",\"headset_verified\":false,\"photo_hud_2d_parity\":true}");
            Debug.Log("2D photo-to-passthrough rectangle checks passed: "+checks);
        }
        finally
        {if(texture!=null)UnityEngine.Object.DestroyImmediate(texture);EditorSceneManager.ClosePreviewScene(scene);}
    }

    static void CheckMotion()
    {
        const int size=160,dx=11,dy=-7;var texture=new Texture2D(size,size,TextureFormat.RGBA32,false);
        try
        {
            var random=new System.Random(87);var noise=new byte[size*size];random.NextBytes(noise);
            var pixels=new Color32[size*size];
            for(int y=2;y<size-2;y++)for(int x=2;x<size-2;x++)
            {
                int sum=0;for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++)sum+=noise[(y+j)*size+x+i];
                byte v=(byte)(sum/9);pixels[y*size+x]=new Color32(v,v,v,255);
            }
            texture.SetPixels32(pixels);texture.Apply();
            var snapshot=Motion.GetMethod("Snapshot",BindingFlags.Static|BindingFlags.NonPublic);
            var follow=Motion.GetMethod("Follow",BindingFlags.Static|BindingFlags.NonPublic);
            var reference=snapshot.Invoke(null,new object[]{texture,320});
            var moved=new Color32[pixels.Length];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                int sx=x-dx,sy=y-dy;
                if(sx<0 || sy<0 || sx>=size || sy>=size)continue;
                byte v=(byte)Mathf.Min(255,pixels[sy*size+sx].r+20);moved[y*size+x]=new Color32(v,v,v,255);
            }
            texture.SetPixels32(moved);texture.Apply();var current=snapshot.Invoke(null,new object[]{texture,320});
            object[] args={reference,current,Normalize(600,600,1000,1100),Vector2.zero,Vector2.zero};
            Check((bool)follow.Invoke(null,args),"Visible translated card patches were lost between inference replies.");
            Check(Vector2.Distance((Vector2)args[4],new Vector2((float)dx/size,(float)dy/size))<.003f,
                "Display motion followed stale screen coordinates instead of the image translation.");
            texture.SetPixels32(new Color32[pixels.Length]);texture.Apply();current=snapshot.Invoke(null,new object[]{texture,320});
            args=new object[]{reference,current,Normalize(600,600,1000,1100),Vector2.zero,Vector2.zero};
            Check(!(bool)follow.Invoke(null,args),"An occluded/untextured region was accepted as a matching card corner.");
        }
        finally{UnityEngine.Object.DestroyImmediate(texture);}
    }

    static void CheckPhysicalProjection(Camera eye,HandCropGeometry.Crop crop)
    {
        var owner=new GameObject("CalibrationFixture");
        try
        {
            var provider=owner.AddComponent<HandRoiProvider>();Call(provider,"SetLive",true);
            var calibration=(QuestRgbCalibration)Get(provider,"calibration");
            // Actual Quest Camera2 metadata read from this headset, not an identity-only fixture.
            var lens=new Pose(new Vector3(-.0323805f,-.01695497f,.06235476f),
                Quaternion.Inverse(new Quaternion(.99518633f,-.00013317f,-.00299101f,.09795541f).normalized)*Quaternion.Euler(180,0,0));
            Set(calibration,"LeftOpticalFromHead",(Pose?)lens);calibration.OpticalFromHead.Add(lens);
            var focal=new Vector2(1168.38f,1168.38f);var principal=new Vector2(866.41217f,862.59009f);
            var intrinsics=new UnityEngine.XR.ARSubsystems.XRCameraIntrinsics(focal,principal,new Vector2Int(1728,1728));
            var point=new Vector3(-.18f,-.26f,.32f);object[] args={point,intrinsics,1728,1728,Vector2.zero};
            Check((bool)Call(provider,"Project",args),"Tracked hand could not project into the RGB image.");
            var pixel=(Vector2)args[4];Check(pixel.y>864,"A hand below eye level projected into the upper half of the JPEG.");
            var frame=Activator.CreateInstance(FrameType,Flags,null,new object[]{eye,1728,1728,crop,true,10,Time.unscaledTime,
                focal,principal,lens.rotation,true,lens.position,point.z},null);
            var bounds=Map(frame,Normalize(pixel.x-3,pixel.y-3,pixel.x+3,pixel.y+3),Matrix4x4.Perspective(90,1,.05f,100));
            float cx=((float)Get(bounds,"Left")+(float)Get(bounds,"Right"))*.5f;
            float cy=((float)Get(bounds,"Bottom")+(float)Get(bounds,"Top"))*.5f;
            Check(Mathf.Abs(cx-(.5f+.5f*point.x/point.z))<.0001f && Mathf.Abs(cy-(.5f+.5f*point.y/point.z))<.0001f,
                "Forward hand crop and inverse HUD projection disagree under real lens rotation/translation.");
        }
        finally{UnityEngine.Object.DestroyImmediate(owner);}
    }
}
