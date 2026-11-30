using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// alarm Scene 화면. 씬의 빈 오브젝트에 붙어 있고, 화면은 전부 코드로 만듭니다 (AppUIKit 사용).
///
///  - 시간표로 자동 설정 버튼 (월~금, 첫 수업 N분 전, 수업 없는 날은 꺼짐)
///  - 요일별 알람 7칸 (눌러서 시간 직접 설정 / 켜기·끄기)
///  - 알람이 잘 울리기 위한 권한 상태 (알림 / 정확한 알람 / 전체 화면 / 배터리)
///  - 테스트 알람
/// </summary>
public class AlarmSceneUI : MonoBehaviour
{
    [Header("한글 폰트 (SeoulHangangEB SDF)")]
    [SerializeField] TMP_FontAsset font;

    // 헤더(위 여백 8 + 상단 바 52)와 하단 탭 바(AppUIKit.BuildTabBar) 높이
    const float HeaderHeight = 60f;
    const float TabBarHeight = 76f;

    AppUIKit kit;
    RectTransform safeRoot;
    Rect lastSafe;

    TMP_Text nextText, autoDesc;
    readonly TMP_Text[] dayTime = new TMP_Text[WeeklyAlarm.Days];
    readonly TMP_Text[] daySub = new TMP_Text[WeeklyAlarm.Days];
    readonly Image[] daySwitch = new Image[WeeklyAlarm.Days];
    readonly TMP_Text[] daySwitchText = new TMP_Text[WeeklyAlarm.Days];

    // 권한 상태 줄
    class PermRow { public TMP_Text state; public GameObject button; public Func<bool> ok; }
    readonly List<PermRow> perms = new List<PermRow>();
    TMP_Text testStatus;

    // 시간 고르기 창
    GameObject editor;
    TMP_Text editorTitle;
    WheelPicker hourWheel, minuteWheel;
    GameObject editorResetBtn;
    int editingDay = -1;

    // 확인 창
    GameObject confirm;
    TMP_Text confirmText;

    // ───────────────────────── 시작 ─────────────────────────

    void Awake()
    {
        kit = new AppUIKit(font != null ? font : TMP_Settings.defaultFontAsset);

        if (Camera.main == null)
        {
            var camGo = new GameObject("Main Camera", typeof(Camera));
            camGo.tag = "MainCamera";
            var cam = camGo.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = AppUIKit.Bg;
            cam.orthographic = true;
        }

        var canvasGo = new GameObject("AlarmCanvas", typeof(RectTransform), typeof(Canvas),
                                      typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(390, 624);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        if (FindObjectOfType<EventSystem>() == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

        Build(canvasGo.transform);
        WeeklyAlarm.Changed += RefreshAll;
    }

    void Start()
    {
        // 시간표가 바뀐 채로 들어왔으면 먼저 반영
        WeeklyAlarm.RefreshAutoIfSourceChanged();
        RefreshAll();
    }

    void OnDestroy() { WeeklyAlarm.Changed -= RefreshAll; }

    // 설정 앱에서 권한을 바꾸고 돌아오면 상태 갱신
    void OnApplicationFocus(bool focus) { if (focus && kit != null) RefreshPerms(); }

    void Update()
    {
        if (safeRoot != null && Screen.safeArea != lastSafe) ApplySafeArea();

        // 안드로이드 뒤로가기: 열린 창 닫기 → 메인으로
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (confirm.activeSelf) confirm.SetActive(false);
            else if (editor.activeSelf) editor.SetActive(false);
            else GoHome();
        }
    }

    void GoHome() { SceneManager.LoadScene(AppUIKit.HomeScene); }

    // ───────────────────────── 화면 만들기 ─────────────────────────

    void Build(Transform canvasRoot)
    {
        var bg = kit.Box(canvasRoot, "Alarm_Background", AppUIKit.Bg, false);
        bg.raycastTarget = false;
        AppUIKit.Stretch(bg.rectTransform);

        var safeGo = AppUIKit.UI("Alarm_SafeArea", canvasRoot);
        safeRoot = safeGo.GetComponent<RectTransform>();
        AppUIKit.Stretch(safeRoot);
        ApplySafeArea();

        // 헤더: 안전 영역(safeRoot) 맨 위에 고정. 스크롤과 무관하게 움직이지 않음
        var header = AppUIKit.UI("Header", safeRoot);
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1);
        hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, HeaderHeight);
        AppUIKit.Group<VerticalLayoutGroup>(header, 24, 24, 8, 0, 0, TextAnchor.UpperLeft);
        kit.BuildTopBar(header.transform, "알람", GoHome, null);

