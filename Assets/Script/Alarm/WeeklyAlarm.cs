using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 요일 반복 알람 (월~일 7칸) 저장·계산.
///
/// - 월~금 칸은 "시간표 자동"으로 둘 수 있어요: 첫 수업 시각 - 설정 화면의 N분(AlarmSettings.LeadMinutes).
///   수업이 없는 요일은 꺼지고, 시간표나 N분이 바뀌면 자동으로 다시 맞춰집니다.
/// - 사용자가 직접 바꾼 칸은 "직접 설정"이 되어 자동 반영에서 빠집니다. 토·일은 직접 설정만 가능.
/// - 실제 울림은 안드로이드 쪽(HaruAlarm.java)이 담당하므로 앱이 꺼져 있어도 울립니다.
///
/// 등교 알림(MorningAlarmService)과는 완전히 별개로 동작합니다.
/// </summary>
public static class WeeklyAlarm
{
    public const int Days = 7;
    public const int WeekdayCount = 5;   // 월~금: 시간표 자동 설정 대상
    public static readonly string[] DayNames = { "월", "화", "수", "목", "금", "토", "일" };

    const string SaveKey = "HaruAlarm.Weekly.v1";
    const string TimetableKey = "ConvenienceApp.WeeklyTimetable.v1";   // WeeklyTimetable 이 저장하는 요약(v1)

    [Serializable]
    public class DayAlarm
    {
        public bool enabled;
        public int hour = 7;
        public int minute = 0;
        public int fireDay = -1;       // 실제로 울리는 요일 (-1 = 이 칸의 요일). 수업이 이른데 N분이 크면 전날.
        public bool auto;              // 시간표 자동
        public bool custom;            // 사용자가 직접 설정
        public int classMinute = -1;   // 자동일 때 기준이 된 첫 수업 시각 (분), 수업 없으면 -1
    }

    [Serializable]
    class SaveData
    {
        public DayAlarm[] days;
        public string syncedTimetable = "";
        public int syncedLead = -1;
    }

    // 시간표 요약 형식 (WeeklyTimetable / MorningAlarmService 와 동일)
    [Serializable] class TtDay { public bool registered; public int firstMinute; public int lastMinute; }
    [Serializable] class TtData { public TtDay[] days; }

    /// <summary>알람 설정이 바뀌면 (화면 갱신용)</summary>
    public static event Action Changed;

    static SaveData cache;

    // ───────────────────────── 읽기 ─────────────────────────

    public static DayAlarm Get(int day) { return Data().days[day]; }

    static SaveData Data()
    {
        if (cache != null) return cache;
        SaveData d = null;
        try { d = JsonUtility.FromJson<SaveData>(PlayerPrefs.GetString(SaveKey, "")); }
        catch (Exception e) { Debug.LogWarning("[WeeklyAlarm] 불러오기 실패: " + e.Message); }
        if (d == null) d = new SaveData();
        if (d.days == null || d.days.Length != Days)
        {
            var old = d.days;
            d.days = new DayAlarm[Days];
            for (int i = 0; i < Days; i++) d.days[i] = (old != null && i < old.Length && old[i] != null) ? old[i] : new DayAlarm();
        }
        for (int i = 0; i < Days; i++) if (d.days[i] == null) d.days[i] = new DayAlarm();
        cache = d;
        return cache;
    }

    /// <summary>울리는 요일 (월=0)</summary>
    public static int FireDay(int day)
    {
        var a = Get(day);
        return a.fireDay < 0 ? day : a.fireDay;
    }

    /// <summary>다음에 울릴 시각. 없으면 null.</summary>
    public static DateTime? NextFire(DateTime now)
    {
        DateTime? best = null;
        for (int d = 0; d < Days; d++)
        {
            var a = Get(d);
            if (!a.enabled) continue;
            DateTime t = NextOccurrence(FireDay(d), a.hour, a.minute, now);
            if (best == null || t < best.Value) best = t;
        }
        return best;
    }

    static DateTime NextOccurrence(int weekday, int hour, int minute, DateTime now)
    {
        int nowDay = ((int)now.DayOfWeek + 6) % 7;   // 월=0
        int diff = (weekday - nowDay + 7) % 7;
        DateTime t = now.Date.AddDays(diff).AddHours(hour).AddMinutes(minute);
        if (t <= now) t = t.AddDays(7);
        return t;
    }

