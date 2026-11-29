using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// MainScene 을 캠퍼스 앱 디자인(날짜 + 날씨 카드 + 바로가기 4개)으로 바꿉니다.
/// MainScene 의 아무 오브젝트(예: EventSystem 말고 새 빈 오브젝트 "MainUI")에 붙이면 끝.
/// 기존 Canvas 의 오브젝트와 UIManager 는 지우지 않고 숨기기만 합니다.
/// </summary>
public class MainSceneUI : MonoBehaviour
{
    [Header("비워 두면 씬 글자의 폰트를 자동으로 씁니다")]
    [SerializeField] TMP_FontAsset font;
    [Header("이름 (피그마의 (가명) 자리)")]
    [SerializeField] string userName = "";

    AppUIKit kit;
    RectTransform safeRoot;
    Rect lastSafe;
    TMP_Text wLoc, wTemp, wDetail, wTip;
    SettingsPanel settings;
    bool gotWeather;

    // 날씨를 마지막으로 불러온 시각 (씬을 오갈 때마다 다시 불러오지 않도록 static)
    static float lastWeatherFetch = -99999f;
    const float WeatherRefreshSeconds = 600f;   // 10분

    void Awake()
    {
        var canvas = FindObjectOfType<Canvas>();
        if (canvas == null) { Debug.LogError("MainSceneUI: 씬에 Canvas 가 없습니다."); return; }

        TMP_FontAsset useFont = font;
        foreach (var t in FindObjectsOfType<TMP_Text>(true))
            if (useFont == null && t.font != null) useFont = t.font;
        kit = new AppUIKit(useFont);

        var scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(390, 624);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        var old = new List<GameObject>();
        foreach (Transform child in canvas.transform)
            if (!transform.IsChildOf(child)) old.Add(child.gameObject);
        foreach (var go in old) go.SetActive(false);

        Build(canvas.transform);
        ShowWeather();

        // 설정 화면: 맨 마지막에 만들어서 메인 화면 위에 덮이게 함
        settings = new SettingsPanel(kit, safeRoot);

        // 앱을 켜자마자 내 위치의 날씨를 자동으로 불러옴
        WeatherUIBridge.Updated += OnWeather;
        StartCoroutine(AutoLoadWeather());
    }

    void OnDestroy()
    {
        WeatherUIBridge.Updated -= OnWeather;
    }

    void OnWeather(WeatherSnapshot s)
    {
        gotWeather = true;
        Apply(s);
    }

    // 메인 화면이 열리면 위치 → 날씨를 자동으로 불러옵니다.
    // (실제 위치·날씨 조회는 날씨 화면과 같은 LocalWeatherController 를 그대로 씁니다.)
    IEnumerator AutoLoadWeather()
    {
        // 최근에 받은 값이 있으면 그대로 보여주고 끝
        if (WeatherUIBridge.HasLast && Time.realtimeSinceStartup - lastWeatherFetch < WeatherRefreshSeconds)
            yield break;

        if (!WeatherUIBridge.HasLast) wTip.text = "내 위치의 날씨를 불러오는 중이에요.";

        // 위치 권한 (등교 알림과 겹치지 않게 한 번에 하나씩)
        yield return LocationPermissionGate.Ensure();

        if (!LocationPermissionGate.Has())
        {
            if (!WeatherUIBridge.HasLast) wTip.text = "위치 권한을 허용하면 내 지역 날씨를 볼 수 있어요.";
            yield break;
        }

        lastWeatherFetch = Time.realtimeSinceStartup;
        if (GetComponent<LocalWeatherController>() == null)
            gameObject.AddComponent<LocalWeatherController>();

        // 40초 안에 못 받으면 안내 문구로 되돌림
        float deadline = Time.realtimeSinceStartup + 40f;
        while (!gotWeather && Time.realtimeSinceStartup < deadline) yield return null;

        if (!gotWeather && !WeatherUIBridge.HasLast)
        {
            lastWeatherFetch = -99999f;   // 다음에 다시 시도
            wTip.text = "날씨를 불러오지 못했어요. 눌러서 다시 확인해 보세요.";
        }
    }