        // 스크롤 영역: 헤더 바로 아래 ~ 하단 탭 바 바로 위
        Transform content = BuildScroll(safeRoot);

        BuildAutoCard(content);
        kit.Label(content, "요일별 알람", 16, AppUIKit.Ink, FontStyles.Bold);
        for (int d = 0; d < WeeklyAlarm.Days; d++) BuildDayRow(content, d);
        BuildPermCard(content);
        BuildTestCard(content);

        kit.BuildTabBar(safeRoot, "alarm");

        // 창들은 맨 마지막에 만들어서 탭 바 위에 덮이게
        BuildEditor(safeRoot);
        BuildConfirm(safeRoot);
    }

    // 세로 스크롤 영역 (요일 7칸 + 카드들이 한 화면에 다 안 들어가서)
    Transform BuildScroll(Transform parent)
    {
        var view = AppUIKit.UI("Scroll", parent);
        // 레이아웃 그룹에 맡기지 않고 앵커로 직접 고정: 위는 헤더 아래, 아래는 탭 바 위
        var vrt = view.GetComponent<RectTransform>();
        vrt.anchorMin = Vector2.zero;
        vrt.anchorMax = Vector2.one;
        vrt.pivot = new Vector2(0.5f, 0.5f);
        vrt.offsetMin = new Vector2(0, TabBarHeight);
        vrt.offsetMax = new Vector2(0, -HeaderHeight);
        var hit = view.AddComponent<Image>();
        hit.color = AppUIKit.Clear;              // 빈 곳을 잡아도 스크롤되도록
        view.AddComponent<RectMask2D>();

        var content = AppUIKit.UI("Content", view.transform);
        var crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1);
        crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1);
        crt.sizeDelta = Vector2.zero;
        // 좌우 24는 다른 화면과 같은 여백, 위 8은 헤더와의 간격, 아래 24는 마지막 카드가 탭 바에 붙지 않게
        var vlg = AppUIKit.Group<VerticalLayoutGroup>(content, 24, 24, 8, 24, 10, TextAnchor.UpperLeft);
        vlg.childForceExpandWidth = true;
        var fit = content.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var sr = view.AddComponent<ScrollRect>();
        sr.content = crt;
        sr.viewport = view.GetComponent<RectTransform>();
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 30f;
        return content.transform;
    }

    void BuildAutoCard(Transform root)
    {
        var card = kit.Card(root, "AutoCard", AppUIKit.Accent, false, 20, 16, 8);
        kit.Label(card.transform, "다음 알람", 13, AppUIKit.OnAccent, FontStyles.Normal);
        nextText = kit.Label(card.transform, "", 24, AppUIKit.White, FontStyles.Bold);
        autoDesc = kit.Label(card.transform, "", 13, AppUIKit.OnAccent, FontStyles.Normal);

        var btn = kit.Box(card.transform, "AutoButton", AppUIKit.White, true);
        AppUIKit.Size(btn.gameObject, h: 46);
        AppUIKit.OnClick(btn.gameObject, OnAutoPressed);
        AppUIKit.Group<VerticalLayoutGroup>(btn.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(btn.transform, "시간표로 자동 설정 (월~금)", 15, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
    }

    void BuildDayRow(Transform root, int day)
    {
        var card = kit.Card(root, "Day" + day, AppUIKit.White, true, 18, 12, 10);
        AppUIKit.Size(card.gameObject, h: 68);
        AppUIKit.OnClick(card.gameObject, () => OpenEditor(day));

        var name = kit.Label(card.transform, WeeklyAlarm.DayNames[day], 18, day >= 5 ? AppUIKit.C("C0392B") : AppUIKit.Ink,
                             FontStyles.Bold, TextAlignmentOptions.Center);
        AppUIKit.Size(name.gameObject, w: 28);

        var col = AppUIKit.UI("Col", card.transform);
        AppUIKit.Group<VerticalLayoutGroup>(col, 0, 0, 0, 0, 0, TextAnchor.MiddleLeft);
        AppUIKit.Size(col, flexW: 1);
        dayTime[day] = kit.Label(col.transform, "--:--", 24, AppUIKit.Ink, FontStyles.Bold);
        daySub[day] = kit.Label(col.transform, "", 11, AppUIKit.Sub, FontStyles.Normal);
        daySub[day].enableWordWrapping = false;
        daySub[day].overflowMode = TextOverflowModes.Ellipsis;

        var sw = kit.Box(card.transform, "Switch", AppUIKit.Line, true);
        AppUIKit.Size(sw.gameObject, 64, 36);
        AppUIKit.OnClick(sw.gameObject, () => Toggle(day));
        AppUIKit.Group<VerticalLayoutGroup>(sw.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        daySwitch[day] = sw;
        daySwitchText[day] = kit.Label(sw.transform, "꺼짐", 13, AppUIKit.Sub, FontStyles.Bold, TextAlignmentOptions.Center);
    }

    void BuildPermCard(Transform root)
    {
        var card = kit.Card(root, "PermCard", AppUIKit.White, false, 20, 16, 8);
        kit.Label(card.transform, "알람이 잘 울리려면", 16, AppUIKit.Ink, FontStyles.Bold);
        kit.Label(card.transform, "앱을 닫거나 폰을 재부팅해도 울리도록 아래 항목을 확인해 주세요. 폰 전원이 꺼져 있으면 울릴 수 없어요.",
                  12, AppUIKit.Sub, FontStyles.Normal);

        AddPerm(card.transform, "알림 허용", () => AlarmNative.NotificationsEnabled, AlarmNative.OpenNotificationSettings);
        AddPerm(card.transform, "정확한 시간 알람", () => AlarmNative.CanScheduleExact, AlarmNative.OpenExactAlarmSettings);
        AddPerm(card.transform, "잠금 화면 전체 알람", () => AlarmNative.CanUseFullScreen, AlarmNative.OpenFullScreenSettings);
        AddPerm(card.transform, "배터리 '제한 없음'", () => AlarmNative.IgnoringBatteryOptimizations, AlarmNative.OpenBatterySettings);

        kit.Label(card.transform, "삼성: 설정 > 배터리 > 백그라운드 사용 제한에서 이 앱이 '잠자는 앱'에 없어야 해요. 앱 정보에서 '강제 중지'하면 알람이 지워지니 앱을 다시 한 번 열어 주세요.",
                  11, AppUIKit.Sub, FontStyles.Normal);
    }

    void AddPerm(Transform parent, string label, Func<bool> ok, Action open)
    {
        var row = AppUIKit.UI("Perm", parent);
        AppUIKit.Group<HorizontalLayoutGroup>(row, 0, 0, 2, 2, 8, TextAnchor.MiddleLeft);
        AppUIKit.Size(row, h: 38);
        var l = kit.Label(row.transform, label, 14, AppUIKit.Ink, FontStyles.Normal);
        AppUIKit.Size(l.gameObject, flexW: 1);
        var state = kit.Label(row.transform, "", 13, AppUIKit.Sub, FontStyles.Bold, TextAlignmentOptions.Right);
        state.enableWordWrapping = false;

        var btn = kit.Box(row.transform, "Open", AppUIKit.AccentSoft, true);
        AppUIKit.Size(btn.gameObject, 64, 32);
        AppUIKit.OnClick(btn.gameObject, open);
        AppUIKit.Group<VerticalLayoutGroup>(btn.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(btn.transform, "설정", 13, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);

        perms.Add(new PermRow { state = state, button = btn.gameObject, ok = ok });
    }

    void BuildTestCard(Transform root)
    {
        var card = kit.Card(root, "TestCard", AppUIKit.White, false, 20, 16, 8);
        var btn = kit.Box(card.transform, "TestButton", AppUIKit.AccentSoft, true);
        AppUIKit.Size(btn.gameObject, h: 44);
        AppUIKit.OnClick(btn.gameObject, () =>
        {
            AlarmNative.Test(10);
            testStatus.text = AlarmNative.Supported
                ? "10초 뒤 울려요. 앱을 닫고 화면을 꺼 두고 기다려 보세요."
                : "휴대폰(안드로이드)에서만 울려요.";
        });
        AppUIKit.Group<VerticalLayoutGroup>(btn.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(btn.transform, "10초 뒤 테스트 알람", 14, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
        testStatus = kit.Label(card.transform, "알람음과 잠금 화면 알람을 미리 확인할 수 있어요.", 12, AppUIKit.Sub, FontStyles.Normal);
    }

    // 화면 전체를 덮는 반투명 배경 + 가운데 카드
    Transform Overlay(Transform parent, string name, out GameObject root)
    {
        var dim = kit.Box(parent, name, new Color(0, 0, 0, 0.45f), false);
        AppUIKit.Stretch(dim.rectTransform);
        root = dim.gameObject;
        AppUIKit.Group<VerticalLayoutGroup>(root, 20, 20, 0, 0, 0, TextAnchor.MiddleCenter);
        var card = kit.Card(root.transform, "Card", AppUIKit.White, false, 20, 18, 12);
        return card.transform;
    }

    void BuildEditor(Transform parent)
    {
        Transform card = Overlay(parent, "Editor", out editor);
        editorTitle = kit.Label(card, "", 18, AppUIKit.Ink, FontStyles.Bold);

        var row = AppUIKit.UI("WheelRow", card);
        AppUIKit.Group<HorizontalLayoutGroup>(row, 0, 0, 0, 0, 4, TextAnchor.MiddleCenter);
        AppUIKit.Size(row, h: WheelPicker.ItemHeight * 5);
        string[] hours = new string[24];
        for (int i = 0; i < 24; i++) hours[i] = i.ToString("00");
        string[] mins = new string[60];
        for (int i = 0; i < 60; i++) mins[i] = i.ToString("00");
        hourWheel = WheelPicker.Create(kit, row.transform, "HourWheel", hours);
        Unit(row.transform, "시");
        minuteWheel = WheelPicker.Create(kit, row.transform, "MinuteWheel", mins);
        Unit(row.transform, "분");

        editorResetBtn = MakeButton(card, "시간표 자동으로 되돌리기", AppUIKit.AccentSoft, AppUIKit.Accent, () =>
        {
            WeeklyAlarm.ResetToAuto(editingDay);
            editor.SetActive(false);
        });

        var btns = AppUIKit.UI("Buttons", card);
        AppUIKit.Group<HorizontalLayoutGroup>(btns, 0, 0, 0, 0, 10, TextAnchor.MiddleCenter);
        AppUIKit.Size(MakeButton(btns.transform, "취소", AppUIKit.Line, AppUIKit.Ink, () => editor.SetActive(false)), flexW: 1);
        AppUIKit.Size(MakeButton(btns.transform, "저장", AppUIKit.Accent, AppUIKit.White, SaveEditor), flexW: 1);

        editor.SetActive(false);
    }

    void BuildConfirm(Transform parent)
    {
        Transform card = Overlay(parent, "Confirm", out confirm);
        kit.Label(card, "직접 설정한 요일이 있어요", 18, AppUIKit.Ink, FontStyles.Bold);
        confirmText = kit.Label(card, "", 14, AppUIKit.Sub, FontStyles.Normal);

        MakeButton(card, "덮어쓰기 (모두 시간표대로)", AppUIKit.Accent, AppUIKit.White, () =>
        {
            confirm.SetActive(false);
            WeeklyAlarm.ApplyAutoFromTimetable(true);
        });
        MakeButton(card, "직접 설정한 요일은 제외", AppUIKit.AccentSoft, AppUIKit.Accent, () =>
        {
            confirm.SetActive(false);
            WeeklyAlarm.ApplyAutoFromTimetable(false);
        });
        MakeButton(card, "취소", AppUIKit.Line, AppUIKit.Ink, () => confirm.SetActive(false));

        confirm.SetActive(false);
    }

    GameObject MakeButton(Transform parent, string text, Color bg, Color fg, Action onClick)
    {
        var b = kit.Box(parent, "Button", bg, true);
        AppUIKit.Size(b.gameObject, h: 46);
        AppUIKit.OnClick(b.gameObject, onClick);
        AppUIKit.Group<VerticalLayoutGroup>(b.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(b.transform, text, 15, fg, FontStyles.Bold, TextAlignmentOptions.Center);
        return b.gameObject;
    }

    void Unit(Transform parent, string text)
    {
        var t = kit.Label(parent, text, 15, AppUIKit.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        t.enableWordWrapping = false;
        AppUIKit.Size(t.gameObject, w: 30);
    }

    // ───────────────────────── 동작 ─────────────────────────

    void OnAutoPressed()
    {
        if (!WeeklyAlarm.HasTimetable())
        {
            autoDesc.text = "시간표에 월~금 수업이 없어요. 시간표를 먼저 저장해 주세요.";
            return;
        }
        List<int> custom = WeeklyAlarm.CustomWeekdays();
        if (custom.Count == 0)
        {
            WeeklyAlarm.ApplyAutoFromTimetable(true);
            return;
        }
        var names = new List<string>();
        foreach (int d in custom) names.Add(WeeklyAlarm.DayNames[d]);
        confirmText.text = string.Join(", ", names) + "요일은 직접 설정한 알람이에요.\n시간표 기준으로 덮어쓸까요, 그 요일은 그대로 둘까요?";
        confirm.SetActive(true);
    }

    void Toggle(int day)
    {
        var a = WeeklyAlarm.Get(day);
        WeeklyAlarm.SetManual(day, !a.enabled, a.hour, a.minute);
    }

    void OpenEditor(int day)
    {
        editingDay = day;
        var a = WeeklyAlarm.Get(day);
        editorTitle.text = WeeklyAlarm.DayNames[day] + "요일 알람";
        editor.SetActive(true);
        hourWheel.SetValue(a.hour);
        minuteWheel.SetValue(a.minute);
        editorResetBtn.SetActive(day < WeeklyAlarm.WeekdayCount && !a.auto);
    }

    void SaveEditor()
    {
        if (editingDay < 0) return;
        // 시간을 고르고 저장하면 그 요일은 켜짐 + 직접 설정
        WeeklyAlarm.SetManual(editingDay, true, hourWheel.Value, minuteWheel.Value);
        editor.SetActive(false);
    }

    // ───────────────────────── 화면 갱신 ─────────────────────────

    void RefreshAll()
    {
        if (nextText == null) return;
        var ko = CultureInfo.GetCultureInfo("ko-KR");

        DateTime? next = WeeklyAlarm.NextFire(DateTime.Now);
        nextText.text = next.HasValue
            ? next.Value.ToString("M/d (ddd) HH:mm", ko)
            : "예약된 알람 없음";
        autoDesc.text = "자동 설정: 월~금 첫 수업 " + AlarmSettings.LeadText(AlarmSettings.LeadMinutes) +
                        " 전 (설정 화면 값). 수업 없는 날은 꺼져요.";

        for (int d = 0; d < WeeklyAlarm.Days; d++)
        {
            var a = WeeklyAlarm.Get(d);
            dayTime[d].text = WeeklyAlarm.TimeText(a.hour, a.minute);
            dayTime[d].color = a.enabled ? AppUIKit.Ink : AppUIKit.Sub;

            string sub;
            if (a.auto)
            {
                if (a.classMinute < 0) sub = "시간표 자동 · 수업 없음";
                else
                {
                    sub = "시간표 자동 · 첫 수업 " + WeeklyAlarm.TimeText(a.classMinute / 60, a.classMinute % 60);
                    int fd = WeeklyAlarm.FireDay(d);
                    if (fd != d) sub += " · 전날(" + WeeklyAlarm.DayNames[fd] + ") 울림";
                }
            }
            else if (a.custom) sub = "직접 설정";
            else sub = "눌러서 시간 설정";
            daySub[d].text = sub;

            daySwitch[d].color = a.enabled ? AppUIKit.Accent : AppUIKit.Line;
            daySwitchText[d].text = a.enabled ? "켜짐" : "꺼짐";
            daySwitchText[d].color = a.enabled ? AppUIKit.White : AppUIKit.Sub;
        }
        RefreshPerms();
    }

    void RefreshPerms()
    {
        foreach (var p in perms)
        {
            if (!AlarmNative.Supported)
            {
                p.state.text = "휴대폰에서 확인";
                p.state.color = AppUIKit.Sub;
                p.button.SetActive(false);
                continue;
            }
            bool ok = p.ok();
            p.state.text = ok ? "허용됨" : "설정 필요";
            p.state.color = ok ? AppUIKit.C("1E8E5A") : AppUIKit.C("C0392B");
            p.button.SetActive(!ok);
        }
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
