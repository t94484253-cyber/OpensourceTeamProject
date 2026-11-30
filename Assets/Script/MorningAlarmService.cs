using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
#if UNITY_ANDROID
using UnityEngine.Android;
using Unity.Notifications.Android;
#endif

/// <summary>
/// 등교 알림 서비스.
///
/// 앱이 켜질 때(그리고 시간표를 저장할 때) 자동으로 실행되어,
/// 앞으로 7일 안의 "첫 수업 2시간 전"에 울릴 로컬 알림을 예약합니다.
///
/// 알림 예시
///   제목: 등교 준비 · 첫 수업 09:00
///   내용: 수업 1시간 전(08:00) 맑음 12℃ / 돌아올 때(18:00) 비가 와요 8℃
///         우산을 챙기세요.
///         버스: 신창역 정류장 → 123번 (후문 방면 · 7개 정류장)
///         예상 버스 도착까지 N분 (HH:mm 조회 기준 · 전체 소요시간 미확인)
///
/// 버스 정보는 공공데이터포털(TAGO) 실시간 도착 예정 응답값(arrtime)만 씁니다.
/// arrtime 은 "정류장에 버스가 오기까지 남은 시간"이지 총 통학시간이 아니므로,
/// 출발 시각을 역산하지 않고 전체 소요시간은 "미확인"으로 표시합니다.
///
/// 알림은 앱이 꺼져 있어도 울리지만, 내용(날씨·버스)은 "예약하던 시점"의 값입니다.
/// 그래서 앱을 열 때마다 최신 예보로 다시 예약합니다.
///
/// 씬에 따로 붙일 필요 없이 앱 시작 시 스스로 생성됩니다.
/// </summary>
public class MorningAlarmService : MonoBehaviour
{
    // ───────── 설정값 ─────────
    // 알림 시각(첫 수업 몇 분 전)과 켜기/끄기는 설정 화면에서 바꿉니다 → AlarmSettings
    const int ArriveBeforeClassMinutes = 20;   // 후문 도착 목표: 첫 수업 20분 전 (CommuteController와 동일)
    const int WeatherBeforeClassMinutes = 60;  // 등교 시간대 날씨를 볼 시각 (수업 1시간 전, 통학시간과 무관)
    const int PlanDays = 7;                    // 며칠 앞까지 예약할지
    const double AtCampusRadiusMeters = 1500;  // 학교 근처에서 연 앱은 "집"으로 저장하지 않음
    const float MinRerunSeconds = 1200f;       // 앱 복귀 시 재예약 최소 간격 (20분)

    // 학교 후문 기본 좌표 (CommuteController에 저장된 값이 있으면 그걸 우선 사용)
    const double DefaultCampusLat = 36.7684;
    const double DefaultCampusLon = 126.9289;
    // 에디터 테스트용 집 좌표 (LocalWeatherController의 테스트 좌표와 동일)
    const double EditorHomeLat = 36.7929;
    const double EditorHomeLon = 126.9401;

    const string ChannelId = "morning_alarm";
    const string TimetableKey = "ConvenienceApp.WeeklyTimetable.v1";

    // PlayerPrefs 키
    const string PrefPublicKey = "MorningAlarm.PublicDataKey";
    const string PrefStopTitle = "MorningAlarm.StopTitle";
    const string PrefStopLat = "MorningAlarm.StopLat";
    const string PrefStopLon = "MorningAlarm.StopLon";
    const string PrefHomeLat = "MorningAlarm.HomeLat";
    const string PrefHomeLon = "MorningAlarm.HomeLon";

    static MorningAlarmService instance;

    bool running, pending, started;
    float lastRun = -99999f;

    // ───────── 외부에서 쓰는 함수 ─────────

    /// <summary>시간표를 저장한 직후 호출하면 알림을 즉시 다시 예약합니다.</summary>
    public static void RequestReschedule()
    {
        if (instance != null) instance.Kick(true);
    }