    void Update()
    {
        if (safeRoot != null && Screen.safeArea != lastSafe) ApplySafeArea();
    }

    void Build(Transform canvasRoot)
    {
        var bg = kit.Box(canvasRoot, "Main_Background", AppUIKit.Bg, false);
        bg.raycastTarget = false;
        AppUIKit.Stretch(bg.rectTransform);

        var safeGo = AppUIKit.UI("Main_SafeArea", canvasRoot);
        safeRoot = safeGo.GetComponent<RectTransform>();
        AppUIKit.Stretch(safeRoot);
        ApplySafeArea();

        var root = kit.NewScreen(safeRoot, 24);
        root.GetComponent<VerticalLayoutGroup>().spacing = 14;

        // 날짜 + 이름
        var d = System.DateTime.Now;
        var ko = CultureInfo.GetCultureInfo("ko-KR");
        // 윗줄: 왼쪽에 날짜 + 이름, 오른쪽에 설정 버튼
        var header = AppUIKit.UI("Header", root);
        AppUIKit.Group<HorizontalLayoutGroup>(header, 0, 0, 0, 0, 8, TextAnchor.MiddleLeft);
        var titleCol = AppUIKit.UI("TitleCol", header.transform);
        AppUIKit.Group<VerticalLayoutGroup>(titleCol, 0, 0, 0, 0, 2, TextAnchor.UpperLeft);
        AppUIKit.Size(titleCol, flexW: 1);
        kit.Label(titleCol.transform, d.Month + "월 " + d.Day + "일 " + d.ToString("dddd", ko), 14, AppUIKit.Sub, FontStyles.Normal);
        kit.Label(titleCol.transform, string.IsNullOrEmpty(userName) ? "오늘 하루" : userName, 26, AppUIKit.Ink, FontStyles.Bold);

        var gear = kit.Box(header.transform, "SettingsButton", AppUIKit.AccentSoft, true);
        AppUIKit.Size(gear.gameObject, 72, 40);
        AppUIKit.OnClick(gear.gameObject, () => settings.Show());
        AppUIKit.Group<VerticalLayoutGroup>(gear.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(gear.transform, "설정", 14, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);

        // 날씨 카드 (누르면 날씨 씬)
        var hero = kit.Card(root, "WeatherCard", AppUIKit.Accent, false, 20, 18, 4);
        AppUIKit.OnClick(hero.gameObject, () => SceneManager.LoadScene("weather Scene"));
        wLoc = kit.Label(hero.transform, "날씨", 14, AppUIKit.OnAccent, FontStyles.Normal);
        wTemp = kit.Label(hero.transform, "--°", 48, AppUIKit.White, FontStyles.Bold);
        wDetail = kit.Label(hero.transform, "", 13, AppUIKit.OnAccent, FontStyles.Normal);
        wTip = kit.Label(hero.transform, "", 14, AppUIKit.White, FontStyles.Normal);

        // 오늘 일정 카드 (캘린더에 저장한 오늘 메모, 누르면 캘린더로)
        var today = kit.Card(root, "TodayCard", AppUIKit.White, false, 20, 16, 6);
        AppUIKit.OnClick(today.gameObject, () => SceneManager.LoadScene("calender Scene"));
        kit.Label(today.transform, "오늘 일정", 13, AppUIKit.Sub, FontStyles.Normal);
        string memo = LoadTodayMemo();
        bool has = !string.IsNullOrEmpty(memo);
        var memoLabel = kit.Label(today.transform, has ? memo : "오늘 일정이 없어요. 눌러서 메모를 추가해 보세요.",
                                  15, has ? AppUIKit.Ink : AppUIKit.Sub, FontStyles.Normal);
        memoLabel.richText = false;
        memoLabel.overflowMode = TextOverflowModes.Ellipsis;
        memoLabel.maxVisibleLines = 3;

        kit.Label(root, "바로가기", 16, AppUIKit.Ink, FontStyles.Bold);

        string[] subs = { "이번 달 일정", "현재 기온과 습도", "이번 주 수업", "버스 도착 정보" };
        for (int row = 0; row < 2; row++)
        {
            var line = AppUIKit.UI("ShortcutRow", root);
            AppUIKit.Group<HorizontalLayoutGroup>(line, 0, 0, 0, 0, 14, TextAnchor.UpperLeft);
            for (int col = 0; col < 2; col++)
            {
                int i = row * 2 + col;
                string scene = AppUIKit.TabScenes[i];
                var card = kit.Card(line.transform, AppUIKit.TabKeys[i] + "Card", AppUIKit.White, false, 16, 16, 4);
                AppUIKit.Size(card.gameObject, flexW: 1, h: 110);
                AppUIKit.OnClick(card.gameObject, () => SceneManager.LoadScene(scene));

                var icon = AppUIKit.LoadIcon(AppUIKit.TabKeys[i]);
                if (icon != null)
                {
                    var ic = kit.Box(card.transform, "Icon", AppUIKit.Accent, false);
                    ic.sprite = icon; ic.preserveAspect = true; ic.raycastTarget = false;
                    AppUIKit.Size(ic.gameObject, 26, 26);
                }
                kit.Label(card.transform, AppUIKit.TabNames[i], 17, AppUIKit.Ink, FontStyles.Bold);
                kit.Label(card.transform, subs[i], 12, AppUIKit.Sub, FontStyles.Normal);
            }
        }
    }

    // ───── 캘린더 메모 읽기 (SimpleCalendar 가 PlayerPrefs 에 저장한 값) ─────
    const string CalendarSaveKey = "ConvenienceApp.CalendarNotes.v1";

    [System.Serializable] class NoteEntry { public string date; public string memo; }
    [System.Serializable] class NoteSaveData { public List<NoteEntry> entries = new List<NoteEntry>(); }

    static string LoadTodayMemo()
    {
        if (!PlayerPrefs.HasKey(CalendarSaveKey)) return null;
        try
        {
            var data = JsonUtility.FromJson<NoteSaveData>(PlayerPrefs.GetString(CalendarSaveKey));
            if (data == null || data.entries == null) return null;
            string key = System.DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var e in data.entries)
                if (e != null && e.date == key && !string.IsNullOrWhiteSpace(e.memo))
                    return e.memo.Trim();
        }
        catch (System.Exception ex) { Debug.LogWarning("메모 읽기 실패: " + ex.Message); }
        return null;
    }

