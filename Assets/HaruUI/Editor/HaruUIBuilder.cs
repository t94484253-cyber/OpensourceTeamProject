using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor;
using UnityEditor.Events;

public class HaruSpriteImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if(!assetPath.StartsWith("Assets/HaruUI/Sprites/")) return;
        var t=(TextureImporter)assetImporter;
        t.textureType=TextureImporterType.Sprite;
        t.spriteImportMode=SpriteImportMode.Single;
        t.alphaIsTransparency=true;
        t.mipmapEnabled=false;
        t.textureCompression=TextureImporterCompression.Uncompressed;
        t.maxTextureSize=2048;
        string n=System.IO.Path.GetFileNameWithoutExtension(assetPath);
        if(n=="card" || n=="pill" || n.StartsWith("button_"))
            t.spriteBorder=new Vector4(100,100,100,100);
    }
}

public static class HaruUIBuilder
{
    static Font font;
    static Color C(string s) { Color c; ColorUtility.TryParseHtmlString(s,out c); return c; }
    static Sprite S(string n) { return AssetDatabase.LoadAssetAtPath<Sprite>("Assets/HaruUI/Sprites/"+n+".png"); }
    static RectTransform Box(string name,Transform parent,float x,float y,float w,float h)
    {
        var go=new GameObject(name,typeof(RectTransform));var r=go.GetComponent<RectTransform>();r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=new Vector2(0,1); r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
    }
    static Image Picture(string name,Transform parent,float x,float y,float w,float h,string sprite,string color="#FFFFFF")
    {
        var r=Box(name,parent,x,y,w,h);var im=r.gameObject.AddComponent<Image>();im.sprite=S(sprite);im.color=C(color);
        im.type=(sprite=="card" || sprite=="pill" || sprite.StartsWith("button_"))?Image.Type.Sliced:Image.Type.Simple;
        im.raycastTarget=false;return im;
    }
    static Text Label(string name,Transform parent,string text,float x,float y,float w,float h,int size,string color="#203B38",bool bold=false)
    {
        var r=Box(name,parent,x,y,w,h);var t=r.gameObject.AddComponent<Text>();t.font=font;t.text=text;t.fontSize=size;t.color=C(color);
        t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;t.raycastTarget=false;t.verticalOverflow=VerticalWrapMode.Truncate;return t;
    }
    static Button Click(Image image)
    {
        image.raycastTarget=true;var b=image.gameObject.AddComponent<Button>();b.targetGraphic=image;
        var colors=b.colors;colors.highlightedColor=C("#EDF6F1");colors.pressedColor=C("#BDD8CC");b.colors=colors;return b;
    }
    [MenuItem("Haru UI/Create Demo Canvas")]
    public static void Build()
    {
        font=Selection.activeObject as Font;
        if(!font)
        {
#if UNITY_2022_2_OR_NEWER
            font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            font=Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            Debug.LogWarning("한글 폰트를 선택하지 않았습니다. 한글 지원 TTF 폰트를 프로젝트에 넣고 선택한 뒤 다시 생성하거나 Text의 Font를 교체하세요.");
        }
        var go=new GameObject("HaruUI_Demo",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        Undo.RegisterCreatedObjectUndo(go,"Create Haru UI");go.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
        var scaler=go.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(570,1024);scaler.matchWidthOrHeight=0.5f;
        var root=Box("DesignRoot",go.transform,0,0,570,1024);root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);root.anchoredPosition=Vector2.zero;
        var bg=Picture("Background",root,0,0,570,1024,"", "#F0F7F4");bg.rectTransform.anchorMin=Vector2.zero;bg.rectTransform.anchorMax=Vector2.one;bg.rectTransform.offsetMin=bg.rectTransform.offsetMax=Vector2.zero;
        var nav=go.AddComponent<HaruNavigation>();nav.pages=new GameObject[4];nav.tabIcons=new Image[4];nav.tabLabels=new Text[4];
        string[] names={"홈","시간표","알림","설정"};string[] icons={"home","calendar","bell","settings"};
        for(int i=0;i<4;i++)
        {
            var page=Box("Page_"+i,root,0,0,570,936);nav.pages[i]=page.gameObject;
            if(i>0){Label("Heading",page,names[i],30,70,510,60,32,bold:true);Label("Placeholder",page,"이 화면에 "+names[i]+" 기능을 연결하세요.",30,155,510,100,22);}
        }
        Transform home=nav.pages[0].transform;
        Picture("BrandIcon",home,28,45,32,32,"icon_calendar_primary");Label("Brand",home,"하루준비",70,43,350,50,29,"#205B49",true);
        Picture("Profile",home,495,42,47,47,"icon_user_primary");
        Label("Date",home,"10월 28일 수요일",32,125,500,40,24,bold:true);
        Label("Advice",home,"우산과 겉옷을\n챙겨주세요",32,168,350,110,41,"#28765F",true);
        Picture("Umbrella",home,368,185,80,80,"icon_umbrella_primary");Picture("Jacket",home,459,185,80,80,"icon_jacket_primary");
        Label("AdviceDetail",home,"오후에 비가 오고, 일교차가 커요",32,279,510,34,21,"#75817F");
        Picture("WeatherCard",home,18,327,534,100,"card");Label("WeatherTitle",home,"학교 날씨",38,358,120,40,22,bold:true);
        Picture("Cloud",home,160,353,57,48,"icon_cloud_muted");Label("Temperature",home,"14°",226,349,90,60,40,"#28765F",true);
        Label("Conditions",home,"흐림",310,366,65,30,18);Label("WeatherValues",home,"최저 10° · 최고 21°\n일교차 11°\n강수 확률 70%",391,341,155,85,17);
        Picture("DepartureCard",home,18,443,534,231,"card");Picture("Bus",home,38,461,26,26,"icon_bus_primary");
        Label("DepartureHeading",home,"오늘의 출발",73,460,300,35,24,bold:true);Label("DepartureTime",home,"08:20",49,498,260,90,64,"#28765F",true);
        Picture("CountdownPill",home,303,501,226,46,"pill");Label("Countdown",home,"20분 뒤 출발해요",322,508,215,38,22,"#28765F",true);
        Label("TravelDuration",home,"이동 40분 · 여유 10분",321,554,215,34,18,"#75817F");
        Picture("RouteLine",home,97,612,375,5,"","#D4DEDB");Picture("RouteProgress",home,97,612,190,5,"","#28765F");
        string[] steps={"done","current","future"};string[] stepLabels={"준비","출발","도착"};
        for(int i=0;i<3;i++){Picture("Step_"+i,home,80+190*i,598,34,34,"step_"+steps[i]);Label("StepLabel_"+i,home,stepLabels[i],78+190*i,639,70,27,18,bold:true);}
        Picture("ClassCard",home,18,691,534,201,"card");Picture("Graduation",home,39,710,29,29,"icon_graduation_primary");
        Label("ClassHeading",home,"첫 강의",74,707,200,35,24,bold:true);Label("ClassTime",home,"09:10",53,746,220,67,55,"#28765F",true);
        Label("ClassName",home,"오픈소스활용",285,741,240,43,27,bold:true);Label("Classroom",home,"공학관 301호",308,785,220,32,19,"#75817F");Picture("Pin",home,282,787,21,25,"icon_pin_muted");
        var toggle=Picture("NotificationButton",home,32,826,506,51,"button_normal");var button=Click(toggle);
        var states=new SpriteState();states.pressedSprite=S("button_pressed");states.disabledSprite=S("button_disabled");button.transition=Selectable.Transition.SpriteSwap;button.spriteState=states;
        Picture("Bell",home,150,838,25,25,"icon_bell_white");nav.notificationLabel=Label("NotificationLabel",home,"출발 알림 켜짐 · 시제품",185,837,350,35,21,"#FFFFFF",true);
        UnityEventTools.AddPersistentListener(button.onClick,nav.ToggleNotificationPreview);
        Label("DemoNotice",home,"예시 화면 · 가상 데이터",185,908,350,28,17,"#75817F");
        Picture("BottomBar",root,0,947,570,77,"","#FFFFFF");
        for(int i=0;i<4;i++)
        {
            var target=Picture("Tab_"+i,root,i*142.5f,948,142.5f,76,"","#FFFFFF");var b=Click(target);
            nav.tabIcons[i]=Picture("Icon",target.transform,53,6,35,35,"icon_"+icons[i]+"_white");
            nav.tabLabels[i]=Label("Label",target.transform,names[i],0,45,142.5f,27,18);nav.tabLabels[i].alignment=TextAnchor.MiddleCenter;
            UnityEventTools.AddIntPersistentListener(b.onClick,nav.OpenPage,i);
        }
        if(Object.FindObjectOfType<EventSystem>()==null)
        {
            var es=new GameObject("EventSystem",typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            var type=System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if(type!=null) es.AddComponent(type); else es.AddComponent<StandaloneInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
            Undo.RegisterCreatedObjectUndo(es,"Create EventSystem");
        }
        nav.OpenPage(0);Selection.activeGameObject=go;EditorUtility.SetDirty(go);
        Debug.Log("하루준비 화면 생성 완료. 화면 잘림 방지 영역, 스크롤과 실제 서비스 연결은 프로젝트에 맞춰 추가하세요.");
    }
}
