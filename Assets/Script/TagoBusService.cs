using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

// ───────── 결과 데이터 ─────────

/// <summary>API 호출 실패 종류. None 이외는 모두 "API 오류"로 표시합니다.</summary>
public enum TagoErrorKind { None, Network, Auth, Service, Parse }

/// <summary>공공데이터포털 응답 하나 (성공 시 response.body.items.item 목록)</summary>
public class TagoResult
{
    public TagoErrorKind error;
    public string message = "";
    public List<JToken> items = new List<JToken>();
    public bool Ok { get { return error == TagoErrorKind.None; } }
}

public class TagoStop
{
    public string cityCode, nodeId, name;
    public double lat, lon;
    public double distance;   // 기준 좌표(출발지 또는 후문)까지 직선거리(m)
}

/// <summary>정류장 실시간 도착 정보 상태</summary>
public enum ArrivalState { NotRequested, ApiError, NoPrediction, Predicted }

/// <summary>도착 예정 차량의 실시간 위치 식별 상태</summary>
public enum VehicleLocState { NotRequested, ApiError, Matched, NotFound, Ambiguous, NoStopCount }

/// <summary>도착 예정 차량 한 대 (arrtime 응답값 그대로)</summary>
public class BusArrivalEntry
{
    public int arrSeconds;          // arrtime (초) — 응답값 그대로, 추정·보정 없음
    public int? prevStops;          // arrprevstationcnt — 응답에 없으면 null
    public VehicleLocState loc = VehicleLocState.NotRequested;
    public string vehicleNo, vehicleNodeName;
    public int vehicleNodeOrd;
    public int candidateCount;      // Ambiguous 일 때 후보 차량 수
}

public class BusLiveInfo
{
    public ArrivalState state = ArrivalState.NotRequested;
    public string error = "";       // 도착 API 오류 내용
    public string locError = "";    // 위치 API 오류 내용
    public DateTime fetchedAt;
    public List<BusArrivalEntry> arrivals = new List<BusArrivalEntry>();
}

/// <summary>출발 정류장 → 후문 방면 정류장으로 "정방향"이 확인된 노선 하나</summary>
public class BusRideOption
{
    public string cityCode, routeId, routeNo, routeType;
    public TagoStop board, alight;
    public int boardOrd;            // 출발 도시 노선 경유 목록에서 승차 정류장 nodeord (차량 위치 매칭 기준)
    public int stopCount;           // 승차 → 하차 정류장 수 (노선 경유 순번 차)
    public string verifyNote = "";  // 정방향을 어떻게 확인했는지
    public bool crossCity;
    public BusLiveInfo live = new BusLiveInfo();

    // 화면 연결 (카드가 지워지면 Unity 에서 null 로 판정됨)
    [NonSerialized] public UnityEngine.UI.Text arrivalText, locationText;
}

public class RideSearchResult
{
    public TagoErrorKind error;     // 필수 단계(근접 정류소 조회) 실패 시
    public string errorMessage = "";
    public List<BusRideOption> options = new List<BusRideOption>();
    public int originStopCount, destStopCount;
    public int sharedRouteCount;    // 출발·도착 양쪽을 지나는 노선 수
    public int reverseRejected;     // 순번 비교 결과 역방향이라 제외한 노선 수
    public int partialApiFailures;  // 일부 단계 API 실패 건수
    public string lastPartialError = "";
}

/// <summary>
/// 국토교통부 TAGO(공공데이터포털) 버스 API만 사용합니다.
///  - 정류소정보(BusSttnInfoInqireService): 좌표 근접 정류소, 정류소 경유 노선
///  - 노선정보(BusRouteInfoInqireService): 노선별 경유 정류소(nodeord)
///  - 도착정보(ArvlInfoInqireService): 정류소·노선별 실시간 도착 예정(arrtime, arrprevstationcnt)
///  - 위치정보(BusLcInfoInqireService): 노선별 버스 위치(nodeord)
/// 첫차·막차·배차간격 등으로 도착 시각을 추정하지 않습니다.
/// </summary>
public static class TagoBusService
{
    const string Base = "https://apis.data.go.kr/1613000/";
    const string StopSvc = "BusSttnInfoInqireService";
    const string RouteSvc = "BusRouteInfoInqireService";
    const string ArrivalSvc = "ArvlInfoInqireService";
    const string LocationSvc = "BusLcInfoInqireService";

