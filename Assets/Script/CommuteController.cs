using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

/// <summary>
/// 현재 위치 → 학교 후문 정류장 방면 버스를 공공데이터포털(TAGO) 실시간 정보만으로 보여 줍니다.
///  1) 출발지·후문 근접 정류소 → 경유 노선 → 노선 경유 순번(nodeord)으로 정방향 정류장·노선만 선택
///  2) 정류장 실시간 도착 예정(arrtime, arrprevstationcnt) 응답값 그대로 표시
///  3) 노선 버스 위치(nodeord)로 "출발 정류장 순번 - 차량 순번 == 남은 정류장 수" 인 차량만 매칭
/// 확인되지 않은 값(소요시간 등)은 추정하지 않습니다.
/// </summary>
public class CommuteController : MonoBehaviour
{
    [Serializable] public class Place { public string title; public double latitude; public double longitude; }
    [Header("공공데이터포털(TAGO) 인증키 — 정류소·노선·실시간 도착·버스 위치 조회")]
    [SerializeField] string publicDataKey;
    [Header("실제로 확인한 후문 하차 정류장 좌표")]
    [SerializeField] Place rearStop = new Place();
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
    [Header("실시간 갱신")]
    [Tooltip("실시간 도착·위치 재조회 간격(초). 공공데이터포털 일일 호출 한도를 고려하세요.")]
    [SerializeField] float refreshSeconds = 60f;
    [Tooltip("검색 1회당 자동 재조회 최대 횟수")]
    [SerializeField] int maxRefreshCount = 10;

    readonly string[] days = { "월", "화", "수", "목", "금", "토", "일" };
    RideSearchResult search;            // 마지막 검색 결과 (정방향 노선 + 실시간 상태)
    DateTime searchedAt;
    RectTransform cardRoot;             // 경로 카드가 들어갈 칸 (CommuteAutoUI 가 연결)
    Font cardFont;
    bool busy, locationStarted, hasLocation;
    double latitude, longitude;
    Coroutine liveLoop;

    public void ConfigureUI(CampusTileMap m, Dropdown daysUI, Dropdown buildingsUI, Text result, Text status,
        Button searchBtn, Button back, Button campus, Button location)
    {
        map = m; dayDropdown = daysUI; buildingDropdown = buildingsUI;
        resultText = result; statusText = status; searchButton = searchBtn;
        backButton = back; campusButton = campus; myLocationButton = location;
    }

    public void ConfigureCards(RectTransform root, Font font) { cardRoot = root; cardFont = font; }

