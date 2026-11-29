using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// 이 구성요소와 CommuteController를 같은 빈 오브젝트에 붙입니다.
[RequireComponent(typeof(CommuteController))]
public class CommuteAutoUI : MonoBehaviour
{
    [SerializeField] Font koreanFont;
    Font font;
    DefaultControls.Resources resources;
    void Awake()
    {
        font = koreanFont;
        if (!font) {
#if UNITY_2022_2_OR_NEWER
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        }
        if (!EventSystem.current) {
            GameObject es = new GameObject("CommuteEventSystem", typeof(EventSystem));
            es.transform.SetParent(transform, false);
#if ENABLE_INPUT_SYSTEM
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }
        GameObject root = new GameObject("CommuteCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920); scaler.matchWidthOrHeight = .5f;
        RectTransform background = Rect("Background", root.transform, 0, 0, 1, 1);
        background.gameObject.AddComponent<Image>().color = new Color32(245, 246, 248, 255);
        Label("교통 · 캠퍼스 지도", background, .04f, .91f, .73f, .96f, 43);
        Button back = Button("돌아가기", background, .76f, .91f, .96f, .955f);
        Dropdown days = Dropdown(background, .04f, .85f, .32f, .90f);
        Dropdown buildings = Dropdown(background, .35f, .85f, .96f, .90f);
        RectTransform mapRect = Rect("CampusMap", background, .04f, .665f, .96f, .835f);
        CampusTileMap map = mapRect.gameObject.AddComponent<CampusTileMap>();
        Text mapStatus = Label("지도 준비 중", background, .04f, .615f, .96f, .64f, 21);
        map.Configure(font, mapStatus);
        // 저작권 표시는 지도 아래에 상시 노출합니다.
        Button attribution = Button("© OpenStreetMap contributors", background, .04f, .64f, .72f, .665f);
        attribution.onClick.AddListener(map.OpenAttribution);
        Button minus = Button("-", background, .75f, .64f, .85f, .665f);
        Button plus = Button("+", background, .86f, .64f, .96f, .665f);
        minus.onClick.AddListener(map.ZoomOut); plus.onClick.AddListener(map.ZoomIn);
        Button campus = Button("캠퍼스", background, .04f, .57f, .28f, .61f);
        Button location = Button("현재 위치", background, .30f, .57f, .56f, .61f);
        Button search = Button("현재 위치로 검색", background, .58f, .57f, .96f, .61f);
        Text status = Label("", background, .04f, .525f, .96f, .565f, 24);
        GameObject scrollObj = DefaultControls.CreateScrollView(resources);
        scrollObj.name = "RouteResults";
        Place(scrollObj.GetComponent<RectTransform>(), background, .04f, .02f, .96f, .52f);
        ScrollRect scroll = scrollObj.GetComponent<ScrollRect>();
        scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
        if (scroll.horizontalScrollbar) { Destroy(scroll.horizontalScrollbar.gameObject); scroll.horizontalScrollbar = null; }
        RectTransform content = scroll.content;
        content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1); content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;
        // 내용 칸: 위에서 아래로 쌓는 레이아웃 (안내 글 → 경로 카드들)
        VerticalLayoutGroup list = content.gameObject.AddComponent<VerticalLayoutGroup>();
        list.spacing = 16; list.padding = new RectOffset(6, 6, 6, 12);
        list.childControlWidth = true; list.childControlHeight = true;
        list.childForceExpandWidth = true; list.childForceExpandHeight = false;
        GameObject headObj = new GameObject("Header", typeof(RectTransform));
        headObj.transform.SetParent(content, false);
        Text result = headObj.AddComponent<Text>();
        result.font = font; result.fontSize = 24; result.color = new Color32(35, 45, 60, 255);
        result.alignment = TextAnchor.UpperLeft; result.supportRichText = false;
        result.horizontalOverflow = HorizontalWrapMode.Wrap;
        result.verticalOverflow = VerticalWrapMode.Overflow;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        GameObject cardsObj = new GameObject("RouteCards", typeof(RectTransform));
        cardsObj.transform.SetParent(content, false);
        VerticalLayoutGroup cardList = cardsObj.AddComponent<VerticalLayoutGroup>();
        cardList.spacing = 16;
        cardList.childControlWidth = true; cardList.childControlHeight = true;
        cardList.childForceExpandWidth = true; cardList.childForceExpandHeight = false;
        foreach (Text t in root.GetComponentsInChildren<Text>(true)) {
            t.font = font; t.supportRichText = false;
        }
        GetComponent<CommuteController>().ConfigureCards(cardsObj.GetComponent<RectTransform>(), font);
        GetComponent<CommuteController>().ConfigureUI(map, days, buildings, result, status, search, back, campus, location);
    }
    RectTransform Rect(string name, Transform parent, float l, float b, float r, float t)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        RectTransform rect = obj.GetComponent<RectTransform>(); Place(rect, parent, l, b, r, t); return rect;
    }
    void Place(RectTransform rect, Transform parent, float l, float b, float r, float t)
    {
        rect.SetParent(parent, false); rect.anchorMin = new Vector2(l, b); rect.anchorMax = new Vector2(r, t);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
    Text Label(string title, Transform parent, float l, float b, float r, float t, int size)
    {
        Text text = Rect(title, parent, l, b, r, t).gameObject.AddComponent<Text>();
        text.font = font; text.fontSize = size; text.text = title;
        text.color = new Color32(35, 45, 60, 255); text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false; return text;
    }
    Button Button(string title, Transform parent, float l, float b, float r, float t)
    {
        GameObject obj = DefaultControls.CreateButton(resources); obj.name = title;
        Place(obj.GetComponent<RectTransform>(), parent, l, b, r, t);
        Text text = obj.GetComponentInChildren<Text>(); text.text = title; text.font = font; text.fontSize = 25;
        return obj.GetComponent<Button>();
    }
    Dropdown Dropdown(
     Transform parent,
     float l, float b,
     float r, float t
 )
    {
        // 요일 한 줄의 높이
        const float rowHeight = 72f;

        Color textColor = new Color32(30, 40, 55, 255);

        // 닫힌 상태의 선택 상자
        RectTransform root = Rect(
            "SelectionDropdown",
            parent,
            l, b, r, t
        );

        Image rootImage = root.gameObject.AddComponent<Image>();
        rootImage.color = Color.white;

        Dropdown dropdown = root.gameObject.AddComponent<Dropdown>();
        dropdown.targetGraphic = rootImage;

        Text caption = Label(
            "",
            root,
            0f, 0f, 1f, 1f,
            29
        );

        caption.alignment = TextAnchor.MiddleLeft;
        caption.color = textColor;

        caption.rectTransform.offsetMin = new Vector2(20f, 4f);
        caption.rectTransform.offsetMax = new Vector2(-45f, -4f);

        dropdown.captionText = caption;

        Label(
            "▼",
            root,
            0.82f, 0f, 1f, 1f,
            20
        );

        // 펼쳐지는 목록 전체
        RectTransform template = Rect(
            "Template",
            root,
            0f, 0f, 1f, 0f
        );

        template.pivot = new Vector2(0.5f, 1f);
        template.sizeDelta = new Vector2(0f, 520f);
        template.anchoredPosition = new Vector2(0f, -4f);

        Image templateImage =
            template.gameObject.AddComponent<Image>();

        templateImage.color = Color.white;

        ScrollRect scroll =
            template.gameObject.AddComponent<ScrollRect>();

        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        // 목록이 실제로 보이는 영역
        RectTransform viewport = Rect(
            "Viewport",
            template,
            0f, 0f, 1f, 1f
        );

        viewport.gameObject.AddComponent<RectMask2D>();

        // 요일 항목들이 들어가는 영역
        RectTransform content = Rect(
            "Content",
            viewport,
            0f, 1f, 1f, 1f
        );

        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = new Vector2(0f, rowHeight);
        content.anchoredPosition = Vector2.zero;

        // 요일 한 줄의 원본
        // 각 줄의 위치는 Dropdown이 자동으로 계산
        RectTransform itemRect = Rect(
            "Item",
            content,
            0f, 1f, 1f, 1f
        );

        itemRect.pivot = new Vector2(0.5f, 0.5f);
        itemRect.sizeDelta = new Vector2(0f, rowHeight);

        itemRect.anchoredPosition =
            new Vector2(0f, -rowHeight / 2f);

        Image itemBackground =
            itemRect.gameObject.AddComponent<Image>();

        itemBackground.color = Color.white;

        Toggle itemToggle =
            itemRect.gameObject.AddComponent<Toggle>();

        itemToggle.targetGraphic = itemBackground;

        ColorBlock colors = itemToggle.colors;

        colors.normalColor = Color.white;
        colors.highlightedColor =
            new Color32(230, 238, 255, 255);
        colors.pressedColor =
            new Color32(210, 225, 255, 255);
        colors.selectedColor =
            new Color32(230, 238, 255, 255);

        itemToggle.colors = colors;

        // 선택된 요일 앞에 표시할 작은 사각형
        RectTransform checkRect = Rect(
            "Checkmark",
            itemRect,
            0f, 0.5f, 0f, 0.5f
        );

        checkRect.sizeDelta = new Vector2(10f, 10f);
        checkRect.anchoredPosition = new Vector2(17f, 0f);

        Image checkImage =
            checkRect.gameObject.AddComponent<Image>();

        checkImage.color = new Color32(36, 87, 214, 255);
        checkImage.raycastTarget = false;

        itemToggle.graphic = checkImage;

        // 요일 글자
        Text itemText = Label(
            "목록 항목",
            itemRect,
            0f, 0f, 1f, 1f,
            29
        );

        itemText.alignment = TextAnchor.MiddleLeft;
        itemText.color = textColor;
        itemText.resizeTextForBestFit = false;

        itemText.horizontalOverflow =
            HorizontalWrapMode.Overflow;

        itemText.verticalOverflow =
            VerticalWrapMode.Truncate;

        itemText.rectTransform.offsetMin =
            new Vector2(36f, 4f);

        itemText.rectTransform.offsetMax =
            new Vector2(-12f, -4f);

        scroll.viewport = viewport;
        scroll.content = content;

        dropdown.template = template;
        dropdown.itemText = itemText;

        // 원본은 숨기고, 목록을 펼칠 때 복제해서 표시
        template.gameObject.SetActive(false);

        return dropdown;
    }


}