    const int MaxOriginStops = 6;        // 출발지 근처 정류소 중 가까운 순으로 검사할 개수
    const int MaxDestStops = 6;          // 후문 근처 정류소 중 가까운 순으로 검사할 개수
    const int MaxOptions = 5;            // 화면에 보여 줄 정방향 노선 수
    const double SameStopMeters = 40;    // 도시가 다를 때 좌표로 같은 정류장이라 볼 거리

    class RouteNode { public string nodeId, name; public int ord; public double lat, lon; public bool hasPos; }
    class RouteAtStop { public TagoStop stop; public string routeId, routeNo, routeType; }

    static readonly Dictionary<string, List<RouteNode>> routeNodeCache = new Dictionary<string, List<RouteNode>>();
    static readonly Dictionary<string, List<JToken>> throughCache = new Dictionary<string, List<JToken>>();

    // ───────── 1) 정방향 노선 찾기 ─────────

    public static IEnumerator FindForwardRides(string key, double oLat, double oLon, double dLat, double dLon,
        Action<RideSearchResult> done)
    {
        RideSearchResult res = new RideSearchResult();

        TagoResult o = null, d = null;
        yield return Nearby(key, oLat, oLon, r => o = r);
        if (!o.Ok) { res.error = o.error; res.errorMessage = "출발지 근접 정류소 조회 실패 · " + o.message; done(res); yield break; }
        yield return Nearby(key, dLat, dLon, r => d = r);
        if (!d.Ok) { res.error = d.error; res.errorMessage = "후문 근접 정류소 조회 실패 · " + d.message; done(res); yield break; }

        List<TagoStop> oStops = ToStops(o.items, oLat, oLon).OrderBy(s => s.distance).Take(MaxOriginStops).ToList();
        List<TagoStop> dStops = ToStops(d.items, dLat, dLon).OrderBy(s => s.distance).Take(MaxDestStops).ToList();
        res.originStopCount = oStops.Count;
        res.destStopCount = dStops.Count;
        if (oStops.Count == 0 || dStops.Count == 0) { done(res); yield break; }

        // 2) 각 정류소의 경유 노선
        List<RouteAtStop> oRoutes = new List<RouteAtStop>(), dRoutes = new List<RouteAtStop>();
        foreach (TagoStop s in oStops)
        {
            TagoResult t = null;
            yield return ThroughRoutes(key, s, r => t = r);
            if (!t.Ok) { res.partialApiFailures++; res.lastPartialError = t.message; continue; }
            oRoutes.AddRange(t.items.Select(it => ToRouteAtStop(s, it)).Where(x => x != null));
        }
        foreach (TagoStop s in dStops)
        {
            TagoResult t = null;
            yield return ThroughRoutes(key, s, r => t = r);
            if (!t.Ok) { res.partialApiFailures++; res.lastPartialError = t.message; continue; }
            dRoutes.AddRange(t.items.Select(it => ToRouteAtStop(s, it)).Where(x => x != null));
        }

        // 3) 출발 쪽 노선별로 후문 쪽 정류소 후보를 묶음
        //    같은 도시: routeid 가 같은 노선 / 다른 도시: routeno 가 같은 노선
        foreach (var group in oRoutes.GroupBy(x => x.stop.cityCode + "|" + x.routeId))
        {
            RouteAtStop first = group.First();
            string city = first.stop.cityCode;
            List<TagoStop> originsOnRoute = group.Select(x => x.stop).Distinct().ToList();
            List<TagoStop> sameCityDest = dRoutes
                .Where(x => x.stop.cityCode == city && x.routeId == first.routeId)
                .Select(x => x.stop).Distinct().ToList();
            List<RouteAtStop> otherCityDest = dRoutes
                .Where(x => x.stop.cityCode != city && SameRouteNo(x.routeNo, first.routeNo))
                .ToList();
            if (sameCityDest.Count == 0 && otherCityDest.Count == 0) continue;
            res.sharedRouteCount++;

            List<RouteNode> nodes = null; TagoResult err = null;
            yield return RouteNodes(key, city, first.routeId, (n, e) => { nodes = n; err = e; });
            if (nodes == null) { res.partialApiFailures++; res.lastPartialError = err != null ? err.message : ""; continue; }

            BusRideOption best = null;

            // 3-A) 출발 도시 노선 경유 목록에서 nodeord 비교
            foreach (TagoStop os in originsOnRoute)
                foreach (RouteNode on in nodes.Where(n => n.nodeId == os.nodeId))
                {
                    // 같은 도시 하차 후보: nodeid 로 일치
                    foreach (TagoStop ds in sameCityDest)
                        foreach (RouteNode dn in nodes.Where(n => n.nodeId == ds.nodeId && n.ord > on.ord))
                            Consider(ref best, first, os, ds, on.ord, dn.ord - on.ord,
                                "노선 경유 순번 " + on.ord + " → " + dn.ord, false);
                    // 다른 도시 하차 후보: 출발 도시 노선 목록 안에서 좌표로 같은 정류장 확인
                    foreach (RouteAtStop dr in otherCityDest)
                        foreach (RouteNode dn in nodes.Where(n => n.hasPos && n.ord > on.ord &&
                                 Meters(n.lat, n.lon, dr.stop.lat, dr.stop.lon) <= SameStopMeters))
                            Consider(ref best, first, os, dr.stop, on.ord, dn.ord - on.ord,
                                "노선 경유 순번 " + on.ord + " → " + dn.ord + " (도시코드 " + city + "→" + dr.stop.cityCode + ", 좌표 일치)", true);
                }

            // 3-B) 다른 도시인데 출발 도시 노선 목록으로 확인이 안 되면 도착 도시 노선 목록으로 확인
            if (best == null && otherCityDest.Count > 0)
            {
                foreach (var g2 in otherCityDest.GroupBy(x => x.stop.cityCode + "|" + x.routeId))
                {
                    RouteAtStop dr0 = g2.First();
                    List<RouteNode> nodes2 = null; TagoResult err2 = null;
                    yield return RouteNodes(key, dr0.stop.cityCode, dr0.routeId, (n, e) => { nodes2 = n; err2 = e; });
                    if (nodes2 == null) { res.partialApiFailures++; res.lastPartialError = err2 != null ? err2.message : ""; continue; }

                    foreach (TagoStop os in originsOnRoute)
                    {
                        // 출발 정류장은 출발 도시 노선 목록에 nodeid 로 반드시 있어야 차량 위치를 매칭할 수 있음
                        RouteNode boardNode = nodes.FirstOrDefault(n => n.nodeId == os.nodeId);
                        if (boardNode == null) continue;
                        foreach (RouteNode on2 in nodes2.Where(n => n.hasPos && Meters(n.lat, n.lon, os.lat, os.lon) <= SameStopMeters))
                            foreach (RouteAtStop dr in g2)
                                foreach (RouteNode dn in nodes2.Where(n => n.nodeId == dr.stop.nodeId && n.ord > on2.ord))
                                    Consider(ref best, first, os, dr.stop, boardNode.ord, dn.ord - on2.ord,
                                        "도착 도시(" + dr.stop.cityCode + ") 노선 경유 순번 " + on2.ord + " → " + dn.ord + " (좌표 일치)", true);
                    }
                }
            }

            if (best != null) res.options.Add(best);
            else res.reverseRejected++;
        }

        // 같은 번호 노선이 여러 routeid 로 잡히면(상·하행 분리 등) 정방향 확인된 것만 남아 있음
        res.options = res.options
            .OrderBy(x => x.board.distance).ThenBy(x => x.stopCount)
            .Take(MaxOptions).ToList();
        done(res);
    }

