using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 실시간 버스 정보(TAGO) 문구를 만듭니다. 응답에 없는 값은 추정하지 않고 "누락/식별 불가/오류"로 구분합니다.
/// </summary>
public static class BusLiveText
{
    public static readonly Color Live = new Color32(214, 64, 55, 255);
    public static readonly Color Missing = new Color32(110, 120, 135, 255);
    public static readonly Color Error = new Color32(200, 120, 0, 255);

    public static string Arrival(BusRideOption o, out Color color)
    {
        BusLiveInfo l = o.live;
        switch (l.state)
        {
            case ArrivalState.ApiError:
                color = Error; return "[API 오류] 실시간 도착 조회 실패 · " + l.error;
            case ArrivalState.NoPrediction:
                color = Missing; return "[도착 예측 누락] 현재 실시간 도착 예정 정보(arrtime) 없음 · 운행 종료·차고지 대기 등";
            case ArrivalState.Predicted:
                color = Live;
                StringBuilder b = new StringBuilder();
                for (int i = 0; i < l.arrivals.Count && i < 2; i++)
                {
                    BusArrivalEntry e = l.arrivals[i];
                    if (i > 0) b.Append("\n다음 ");
                    b.Append(Seconds(e.arrSeconds)).Append(" 후 도착 예정");
                    b.Append(e.prevStops.HasValue ? " · " + e.prevStops.Value + "정류장 전" : " · 남은 정류장 수 미제공");
                }
                return b.ToString();
            default:
                color = Missing; return "실시간 도착 정보 확인 중...";
        }
    }

    public static string Location(BusRideOption o)
    {
        BusLiveInfo l = o.live;
        if (l.state != ArrivalState.Predicted) return "";
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < l.arrivals.Count && i < 2; i++)
        {
            BusArrivalEntry e = l.arrivals[i];
            if (i > 0) b.Append("\n");
            b.Append(i == 0 ? "첫 차량: " : "다음 차량: ");
            switch (e.loc)
            {
                case VehicleLocState.Matched:
                    b.Append(e.vehicleNo).Append(" · 현재 ").Append(e.vehicleNodeName)
                     .Append(" (노선 순번 ").Append(e.vehicleNodeOrd).Append(")"); break;
                case VehicleLocState.NotFound:
                    b.Append("[위치 식별 불가] 남은 정류장 수와 순번이 일치하는 차량 없음"); break;
                case VehicleLocState.Ambiguous:
                    b.Append("[위치 식별 불가] 일치 후보 ").Append(e.candidateCount).Append("대로 특정 불가"); break;
                case VehicleLocState.NoStopCount:
                    b.Append("[위치 식별 불가] 남은 정류장 수(arrprevstationcnt) 미제공"); break;
                case VehicleLocState.ApiError:
                    b.Append("[위치 API 오류] ").Append(l.locError); break;
                default:
                    b.Append("위치 확인 전"); break;
            }
        }
        return b.ToString();
    }

    public static string Seconds(int s)
    {
        if (s < 60) return s + "초";
        return (s / 60) + "분" + (s % 60 > 0 ? " " + (s % 60) + "초" : "");
    }

    public static string Meters(double m) { return m >= 1000 ? (m / 1000).ToString("0.0") + "km" : Mathf.RoundToInt((float)m) + "m"; }
}

/// <summary>정방향 버스 노선 카드를 코드로 만들어 줍니다. (legacy uGUI Image/Text 사용)</summary>
public static class RouteCardView
{
    static readonly Color Ink = new Color32(30, 40, 55, 255);
    static readonly Color Sub = new Color32(110, 120, 135, 255);
    static readonly Color Line = new Color32(228, 232, 238, 255);

    public static void Clear(RectTransform root)
    {
        if (root == null) return;
        for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(root.GetChild(i).gameObject);
    }

