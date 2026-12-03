using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Offline Live zone, draw, table and penalty checks in an isolated scene.</summary>
public static class LiveSceneChecks
{
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static int checks;
    static GameObject root;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
    static object Call(object target,string method,params object[] args)=>target.GetType().GetMethod(method,Flags).Invoke(target,args);
    static object Get(object target,string name)
    {var property=target.GetType().GetProperty(name,Flags);return property!=null ? property.GetValue(target) : target.GetType().GetField(name,Flags).GetValue(target);}
    static CardEntry Card(string label,float x=10,float y=10)
    {var c=CardEntry.FromLabel(label,.9f,new[]{x,y,x+20,y+30});c.matchingObservations=5;return c;}
    static List<CardEntry> Cards(params string[] labels)
    {var result=new List<CardEntry>();for(int i=0;i<labels.Length;i++)result.Add(Card(labels[i],10+i*40));return result;}
    static GameSessionState Session(string top,params string[] hand)
    {
        var go=new GameObject("Live scene session");go.transform.SetParent(root.transform);
        var s=go.AddComponent<GameSessionState>();
        if(hand.Length>0)Check(s.TrySave(ScanTarget.Hand,Cards(hand),null,out _),"Could not initialize hand.");
        if(top!=null)Check(s.TrySave(ScanTarget.Discard,Cards(top),null,out _),"Could not initialize top.");
        return s;
    }
    static bool Apply(GameSessionState s,List<CardEntry> cards,RuleSet rules=null)=>s.TryApplyLiveHandScan(cards,s.Hand.Count,rules,out _);
    static bool Top(GameSessionState s,CardEntry card)=>(bool)Call(s,"TryApplyLiveTop",card,null);