    // ───────────────────────── 시간표 ─────────────────────────

    /// <summary>시간표의 해당 요일 첫 수업 (분). 없으면 -1.</summary>
    public static int FirstClassMinute(int day)
    {
        TtData tt = null;
        try { tt = JsonUtility.FromJson<TtData>(PlayerPrefs.GetString(TimetableKey, "")); }
        catch { return -1; }
        if (tt == null || tt.days == null || tt.days.Length != 7) return -1;
        TtDay r = tt.days[day];
        if (r == null || !r.registered) return -1;
        if (r.firstMinute < 0 || r.firstMinute >= 1440) return -1;
        return r.firstMinute;
    }

    public static bool HasTimetable()
    {
        for (int d = 0; d < WeekdayCount; d++) if (FirstClassMinute(d) >= 0) return true;
        return false;
    }

    // 자동 칸 하나를 시간표 기준으로 계산
    static void ComputeAuto(int day, DayAlarm a)
    {
        int first = FirstClassMinute(day);
        a.classMinute = first;
        if (first < 0)
        {
            a.enabled = false;   // 수업 없는 날은 끔
            a.fireDay = -1;
            return;
        }
        int fire = first - AlarmSettings.LeadMinutes;
        int fireDay = day;
        while (fire < 0) { fire += 1440; fireDay = (fireDay + 6) % 7; }   // 전날로 넘어감
        a.enabled = true;
        a.hour = fire / 60;
        a.minute = fire % 60;
        a.fireDay = fireDay == day ? -1 : fireDay;
    }

    /// <summary>직접 설정한 월~금 칸 목록 (자동 설정 버튼의 확인 창에 표시)</summary>
    public static List<int> CustomWeekdays()
    {
        var list = new List<int>();
        for (int d = 0; d < WeekdayCount; d++) if (Get(d).custom) list.Add(d);
        return list;
    }

    /// <summary>
    /// "시간표로 자동 설정" 버튼.
    /// overwriteCustom = true 면 직접 설정한 요일도 덮어쓰고, false 면 그 요일은 그대로 둡니다.
    /// </summary>
    public static void ApplyAutoFromTimetable(bool overwriteCustom)
    {
        for (int d = 0; d < WeekdayCount; d++)
        {
            var a = Get(d);
            if (a.custom && !overwriteCustom) continue;
            a.auto = true;
            a.custom = false;
            ComputeAuto(d, a);
        }
        Commit();
    }

    /// <summary>직접 설정 (요일 칸을 눌러 시간을 바꾸거나 켜기/끄기)</summary>
    public static void SetManual(int day, bool enabled, int hour, int minute)
    {
        var a = Get(day);
        a.enabled = enabled;
        a.hour = Mathf.Clamp(hour, 0, 23);
        a.minute = Mathf.Clamp(minute, 0, 59);
        a.fireDay = -1;
        a.auto = false;
        a.custom = true;
        a.classMinute = -1;
        Commit();
    }

    /// <summary>직접 설정한 칸을 다시 시간표 자동으로 (월~금만)</summary>
    public static void ResetToAuto(int day)
    {
        if (day < 0 || day >= WeekdayCount) return;
        var a = Get(day);
        a.auto = true;
        a.custom = false;
        ComputeAuto(day, a);
        Commit();
    }

    /// <summary>
    /// 시간표나 "첫 수업 N분 전" 값이 바뀌었으면 자동 칸을 다시 계산합니다.
    /// 바뀐 게 있으면 true.
    /// </summary>
    public static bool RefreshAutoIfSourceChanged()
    {
        var data = Data();
        string tt = PlayerPrefs.GetString(TimetableKey, "");
        int lead = AlarmSettings.LeadMinutes;
        if (tt == data.syncedTimetable && lead == data.syncedLead) return false;

        for (int d = 0; d < WeekdayCount; d++)
        {
            var a = data.days[d];
            if (a.auto) ComputeAuto(d, a);
        }
        Commit();
        return true;
    }

    // 저장 + 안드로이드에 전달
    static void Commit()
    {
        var data = Data();
        data.syncedTimetable = PlayerPrefs.GetString(TimetableKey, "");
        data.syncedLead = AlarmSettings.LeadMinutes;
        try
        {
            PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
        }
        catch (Exception e) { Debug.LogWarning("[WeeklyAlarm] 저장 실패: " + e.Message); }

        PushToNative();
        if (Changed != null) Changed();
    }