    public static void AddNote(RectTransform root, Font font, string text)
    {
        Text t = Txt(root, font, text, 22, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
    }

    /// <summary>TAGO routetp(일반/좌석/급행/마을 등) → 배지 색</summary>
    public static Color RouteColor(string routeType)
    {
        string t = routeType ?? "";
        if (t.Contains("급행") || t.Contains("광역") || t.Contains("좌석")) return Hex(0xD9473F);
        if (t.Contains("마을")) return Hex(0xD9A100);
        if (t.Contains("간선")) return Hex(0x3B6FE0);
        return Hex(0x2EAA5C);
    }

    static Color Hex(int rgb)
    {
        return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    public static void Add(RectTransform root, Font font, BusRideOption o, int index, string destTitle, double destWalkMeters)
    {
        GameObject card = Box(root, "RideCard" + index, Color.white).gameObject;
        VLG(card, 28, 12);

        // 1) 노선 배지 + 노선 종류
        GameObject head = Obj("Head", card.transform);
        HLG(head, 14, TextAnchor.MiddleLeft, false);
        GameObject pill = Box(head.transform, "Pill", RouteColor(o.routeType)).gameObject;
        HorizontalLayoutGroup ph = HLG(pill, 0, TextAnchor.MiddleCenter, true);
        ph.padding = new RectOffset(18, 18, 6, 6);
        Le(pill, -1, -1, 0, -1, -1);
        Txt(pill.transform, font, o.routeNo + "번", 34, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
        Text kind = Txt(head.transform, font, (string.IsNullOrEmpty(o.routeType) ? "" : o.routeType + " · ") + "후문 방면(정방향 확인)",
            24, Sub, TextAnchor.MiddleLeft, FontStyle.Normal);
        Le(kind.gameObject, -1, -1, 1, -1, -1);

        // 2) 실시간 도착 / 차량 위치 (CommuteController 가 갱신)
        Color c;
        string arr = BusLiveText.Arrival(o, out c);
        o.arrivalText = Txt(card.transform, font, arr, 30, c, TextAnchor.UpperLeft, FontStyle.Bold);
        o.locationText = Txt(card.transform, font, BusLiveText.Location(o), 22, Sub, TextAnchor.UpperLeft, FontStyle.Normal);

        Image div = Box(card.transform, "Divider", Line);
        Le(div.gameObject, -1, -1, -1, 2, 2);

        // 3) 승차 → 하차 → 건물 (모두 응답값·좌표 직선거리만 사용)
        Txt(card.transform, font, o.board.name + " 승차", 30, Ink, TextAnchor.UpperLeft, FontStyle.Bold);
        Txt(card.transform, font, "현재 위치에서 직선거리 약 " + BusLiveText.Meters(o.board.distance), 22, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
        Txt(card.transform, font, o.stopCount + "개 정류장 이동 · " + o.verifyNote, 22, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
        Txt(card.transform, font, o.alight.name + " 하차", 28, Ink, TextAnchor.UpperLeft, FontStyle.Normal);
        if (!string.IsNullOrEmpty(destTitle))
            Txt(card.transform, font, "하차 정류장 → " + destTitle + " 직선거리 약 " + BusLiveText.Meters(destWalkMeters), 22, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
        Txt(card.transform, font, "전체 소요시간 미확인 (도보·승차 시간은 제공하지 않음)", 22, Sub, TextAnchor.UpperLeft, FontStyle.Italic);
    }

    /// <summary>카드 없이 글자로만 보여 줄 때</summary>
    public static string ToText(BusRideOption o, int index, string destTitle, double destWalkMeters)
    {
        Color c;
        StringBuilder b = new StringBuilder();
        b.AppendLine("\n[" + index + "] " + o.routeNo + "번 · " + o.board.name + " 승차 → " + o.alight.name + " 하차 (" + o.stopCount + "개 정류장)");
        b.AppendLine(BusLiveText.Arrival(o, out c));
        string loc = BusLiveText.Location(o);
        if (loc.Length > 0) b.AppendLine(loc);
        b.AppendLine("출발 정류장 직선 약 " + BusLiveText.Meters(o.board.distance) +
                     (string.IsNullOrEmpty(destTitle) ? "" : " · 하차 후 " + destTitle + " 직선 약 " + BusLiveText.Meters(destWalkMeters)));
        b.AppendLine("전체 소요시간 미확인");
        return b.ToString();
    }

    // ───────── 작은 도우미들 ─────────

    static GameObject Obj(string name, Transform parent)
    {
        GameObject g = new GameObject(name, typeof(RectTransform));
        g.transform.SetParent(parent, false);
        return g;
    }

    static Image Box(Transform parent, string name, Color c)
    {
        GameObject g = Obj(name, parent);
        Image i = g.AddComponent<Image>();
        i.color = c;
        i.raycastTarget = false;
        return i;
    }

    static Text Txt(Transform parent, Font font, string s, int size, Color c, TextAnchor a, FontStyle st)
    {
        GameObject g = Obj("Text", parent);
        Text t = g.AddComponent<Text>();
        t.font = font;
        t.text = s;
        t.fontSize = size;
        t.color = c;
        t.alignment = a;
        t.fontStyle = st;
        t.supportRichText = false;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    static LayoutElement Le(GameObject g, float minW, float prefW, float flexW, float minH, float prefH)
    {
        LayoutElement e = g.GetComponent<LayoutElement>();
        if (e == null) e = g.AddComponent<LayoutElement>();
        e.minWidth = minW;
        e.preferredWidth = prefW;
        e.flexibleWidth = flexW;
        e.minHeight = minH;
        e.preferredHeight = prefH;
        return e;
    }

    static VerticalLayoutGroup VLG(GameObject g, int pad, float spacing)
    {
        VerticalLayoutGroup v = g.AddComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(pad, pad, pad, pad);
        v.spacing = spacing;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        return v;
    }

    static HorizontalLayoutGroup HLG(GameObject g, float spacing, TextAnchor align, bool expandHeight)
    {
        HorizontalLayoutGroup h = g.AddComponent<HorizontalLayoutGroup>();
        h.spacing = spacing;
        h.childAlignment = align;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = expandHeight;
        return h;
    }
}