    [MenuItem("Tools/AR AI Card Tutor/Check Live zones draws and table rules")]
    public static void Run()
    {
        LiveHandStabilityChecks.Run();
        checks=0;var scene=EditorSceneManager.NewPreviewScene();root=new GameObject("Live scene checks");SceneManager.MoveGameObjectToScene(root,scene);
        var rules=ScriptableObject.CreateInstance<RuleSet>();
        try
        {
            Geometry();Zones();Draws();Rules(rules);Table(rules);
            string dir=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../output/live_scene"));Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"checks.json"),"{\"checks_passed\":"+checks+",\"network_requests\":0,\"headset_verified\":false}");
            Debug.Log("Live scene checks passed: "+checks);
        }
        finally{UnityEngine.Object.DestroyImmediate(rules);EditorSceneManager.ClosePreviewScene(scene);root=null;}
    }
    static void Geometry()
    {
        var a=Card("Green 4",10);var b=Card("Green 4",50);var visible=new List<CardEntry>{a,b};
        Check(!LiveDrawGeometry.SuspiciousAddition(b,visible),"Close identical adjacent cards were blocked.");
        b.bbox=new float[]{310,10,330,40};
        Check(LiveDrawGeometry.SuspiciousAddition(b,visible),"Distant opposite indices with no intervening cards were admitted.");
        visible.Add(Card("Blue 5",150));
        Check(!LiveDrawGeometry.SuspiciousAddition(b,visible),"A distant identical card with intervening cards was blocked.");
        a.cardBounds=new float[]{0,0,180,270};b.cardBounds=(float[])a.cardBounds.Clone();
        Check(LiveDrawGeometry.SuspiciousAddition(b,visible),"Indices of one measured body were admitted twice.");
        b.cardBounds=new float[]{280,0,460,270};a.ownershipConfidence=b.ownershipConfidence=.85f;visible.RemoveAt(2);
        Check(!LiveDrawGeometry.SuspiciousAddition(b,visible),"Independent high-confidence card bodies were merged.");
        b.bbox=null;b.cardBounds=null;
        Check(LiveDrawGeometry.SuspiciousAddition(b,visible),"An identical addition without spatial evidence was admitted.");
        b=Card("Red 3",50);b.duplicateSuspect=true;
        Check(LiveDrawGeometry.SuspiciousAddition(b,new[]{b}),"Server ownership warning was ignored.");
    }
    static void Zones()
    {
        var crop=new HandCropGeometry.Crop(100,100,200,200);
        var inside=Card("Blue 5",130,130);var outside=Card("Red 3",400,130);
        Check(LiveSceneZones.HandOnly(new[]{inside,outside},crop).Count==1,"Hand admitted a corner outside green.");
        Check(!LiveSceneZones.OutsideHand(inside,crop) && LiveSceneZones.OutsideHand(outside,crop),"Hand and table overlap.");
        outside.cardBounds=new float[]{250,90,450,350};
        Check(!LiveSceneZones.OutsideHand(outside,crop),"A held card body crossing green became a table card.");
        var second=Card("Blue 5",160,190);inside.cardBounds=new float[]{110,110,210,270};second.cardBounds=(float[])inside.cardBounds.Clone();
        inside.ownershipConfidence=second.ownershipConfidence=.85f;inside.duplicateSuspect=second.duplicateSuspect=true;
        var unique=LiveSceneZones.HandOnly(new[]{inside,second},crop);
        Check(unique.Count==1 && !unique[0].duplicateSuspect,"Common-body indices did not coalesce into one useful observation.");
        second.cardBounds=new float[]{230,110,330,270};
        Check(LiveSceneZones.UniqueBodies(new[]{inside,second}).Count==2,"Distinct same-face bodies were merged by label.");
        var copy=CardEntry.Snapshot(inside);copy.bbox[0]=0;copy.cardBounds[0]=0;
        Check(inside.bbox[0]==130 && inside.cardBounds[0]==110,"Evidence snapshots shared mutable coordinates.");
    }
    static void Draws()
    {
        var s=Session("Red 5","Green 4");
        var added=Cards("Green 4","Blue 1");
        Check(!Apply(s,added) && s.DrawVerificationRounds==1,"Draw did not start round verification.");
        Check(!Apply(s,added) && s.DrawVerificationRounds==2,"Draw verification reset between stable rounds.");
        Apply(s,Cards("Green 4"));
        Check(s.DrawVerificationRounds==0 && !Apply(s,added),"An absent addition did not restart verification.");
        Apply(s,added);Check(Apply(s,added) && s.Hand.Count==2,"Three new matching rounds did not admit draw.");
        var opposite=Session("Red 5","Green 4");
        for(int i=0;i<8;i++)
        {
            var pair=new List<CardEntry>{Card("Green 4",10),Card("Green 4",310)};
            Check(!Apply(opposite,pair) && opposite.Hand.Count==1,"Repeated second corner became a drawn card.");
        }
        var intervening=Session("Red 5","Green 4","Blue 1");
        var fan=new List<CardEntry>{Card("Green 4",10),Card("Blue 1",150),Card("Green 4",310)};
        Apply(intervening,fan);Apply(intervening,fan);
        Check(Apply(intervening,fan) && intervening.Hand.Count==3,"Intervening-card evidence could not admit a real identical draw.");
    }
    static void Rules(RuleSet rules)
    {
        rules.drawTwoStacking=rules.wildDrawFourStacking=true;
        var s=Session(null,"Blue Draw 2","Blue 1");Call(s,"ConfigureLiveRules",rules);
        Check(Top(s,Card("Red Draw 2")) && s.LiveRules.PendingPenalty==2,"New +2 did not establish conditional draw advice.");
        int revision=s.LiveRules.Revision;
        for(int i=0;i<10;i++)Top(s,Card("Red Draw 2"));
        Check(s.LiveRules.PendingPenalty==2 && s.LiveRules.Revision==revision,"Repeated frames counted a static +2 repeatedly.");
        var engine=new LiveRuleEngine(rules,s.LiveRules);
        Check(engine.Check(s.Hand[0],s.Hand,s.Discard,s.ActiveColor).Legal,"Enabled same-type +2 stack was blocked.");
        Check(!engine.Check(s.Hand[1],s.Hand,s.Discard,s.ActiveColor).Legal,"Ordinary card bypassed pending draw penalty.");
        rules.drawTwoStacking=false;
        Check(!new LiveRuleEngine(rules,s.LiveRules).Check(s.Hand[0],s.Hand,s.Discard,s.ActiveColor).Legal,"Disabled stacking was ignored.");
        rules.drawTwoStacking=true;
        Check((bool)Call(s,"ConfirmLiveSameStack") && s.LiveRules.PendingPenalty==4,"Explicit same-face stack failed.");
        Check(!(bool)Call(s,"ConfirmLiveSameStack") && s.LiveRules.PendingPenalty==4,"Same-face confirmation double-counted one event.");
        s.LiveRules.Settle();Check(s.LiveRules.PendingPenalty==0,"Settling did not clear draw advice.");
        Top(s,Card("Yellow Draw 2"));
        var pay=Cards("Blue Draw 2","Blue 1","Green 7","Yellow 9");
        Apply(s,pay,rules);Apply(s,pay,rules);
        Check(Apply(s,pay,rules) && s.Hand.Count==4 && s.LiveRules.PendingPenalty==0,"A verified two-card penalty draw failed.");
        var partial=Session(null,"Blue 1");Call(partial,"ConfigureLiveRules",rules);Top(partial,Card("Wild Draw 4"));
        Check(partial.WaitingForWildDiscard && partial.LiveRules.SuggestedDraw(partial.Hand,partial.Discard,null,rules)==4,"+4 draw advice required an invented colour.");
        for(int i=0;i<3;i++)Apply(partial,Cards("Blue 1","Green 7"),rules);
        Check(partial.Hand.Count==2 && partial.LiveRules.PendingPenalty==3,"Partial penalty payment did not reduce remaining count.");
        Top(partial,Card("Red 9"));Check(partial.LiveRules.PendingPenalty==0 && !partial.WaitingForWildDiscard,"New ordinary top retained obsolete penalty/colour state.");
        var own=Session("Red 5","Red Draw 2","Blue 1");Call(own,"ConfigureLiveRules",rules);
        Check(!Top(own,Card("Red Draw 2")) && own.Discard.DisplayName=="Red 5","Own candidate top replaced the prior rule basis before a play.");
        Check(!Apply(own,Cards("Blue 1"),rules) && Apply(own,Cards("Blue 1"),rules),"Own legal +2 did not use two disappearance rounds.");
        Check(own.Hand.Count==1 && own.LiveRules.PendingPenalty==2 && own.LastPlayed==own.Discard,"Own +2 did not transfer exactly once.");
        Top(own,Card("Red Draw 2"));Check(own.LiveRules.PendingPenalty==2,"Table confirmation double-counted own +2.");
        var external=Session("Red 5","Blue Draw 2","Blue 1");Call(external,"ConfigureLiveRules",rules);
        Top(external,Card("Blue Draw 2"));Apply(external,Cards("Blue Draw 2","Blue 1"),rules);
        Check(external.Discard.DisplayName=="Blue Draw 2" && external.Hand.Count==2,"An external identical copy consumed a held card.");
        var cross=Session(null,"Wild Draw 4","Blue Draw 2");Call(cross,"ConfigureLiveRules",rules);Top(cross,Card("Yellow Draw 2"));
        Check(!new LiveRuleEngine(rules,cross.LiveRules).Check(cross.Hand[0],cross.Hand,cross.Discard,cross.ActiveColor).Legal,"Cross-type +4 on +2 was allowed.");
    }
    static void Table(RuleSet rules)
    {
        var assembly=typeof(CardScanClient).Assembly;var trackerType=assembly.GetType("LiveTableTracker");
        var overlayType=assembly.GetType("HandScanOverlay");var frameType=overlayType.GetNestedType("Frame",BindingFlags.NonPublic);
        var tracker=Activator.CreateInstance(trackerType,true);
        var eyeGo=new GameObject("Test eye");eyeGo.transform.SetParent(root.transform);var eye=eyeGo.AddComponent<Camera>();
        var crop=new HandCropGeometry.Crop(100,100,200,200);
        Func<int,object> frame=id=>Activator.CreateInstance(frameType,new object[]{eye,1000,800,crop,true,id,Time.unscaledTime,
            new Vector2(700,700),new Vector2(500,400),Quaternion.identity,true,Vector3.zero,.5f});
        var s=Session(null,"Blue 1");Call(s,"ConfigureLiveRules",rules);
        var visible=new List<CardEntry>{Card("Red 5",500,400)};
        for(int i=1;i<=5;i++)
        {
            var c=(CardEntry)Call(tracker,"Observe",frame(i),visible,null);
            Check((int)Get(tracker,"Votes")==i,"Table votes did not count unique frames.");
            if(i<5)Check(s.Discard==null,"Unverified top changed rule basis.");else Top(s,c);
        }
        Call(tracker,"Observe",frame(5),visible,null);Check((int)Get(tracker,"Votes")==5,"Repeated frame increased table votes.");
        var wrong=new List<CardEntry>{Card("Yellow 7",500,400)};
        Call(tracker,"Observe",frame(6),wrong,null);
        Check((int)Get(tracker,"Votes")==1 && s.Discard.DisplayName=="Red 5","One wrong table result changed confirmed top.");
        Call(tracker,"Observe",frame(7),new List<CardEntry>{Card("Green 9",900,700)},null);
        Check(Get(tracker,"Candidate")==null && s.Discard.DisplayName=="Red 5","Table lock jumped to a distant card.");
        var ambiguous=Activator.CreateInstance(trackerType,true);
        var two=new List<CardEntry>{Card("Red 5",500,400),Card("Yellow 7",800,600)};
        Check(Call(ambiguous,"Observe",frame(1),two,null)==null && (bool)Get(ambiguous,"Ambiguous"),"Multiple unseeded table cards chose a random top.");
        var seeded=Activator.CreateInstance(trackerType,true);
        Check(((CardEntry)Call(seeded,"Observe",frame(1),two,s.Discard)).DisplayName=="Red 5","Unique seed top could not select table location.");
        var before=frame(20);eye.transform.position=new Vector3(.1f,0,0);eye.transform.rotation=Quaternion.Euler(0,10,0);
        var atDepth=Call(before,"AtDepth",.9f);
        Check((Vector3)Get(atDepth,"CapturePosition")==Vector3.zero && (Quaternion)Get(atDepth,"CaptureRotation")==Quaternion.identity,"Changing overlay depth recaptured the head pose at response time.");
        eye.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
        var same=(float[])trackerType.GetMethod("Reproject",Flags).Invoke(null,new object[]{new float[]{500,400,520,430},before,frame(21),.9f});
        Check(Mathf.Abs(same[0]-500)<.01f && Mathf.Abs(same[3]-430)<.01f,"Stationary table reprojection moved its box.");
        var overlay=root.AddComponent(overlayType);Call(overlay,"StyleAsTable");
        Check(!(bool)Get(overlay,"drawRegion") && ((Color)Get(overlay,"cardTint")).b>.99f,"Purple table overlay reused the green hand region.");
        Call(overlay,"ShowFrame",frame(30),visible,null);
        var hud=(Canvas)Get(overlay,"Hud");
        Check(hud!=null && hud.renderMode==RenderMode.ScreenSpaceCamera,"Table boxes became world-space objects.");
        Check(!hud.transform.Find("RecognitionCrop").gameObject.activeSelf,"Table overlay drew an extra green crop.");
    }
}
