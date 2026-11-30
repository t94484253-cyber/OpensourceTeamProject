using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 여러 씬에서 같이 쓰는 UI 도구 모음입니다. (색상, 카드, 글자, 상단 바, 하단 탭)
/// 날씨 씬 외에 캘린더·시간표·교통 씬을 꾸밀 때도 그대로 가져다 쓰면 모양이 똑같이 맞습니다.
/// </summary>
public class AppUIKit
{
    // ───── 색상 ─────
    public static Color C(string hex) { Color c; ColorUtility.TryParseHtmlString("#" + hex, out c); return c; }
    public static readonly Color Bg = C("F5F6F8");
    public static readonly Color Ink = C("14181F");
    public static readonly Color Sub = C("5B6472");
    public static readonly Color Line = C("E3E6EB");
    public static readonly Color Accent = C("2457D6");
    public static readonly Color AccentSoft = C("E8EEFC");
    public static readonly Color OnAccent = C("DCE5FF");
    public static readonly Color White = Color.white;
    public static readonly Color Clear = new Color(0, 0, 0, 0);

    // ───── 하단 탭 / 씬 이름 (Build Settings 의 씬 이름과 똑같이) ─────
    public const string HomeScene = "MainScene";
    public static readonly string[] TabKeys = { "calendar", "weather", "timetable", "traffic", "alarm" };
    public static readonly string[] TabNames = { "캘린더", "날씨", "시간표", "교통", "알람" };
    public static readonly string[] TabScenes = { "calender Scene", "weather Scene", "time Table Scene", "traffic Scene", "alarm Scene" };

    public readonly TMP_FontAsset Font;
    readonly Sprite round;
    public Sprite Round { get { return round; } }

    public AppUIKit(TMP_FontAsset font)
    {
        Font = font;
        round = MakeRoundSprite(48, 20);
    }

    // ───────────────────────── 기본 부품 ─────────────────────────

    public static GameObject UI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    public Image Box(Transform parent, string name, Color color, bool rounded)
    {
        var go = UI(name, parent);
        var img = go.AddComponent<Image>();
        img.color = color;
        if (rounded) { img.sprite = round; img.type = Image.Type.Sliced; }
        return img;
    }

    // 둥근 카드 + 안에 레이아웃
    public Image Card(Transform parent, string name, Color color, bool horizontal, int padX, int padY, float spacing)
    {
        var img = Box(parent, name, color, true);
        if (horizontal) Group<HorizontalLayoutGroup>(img.gameObject, padX, padX, padY, padY, spacing, TextAnchor.MiddleLeft);
        else Group<VerticalLayoutGroup>(img.gameObject, padX, padX, padY, padY, spacing, TextAnchor.UpperLeft);
        return img;
    }

    public static T Group<T>(GameObject go, int l, int r, int t, int b, float spacing, TextAnchor align)
        where T : HorizontalOrVerticalLayoutGroup
    {
        var lg = go.AddComponent<T>();
        lg.padding = new RectOffset(l, r, t, b);
        lg.spacing = spacing;
        lg.childAlignment = align;
        lg.childControlWidth = true;
        lg.childControlHeight = true;
        lg.childForceExpandWidth = lg is VerticalLayoutGroup;
        lg.childForceExpandHeight = false;
        return lg;
    }

    public TMP_Text Label(Transform parent, string text, float size, Color color, FontStyles style,
                          TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        var go = UI("Text", parent);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (Font != null) t.font = Font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.fontStyle = style;
        t.alignment = align;
        t.raycastTarget = false;
        return t;
    }

    public static void Size(GameObject go, float w = -1, float h = -1, float flexW = -1, float flexH = -1)
    {
        if (!go.TryGetComponent(out LayoutElement le)) le = go.AddComponent<LayoutElement>();
        if (w >= 0) le.preferredWidth = w;
        if (h >= 0) le.preferredHeight = h;
        if (flexW >= 0) le.flexibleWidth = flexW;
        if (flexH >= 0) le.flexibleHeight = flexH;
    }

    public static void Spacer(Transform parent)
    {
        var go = UI("Spacer", parent);
        Size(go, flexW: 1, flexH: 1);
    }

    public static void OnClick(GameObject go, Action action)
    {
        var b = go.AddComponent<Button>();
        b.targetGraphic = go.GetComponent<Graphic>();
        b.onClick.AddListener(() => action());
    }

    public static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    /// <summary>Assets/Resources 폴더의 icon_[이름].png 를 불러옵니다. 없으면 null.</summary>
    public static Sprite LoadIcon(string key)
    {
        var tex = Resources.Load<Texture2D>("icon_" + key);
        if (tex == null) return null;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
    }