    // 날씨 씬에서 마지막으로 받은 값을 보여줍니다. 아직 없으면 직접 한 번 불러옵니다.
    void ShowWeather()
    {
        if (WeatherUIBridge.HasLast) { Apply(WeatherUIBridge.Last); return; }
        wTemp.text = "--°";
        wTip.text = "눌러서 날씨를 확인하세요.";
    }

    void Apply(WeatherSnapshot s)
    {
        wLoc.text = string.IsNullOrEmpty(s.place) ? "현재 위치" : s.place + " · " + s.condition;
        wTemp.text = s.temp.ToString("0.0", CultureInfo.InvariantCulture) + "°";
        wDetail.text = "체감 " + s.feels.ToString("0.0", CultureInfo.InvariantCulture) + "° · 습도 " + s.humidity +
                       "% · 풍속 " + s.wind.ToString("0.0", CultureInfo.InvariantCulture) + "m/s";
        string c = s.condition ?? "";
        wTip.text = (c.Contains("비") || c.Contains("소나기") || c.Contains("뇌우")) ? "우산을 챙기세요."
                  : c.Contains("눈") ? "눈이 와요. 미끄러우니 조심하세요."
                  : "오늘도 좋은 하루 보내세요.";
    }

    void ApplySafeArea()
    {
        lastSafe = Screen.safeArea;
        var min = lastSafe.position;
        var max = lastSafe.position + lastSafe.size;
        min.x /= Screen.width; min.y /= Screen.height;
        max.x /= Screen.width; max.y /= Screen.height;
        safeRoot.anchorMin = min; safeRoot.anchorMax = max;
        safeRoot.offsetMin = Vector2.zero; safeRoot.offsetMax = Vector2.zero;
    }
}
