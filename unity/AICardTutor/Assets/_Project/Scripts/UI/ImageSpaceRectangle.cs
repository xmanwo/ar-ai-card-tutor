using UnityEngine;
using UnityEngine.UI;

/// <summary>Shared photo/HUD rectangle convention: full JPEG pixels, top-left origin, one Y flip.</summary>
internal static class ImageSpaceRectangle
{
    internal readonly struct Bounds
    {
        public readonly float Left,Bottom,Right,Top;
        public Bounds(float left,float bottom,float right,float top){Left=left;Bottom=bottom;Right=right;Top=top;}
    }
    internal static bool Normalize(float left,float top,float right,float bottom,int width,int height,out Bounds bounds)
    {
        bounds=default;
        if(width<=0 || height<=0 || !HandCropGeometry.Finite(left) || !HandCropGeometry.Finite(top) ||
            !HandCropGeometry.Finite(right) || !HandCropGeometry.Finite(bottom) || right<=left || bottom<=top)return false;
        left=Mathf.Max(0,left);top=Mathf.Max(0,top);right=Mathf.Min(width,right);bottom=Mathf.Min(height,bottom);
        if(right<=left || bottom<=top)return false;
        bounds=new Bounds(left/width,1-bottom/height,right/width,1-top/height);return true;
    }
    internal static void Place(RectTransform rect,Bounds bounds)
    {
        rect.anchorMin=new Vector2(bounds.Left,bounds.Bottom);rect.anchorMax=new Vector2(bounds.Right,bounds.Top);
        rect.offsetMin=rect.offsetMax=Vector2.zero;
    }
    internal static RectTransform Create(Transform parent,string name,Color colour,float thickness=2)
    {
        var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();rect.SetParent(parent,false);
        Edge(rect,"Top",new Vector2(0,1),Vector2.one,new Vector2(0,thickness),colour);
        Edge(rect,"Bottom",Vector2.zero,new Vector2(1,0),new Vector2(0,thickness),colour);
        Edge(rect,"Left",Vector2.zero,new Vector2(0,1),new Vector2(thickness,0),colour);
        Edge(rect,"Right",new Vector2(1,0),Vector2.one,new Vector2(thickness,0),colour);return rect;
    }
    internal static void Colour(RectTransform rect,Color colour)
    {foreach(var image in rect.GetComponentsInChildren<Image>(true))image.color=colour;}
    static void Edge(Transform parent,string name,Vector2 min,Vector2 max,Vector2 size,Color colour)
    {
        var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();rect.SetParent(parent,false);
        rect.anchorMin=min;rect.anchorMax=max;rect.sizeDelta=size;rect.anchoredPosition=Vector2.zero;
        var image=rect.gameObject.AddComponent<Image>();image.color=colour;image.raycastTarget=false;
    }
}