    // 같은 노선 안에서는 정류장 수가 적은 조합 → 출발 정류장이 가까운 조합 순으로 선택
    static void Consider(ref BusRideOption best, RouteAtStop route, TagoStop os, TagoStop ds, int boardOrd,
        int stopCount, string note, bool crossCity)
    {
        if (stopCount <= 0) return;
        if (best != null && (best.stopCount < stopCount ||
            (best.stopCount == stopCount && best.board.distance <= os.distance))) return;
        best = new BusRideOption
        {
            cityCode = os.cityCode, routeId = route.routeId, routeNo = route.routeNo, routeType = route.routeType,
            board = os, alight = ds, boardOrd = boardOrd, stopCount = stopCount, verifyNote = note, crossCity = crossCity
        };
    }

    // ───────── 2) 실시간 도착 + 차량 위치 매칭 ─────────

    public static IEnumerator RefreshLive(string key, BusRideOption opt)
    {
        BusLiveInfo live = new BusLiveInfo { fetchedAt = DateTime.Now };

        TagoResult a = null;
        yield return Request(key, ArrivalSvc, "getSttnAcctoSpcifyRouteBusArvlPrearngeInfoList",
            "cityCode=" + Esc(opt.cityCode) + "&nodeId=" + Esc(opt.board.nodeId) + "&routeId=" + Esc(opt.routeId) +
            "&numOfRows=20&pageNo=1", r => a = r);
        if (!a.Ok)
        {
            live.state = ArrivalState.ApiError;
            live.error = a.message;
            opt.live = live;
            yield break;
        }

        foreach (JToken it in a.items)
        {
            string rid = Str(it["routeid"]);
            if (!string.IsNullOrEmpty(rid) && rid != opt.routeId) continue;   // 다른 노선 응답은 버림
            int? sec = ToInt(it["arrtime"]);
            if (sec == null || sec.Value < 0) continue;                       // arrtime 없으면 대체하지 않음
            live.arrivals.Add(new BusArrivalEntry { arrSeconds = sec.Value, prevStops = ToInt(it["arrprevstationcnt"]) });
        }
        live.arrivals.Sort((x, y) => x.arrSeconds.CompareTo(y.arrSeconds));
        live.state = live.arrivals.Count == 0 ? ArrivalState.NoPrediction : ArrivalState.Predicted;
        if (live.state != ArrivalState.Predicted) { opt.live = live; yield break; }

        TagoResult l = null;
        yield return Request(key, LocationSvc, "getRouteAcctoBusLcList",
            "cityCode=" + Esc(opt.cityCode) + "&routeId=" + Esc(opt.routeId) + "&numOfRows=200&pageNo=1", r => l = r);
        if (!l.Ok)
        {
            live.locError = l.message;
            foreach (BusArrivalEntry e in live.arrivals) e.loc = VehicleLocState.ApiError;
            opt.live = live;
            yield break;
        }

        MatchVehicles(live.arrivals, l.items, opt.boardOrd);
        opt.live = live;
    }