    /// <summary>
    /// 잠깐(기본 1.5초) 기다렸다가 다시 예약합니다. 설정 화면에서 버튼을 연달아 눌러도
    /// 위치·날씨를 매번 새로 받지 않고 마지막 값으로 한 번만 예약하게 해 줍니다.
    /// </summary>
    public static void RequestRescheduleSoon(float seconds = 1.5f)
    {
        if (instance != null) instance.KickSoon(seconds);
    }

    /// <summary>CommuteController가 후문 정류장 이름·좌표를 알려주는 함수.</summary>
    public static void SaveCommuteConfig(string stopTitle, double stopLat, double stopLon)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(stopTitle)) PlayerPrefs.SetString(PrefStopTitle, stopTitle);
            if (!(stopLat == 0 && stopLon == 0))
            {
                PlayerPrefs.SetString(PrefStopLat, stopLat.ToString("R", CultureInfo.InvariantCulture));
                PlayerPrefs.SetString(PrefStopLon, stopLon.ToString("R", CultureInfo.InvariantCulture));
            }
            PlayerPrefs.Save();
        }
        catch (Exception e) { Debug.LogWarning("[MorningAlarm] 교통 설정 저장 실패: " + e.Message); }
    }

    /// <summary>CommuteController가 공공데이터포털 인증키를 알려주는 함수. (도시코드는 근접 정류소 응답의 citycode 사용)</summary>
    public static void SaveBusInfoConfig(string publicDataKey)
    {
        try
        {
            PlayerPrefs.SetString(PrefPublicKey, (publicDataKey ?? "").Trim());
            PlayerPrefs.Save();
        }
        catch (Exception e) { Debug.LogWarning("[MorningAlarm] 버스 정보 설정 저장 실패: " + e.Message); }
    }

    /// <summary>
    /// 알림이 실제로 울리는지 확인하는 테스트 (기본 10초 뒤). 버튼 OnClick 등에 연결해서 쓰세요.
    /// 실제 기기(안드로이드)에서만 울립니다.
    /// </summary>
    public static void SendTestNotification(int seconds = 10)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        RegisterChannel();
        var n = new AndroidNotification
        {
            Title = "등교 준비 · 테스트",
            Text = "집 나설 때(08:30) 맑음 / 돌아올 때(18:00) 비가 와요",
            FireTime = DateTime.Now.AddSeconds(Mathf.Max(3, seconds)),
            Style = NotificationStyle.BigTextStyle,
            ShouldAutoCancel = true
        };
        AndroidNotificationCenter.SendNotification(n, ChannelId);
#else
        Debug.Log("[MorningAlarm] 테스트 알림은 안드로이드 기기에서만 울립니다.");