    void Start()
    {
        if (!map || !dayDropdown || !buildingDropdown || !resultText || !statusText || !searchButton)
        { Debug.LogError("교통 화면 필수 연결을 확인하세요."); enabled = false; return; }
        // 등교 알림이 같은 인증키·후문 좌표를 쓰도록 공유
        MorningAlarmService.SaveCommuteConfig(rearStop.title, rearStop.latitude, rearStop.longitude);
        MorningAlarmService.SaveBusInfoConfig(publicDataKey);
        // 요일 선택은 실시간 정보에는 쓰이지 않지만 화면 구성을 유지하기 위해 표시만 합니다.
        dayDropdown.ClearOptions();
        dayDropdown.AddOptions(days.Select(x => x + "요일").ToList());
        dayDropdown.value = ((int)DateTime.Now.DayOfWeek + 6) % 7;
        dayDropdown.interactable = false;
        buildingDropdown.ClearOptions();
        buildingDropdown.AddOptions(buildings.Length == 0
            ? new List<string> { "인스펙터에서 건물을 등록하세요" }
            : buildings.Select(x => x == null ? "미등록" : x.title).ToList());
        // 노선은 후문 정류장 기준이므로 건물이 바뀌면 하차 후 거리만 다시 그립니다.
        buildingDropdown.onValueChanged.AddListener(_ => { FocusBuilding(); RenderRides(); });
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
        resultText.text = "가고 싶은 건물을 고르고 검색하세요.\n현재 위치 근처에서 후문 방면으로 가는 버스의 실시간 도착 예정 정보를 보여 드려요.";
        statusText.text = "현재 위치는 검색할 때만 확인합니다.";
        // 필수 설정을 마치면 씬 진입 시 자동으로 첫 검색을 시작합니다.
        if (!string.IsNullOrWhiteSpace(publicDataKey) && Valid(rearStop)) Search();
    }
    bool Valid(Place p) => p != null && !string.IsNullOrWhiteSpace(p.title) &&
        p.latitude >= -85 && p.latitude <= 85 && p.longitude >= -180 && p.longitude <= 180 &&
        !(p.latitude == 0 && p.longitude == 0);
    Place SelectedBuilding() =>
        buildings.Length > buildingDropdown.value && Valid(buildings[buildingDropdown.value]) ? buildings[buildingDropdown.value] : null;
    void FocusCampus() { if (Valid(rearStop)) map.Focus(rearStop.latitude, rearStop.longitude, 17); }
    void FocusBuilding() { Place p = SelectedBuilding(); if (p != null) map.Focus(p.latitude, p.longitude, 18); }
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
        if (string.IsNullOrWhiteSpace(publicDataKey)) { statusText.text = "공공데이터포털 인증키(Public Data Key)를 입력하세요."; return; }
        if (!Valid(rearStop)) { statusText.text = "후문 정류장 이름과 좌표를 등록하세요."; return; }
        StartCoroutine(SearchRoutine());
    }
    IEnumerator SearchRoutine()
    {
        busy = true; searchButton.interactable = false;
        if (liveLoop != null) { StopCoroutine(liveLoop); liveLoop = null; }
        search = null; resultText.text = ""; ClearCards();
        yield return AcquireLocation();
        if (!hasLocation) { Finish(); yield break; }
        RefreshPins();

        statusText.text = "출발지·후문 근처 정류소와 정방향 노선 확인 중...";
        RideSearchResult found = null;
        yield return TagoBusService.FindForwardRides(publicDataKey, latitude, longitude,
            rearStop.latitude, rearStop.longitude, r => found = r);
        searchedAt = DateTime.Now;

        if (found.error != TagoErrorKind.None)
        {
            statusText.text = "[API 오류] " + TagoBusService.ErrorKindText(found.error) + " · " + found.errorMessage;
            resultText.text = "공공데이터포털 요청이 실패해 정류장·노선을 확인하지 못했어요.\n" +
                              "인터넷 연결, 인증키(활용신청 승인 여부: 정류소·노선·도착·위치정보 4개 서비스), 일일 호출 한도를 확인하세요.";
            Finish(); yield break;
        }

        search = found;
        if (found.options.Count > 0)
        {
            statusText.text = "실시간 도착 예정 정보 조회 중...";
            foreach (BusRideOption o in found.options) yield return TagoBusService.RefreshLive(publicDataKey, o);
            // 도착 예정이 있는 노선 → 도착 예측 누락 → API 오류 순, 같은 그룹은 빨리 오는 순
            found.options = found.options
                .OrderBy(o => o.live.state == ArrivalState.Predicted ? 0 : o.live.state == ArrivalState.NoPrediction ? 1 : 2)
                .ThenBy(o => o.live.state == ArrivalState.Predicted ? o.live.arrivals[0].arrSeconds : int.MaxValue)
                .ThenBy(o => o.board.distance)
                .ToList();
        }
        RenderRides();
        UpdateStatus();
        if (found.options.Count > 0) liveLoop = StartCoroutine(LiveLoop(found));
        Finish();
    }
    void Finish() { busy = false; if (searchButton) searchButton.interactable = true; }

    // ───────── 실시간 갱신 ─────────

    IEnumerator LiveLoop(RideSearchResult target)
    {
        for (int n = 0; n < maxRefreshCount; n++)
        {
            yield return new WaitForSecondsRealtime(Mathf.Max(20f, refreshSeconds));
            if (target != search) yield break;
            foreach (BusRideOption o in target.options)
            {
                yield return TagoBusService.RefreshLive(publicDataKey, o);
                if (target != search) yield break;
                UpdateCard(o);
            }
            UpdateStatus();
        }
        if (target == search && statusText) statusText.text += "\n자동 갱신 종료 · 다시 검색하면 최신 정보를 받아요.";
        liveLoop = null;
    }

    void UpdateCard(BusRideOption o)
    {
        if (o.arrivalText != null)
        {
            Color c;
            o.arrivalText.text = BusLiveText.Arrival(o, out c);
            o.arrivalText.color = c;
        }
        if (o.locationText != null) o.locationText.text = BusLiveText.Location(o);
    }

    /// <summary>API 오류 / 도착 예측 누락 / 위치 식별 불가를 각각 따로 집계해 표시</summary>
    void UpdateStatus()
    {
        if (search == null || !statusText) return;
        List<BusRideOption> list = search.options;
        if (list.Count == 0)
        {
            statusText.text = search.partialApiFailures > 0
                ? "[API 오류] 일부 조회 실패 " + search.partialApiFailures + "건으로 정방향 노선을 확정하지 못했어요 · " + search.lastPartialError
                : "후문 방면 정방향 노선 없음 (역방향 제외 " + search.reverseRejected + "개)";
            return;
        }
        int predicted = list.Count(o => o.live.state == ArrivalState.Predicted);
        int missing = list.Count(o => o.live.state == ArrivalState.NoPrediction);
        int apiErr = list.Count(o => o.live.state == ArrivalState.ApiError);
        var entries = list.Where(o => o.live.state == ArrivalState.Predicted).SelectMany(o => o.live.arrivals.Take(2)).ToList();
        int unknownLoc = entries.Count(e => e.loc == VehicleLocState.NotFound || e.loc == VehicleLocState.Ambiguous || e.loc == VehicleLocState.NoStopCount);
        int locApiErr = entries.Count(e => e.loc == VehicleLocState.ApiError);

        StringBuilder b = new StringBuilder();
        b.Append("정방향 노선 ").Append(list.Count).Append("개 · 도착 예정 ").Append(predicted);
        b.Append(" · 도착 예측 누락 ").Append(missing).Append(" · API 오류 ").Append(apiErr + locApiErr);
        b.Append(" · 위치 식별 불가 ").Append(unknownLoc);
        if (search.partialApiFailures > 0) b.Append("\n(노선 탐색 중 일부 API 오류 ").Append(search.partialApiFailures).Append("건 — 결과가 불완전할 수 있음)");
        b.Append("\n").Append(DateTime.Now.ToString("HH:mm:ss")).Append(" 갱신");
        statusText.text = b.ToString();
    }

    // ───────── 화면 ─────────

    void ClearCards()
    {
        if (search != null) foreach (BusRideOption o in search.options) { o.arrivalText = null; o.locationText = null; }
        RouteCardView.Clear(cardRoot);
    }

    void RenderRides()
    {
        if (search == null) return;
        ClearCards();
        Place building = SelectedBuilding();
        StringBuilder b = new StringBuilder();
        b.AppendLine("현재 위치 → " + rearStop.title + " 하차" + (building != null ? " → " + building.title : ""));
        b.AppendLine(searchedAt.ToString("HH:mm") + " 조회 · 정류장 실시간 도착 예정 정보만 표시");
        if (search.options.Count == 0)
        {
            b.AppendLine();
            if (search.originStopCount == 0) b.AppendLine("현재 위치 반경 안에서 공공데이터포털에 등록된 정류소를 찾지 못했어요.");
            else if (search.destStopCount == 0) b.AppendLine("후문 좌표 반경 안에서 정류소를 찾지 못했어요. 후문 좌표를 확인하세요.");
            else if (search.sharedRouteCount == 0) b.AppendLine("출발지 근처 정류소와 후문 근처 정류소를 함께 지나는 노선이 없어요. (환승 경로는 지원하지 않음)");
            else b.AppendLine("공통 노선 " + search.sharedRouteCount + "개가 있지만 노선 경유 순번상 모두 후문 반대 방향이라 제외했어요.");
            if (search.partialApiFailures > 0) b.AppendLine("※ 조회 중 API 오류 " + search.partialApiFailures + "건: " + search.lastPartialError);
        }
        double destWalk;
        string footer = "도착 예정 시간은 공공데이터포털(TAGO) 실시간 응답값(arrtime)이며, 도보·승차 소요시간과 전체 통학시간은 제공하지 않습니다.\n" +
                        "거리는 좌표 간 직선거리입니다.\n교통 정보 제공: 국토교통부 TAGO (공공데이터포털)";

        if (cardRoot == null)
        {
            for (int i = 0; i < search.options.Count; i++)
            {
                BusRideOption o = search.options[i];
                destWalk = building != null ? TagoBusService.Meters(o.alight.lat, o.alight.lon, building.latitude, building.longitude) : 0;
                b.Append(RouteCardView.ToText(o, i + 1, building != null ? building.title : null, destWalk));
            }
            b.AppendLine("\n" + footer);
            resultText.text = b.ToString();
            return;
        }
        resultText.text = b.ToString();
        for (int i = 0; i < search.options.Count; i++)
        {
            BusRideOption o = search.options[i];
            destWalk = building != null ? TagoBusService.Meters(o.alight.lat, o.alight.lon, building.latitude, building.longitude) : 0;
            RouteCardView.Add(cardRoot, cardFont, o, i + 1, building != null ? building.title : null, destWalk);
        }
        RouteCardView.AddNote(cardRoot, cardFont, footer);
    }

    // ───────── 위치 ─────────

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
}