    /// <summary>
    /// 같은 노선 여러 차량 중 "출발 정류장 nodeord - 차량 nodeord == arrprevstationcnt" 이고
    /// 출발 정류장보다 앞(nodeord 작음)에 있는 차량 딱 1대만 매칭. 없거나 여러 대면 위치 식별 불가.
    /// </summary>
    public static void MatchVehicles(List<BusArrivalEntry> arrivals, List<JToken> vehicleItems, int boardOrd)
    {
        var vehicles = new List<(string no, string nodeName, int ord)>();
        foreach (JToken v in vehicleItems)
        {
            int? ord = ToInt(v["nodeord"]);
            if (ord == null) continue;
            vehicles.Add((Str(v["vehicleno"]), Str(v["nodenm"]), ord.Value));
        }

        Dictionary<string, int> used = new Dictionary<string, int>();
        foreach (BusArrivalEntry e in arrivals)
        {
            if (e.prevStops == null) { e.loc = VehicleLocState.NoStopCount; continue; }
            int want = e.prevStops.Value;
            var hits = vehicles.Where(v => v.ord < boardOrd && boardOrd - v.ord == want).ToList();
            if (hits.Count == 0) { e.loc = VehicleLocState.NotFound; continue; }
            if (hits.Count > 1) { e.loc = VehicleLocState.Ambiguous; e.candidateCount = hits.Count; continue; }
            e.loc = VehicleLocState.Matched;
            e.vehicleNo = hits[0].no; e.vehicleNodeName = hits[0].nodeName; e.vehicleNodeOrd = hits[0].ord;
            string vk = hits[0].no + "|" + hits[0].ord;
            used[vk] = used.TryGetValue(vk, out int c) ? c + 1 : 1;
        }
        // 한 차량이 두 도착 예정에 동시에 붙으면 둘 다 특정 불가로 처리
        foreach (BusArrivalEntry e in arrivals)
        {
            if (e.loc != VehicleLocState.Matched) continue;
            int n = used[e.vehicleNo + "|" + e.vehicleNodeOrd];
            if (n > 1) { e.loc = VehicleLocState.Ambiguous; e.candidateCount = n; e.vehicleNo = e.vehicleNodeName = null; }
        }
    }

