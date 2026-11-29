using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>한 대의 도착 예정 정보</summary>
public class ArrivalItem
{
    public int seconds;        // 도착까지 남은 시간(초)
    public int stopsAway;      // 몇 정류장 전
}

/// <summary>
/// 국토교통부 TAGO 버스도착정보로 "이 정류장에 이 번호 버스가 몇 분 뒤 오는지" 알아 옵니다.
/// 순서: 노선번호 → 노선ID → (노선이 지나는 정류장 중 승차 정류장 찾기) → 정류장ID → 도착 예정.
/// 노선ID·정류장ID는 한 번 찾으면 기억해 두고 다음부터는 도착 정보만 다시 받습니다.
/// </summary>
public static class BusArrival
{
    const string RouteBase = "https://apis.data.go.kr/1613000/BusRouteInfoInqireService/";
    const string ArrivalBase = "https://apis.data.go.kr/1613000/ArvlInfoInqireService/";

    class Ids { public string routeId; public string nodeId; }
    static readonly Dictionary<string, Ids> cache = new Dictionary<string, Ids>();

    public class Result
    {
        public bool ok;                 // 요청 자체가 성공했는지
        public string message = "";     // 실패·빈 결과 사유 (화면에 보여 줄 짧은 글)
        public List<ArrivalItem> items = new List<ArrivalItem>();
    }

    /// <summary>
    /// busNo 번 버스가 stopName(좌표 lat/lon) 정류장에 오는 시간을 구해 done 으로 돌려줍니다.
    /// </summary>
    public static IEnumerator Fetch(string key, string cityCode, string busNo, string stopName,
        double lat, double lon, Action<Result> done)
    {
        Result r = new Result();
        string k = EncodeKey(key);
        string city = UnityWebRequest.EscapeURL(cityCode);
        string cacheKey = cityCode + "|" + busNo + "|" + stopName;

        Ids ids;
        if (!cache.TryGetValue(cacheKey, out ids))
        {
            ids = new Ids();

            // 1) 노선번호 → 노선ID
            string json1 = null;
            yield return GetText(RouteBase + "getRouteNoList?serviceKey=" + k + "&_type=json&cityCode=" + city +
                "&routeNo=" + UnityWebRequest.EscapeURL(busNo) + "&numOfRows=50&pageNo=1", t => json1 = t);
            if (json1 == null) { r.message = "도착 정보 요청 실패"; done(r); yield break; }

            ids.routeId = PickRouteId(json1, busNo);
            if (string.IsNullOrEmpty(ids.routeId)) { r.ok = true; r.message = "이 지역 버스 정보에 없는 노선이에요"; done(r); yield break; }

            // 2) 노선이 지나는 정류장 목록 → 승차 정류장 찾기
            string json2 = null;
            yield return GetText(RouteBase + "getRouteAcctoThrghSttnList?serviceKey=" + k + "&_type=json&cityCode=" + city +
                "&routeId=" + UnityWebRequest.EscapeURL(ids.routeId) + "&numOfRows=300&pageNo=1", t => json2 = t);
            if (json2 == null) { r.message = "도착 정보 요청 실패"; done(r); yield break; }

            ids.nodeId = PickNodeId(json2, stopName, lat, lon);
            if (string.IsNullOrEmpty(ids.nodeId)) { r.ok = true; r.message = "승차 정류장을 노선 정보에서 찾지 못했어요"; done(r); yield break; }

            cache[cacheKey] = ids;
        }

        // 3) 도착 예정
        string json3 = null;
        yield return GetText(ArrivalBase + "getSttnAcctoSpcifyRouteBusArvlPrearngeInfoList?serviceKey=" + k +
            "&_type=json&cityCode=" + city + "&nodeId=" + UnityWebRequest.EscapeURL(ids.nodeId) +
            "&routeId=" + UnityWebRequest.EscapeURL(ids.routeId) + "&numOfRows=10&pageNo=1", t => json3 = t);
        if (json3 == null) { r.message = "도착 정보 요청 실패"; done(r); yield break; }

        r.ok = true;
        foreach (JToken it in ItemsOf(json3))
        {
            ArrivalItem a = new ArrivalItem();
            a.seconds = ToInt(it["arrtime"]);
            a.stopsAway = ToInt(it["arrprevstationcnt"]);
            r.items.Add(a);
        }
        r.items.Sort((x, y) => x.seconds.CompareTo(y.seconds));
        if (r.items.Count == 0) r.message = "도착 예정 버스 없음";
        done(r);
    }