    /// <summary>현재 설정을 안드로이드 알람에 그대로 다시 등록</summary>
    public static void PushToNative()
    {
        var sb = new System.Text.StringBuilder();
        for (int d = 0; d < Days; d++)
        {
            var a = Get(d);
            if (d > 0) sb.Append(';');
            sb.Append(a.enabled ? 1 : 0).Append(',').Append(FireDay(d)).Append(',')
              .Append(a.hour).Append(',').Append(a.minute);
        }
        AlarmNative.Sync(sb.ToString());
    }

    public static string TimeText(int hour, int minute) { return hour.ToString("00") + ":" + minute.ToString("00"); }
}

/// <summary>
/// 앱이 켜지면 스스로 생겨서, 시간표·N분 값이 바뀌었는지 가끔 확인하고 알람을 다시 맞춥니다.
/// (WeeklyTimetable·SettingsPanel 코드를 고치지 않기 위해 저장값을 지켜보는 방식)
/// </summary>
public class WeeklyAlarmSync : MonoBehaviour
{
    const float CheckSeconds = 2f;
    static WeeklyAlarmSync instance;
    float next;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("WeeklyAlarmSync");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<WeeklyAlarmSync>();
    }

    void Start()
    {
        // 앱을 켤 때마다 안드로이드 쪽 예약을 현재 설정으로 맞춰 둠 (재설치·데이터 이전 대비)
        if (!WeeklyAlarm.RefreshAutoIfSourceChanged()) WeeklyAlarm.PushToNative();
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + CheckSeconds;
        WeeklyAlarm.RefreshAutoIfSourceChanged();
    }
}

/// <summary>안드로이드 알람 플러그인(com.haru.alarm.HaruAlarm) 호출. 에디터에서는 아무것도 하지 않습니다.</summary>
public static class AlarmNative
{
    public static bool Supported
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    const string ClassName = "com.haru.alarm.HaruAlarm";

    static AndroidJavaObject Activity()
    {
        using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            return player.GetStatic<AndroidJavaObject>("currentActivity");
    }

    static void Call(string method, params object[] extra)
    {
        try
        {
            using (var cls = new AndroidJavaClass(ClassName))
            using (var act = Activity())
            {
                var args = new object[extra.Length + 1];
                args[0] = act;
                Array.Copy(extra, 0, args, 1, extra.Length);
                cls.CallStatic(method, args);
            }
        }
        catch (Exception e) { Debug.LogWarning("[AlarmNative] " + method + " 실패: " + e.Message); }
    }

    static bool CallBool(string method, bool fallback)
    {
        try
        {
            using (var cls = new AndroidJavaClass(ClassName))
            using (var act = Activity())
                return cls.CallStatic<bool>(method, act);
        }
        catch (Exception e) { Debug.LogWarning("[AlarmNative] " + method + " 실패: " + e.Message); return fallback; }
    }
#endif

    public static void Sync(string spec)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        Call("sync", spec);
#else
        Debug.Log("[WeeklyAlarm][미리보기] 예약: " + spec);
#endif
    }

    public static void Test(int seconds)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        Call("scheduleTest", seconds);
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    public static bool NotificationsEnabled { get { return CallBool("notificationsEnabled", true); } }
    public static bool CanScheduleExact { get { return CallBool("canScheduleExact", true); } }
    public static bool CanUseFullScreen { get { return CallBool("canUseFullScreen", true); } }
    public static bool IgnoringBatteryOptimizations { get { return CallBool("ignoringBatteryOptimizations", true); } }
    public static void OpenNotificationSettings() { Call("openNotificationSettings"); }
    public static void OpenExactAlarmSettings() { Call("openExactAlarmSettings"); }
    public static void OpenFullScreenSettings() { Call("openFullScreenSettings"); }
    public static void OpenBatterySettings() { Call("openBatterySettings"); }
#else
    public static bool NotificationsEnabled { get { return true; } }
    public static bool CanScheduleExact { get { return true; } }
    public static bool CanUseFullScreen { get { return true; } }
    public static bool IgnoringBatteryOptimizations { get { return true; } }
    public static void OpenNotificationSettings() { }
    public static void OpenExactAlarmSettings() { }
    public static void OpenFullScreenSettings() { }
    public static void OpenBatterySettings() { }
#endif
}
