using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// LocalWeatherController 가 날씨를 받아오면 이 클래스로 값을 넘겨줍니다.
/// (LocalWeatherController 안에 한 줄 추가되어 있습니다.)
/// </summary>
public struct WeatherSnapshot
{
    public string condition;   // 예: 이슬비
    public float temp;         // 현재 기온
    public float feels;        // 체감온도
    public int humidity;       // 습도 %
    public float wind;         // 풍속 m/s
    public string observedAt;  // 2026-11-17 09:45
    public double lat;
    public double lon;
    public string place;       // 예: 아산시 배방읍 / 현재 위치
}

public static class WeatherUIBridge
{
    public static event Action<WeatherSnapshot> Updated;
    public static WeatherSnapshot Last;   // 홈 화면이 마지막 날씨를 보여줄 때 사용
    public static bool HasLast;

    public static void Publish(string condition, float temp, float feels, int humidity, float wind,
                               string observedAt, double lat, double lon, string place)
    {
        var s = new WeatherSnapshot
        {
            condition = condition,
            temp = temp,
            feels = feels,
            humidity = humidity,
            wind = wind,
            observedAt = observedAt,
            lat = lat,
            lon = lon,
            place = place
        };
        Last = s;
        HasLast = true;
        if (Updated != null) Updated(s);
    }
}

/// <summary>
/// weather Scene 의 화면을 새 디자인으로 바꿉니다.
/// WeatherManager 오브젝트에 이 스크립트를 붙이면 끝입니다.
/// 기존 Canvas 안의 오브젝트는 숨기기만 하고(삭제 X), 날씨 기능은 LocalWeatherController 가 그대로 합니다.
/// </summary>
public class WeatherSceneUI : MonoBehaviour
{
    [Header("비워 두면 씬에 있는 글자의 폰트(SeoulHangangEB)를 자동으로 씁니다")]
    [SerializeField] TMP_FontAsset font;

    AppUIKit kit;
    RectTransform safeRoot;
    Rect lastSafe;
    TMP_Text oldStatus;   // LocalWeatherController 가 상태 문구를 적는 기존 글자
    string tip = "날씨 정보를 불러오는 중이에요.";

    TMP_Text wLoc, wTemp, wCond, wFeels, wHumidity, wWind, wHint, wTime, wCoord;

    void Awake()
    {
        var canvas = FindObjectOfType<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("WeatherSceneUI: 씬에 Canvas 가 없습니다.");
            return;
        }

        // 1) 폰트와 상태 글자 찾기 (기존 오브젝트를 숨기기 전에)
        TMP_FontAsset useFont = font;
        foreach (var t in FindObjectsOfType<TMP_Text>(true))
        {
            if (oldStatus == null && t.name.ToLower().Contains("status")) oldStatus = t;
            if (useFont == null && t.font != null && t.font.name.Contains("Seoul")) useFont = t.font;
        }
        if (useFont == null && oldStatus != null) useFont = oldStatus.font;
        kit = new AppUIKit(useFont);

        // 2) 캔버스를 390 x 624 기준(가로 맞춤)으로
        var scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(390, 624);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        // 3) 기존 화면은 숨기기 (삭제하지 않음)
        var old = new List<GameObject>();
        foreach (Transform child in canvas.transform)
            if (!transform.IsChildOf(child)) old.Add(child.gameObject);
        foreach (var go in old) go.SetActive(false);

