using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 캘린더 / 시간표 / 교통 씬에 붙이면
///  1) 하단 탭 바(캘린더·날씨·시간표·교통)를 날씨 씬과 똑같이 달고
///  2) 버튼·입력칸·드롭다운을 둥근 카드 모양으로 바꾸고
///  3) 글자 폰트를 통일합니다.
/// 기존 기능 스크립트는 건드리지 않습니다. 씬 이름으로 현재 탭을 자동 판별합니다.
/// </summary>
public class CampusSkin : MonoBehaviour
{
    [Header("한글 폰트 (기존 글자용, SeoulHangangEB)")]
    [SerializeField] Font legacyFont;
    [Header("한글 폰트 (탭 바용, SeoulHangangEB SDF)")]
    [SerializeField] TMP_FontAsset tmpFont;

    const float TabHeight = 76f;   // AppUIKit.BuildTabBar 의 높이와 같은 값

    AppUIKit kit;
    Canvas tabCanvas;
    Canvas contentCanvas;
    RectTransform contentBg;
    float lastOffset = -1f;

    IEnumerator Start()
    {
        // 다른 스크립트가 화면을 다 만든 뒤에 실행
        yield return null;
        yield return null;

        TMP_FontAsset f = tmpFont != null ? tmpFont : TMP_Settings.defaultFontAsset;
        kit = new AppUIKit(f);

        BuildTabCanvas();
        FindContent();
        Restyle();
    }

    string DetectTab()
    {
        string n = SceneManager.GetActiveScene().name.ToLower();
        if (n.Contains("calen")) return "calendar";
        if (n.Contains("time")) return "timetable";
        if (n.Contains("traffic")) return "traffic";
        return "weather";
    }

    void BuildTabCanvas()
    {
        var go = new GameObject("CampusTabCanvas", typeof(RectTransform), typeof(Canvas),
                                typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        tabCanvas = go.GetComponent<Canvas>();
        tabCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        tabCanvas.sortingOrder = 100;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(390, 624);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        kit.BuildTabBar(go.transform, DetectTab());
    }

    void FindContent()
    {
        foreach (var c in FindObjectsOfType<Canvas>())
        {
            if (c == tabCanvas) continue;
            var bg = c.transform.Find("Background");
            if (bg != null) { contentCanvas = c; contentBg = bg as RectTransform; break; }
        }
    }

    // 화면 크기가 바뀌어도 탭 바 높이만큼 본문을 위로 올려 둡니다.
    void Update()
    {
        if (contentCanvas == null || contentBg == null || tabCanvas == null) return;
        float px = TabHeight * tabCanvas.scaleFactor;
        float units = px / Mathf.Max(0.0001f, contentCanvas.scaleFactor);
        if (Mathf.Abs(units - lastOffset) > 0.01f)
        {
            contentBg.offsetMin = new Vector2(0f, units);
            lastOffset = units;
        }
    }

    void Restyle()
    {
        if (contentCanvas == null) return;

        foreach (var t in contentCanvas.GetComponentsInChildren<Text>(true))
            if (legacyFont != null) t.font = legacyFont;

        foreach (var s in contentCanvas.GetComponentsInChildren<Selectable>(true))
        {
            bool target = s is Button || s is InputField || s is Dropdown;
            if (!target) continue;
            var img = s.targetGraphic as Image;
            if (img == null) continue;

            img.sprite = kit.Round;
            img.type = Image.Type.Sliced;

            if (s is Button)
            {
                var label = s.GetComponentInChildren<Text>(true);
                string txt = label != null ? label.text : "";
                bool primary = txt.Contains("저장") || txt.Contains("검색");
                if (primary)
                {
                    img.color = AppUIKit.Accent;
                    if (label != null) label.color = Color.white;
                }
            }
        }
    }
}
