using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 등교 알림 설정값 (폰에 저장됩니다).
/// MorningAlarmService 가 이 값을 읽어서 알림을 예약합니다.
/// </summary>
public static class AlarmSettings
{
    const string EnabledKey = "MorningAlarm.Enabled";
    const string LeadKey = "MorningAlarm.LeadMinutes";
    public const int DefaultLeadMinutes = 120;
    public const int MinLeadMinutes = 10;
    public const int MaxLeadMinutes = 720;   // 12시간

    /// <summary>등교 알림을 받을지 여부 (기본: 켜짐)</summary>
    public static bool Enabled
    {
        get { return PlayerPrefs.GetInt(EnabledKey, 1) == 1; }
        set { PlayerPrefs.SetInt(EnabledKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    /// <summary>첫 수업 몇 분 전에 알릴지 (기본: 120분, 10분 ~ 12시간)</summary>
    public static int LeadMinutes
    {
        get { return Mathf.Clamp(PlayerPrefs.GetInt(LeadKey, DefaultLeadMinutes), MinLeadMinutes, MaxLeadMinutes); }
        set { PlayerPrefs.SetInt(LeadKey, Mathf.Clamp(value, MinLeadMinutes, MaxLeadMinutes)); PlayerPrefs.Save(); }
    }

    public static string LeadText(int minutes)
    {
        if (minutes < 60) return minutes + "분";
        int h = minutes / 60, m = minutes % 60;
        return m == 0 ? h + "시간" : h + "시간 " + m + "분";
    }
}

/// <summary>
/// 설정 화면. 메인 화면 위에 덮이는 패널이라서 새 씬이 필요 없습니다.
/// MainSceneUI 가 만들고, 설정 버튼을 누르면 Show() 로 엽니다.
/// </summary>
public class SettingsPanel
{
    static readonly int[] LeadOptions = { 30, 60, 90, 120, 180 };
    static readonly string[] LeadLabels = { "30분", "1시간", "1.5시간", "2시간", "3시간" };

    readonly AppUIKit kit;
    readonly GameObject panel;

    Image switchBg;
    TMP_Text switchText;
    TMP_Text leadSummary;
    TMP_Text testStatus;
    WheelPicker hourWheel;
    WheelPicker minuteWheel;
    readonly Image[] chipBg = new Image[LeadOptions.Length];
    readonly TMP_Text[] chipText = new TMP_Text[LeadOptions.Length];

    public SettingsPanel(AppUIKit kit, Transform parent)
    {
        this.kit = kit;

        // 화면 전체를 덮는 배경 (뒤에 있는 메인 화면이 눌리지 않도록 막아 줍니다)
        var bg = kit.Box(parent, "Settings_Overlay", AppUIKit.Bg, false);
        AppUIKit.Stretch(bg.rectTransform);
        panel = bg.gameObject;

        var root = kit.NewScreen(panel.transform, 24);
        root.GetComponent<VerticalLayoutGroup>().spacing = 14;

        kit.BuildTopBar(root, "설정", Hide, null);

        BuildAlarmCard(root);
        BuildLeadCard(root);
        BuildTestCard(root);

        panel.SetActive(false);
    }

    public void Show()
    {
        panel.SetActive(true);
        Refresh(true);
    }

    public void Hide() { panel.SetActive(false); }
    public bool IsOpen { get { return panel.activeSelf; } }

    // ───── 카드 1: 알림 켜기 / 끄기 ─────
    void BuildAlarmCard(Transform root)
    {
        var card = kit.Card(root, "AlarmCard", AppUIKit.White, false, 20, 16, 8);
        kit.Label(card.transform, "등교 알림", 17, AppUIKit.Ink, FontStyles.Bold);
        kit.Label(card.transform, "첫 수업 전에 날씨와 버스 시간을 알려줘요.", 12, AppUIKit.Sub, FontStyles.Normal);

        var row = AppUIKit.UI("Row", card.transform);
        AppUIKit.Group<HorizontalLayoutGroup>(row, 0, 0, 4, 0, 8, TextAnchor.MiddleLeft);
        kit.Label(row.transform, "알림 받기", 15, AppUIKit.Ink, FontStyles.Normal);
        AppUIKit.Spacer(row.transform);

        switchBg = kit.Box(row.transform, "Switch", AppUIKit.Accent, true);
        AppUIKit.Size(switchBg.gameObject, 84, 40);
        AppUIKit.OnClick(switchBg.gameObject, ToggleEnabled);
        AppUIKit.Group<VerticalLayoutGroup>(switchBg.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        switchText = kit.Label(switchBg.transform, "켜짐", 14, AppUIKit.White, FontStyles.Bold, TextAlignmentOptions.Center);
    }

    // ───── 카드 2: 알림 시각 (시계 앱처럼 돌려서 고르기) ─────
    void BuildLeadCard(Transform root)
    {
        var card = kit.Card(root, "LeadCard", AppUIKit.White, false, 20, 16, 8);
        kit.Label(card.transform, "알림 시각", 17, AppUIKit.Ink, FontStyles.Bold);
        kit.Label(card.transform, "첫 수업 몇 시간 몇 분 전에 알려줄까요? 위아래로 돌려서 맞춰 보세요.", 12, AppUIKit.Sub, FontStyles.Normal);

        // 지금 설정된 시간 (크게)
        leadSummary = kit.Label(card.transform, "", 20, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
        AppUIKit.Size(leadSummary.gameObject, h: 36);

        // [시간 휠] 시간 [분 휠] 분
        var row = AppUIKit.UI("WheelRow", card.transform);
        AppUIKit.Group<HorizontalLayoutGroup>(row, 0, 0, 0, 0, 4, TextAnchor.MiddleCenter);
        AppUIKit.Size(row, h: WheelPicker.ItemHeight * 5);

        string[] hours = new string[AlarmSettings.MaxLeadMinutes / 60 + 1];
        for (int i = 0; i < hours.Length; i++) hours[i] = i.ToString();
        string[] minutes = new string[60];
        for (int i = 0; i < minutes.Length; i++) minutes[i] = i.ToString("00");

        hourWheel = WheelPicker.Create(kit, row.transform, "HourWheel", hours);
        UnitLabel(row.transform, "시간");
        minuteWheel = WheelPicker.Create(kit, row.transform, "MinuteWheel", minutes);
        UnitLabel(row.transform, "분");

        // 돌리는 동안엔 위 문구만 바꾸고, 멈추면 저장 + 알림 다시 예약
        hourWheel.Changed += _ => ShowWheelSummary();
        minuteWheel.Changed += _ => ShowWheelSummary();
        hourWheel.Settled += _ => OnWheelSettled();
        minuteWheel.Settled += _ => OnWheelSettled();

        // 자주 쓰는 시간 바로가기
        kit.Label(card.transform, "자주 쓰는 시간", 12, AppUIKit.Sub, FontStyles.Normal);
        var chips = AppUIKit.UI("Chips", card.transform);
        AppUIKit.Group<HorizontalLayoutGroup>(chips, 0, 0, 0, 0, 6, TextAnchor.MiddleCenter);
        AppUIKit.Size(chips, h: 42);

        for (int i = 0; i < LeadOptions.Length; i++)
        {
            int preset = LeadOptions[i];
            var chip = kit.Box(chips.transform, "Chip" + preset, AppUIKit.AccentSoft, true);
            AppUIKit.Size(chip.gameObject, flexW: 1, h: 42);
            AppUIKit.OnClick(chip.gameObject, () => SetLead(preset));
            AppUIKit.Group<VerticalLayoutGroup>(chip.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
            var t = kit.Label(chip.transform, LeadLabels[i], 13, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
            t.enableWordWrapping = false;
            chipBg[i] = chip;
            chipText[i] = t;
        }
    }

    void UnitLabel(Transform parent, string text)
    {
        var t = kit.Label(parent, text, 15, AppUIKit.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        t.enableWordWrapping = false;
        AppUIKit.Size(t.gameObject, w: 44);
    }

    // ───── 카드 3: 테스트 알림 ─────
    void BuildTestCard(Transform root)
    {
        var card = kit.Card(root, "TestCard", AppUIKit.White, false, 20, 16, 10);
        kit.Label(card.transform, "알림 테스트", 17, AppUIKit.Ink, FontStyles.Bold);

        var btn = kit.Box(card.transform, "TestButton", AppUIKit.AccentSoft, true);
        AppUIKit.Size(btn.gameObject, h: 44);
        AppUIKit.OnClick(btn.gameObject, SendTest);
        AppUIKit.Group<VerticalLayoutGroup>(btn.gameObject, 0, 0, 0, 0, 0, TextAnchor.MiddleCenter);
        kit.Label(btn.transform, "10초 뒤 테스트 알림 보내기", 14, AppUIKit.Accent, FontStyles.Bold, TextAlignmentOptions.Center);

        testStatus = kit.Label(card.transform, "휴대폰에서만 알림이 와요.", 12, AppUIKit.Sub, FontStyles.Normal);
    }

    // ───── 동작 ─────
    void ToggleEnabled()
    {
        AlarmSettings.Enabled = !AlarmSettings.Enabled;
        MorningAlarmService.RequestReschedule();   // 켜면 예약, 끄면 예약 취소
        Refresh(false);
    }

    // 바로가기 칩을 눌렀을 때
    void SetLead(int minutes)
    {
        AlarmSettings.LeadMinutes = minutes;
        MorningAlarmService.RequestRescheduleSoon();
        Refresh(true);   // 휠도 그 값으로 이동
    }

    int WheelTotal()
    {
        return hourWheel.Value * 60 + minuteWheel.Value;
    }

    // 휠을 돌리는 중: 위의 큰 문구만 실시간으로 바꿈
    void ShowWheelSummary()
    {
        if (!AlarmSettings.Enabled) return;
        int total = Mathf.Clamp(WheelTotal(), AlarmSettings.MinLeadMinutes, AlarmSettings.MaxLeadMinutes);
        leadSummary.text = "첫 수업 " + AlarmSettings.LeadText(total) + " 전";
    }

    // 휠이 멈췄을 때: 저장하고 알림을 다시 예약
    void OnWheelSettled()
    {
        AlarmSettings.LeadMinutes = WheelTotal();   // 10분 ~ 12시간으로 자동 보정됨
        int applied = AlarmSettings.LeadMinutes;

        // 0시간 0분처럼 범위를 벗어난 값이면 보정된 값으로 휠을 맞춤
        if (applied != WheelTotal()) SyncWheels(applied);

        MorningAlarmService.RequestRescheduleSoon();   // 연달아 돌려도 마지막 값으로 한 번만
        Refresh(false);
    }

    void SyncWheels(int totalMinutes)
    {
        hourWheel.SetValue(totalMinutes / 60);
        minuteWheel.SetValue(totalMinutes % 60);
    }

    void SendTest()
    {
        MorningAlarmService.SendTestNotification(10);
#if UNITY_ANDROID && !UNITY_EDITOR
        testStatus.text = "10초 뒤에 알림이 와요. 앱을 닫고 기다려 보세요.";
#else
        testStatus.text = "휴대폰(안드로이드)에서만 알림이 와요.";
#endif
    }

    // syncWheels: 휠 위치를 저장된 값에 맞출지 (사용자가 휠을 돌리는 중에는 false)
    void Refresh(bool syncWheels)
    {
        bool on = AlarmSettings.Enabled;
        switchBg.color = on ? AppUIKit.Accent : AppUIKit.Line;
        switchText.text = on ? "켜짐" : "꺼짐";
        switchText.color = on ? AppUIKit.White : AppUIKit.Sub;

        int lead = AlarmSettings.LeadMinutes;
        if (syncWheels) SyncWheels(lead);

        for (int i = 0; i < LeadOptions.Length; i++)
        {
            bool sel = LeadOptions[i] == lead;
            chipBg[i].color = sel ? AppUIKit.Accent : AppUIKit.AccentSoft;
            chipText[i].color = sel ? AppUIKit.White : AppUIKit.Accent;
        }

        leadSummary.text = on
            ? "첫 수업 " + AlarmSettings.LeadText(lead) + " 전"
            : "알림이 꺼져 있어요";
    }
}