#endif
    }

    // ───────── 시작 ─────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        GameObject go = new GameObject("MorningAlarmService");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MorningAlarmService>();
    }

    void Start()
    {
        started = true;
        Kick(true);
    }

    void OnApplicationFocus(bool focus)
    {
        // 앱으로 돌아올 때 최신 예보로 갱신 (너무 자주는 안 함)
        if (focus && started) Kick(false);
    }

    Coroutine delayedKick;

    void KickSoon(float seconds)
    {
        if (delayedKick != null) StopCoroutine(delayedKick);
        delayedKick = StartCoroutine(DelayedKick(seconds));
    }

    IEnumerator DelayedKick(float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        delayedKick = null;
        Kick(true);
    }

    void Kick(bool force)
    {
        if (running) { if (force) pending = true; return; }
        if (!force && Time.realtimeSinceStartup - lastRun < MinRerunSeconds) return;
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        running = true;
        lastRun = Time.realtimeSinceStartup;
        // 안쪽 코루틴에서 예외가 나도 running이 풀리도록 한 겹 감쌉니다.
        yield return StartCoroutine(Plan());
        running = false;
        if (pending) { pending = false; Kick(true); }
    }

    // ───────── 데이터 모양 ─────────

    [Serializable] class DayRecord { public bool registered; public int firstMinute; public int lastMinute; }
    [Serializable] class SaveData { public DayRecord[] days; }

    class AlarmPlan
    {
        public DateTime classStart, classEnd, fireTime;
    }

    class HourWx { public int code = -1; public float temp = float.NaN; public int pop = -1; }

    /// <summary>예약 시점에 조회한 버스 정보 (TAGO 실시간 응답값만)</summary>
    class BusSnapshot
    {
        public TagoErrorKind error;      // None 이 아니면 API 오류
        public string errorMessage = "";
        public BusRideOption ride;       // 집 → 후문 정방향 노선 (없으면 null)
        public DateTime fetchedAt;
    }

    // ───────── 전체 흐름 ─────────

    IEnumerator Plan()
    {
        // 0) 설정에서 알림을 껐다면 예약된 것도 모두 취소하고 끝
        if (!AlarmSettings.Enabled)
        {
            CancelStale(new List<AlarmPlan>());
            Debug.Log("[MorningAlarm] 설정에서 알림이 꺼져 있어요.");
            yield break;
        }

        // 1) 시간표에서 앞으로 울릴 알림 목록 만들기
        List<AlarmPlan> alarms = BuildAlarms(DateTime.Now);

        // 2) 더 이상 필요 없는 예약 정리 (수업을 지웠거나 시간표가 바뀐 날)
        CancelStale(alarms);

        if (alarms.Count == 0)
        {
            Debug.Log("[MorningAlarm] 예약할 알림이 없어요. (등록된 수업 없음)");
            yield break;
        }

        // 3) 알림 권한
        bool allowed = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        Unity.Notifications.Android.PermissionRequest req = new Unity.Notifications.Android.PermissionRequest();
        while (req.Status == Unity.Notifications.Android.PermissionStatus.RequestPending) yield return null;
        allowed = req.Status == Unity.Notifications.Android.PermissionStatus.Allowed;
#endif
        if (!allowed)
        {
            Debug.LogWarning("[MorningAlarm] 알림 권한이 없어 예약하지 않았어요.");
            yield break;
        }

        // 4) 위치 / 집 좌표
        LoadCampus(out double campusLat, out double campusLon, out string stopTitle);
        bool hasCurrent = false; double curLat = 0, curLon = 0;
        yield return AcquireLocation((ok, la, lo) => { hasCurrent = ok; curLat = la; curLon = lo; });

        bool hasHome = TryLoadHome(out double homeLat, out double homeLon);
        if (hasCurrent && Distance(curLat, curLon, campusLat, campusLon) > AtCampusRadiusMeters)
        {
            // 학교에서 멀리 떨어진 곳에서 앱을 열었다면 거기를 집으로 간주
            homeLat = curLat; homeLon = curLon; hasHome = true;
            PlayerPrefs.SetString(PrefHomeLat, homeLat.ToString("R", CultureInfo.InvariantCulture));
            PlayerPrefs.SetString(PrefHomeLon, homeLon.ToString("R", CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
        }
#if UNITY_EDITOR
        if (!hasHome) { homeLat = EditorHomeLat; homeLon = EditorHomeLon; hasHome = true; }
#endif
        double wxLat = hasHome ? homeLat : campusLat;
        double wxLon = hasHome ? homeLon : campusLon;

        // 5) 날씨 예보 (시간별, 7일)
        Dictionary<string, HourWx> weather = null;
        yield return FetchWeather(wxLat, wxLon, w => weather = w);

        // 6) 버스 (집 → 후문). 공공데이터포털 인증키·집 좌표가 있을 때만, TAGO 실시간 응답값만 사용
        BusSnapshot bus = null;
        string dataKey = PlayerPrefs.GetString(PrefPublicKey, "");
        if (hasHome && !string.IsNullOrWhiteSpace(dataKey))
            yield return FetchBus(dataKey, homeLat, homeLon, campusLat, campusLon, b => bus = b);

        // 7) 알림 만들어 예약
        bool weatherOk = weather != null && weather.Count > 0;
#if UNITY_ANDROID && !UNITY_EDITOR
        RegisterChannel();
#endif
        foreach (AlarmPlan a in alarms)
        {
            string title, body;
            Compose(a, weather, bus, stopTitle, out title, out body);
            Schedule(a, title, body, weatherOk);
        }
    }

    // ───────── 시간표 ─────────

    static List<AlarmPlan> BuildAlarms(DateTime now)
    {
        List<AlarmPlan> list = new List<AlarmPlan>();
        SaveData data;
        try
        {
            data = JsonUtility.FromJson<SaveData>(PlayerPrefs.GetString(TimetableKey, ""));
        }
        catch { return list; }
        if (data == null || data.days == null || data.days.Length != 7) return list;

        for (int d = 0; d < PlanDays; d++)
        {
            DateTime date = now.Date.AddDays(d);
            int dayIndex = ((int)date.DayOfWeek + 6) % 7;     // 월=0 … 일=6 (시간표와 동일)
            DayRecord r = data.days[dayIndex];
            if (r == null || !r.registered) continue;
            if (r.firstMinute < 0 || r.firstMinute >= 1440 || r.lastMinute <= r.firstMinute) continue;

            DateTime start = date.AddMinutes(r.firstMinute);
            DateTime fire = start.AddMinutes(-AlarmSettings.LeadMinutes);
            if (fire <= now.AddSeconds(30)) continue;          // 이미 지난 알림은 예약하지 않음

            list.Add(new AlarmPlan { classStart = start, classEnd = date.AddMinutes(r.lastMinute), fireTime = fire });
        }
        return list;
    }

    // 수업 날짜를 알림 ID로 사용 → 같은 날 알림은 항상 같은 ID
    static int IdFor(DateTime classDate) => (int)(classDate.Date.Ticks / TimeSpan.TicksPerDay);

    static void CancelStale(List<AlarmPlan> keep)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        HashSet<int> keepIds = new HashSet<int>(keep.Select(a => IdFor(a.classStart)));
        for (int d = 0; d <= PlanDays + 1; d++)
        {
            int id = IdFor(DateTime.Today.AddDays(d));
            if (!keepIds.Contains(id)) AndroidNotificationCenter.CancelNotification(id);
        }
#endif
    }

    // ───────── 위치 ─────────

    IEnumerator AcquireLocation(Action<bool, double, double> done)
    {
#if UNITY_EDITOR
        done(false, 0, 0);
        yield break;
#else
        // 메인 화면의 날씨와 권한 창이 겹치지 않도록 한 번에 하나씩 요청
        yield return LocationPermissionGate.Ensure();
        if (!LocationPermissionGate.Has()) { done(false, 0, 0); yield break; }
        if (!Input.location.isEnabledByUser) { done(false, 0, 0); yield break; }

        bool startedHere = Input.location.status == LocationServiceStatus.Stopped;
        if (startedHere) Input.location.Start(500f, 500f);
        yield return null;
        float deadline = Time.realtimeSinceStartup + 20f;
        while (Input.location.status == LocationServiceStatus.Initializing && Time.realtimeSinceStartup < deadline)
            yield return null;

        if (Input.location.status != LocationServiceStatus.Running)
        {
            if (startedHere) Input.location.Stop();
            done(false, 0, 0);
            yield break;
        }
        LocationInfo info = Input.location.lastData;
        if (startedHere) Input.location.Stop();
        done(true, info.latitude, info.longitude);
#endif
    }

    static bool TryLoadHome(out double lat, out double lon)
    {
        lat = lon = 0;
        return TryParse(PlayerPrefs.GetString(PrefHomeLat, ""), out lat) &&
               TryParse(PlayerPrefs.GetString(PrefHomeLon, ""), out lon);
    }

    static void LoadCampus(out double lat, out double lon, out string title)
    {
        if (!TryParse(PlayerPrefs.GetString(PrefStopLat, ""), out lat)) lat = DefaultCampusLat;
        if (!TryParse(PlayerPrefs.GetString(PrefStopLon, ""), out lon)) lon = DefaultCampusLon;
        title = PlayerPrefs.GetString(PrefStopTitle, "학교 후문");
    }

    static bool TryParse(string s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    static double Distance(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        double dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                   Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

    // ───────── 날씨 ─────────

    IEnumerator FetchWeather(double lat, double lon, Action<Dictionary<string, HourWx>> done)
    {
        string url = "https://api.open-meteo.com/v1/forecast" +
                     "?latitude=" + F(lat) + "&longitude=" + F(lon) +
                     "&hourly=weather_code,temperature_2m,precipitation_probability" +
                     "&forecast_days=" + PlanDays + "&timezone=auto";
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            req.timeout = 20;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("[MorningAlarm] 날씨 요청 실패: " + req.error);
                done(null);
            }
            else
            {
                done(ParseWeather(req.downloadHandler.text));
            }
        }
    }

    static Dictionary<string, HourWx> ParseWeather(string json)
    {
        try
        {
            JObject root = JObject.Parse(json);
            JToken h = root["hourly"];
            JArray times = h?["time"] as JArray;
            JArray codes = h?["weather_code"] as JArray;
            JArray temps = h?["temperature_2m"] as JArray;
            JArray pops = h?["precipitation_probability"] as JArray;
            if (times == null || codes == null) return null;

            var map = new Dictionary<string, HourWx>();
            for (int i = 0; i < times.Count && i < codes.Count; i++)
            {
                HourWx w = new HourWx();
                w.code = (int?)codes[i] ?? -1;
                if (temps != null && i < temps.Count) w.temp = (float?)temps[i] ?? float.NaN;
                if (pops != null && i < pops.Count) w.pop = (int?)pops[i] ?? -1;
                map[(string)times[i]] = w;
            }
            return map;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MorningAlarm] 날씨 해석 실패: " + e.Message);
            return null;
        }
    }

    static string HourKey(DateTime t) =>
        t.ToString("yyyy-MM-dd'T'HH':00'", CultureInfo.InvariantCulture);

    static bool IsRain(int c) => (c >= 51 && c <= 67) || (c >= 80 && c <= 82);
    static bool IsSnow(int c) => (c >= 71 && c <= 77) || c == 85 || c == 86;

    static string Describe(int c)
    {
        switch (c)
        {
            case 0: return "맑음";
            case 1: return "대체로 맑음";
            case 2: return "구름 조금";
            case 3: return "흐림";
            case 45:
            case 48: return "안개";
            default: return "날씨 확인 필요";
        }
    }

    static string Phrase(HourWx w, out bool precipitation)
    {
        precipitation = false;
        if (w == null || w.code < 0) return "날씨 정보 없음";
        string s;
        if (IsRain(w.code)) { s = "비가 와요"; precipitation = true; }
        else if (IsSnow(w.code)) { s = "눈이 와요"; precipitation = true; }
        else if (w.code >= 95) { s = "천둥번개가 쳐요"; precipitation = true; }
        else
        {
            s = Describe(w.code);
            if (w.pop >= 60) { s += " (강수확률 " + w.pop + "%)"; precipitation = true; }
        }
        if (!float.IsNaN(w.temp)) s += " " + Mathf.RoundToInt(w.temp) + "℃";
        return s;
    }

    // ───────── 버스 (TAGO 실시간 도착 예정) ─────────

    // 집 → 후문 정방향 노선을 찾고, 정류장 실시간 도착 예정(arrtime)을 한 번 조회합니다.
    // 여러 노선이면 도착 예정이 있는 노선 중 가장 빨리 오는 것, 없으면 집에서 가장 가까운 정류장 노선.
    IEnumerator FetchBus(string key, double fromLat, double fromLon, double toLat, double toLon, Action<BusSnapshot> done)
    {
        BusSnapshot snap = new BusSnapshot();
        RideSearchResult found = null;
        yield return TagoBusService.FindForwardRides(key, fromLat, fromLon, toLat, toLon, r => found = r);
        snap.fetchedAt = DateTime.Now;
        if (found.error != TagoErrorKind.None)
        {
            snap.error = found.error; snap.errorMessage = found.errorMessage;
            done(snap); yield break;
        }
        if (found.options.Count == 0 && found.partialApiFailures > 0)
        {
            snap.error = TagoErrorKind.Service; snap.errorMessage = found.lastPartialError;
            done(snap); yield break;
        }
        // 알림 예약 때는 호출 수를 줄이려고 가까운 3개 노선만 조회
        List<BusRideOption> list = found.options.Take(3).ToList();
        foreach (BusRideOption o in list) yield return TagoBusService.RefreshLive(key, o);
        snap.fetchedAt = DateTime.Now;
        snap.ride = list
            .OrderBy(o => o.live.state == ArrivalState.Predicted ? 0 : 1)
            .ThenBy(o => o.live.state == ArrivalState.Predicted ? o.live.arrivals[0].arrSeconds : int.MaxValue)
            .ThenBy(o => o.board.distance)
            .FirstOrDefault();
        done(snap);
    }

    // 알림 본문에 붙일 버스 문구. 정류장 도착 대기시간(arrtime)은 총 통학시간이 아니므로 출발 시각 계산에 쓰지 않습니다.
    static string BusLines(BusSnapshot bus, DateTime fireTime)
    {
        if (bus == null) return null;
        if (bus.error != TagoErrorKind.None)
            return "버스: [API 오류] " + TagoBusService.ErrorKindText(bus.error) + " · " + bus.errorMessage;
        if (bus.ride == null) return "버스: 집 근처에서 후문 방면 정방향 노선을 찾지 못했어요";

        BusRideOption o = bus.ride;
        StringBuilder sb = new StringBuilder();
        sb.Append("버스: ").Append(o.board.name).Append(" 정류장 → ").Append(o.routeNo).Append("번 (후문 방면 · ")
          .Append(o.stopCount).Append("개 정류장)");
        string at = bus.fetchedAt.ToString("HH:mm");
        switch (o.live.state)
        {
            case ArrivalState.ApiError:
                sb.Append("\n[API 오류] 실시간 도착 조회 실패 · ").Append(o.live.error); break;
            case ArrivalState.NoPrediction:
                sb.Append("\n[도착 예측 누락] ").Append(at).Append(" 조회 시점에 실시간 도착 예정 정보 없음"); break;
            case ArrivalState.Predicted:
                BusArrivalEntry e = o.live.arrivals[0];
                DateTime busAt = bus.fetchedAt.AddSeconds(e.arrSeconds);
                if (busAt >= fireTime)
                    sb.Append("\n예상 버스 도착까지 ").Append(BusLiveText.Seconds(e.arrSeconds))
                      .Append(" (").Append(at).Append(" 조회 기준 · 전체 소요시간 미확인)");
                else
                    sb.Append("\n실시간 도착 예정은 ").Append(at).Append(" 조회값이라 알림 시점엔 지난 정보예요. 교통 화면에서 확인하세요 (전체 소요시간 미확인)");
                break;
        }
        return sb.ToString();
    }

    // ───────── 문구 만들기 ─────────

    // 메인·날씨 화면에 나오는 한 줄 조언(WeatherSceneUI.MakeTip)과 같은 문장.
    // 집 나설 때와 돌아올 때 중 더 주의할 쪽을 골라요: 눈 > 비 > 추위 > 더위 > 기본 인사
    static string Tip(HourWx a, HourWx b)
    {
        HourWx[] points = { a, b };

        foreach (HourWx w in points)
            if (w != null && IsSnow(w.code)) return "눈이 와요. 미끄러우니 조심하세요.";

        foreach (HourWx w in points)
            if (w != null && (IsRain(w.code) || w.code >= 95 || w.pop >= 60)) return "우산을 챙기세요.";

        float min = float.MaxValue, max = float.MinValue;
        foreach (HourWx w in points)
        {
            if (w == null || float.IsNaN(w.temp)) continue;
            min = Mathf.Min(min, w.temp);
            max = Mathf.Max(max, w.temp);
        }

        if (min <= 5f) return "쌀쌀해요. 따뜻하게 입으세요.";
        if (max >= 28f) return "더워요. 물을 자주 마시세요.";
        return "오늘도 좋은 하루 보내세요.";
    }

    static void Compose(AlarmPlan a, Dictionary<string, HourWx> weather, BusSnapshot bus, string stopTitle,
        out string title, out string body)
    {
        DateTime goal = a.classStart.AddMinutes(-ArriveBeforeClassMinutes);
        // 총 통학시간을 모르므로 출발 시각을 역산하지 않음. 날씨는 수업 1시간 전 시각 기준.
        DateTime leave = a.classStart.AddMinutes(-WeatherBeforeClassMinutes);
        DateTime back = a.classEnd;

        HourWx wLeave = null, wBack = null;
        if (weather != null)
        {
            weather.TryGetValue(HourKey(leave), out wLeave);
            weather.TryGetValue(HourKey(back), out wBack);
        }

        bool rain1, rain2;
        string p1 = Phrase(wLeave, out rain1);
        string p2 = Phrase(wBack, out rain2);
        string tip = Tip(wLeave, wBack);

        StringBuilder sb = new StringBuilder();
        sb.Append("수업 1시간 전(").Append(leave.ToString("HH:mm")).Append(") ").Append(p1);
        sb.Append(" / 돌아올 때(").Append(back.ToString("HH:mm")).Append(") ").Append(p2);
        if (!string.IsNullOrEmpty(tip)) sb.Append("\n").Append(tip);

        string busText = BusLines(bus, a.fireTime);
        if (!string.IsNullOrEmpty(busText))
        {
            sb.Append("\n").Append(busText);
            sb.Append("\n").Append(stopTitle).Append(" 도착 목표 ").Append(goal.ToString("HH:mm")).Append(" (수업 ")
              .Append(ArriveBeforeClassMinutes).Append("분 전)");
        }

        title = "등교 준비 · 첫 수업 " + a.classStart.ToString("HH:mm");
        body = sb.ToString();
    }

    // ───────── 알림 예약 ─────────

    static void Schedule(AlarmPlan a, string title, string body, bool weatherOk)
    {
        int id = IdFor(a.classStart);
#if UNITY_ANDROID && !UNITY_EDITOR
        // 날씨를 못 받았는데 이미 예약된 알림이 있으면, 더 정확한 기존 내용을 유지
        if (!weatherOk && AndroidNotificationCenter.CheckScheduledNotificationStatus(id) == NotificationStatus.Scheduled)
            return;

        AndroidNotificationCenter.CancelNotification(id);
        var n = new AndroidNotification
        {
            Title = title,
            Text = body,                          // BigTextStyle: 펼치면 줄바꿈 포함 전체가 보임
            FireTime = a.fireTime,
            Style = NotificationStyle.BigTextStyle,
            ShouldAutoCancel = true
        };
        AndroidNotificationCenter.SendNotificationWithExplicitID(n, ChannelId, id);
        Debug.Log("[MorningAlarm] 예약 " + a.fireTime.ToString("MM/dd HH:mm") + " · " + title + "\n" + body);
#else
        Debug.Log("[MorningAlarm][미리보기] " + a.fireTime.ToString("MM/dd HH:mm") + " 에 울림\n" + title + "\n" + body);
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    static void RegisterChannel()
    {
        var channel = new AndroidNotificationChannel
        {
            Id = ChannelId,
            Name = "등교 알림",
            Description = "첫 수업 2시간 전 날씨와 버스 정보를 알려줘요.",
            Importance = Importance.High
        };
        AndroidNotificationCenter.RegisterNotificationChannel(channel);
    }
#endif
}