    // ───────── API 단계별 호출 ─────────

    static IEnumerator Nearby(string key, double lat, double lon, Action<TagoResult> done)
    {
        yield return Request(key, StopSvc, "getCrdntPrxmtSttnList",
            "gpsLati=" + F(lat) + "&gpsLong=" + F(lon) + "&numOfRows=100&pageNo=1", done);
    }

    static IEnumerator ThroughRoutes(string key, TagoStop s, Action<TagoResult> done)
    {
        string ck = s.cityCode + "|" + s.nodeId;
        if (throughCache.TryGetValue(ck, out List<JToken> cached))
        { done(new TagoResult { items = cached }); yield break; }
        TagoResult r = null;
        yield return Request(key, StopSvc, "getSttnThrghRouteList",
            "cityCode=" + Esc(s.cityCode) + "&nodeid=" + Esc(s.nodeId) + "&numOfRows=200&pageNo=1", x => r = x);
        if (r.Ok) throughCache[ck] = r.items;
        done(r);
    }

    static IEnumerator RouteNodes(string key, string city, string routeId, Action<List<RouteNode>, TagoResult> done)
    {
        string ck = city + "|" + routeId;
        if (routeNodeCache.TryGetValue(ck, out List<RouteNode> cached)) { done(cached, null); yield break; }
        TagoResult r = null;
        yield return Request(key, RouteSvc, "getRouteAcctoThrghSttnList",
            "cityCode=" + Esc(city) + "&routeId=" + Esc(routeId) + "&numOfRows=1000&pageNo=1", x => r = x);
        if (!r.Ok) { done(null, r); yield break; }
        List<RouteNode> list = new List<RouteNode>();
        foreach (JToken it in r.items)
        {
            int? ord = ToInt(it["nodeord"]);
            string id = Str(it["nodeid"]);
            if (ord == null || string.IsNullOrEmpty(id)) continue;
            RouteNode n = new RouteNode { nodeId = id, name = Str(it["nodenm"]), ord = ord.Value };
            n.hasPos = ToDouble(it["gpslati"], out n.lat) & ToDouble(it["gpslong"], out n.lon);
            list.Add(n);
        }
        list.Sort((x, y) => x.ord.CompareTo(y.ord));
        routeNodeCache[ck] = list;
        done(list, null);
    }