    // ───────── 결과 고르기 ─────────

    static string PickRouteId(string json, string busNo)
    {
        // 번호가 정확히 같은 노선만 (402 로 검색하면 4021 도 함께 오므로)
        foreach (JToken it in ItemsOf(json))
            if (Same(it["routeno"] == null ? "" : it["routeno"].ToString(), busNo))
                return it["routeid"] == null ? null : it["routeid"].ToString();
        return null;
    }

    static string PickNodeId(string json, string stopName, double lat, double lon)
    {
        string want = Norm(stopName);
        string bestId = null;
        double bestDist = double.MaxValue;
        string nearId = null;
        double nearDist = double.MaxValue;

        foreach (JToken it in ItemsOf(json))
        {
            string id = it["nodeid"] == null ? null : it["nodeid"].ToString();
            if (string.IsNullOrEmpty(id)) continue;
            string nm = Norm(it["nodenm"] == null ? "" : it["nodenm"].ToString());

            double d = 0;
            bool hasPos = lat != 0 || lon != 0;
            double la, lo;
            if (hasPos && ToDouble(it["gpslati"], out la) && ToDouble(it["gpslong"], out lo))
                d = Meters(lat, lon, la, lo);
            else if (hasPos) d = 5000;    // 좌표를 모르는 정류장은 불리하게

            bool nameMatch = nm.Length > 0 && want.Length > 0 && (nm == want || nm.Contains(want) || want.Contains(nm));
            // 같은 이름의 정류장이 맞은편에도 있으므로, 이름이 같은 것 중 가장 가까운 쪽
            if (nameMatch && d < bestDist) { bestDist = d; bestId = id; }
            if (d < nearDist) { nearDist = d; nearId = id; }
        }
        if (bestId != null) return bestId;
        return nearDist <= 150 ? nearId : null;      // 이름이 안 맞아도 150m 안이면 같은 정류장으로 봄
    }

    // ───────── 작은 도우미 ─────────

    static bool Same(string a, string b)
    {
        return a.Split('(')[0].Trim() == b.Split('(')[0].Trim();
    }

    // 공백·괄호 안 내용·소문자 차이를 없애 정류장 이름을 비교
    static string Norm(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int p = s.IndexOf('(');
        if (p >= 0) s = s.Substring(0, p);
        return s.Replace(" ", "").Replace("정류장", "").Replace("정류소", "").ToLowerInvariant();
    }

    static int ToInt(JToken t)
    {
        double d;
        return ToDouble(t, out d) ? (int)d : 0;
    }

    static bool ToDouble(JToken t, out double d)
    {
        d = 0;
        if (t == null) return false;
        return double.TryParse(t.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    }

    static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        double dLat = (lat2 - lat1) * 111320.0;
        double dLon = (lon2 - lon1) * 111320.0 * Math.Cos(lat1 * Math.PI / 180.0);
        return Math.Sqrt(dLat * dLat + dLon * dLon);
    }

    // 인증키는 "인코딩된 키"와 "디코딩된 키" 어느 쪽을 넣어도 되게 맞춤
    static string EncodeKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Contains("%")) key = UnityWebRequest.UnEscapeURL(key);
        return UnityWebRequest.EscapeURL(key);
    }

    static IEnumerator GetText(string url, Action<string> done)
    {
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            req.timeout = 15;
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                // 인증키가 들어간 주소는 로그에 남기지 않습니다.
                string body = req.downloadHandler != null ? req.downloadHandler.text : "";
                if (body != null && body.Length > 200) body = body.Substring(0, 200);
                Debug.LogWarning("[BusArrival] 요청 실패 (" + req.responseCode + ") " +
                                 url.Split('?')[0] + " / " + req.error + " / " + body);
                done(null);
            }
            else done(req.downloadHandler.text);
        }
    }

    // response.body.items.item 을 항상 목록으로 (결과가 1개면 객체, 0개면 빈 문자열로 오기도 함)
    static List<JToken> ItemsOf(string json)
    {
        List<JToken> list = new List<JToken>();
        try
        {
            JToken items = JObject.Parse(json)["response"]["body"]["items"];
            JToken item = items is JObject ? items["item"] : null;
            JArray arr = item as JArray;
            if (arr != null) list.AddRange(arr);
            else if (item != null) list.Add(item);
        }
        catch (Exception)
        {
            string head = json == null ? "" : (json.Length > 160 ? json.Substring(0, 160) : json);
            Debug.LogWarning("[BusArrival] 응답을 해석하지 못했어요: " + head);
        }
        return list;
    }
}