    // ───────────────────────── 화면 뼈대 ─────────────────────────

    /// <summary>화면 전체를 채우는 세로 정렬 영역. 여기에 카드들을 위에서부터 쌓습니다.</summary>
    public Transform NewScreen(Transform parent, int bottomPad)
    {
        var go = UI("Screen", parent);
        Stretch(go.GetComponent<RectTransform>());
        Group<VerticalLayoutGroup>(go, 24, 24, 20, bottomPad, 0, TextAnchor.UpperLeft);
        return go.transform;
    }

    /// <summary>뒤로가기 + 제목 (+ 새로고침 버튼) 이 있는 윗줄.</summary>
    public void BuildTopBar(Transform parent, string title, Action onBack, Action onRefresh)
    {
        var bar = UI("TopBar", parent);
        Group<HorizontalLayoutGroup>(bar, 0, 0, 0, 8, 4, TextAnchor.MiddleLeft);
        Size(bar, h: 52);

        var back = Box(bar.transform, "Back", Clear, false);
        Size(back.gameObject, 44, 44);
        OnClick(back.gameObject, onBack);
        Group<VerticalLayoutGroup>(back.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        var arrow = Label(back.transform, "<", 24, Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        arrow.richText = false; // "<" 가 태그 시작으로 읽히지 않게

        Label(bar.transform, title, 22, Ink, FontStyles.Bold);
        Spacer(bar.transform);

        if (onRefresh != null)
        {
            var btn = Box(bar.transform, "Refresh", AccentSoft, true);
            Size(btn.gameObject, 84, 40);
            OnClick(btn.gameObject, onRefresh);
            Group<VerticalLayoutGroup>(btn.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
            Label(btn.transform, "새로고침", 14, Accent, FontStyles.Bold, TextAlignmentOptions.Center);
        }
    }

    /// <summary>
    /// 아래쪽 탭 4개. 누르면 해당 씬으로 이동합니다.
    /// activeKey: "calendar", "weather", "timetable", "traffic"
    /// </summary>
    public GameObject BuildTabBar(Transform parent, string activeKey)
    {
        var bar = Box(parent, "TabBar", White, false);
        var rt = bar.rectTransform;
        rt.anchorMin = new Vector2(0, 0);
        rt.anchorMax = new Vector2(1, 0);
        rt.pivot = new Vector2(0.5f, 0);
        rt.sizeDelta = new Vector2(0, 76);
        rt.anchoredPosition = Vector2.zero;
        Group<HorizontalLayoutGroup>(bar.gameObject, 12, 12, 8, 12, 4, TextAnchor.MiddleCenter);

        // 위쪽 얇은 선 (레이아웃 계산에서는 제외)
        var line = Box(bar.transform, "TopLine", Line, false);
        line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var lrt = line.rectTransform;
        lrt.anchorMin = new Vector2(0, 1);
        lrt.anchorMax = new Vector2(1, 1);
        lrt.pivot = new Vector2(0.5f, 1);
        lrt.sizeDelta = new Vector2(0, 1);
        lrt.anchoredPosition = Vector2.zero;

        for (int i = 0; i < TabKeys.Length; i++)
        {
            bool on = TabKeys[i] == activeKey;
            string scene = TabScenes[i];

            var tab = Box(bar.transform, TabKeys[i] + "Tab", on ? AccentSoft : Clear, true);
            Size(tab.gameObject, flexW: 1, h: 56);
            if (!on) OnClick(tab.gameObject, () => SceneManager.LoadScene(scene));
            Group<VerticalLayoutGroup>(tab.gameObject, 0, 0, 4, 4, 2, TextAnchor.MiddleCenter);

            var icon = LoadIcon(TabKeys[i]);
            if (icon != null)
            {
                var ic = Box(tab.transform, "Icon", on ? Accent : Sub, false);
                ic.sprite = icon;
                ic.preserveAspect = true;
                ic.raycastTarget = false;
                Size(ic.gameObject, 22, 22);
            }
            Label(tab.transform, TabNames[i], 12, on ? Accent : Sub,
                  on ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.Center);
        }
        return bar.gameObject;
    }

    // 모서리가 둥근 9-slice 스프라이트를 코드로 생성
    static Sprite MakeRoundSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float cx = Mathf.Clamp(px, radius, size - radius);
                float cy = Mathf.Clamp(py, radius, size - radius);
                float d = Vector2.Distance(new Vector2(px, py), new Vector2(cx, cy));
                tex.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(radius - d + 0.5f)));
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                             SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }
}