    static List<TagoStop> ToStops(List<JToken> items, double refLat, double refLon)
    {
        List<TagoStop> list = new List<TagoStop>();
        foreach (JToken it in items)
        {
            TagoStop s = new TagoStop { cityCode = Str(it["citycode"]), nodeId = Str(it["nodeid"]), name = Str(it["nodenm"]) };
            if (string.IsNullOrEmpty(s.cityCode) || string.IsNullOrEmpty(s.nodeId)) continue;
            if (!ToDouble(it["gpslati"], out s.lat) || !ToDouble(it["gpslong"], out s.lon)) continue;
            s.distance = Meters(refLat, refLon, s.lat, s.lon);
            if (!list.Any(x => x.cityCode == s.cityCode && x.nodeId == s.nodeId)) list.Add(s);
        }
        return list;
    }

    static RouteAtStop ToRouteAtStop(TagoStop s, JToken it)
    {
        string id = Str(it["routeid"]);
        if (string.IsNullOrEmpty(id)) return null;
        return new RouteAtStop { stop = s, routeId = id, routeNo = Str(it["routeno"]), routeType = Str(it["routetp"]) };
    }

    // ───────── 요청 / 오류 구분 ─────────

    /// <summary>
    /// 공공데이터포털 serviceKey: "%"가 있으면 이미 인코딩된 키이므로 한 번 디코딩한 뒤 다시 한 번만 인코딩(이중 인코딩 방지).
    /// </summary>
    public static string EncodeKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Contains("%")) key = UnityWebRequest.UnEscapeURL(key);
        return UnityWebRequest.EscapeURL(key);
    }

    static IEnumerator Request(string key, string service, string op, string query, Action<TagoResult> done)
    {
        TagoResult r = new TagoResult();
        if (string.IsNullOrWhiteSpace(key))
        {
            r.error = TagoErrorKind.Auth; r.message = "공공데이터포털 인증키가 비어 있어요";
            done(r); yield break;
        }
        string url = Base + service + "/" + op + "?serviceKey=" + EncodeKey(key) + "&_type=json&" + query;
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            req.timeout = 15;
            yield return req.SendWebRequest();
            string body = req.downloadHandler != null ? (req.downloadHandler.text ?? "") : "";
            if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
            {
                r.error = TagoErrorKind.Network; r.message = "네트워크 실패 (" + req.error + ")";
            }
            else if (req.result == UnityWebRequest.Result.ProtocolError)
            {
                ParseBody(body, r);
                if (r.Ok || r.error == TagoErrorKind.Parse)
                {
                    long code = req.responseCode;
                    r.items.Clear();
                    r.error = (code == 401 || code == 403) ? TagoErrorKind.Auth : TagoErrorKind.Service;
                    r.message = (r.error == TagoErrorKind.Auth ? "인증키 거부" : "서버 오류") + " (HTTP " + code + ")";
                }
            }
            else ParseBody(body, r);

            // 인증키가 들어간 URL 은 로그에 남기지 않습니다.
            if (!r.Ok) Debug.LogWarning("[TAGO] " + service + "/" + op + " 실패: " + r.error + " · " + r.message);
        }
        done(r);
    }

    static void ParseBody(string body, TagoResult r)
    {
        string t = (body ?? "").Trim();
        if (t.StartsWith("<"))
        {
            // 게이트웨이 오류는 _type=json 이어도 XML 로 옴
            string reason = Tag(t, "returnReasonCode"), auth = Tag(t, "returnAuthMsg");
            string code = Tag(t, "resultCode"), msg = Tag(t, "resultMsg");
            if (!string.IsNullOrEmpty(reason)) { Classify(reason, auth, r); return; }
            if (!string.IsNullOrEmpty(code) && !IsOkCode(code)) { Classify(code, msg, r); return; }
            r.error = TagoErrorKind.Parse; r.message = "JSON 이 아닌 응답 (XML)";
            return;
        }
        if (!t.StartsWith("{"))
        {
            bool auth = t.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        t.IndexOf("SERVICE_KEY", StringComparison.OrdinalIgnoreCase) >= 0;
            r.error = auth ? TagoErrorKind.Auth : TagoErrorKind.Parse;
            r.message = auth ? "인증키 오류" : "알 수 없는 응답: " + (t.Length > 60 ? t.Substring(0, 60) : t);
            return;
        }
        try
        {
            JObject root = JObject.Parse(t);
            JToken header = root["response"]?["header"];
            string code = Str(header?["resultCode"]);
            if (string.IsNullOrEmpty(code)) { r.error = TagoErrorKind.Parse; r.message = "응답 헤더 없음"; return; }
            if (!IsOkCode(code)) { Classify(code, Str(header?["resultMsg"]), r); return; }
            if (code == "03") return;   // NODATA_ERROR: 오류가 아니라 결과 0건
            JToken items = root["response"]?["body"]?["items"];
            JToken item = items is JObject ? items["item"] : null;   // 0건이면 items 가 "" 로 옴
            if (item is JArray arr) r.items.AddRange(arr);
            else if (item != null && item.Type == JTokenType.Object) r.items.Add(item);
        }
        catch (Exception e) { r.error = TagoErrorKind.Parse; r.message = "응답 해석 실패 (" + e.GetType().Name + ")"; }
    }

    static bool IsOkCode(string code) { return code == "00" || code == "0" || code == "03"; }

    static void Classify(string code, string msg, TagoResult r)
    {
        switch (code.TrimStart('0'))
        {
            case "20": case "30": case "31": case "32":
                r.error = TagoErrorKind.Auth; break;
            default:
                r.error = TagoErrorKind.Service; break;
        }
        string hint;
        switch (code.TrimStart('0'))
        {
            case "20": hint = "서비스 접근 거부(활용신청 확인)"; break;
            case "22": hint = "일일 호출 한도 초과"; break;
            case "30": hint = "등록되지 않은 인증키"; break;
            case "31": hint = "활용기간 만료"; break;
            case "32": hint = "등록되지 않은 IP"; break;
            default: hint = "에러 코드"; break;
        }
        r.message = hint + " (코드 " + code + (string.IsNullOrEmpty(msg) ? "" : ", " + msg) + ")";
    }

    // ───────── 작은 도우미 ─────────

    public static string ErrorKindText(TagoErrorKind k)
    {
        switch (k)
        {
            case TagoErrorKind.Network: return "네트워크 실패";
            case TagoErrorKind.Auth: return "인증키 오류";
            case TagoErrorKind.Service: return "공공데이터포털 에러 응답";
            case TagoErrorKind.Parse: return "응답 형식 오류";
            default: return "";
        }
    }

    static string Tag(string xml, string name)
    {
        Match m = Regex.Match(xml, "<" + name + ">\\s*([^<]*?)\\s*</" + name + ">");
        return m.Success ? m.Groups[1].Value : "";
    }

    static bool SameRouteNo(string a, string b)
    {
        string x = (a ?? "").Split('(')[0].Replace(" ", ""), y = (b ?? "").Split('(')[0].Replace(" ", "");
        return x.Length > 0 && x == y;
    }

    static string Esc(string s) { return UnityWebRequest.EscapeURL(s ?? ""); }
    static string F(double v) { return v.ToString(CultureInfo.InvariantCulture); }
    static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? "" : t.ToString().Trim(); }

    static int? ToInt(JToken t)
    {
        double d;
        if (!ToDouble(t, out d)) return null;
        return (int)d;
    }

    static bool ToDouble(JToken t, out double d)
    {
        d = 0;
        if (t == null || t.Type == JTokenType.Null) return false;
        return double.TryParse(t.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    }

    public static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        double dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                   Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