        // 4) 새 화면 만들기
        Build(canvas.transform);
        WeatherUIBridge.Updated += Apply;
    }

    void OnDestroy()
    {
        WeatherUIBridge.Updated -= Apply;
    }

    void Update()
    {
        if (safeRoot == null) return;
        if (Screen.safeArea != lastSafe) ApplySafeArea();

        // 불러오는 중 / 오류 문구는 안내 카드 자리에 보여주고, 성공하면 날씨 팁을 보여줍니다.
        string status = oldStatus != null ? oldStatus.text : "";
        bool busy = !string.IsNullOrEmpty(status) && !status.Contains("기준 시각");
        string want = busy ? status : tip;
        if (wHint != null && wHint.text != want) wHint.text = want;
    }

    // ───────────────────────── 화면 만들기 ─────────────────────────

    void Build(Transform canvasRoot)
    {
        var bg = kit.Box(canvasRoot, "Weather_Background", AppUIKit.Bg, false);
        bg.raycastTarget = false;
        AppUIKit.Stretch(bg.rectTransform);

        var safeGo = AppUIKit.UI("Weather_SafeArea", canvasRoot);
        safeRoot = safeGo.GetComponent<RectTransform>();
        AppUIKit.Stretch(safeRoot);
        ApplySafeArea();

        var root = kit.NewScreen(safeRoot, 84);
        root.GetComponent<VerticalLayoutGroup>().spacing = 10;

        kit.BuildTopBar(root, "날씨", GoHome, RefreshNow);

        // 메인 카드
        var hero = kit.Card(root, "Hero", AppUIKit.Accent, false, 20, 18, 4);
        wLoc = kit.Label(hero.transform, "", 14, AppUIKit.OnAccent, FontStyles.Normal);

        var tempRow = AppUIKit.UI("TempRow", hero.transform);
        AppUIKit.Group<HorizontalLayoutGroup>(tempRow, 0, 0, 0, 0, 0, TextAnchor.MiddleLeft);
        wTemp = kit.Label(tempRow.transform, "--°", 56, AppUIKit.White, FontStyles.Bold);
        AppUIKit.Spacer(tempRow.transform);
        var cloud = AppUIKit.LoadIcon("weather");
        if (cloud != null)
        {
            var im = kit.Box(tempRow.transform, "Glyph", AppUIKit.White, false);
            im.sprite = cloud;
            im.preserveAspect = true;
            im.raycastTarget = false;
            AppUIKit.Size(im.gameObject, 56, 56);
        }

        wCond = kit.Label(hero.transform, "", 20, AppUIKit.White, FontStyles.Bold);
        wFeels = kit.Label(hero.transform, "", 14, AppUIKit.OnAccent, FontStyles.Normal);

        // 습도 / 풍속
        var metrics = AppUIKit.UI("Metrics", root);
        AppUIKit.Group<HorizontalLayoutGroup>(metrics, 0, 0, 0, 0, 14, TextAnchor.UpperLeft);
        var hum = kit.Card(metrics.transform, "Humidity", AppUIKit.White, false, 16, 14, 4);
        AppUIKit.Size(hum.gameObject, flexW: 1);
        kit.Label(hum.transform, "습도", 13, AppUIKit.Sub, FontStyles.Normal);
        wHumidity = kit.Label(hum.transform, "--", 26, AppUIKit.Ink, FontStyles.Bold);
        var wind = kit.Card(metrics.transform, "Wind", AppUIKit.White, false, 16, 14, 4);
        AppUIKit.Size(wind.gameObject, flexW: 1);
        kit.Label(wind.transform, "풍속", 13, AppUIKit.Sub, FontStyles.Normal);
        wWind = kit.Label(wind.transform, "--", 26, AppUIKit.Ink, FontStyles.Bold);

        // 안내 한 줄 (날씨 팁 / 불러오는 중 / 오류 문구)
        var hint = kit.Card(root, "Hint", AppUIKit.AccentSoft, false, 16, 12, 0);
        wHint = kit.Label(hint.transform, tip, 14, AppUIKit.C("1B3FA0"), FontStyles.Normal);

        // 기준 시각 / 위치
        var info = kit.Card(root, "Info", AppUIKit.White, false, 16, 14, 8);
        wTime = InfoRow(info.transform, "날씨 기준 시각");
        var divider = kit.Box(info.transform, "Divider", AppUIKit.Line, false);
        AppUIKit.Size(divider.gameObject, h: 1);
        wCoord = InfoRow(info.transform, "위치");

        kit.BuildTabBar(safeRoot, "weather");
    }

    TMP_Text InfoRow(Transform parent, string label)
    {
        var row = AppUIKit.UI("Row", parent);
        AppUIKit.Group<HorizontalLayoutGroup>(row, 0, 0, 0, 0, 0, TextAnchor.MiddleLeft);
        kit.Label(row.transform, label, 13, AppUIKit.Sub, FontStyles.Normal);
        AppUIKit.Spacer(row.transform);
        return kit.Label(row.transform, "--", 13, AppUIKit.Ink, FontStyles.Bold, TextAlignmentOptions.Right);
    }

    // ───────────────────────── 값 채우기 ─────────────────────────

    void Apply(WeatherSnapshot s)
    {
        wLoc.text = string.IsNullOrEmpty(s.place) ? "현재 위치" : s.place;
        wTemp.text = F1(s.temp) + "°";
        wCond.text = s.condition;
        wFeels.text = "체감온도 " + F1(s.feels) + "°";
        wHumidity.text = s.humidity + "<size=16>%</size>";
        wWind.text = F1(s.wind) + "<size=16> m/s</size>";
        wTime.text = s.observedAt;
        wCoord.text = string.IsNullOrEmpty(s.place) ? "현재 위치" : s.place;
        tip = MakeTip(s);
    }

    static string F1(float v)
    {
        return v.ToString("0.0", CultureInfo.InvariantCulture);
    }

    static string MakeTip(WeatherSnapshot s)
    {
        string c = s.condition ?? "";
        if (c.Contains("눈")) return "눈이 와요. 미끄러우니 조심하세요.";
        if (c.Contains("비") || c.Contains("소나기") || c.Contains("뇌우")) return "우산을 챙기세요.";
        if (s.temp <= 5f) return "쌀쌀해요. 따뜻하게 입으세요.";
        if (s.temp >= 28f) return "더워요. 물을 자주 마시세요.";
        return "오늘도 좋은 하루 보내세요.";
    }

    // ───────────────────────── 버튼 동작 ─────────────────────────

    void GoHome()
    {
        SceneManager.LoadScene(AppUIKit.HomeScene);
    }

    void RefreshNow()
    {
        var controller = FindObjectOfType<LocalWeatherController>();
        if (controller != null) controller.RefreshWeather();
    }

    void ApplySafeArea()
    {
        lastSafe = Screen.safeArea;
        var min = lastSafe.position;
        var max = lastSafe.position + lastSafe.size;
        min.x /= Screen.width; min.y /= Screen.height;
        max.x /= Screen.width; max.y /= Screen.height;
        safeRoot.anchorMin = min;
        safeRoot.anchorMax = max;
        safeRoot.offsetMin = Vector2.zero;
        safeRoot.offsetMax = Vector2.zero;
    }
}
