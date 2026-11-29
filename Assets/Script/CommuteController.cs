using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class CommuteController : MonoBehaviour
{
    [Serializable] public class Place { public string title; public double latitude; public double longitude; }
    [Header("교통 서비스에서 직접 요청 가능한 인증키")]
    [SerializeField] string odsayKey;
    [Header("공공데이터포털 인증키 (등교 알림의 버스 운행 정보: 첫차·막차·배차간격)")]
    [SerializeField] string publicDataKey;
    [Header("TAGO 도시코드 (비워 두면 Console 에 도시코드 목록이 출력됩니다)")]
    [SerializeField] string tagoCityCode;
    [Header("실제로 확인한 후문 하차 정류장")]
    [SerializeField] Place rearStop = new Place();
    [Tooltip("ODsay 정류장 ID. 지자체 정류장 번호와 다릅니다.")]
    [SerializeField] int rearStopOdsayId;
    [Tooltip("켜면 지정 정류장에 정확히 하차하는 경로만 표시합니다. 끄면 후문 좌표까지의 주변 정류장 경로도 표시합니다.")]
    [SerializeField] bool strictStopMatch = false;
    int candidateCount;
    [Header("실제로 확인한 캠퍼스 건물 좌표")]
    [SerializeField] Place[] buildings = new Place[0];
    [Header("화면 연결")]
    [SerializeField] CampusTileMap map;
    [SerializeField] Dropdown dayDropdown;
    [SerializeField] Dropdown buildingDropdown;
    [SerializeField] Text resultText;
    [SerializeField] Text statusText;
    [SerializeField] Button searchButton;
    [SerializeField] Button backButton;
    [SerializeField] Button campusButton;
    [SerializeField] Button myLocationButton;
    [SerializeField] string mainSceneName = "MainScene";
    [Header("에디터에서만 사용할 출발 좌표: 직접 입력")]
    [SerializeField] double editorLatitude;
    [SerializeField] double editorLongitude;

    const string TimetableKey = "ConvenienceApp.WeeklyTimetable.v1";
    readonly string[] days = { "월", "화", "수", "목", "금", "토", "일" };
    [Serializable] class DayRecord { public bool registered; public int firstMinute; public int lastMinute; }
    [Serializable] class Timetable { public DayRecord[] days; }
    JArray routes;
    RectTransform cardRoot;   // 경로 카드가 들어갈 칸 (CommuteAutoUI 가 연결)
    Font cardFont;
    bool busy, locationStarted, hasLocation;
    double latitude, longitude;

    public void ConfigureUI(CampusTileMap m, Dropdown daysUI, Dropdown buildingsUI, Text result, Text status,
        Button search, Button back, Button campus, Button location)
    {
        map = m; dayDropdown = daysUI; buildingDropdown = buildingsUI;
        resultText = result; statusText = status; searchButton = search;
        backButton = back; campusButton = campus; myLocationButton = location;
    }

    public void ConfigureCards(RectTransform root, Font font) { cardRoot = root; cardFont = font; }

    void Start()
    {
        if (!map || !dayDropdown || !buildingDropdown || !resultText || !statusText || !searchButton)
        { Debug.LogError("교통 화면 필수 연결을 확인하세요."); enabled = false; return; }
        // 등교 알림이 같은 인증키·후문 좌표를 쓰도록 공유
        MorningAlarmService.SaveCommuteConfig(odsayKey, rearStop.title, rearStop.latitude, rearStop.longitude);
        MorningAlarmService.SaveBusInfoConfig(publicDataKey, tagoCityCode);
        dayDropdown.ClearOptions();
        dayDropdown.AddOptions(days.Select(x => x + "요일").ToList());
        dayDropdown.value = ((int)DateTime.Now.DayOfWeek + 6) % 7;
        buildingDropdown.ClearOptions();
        buildingDropdown.AddOptions(buildings.Length == 0
            ? new List<string> { "인스펙터에서 건물을 등록하세요" }
            : buildings.Select(x => x == null ? "미등록" : x.title).ToList());
        dayDropdown.onValueChanged.AddListener(_ => RenderRoutes());
        buildingDropdown.onValueChanged.AddListener(_ => { FocusBuilding(); routes = null; ClearCards(); resultText.text = "목적지가 바뀌었어요. '현재 위치로 검색'을 눌러 주세요."; if (!busy) Search(); });
        searchButton.onClick.AddListener(Search);
        if (backButton) backButton.onClick.AddListener(() => {
            if (Application.CanStreamedLevelBeLoaded(mainSceneName)) SceneManager.LoadScene(mainSceneName);
            else statusText.text = "메인 씬 이름과 빌드 목록을 확인하세요.";
        });
        if (campusButton) campusButton.onClick.AddListener(FocusCampus);
        if (myLocationButton) myLocationButton.onClick.AddListener(() => {
            if (hasLocation) map.Focus(latitude, longitude, 15);
            else statusText.text = "먼저 현재 위치로 검색해 주세요.";
        });
        RefreshPins();
        FocusCampus();
        resultText.text = "가고 싶은 건물을 고르고 검색하세요.\n현재 위치에서 그 건물까지 지금 출발하면 어떤 버스를 타고 얼마나 걸리는지 보여 드려요.";
        statusText.text = "현재 위치는 경로 검색할 때만 확인합니다.";
        // 필수 설정을 마치면 씬 진입 시 자동으로 첫 검색을 시작합니다.
        if (!string.IsNullOrWhiteSpace(odsayKey) && (!strictStopMatch || (Valid(rearStop) && rearStopOdsayId > 0)) &&
            buildings.Length > 0 && Valid(buildings[buildingDropdown.value])) Search();
    }
    bool Valid(Place p) => p != null && !string.IsNullOrWhiteSpace(p.title) &&
        p.latitude >= -85 && p.latitude <= 85 && p.longitude >= -180 && p.longitude <= 180 &&
        !(p.latitude == 0 && p.longitude == 0);
    void FocusCampus() { if (Valid(rearStop)) map.Focus(rearStop.latitude, rearStop.longitude, 17); }
    void FocusBuilding() {
        if (buildings.Length > buildingDropdown.value && Valid(buildings[buildingDropdown.value])) {
            Place p = buildings[buildingDropdown.value]; map.Focus(p.latitude, p.longitude, 18);
        }
    }
    void RefreshPins()
    {
        map.ClearPins();
        if (Valid(rearStop)) map.AddPin(rearStop.title, rearStop.latitude, rearStop.longitude, () => FocusCampus());
        for (int i = 0; i < buildings.Length; i++) {
            int index = i; Place p = buildings[i];
            if (Valid(p)) map.AddPin(p.title, p.latitude, p.longitude, () => {
                buildingDropdown.value = index; FocusBuilding();
            });
        }
        if (hasLocation) map.AddPin("현재 위치", latitude, longitude, null);
    }
    public void Search()
    {
        if (busy) return;
        if (string.IsNullOrWhiteSpace(odsayKey)) { statusText.text = "교통 인증키를 입력하세요."; return; }
        if (strictStopMatch && (!Valid(rearStop) || rearStopOdsayId <= 0)) { statusText.text = "후문 정류장 좌표와 ODsay 정류장 ID를 등록하세요."; return; }
        if (buildings.Length == 0 || !Valid(buildings[buildingDropdown.value])) { statusText.text = "선택 건물의 이름과 좌표를 등록하세요."; return; }
        StartCoroutine(SearchRoutine());
    }
    IEnumerator SearchRoutine()
    {
        busy = true; searchButton.interactable = false;
        routes = null; resultText.text = ""; ClearCards();
        yield return AcquireLocation();
        if (!hasLocation) { Finish(); yield break; }
        RefreshPins();
        Place dest = buildings[buildingDropdown.value];
        statusText.text = "현재 위치에서 " + dest.title + "까지 경로 검색 중...";
        string url = "https://api.odsay.com/v1/api/searchPubTransPathR?output=json&lang=0" +
            "&SX=" + F(longitude) + "&SY=" + F(latitude) +
            "&EX=" + F(dest.longitude) + "&EY=" + F(dest.latitude) +
            "&apiKey=" + UnityWebRequest.EscapeURL(odsayKey.Trim());
        using (UnityWebRequest req = UnityWebRequest.Get(url)) {
            req.timeout = 25;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) {
                // 인증키가 포함된 요청 URL은 로그에 출력하지 않습니다.
                statusText.text = "교통 요청 실패. 인터넷·키의 직접 호출 허용 설정·이용 한도를 확인하세요.";
                Finish(); yield break;
            }
            try {
                JObject root = JObject.Parse(req.downloadHandler.text);
                JToken error = root["error"];
                if (error != null) {
                    JToken e = error is JArray array ? array.First : error;
                    statusText.text = "교통 서비스 안내: " + (e?["msg"]?.ToString() ?? "경로 검색 실패");
                } else if ((int?)root["result"]?["searchType"] != 0) {
                    statusText.text = "도시간 열차·시외버스 경로는 이 버전에서 지원하지 않습니다.";
                } else {
                    JArray found = root["result"]?["path"] as JArray;
                    candidateCount = found == null ? 0 : found.Count;
                    routes = new JArray();
                    if (found != null) foreach (JToken route in found) {
                        JArray segments = route["subPath"] as JArray;
                        JToken lastRide = segments?.LastOrDefault(x => (int?)x["trafficType"] == 1 || (int?)x["trafficType"] == 2);
                        // 좌표 근처 다른 정류장에 내리는 경로를 후문 하차라고 표시하지 않음
                        if ((!strictStopMatch || (int?)lastRide?["endID"] == rearStopOdsayId) &&
                            ((double?)route["info"]?["totalTime"] ?? 0) > 0)
                            routes.Add(route.DeepClone());
                    }
                    statusText.text = routes.Count > 0
                        ? "경로 " + routes.Count + "개 · 아래 결과를 위로 밀어 확인하세요."
                        : "표시할 경로 없음 · 아래 안내를 확인하세요.";
                    RenderRoutes();
                }
            } catch (Exception) { statusText.text = "응답을 해석하지 못했어요. API 제공 형식과 이용 권한을 확인하세요."; }
        }
        Finish();
    }
    void Finish() { busy = false; if (searchButton) searchButton.interactable = true; }
    IEnumerator AcquireLocation()
    {
        hasLocation = false;
#if UNITY_EDITOR
        if (editorLatitude < -85 || editorLatitude > 85 || editorLongitude < -180 || editorLongitude > 180 ||
            (editorLatitude == 0 && editorLongitude == 0)) {
            statusText.text = "에디터 테스트용 출발 좌표를 직접 입력하세요."; yield break;
        }
        latitude = editorLatitude; longitude = editorLongitude; hasLocation = true;
        yield break;
#else
#if UNITY_ANDROID
        bool HasPermission() => Permission.HasUserAuthorizedPermission(Permission.CoarseLocation) || Permission.HasUserAuthorizedPermission(Permission.FineLocation);
        if (!HasPermission()) {
            bool finished = false;
            PermissionCallbacks cb = new PermissionCallbacks();
            cb.PermissionGranted += _ => finished = true;
            cb.PermissionDenied += _ => finished = true;
            cb.PermissionDeniedAndDontAskAgain += _ => finished = true;
            Permission.RequestUserPermissions(new [] { Permission.CoarseLocation, Permission.FineLocation }, cb);
            float until = Time.realtimeSinceStartup + 60;
            while (!finished && Time.realtimeSinceStartup < until) yield return null;
            if (!HasPermission()) { statusText.text = "휴대전화 설정에서 앱 위치 권한을 허용하세요."; yield break; }
        }
#endif
        statusText.text = "현재 위치 확인 중...";
        Input.location.Start(100, 100); locationStarted = true;
        yield return null;
        float deadline = Time.realtimeSinceStartup + 30;
        while (Input.location.status == LocationServiceStatus.Initializing && Time.realtimeSinceStartup < deadline) yield return null;
        if (Input.location.status != LocationServiceStatus.Running) {
            StopLocation(); statusText.text = "위치를 확인하지 못했어요. 위치 기능과 권한을 확인하세요."; yield break;
        }
        latitude = Input.location.lastData.latitude; longitude = Input.location.lastData.longitude;
        hasLocation = true; StopLocation();
#endif
    }
    void StopLocation() { if (locationStarted) { Input.location.Stop(); locationStarted = false; } }
    void OnDestroy() { StopLocation(); }
    static string F(double value) => value.ToString(CultureInfo.InvariantCulture);
    bool FirstClass(out DateTime date, out string error)
    {
        date = default; error = "";
        try {
            Timetable t = JsonUtility.FromJson<Timetable>(PlayerPrefs.GetString(TimetableKey, ""));
            if (t?.days == null || t.days.Length != 7) { error = "먼저 시간표 씬에서 수업 시간을 저장하세요."; return false; }
            DayRecord d = t.days[dayDropdown.value];
            if (d == null || !d.registered) { error = "선택 요일에는 등록한 수업이 없어요."; return false; }
            if (d.firstMinute < 0 || d.firstMinute >= 1440) { error = "시간표 시작 시각이 올바르지 않아요."; return false; }
            int today = ((int)DateTime.Now.DayOfWeek + 6) % 7;
            date = DateTime.Today.AddDays((dayDropdown.value - today + 7) % 7).AddMinutes(d.firstMinute);
            if (date <= DateTime.Now) date = date.AddDays(7);
            return true;
        } catch { error = "시간표 저장 정보를 읽지 못했어요."; return false; }
    }
    void ClearCards() { RouteCardView.Clear(cardRoot); }
    void RenderRoutes()
    {
        if (routes == null) return;
        ClearCards();
        if (buildings.Length <= buildingDropdown.value || !Valid(buildings[buildingDropdown.value])) {
            resultText.text = "선택 건물의 이름과 좌표를 등록하세요."; return;
        }
        Place building = buildings[buildingDropdown.value];
        DateTime now = DateTime.Now;
        StringBuilder b = new StringBuilder();
        b.AppendLine("현재 위치 → " + building.title);
        b.AppendLine(now.ToString("HH:mm") + " 지금 출발 기준");
        if (routes.Count == 0) b.AppendLine(strictStopMatch
            ? "검색 후보 " + candidateCount + "개 중 지정 하차 정류장과 일치하는 경로가 없습니다. Strict Stop Match를 끄면 주변 정류장 경로도 표시합니다."
            : "서비스가 표시 가능한 경로를 반환하지 않았습니다. 출발·목적지 좌표와 서비스 범위를 확인하세요.");

        List<RouteData> list = routes
            .OrderBy(x => (double?)x["info"]?["totalTime"] ?? double.MaxValue)
            .Take(3)
            .Select(x => RouteData.From(x, now))
            .ToList();
        string footer = "소요 시간은 예상이며 실제 운행·도착을 보장하지 않습니다.\n교통 정보 제공: ODsay";

        if (cardRoot == null) {
            for (int i = 0; i < list.Count; i++) b.Append(list[i].ToText(i + 1));
            b.AppendLine("\n" + footer);
            resultText.text = b.ToString();
            return;
        }
        resultText.text = b.ToString();
        for (int i = 0; i < list.Count; i++) RouteCardView.Add(cardRoot, cardFont, list[i], i + 1);
        RouteCardView.AddNote(cardRoot, cardFont, footer);
        StartArrivals(list);
    }

    // ───────── 실시간 도착 정보 (TAGO 버스도착정보) ─────────
    Coroutine arrivalLoop;
    void StartArrivals(List<RouteData> list)
    {
        if (arrivalLoop != null) StopCoroutine(arrivalLoop);
        arrivalLoop = StartCoroutine(ArrivalLoop(list));
    }

    IEnumerator ArrivalLoop(List<RouteData> list)
    {
        const float refreshSeconds = 30f;
        while (true)
        {
            bool anyAlive = false;
            foreach (RouteData d in list)
                foreach (RouteStep st in d.steps)
                {
                    if (st.type != 2 || st.arrivalText == null) continue;   // 화면이 바뀌어 사라졌으면 건너뜀
                    anyAlive = true;
                    yield return FillArrival(st);
                }
            if (!anyAlive) yield break;
            yield return new WaitForSecondsRealtime(refreshSeconds);
        }
    }

    IEnumerator FillArrival(RouteStep st)
    {
        if (string.IsNullOrWhiteSpace(publicDataKey)) { SetArrival(st, "공공데이터 인증키(Public Data Key)를 입력하면 실시간 도착이 보여요", false); yield break; }
        if (string.IsNullOrWhiteSpace(tagoCityCode)) { SetArrival(st, "Tago City Code를 입력하면 실시간 도착이 보여요", false); yield break; }

        List<string> rows = new List<string>();
        bool anyBus = false;
        foreach (string no in st.lines)
        {
            BusArrival.Result res = null;
            yield return BusArrival.Fetch(publicDataKey, tagoCityCode.Trim(), no, st.startName, st.startLat, st.startLon, r => res = r);
            if (st.arrivalText == null) yield break;   // 기다리는 사이 화면이 바뀜
            if (res == null || !res.ok) { rows.Add(no + "  " + (res == null ? "도착 정보 없음" : res.message)); continue; }
            if (res.items.Count == 0) { rows.Add(no + "  " + res.message); continue; }
            anyBus = true;
            ArrivalItem a = res.items[0];
            string when = a.seconds < 60 ? "곧 도착" : Mathf.CeilToInt(a.seconds / 60f) + "분 후";
            string away = a.stopsAway > 0 ? " · " + a.stopsAway + "정류장 전" : "";
            string next = res.items.Count > 1 ? "  (다음 " + Mathf.CeilToInt(res.items[1].seconds / 60f) + "분 후)" : "";
            rows.Add(no + "  " + when + away + next);
        }
        SetArrival(st, rows.Count == 0 ? "도착 정보 없음" : string.Join("\n", rows.ToArray()), anyBus);
    }

    void SetArrival(RouteStep st, string text, bool live)
    {
        if (st.arrivalText == null) return;
        st.arrivalText.text = text;
        st.arrivalText.color = live ? new Color32(214, 64, 55, 255) : new Color32(110, 120, 135, 255);
    }
}
