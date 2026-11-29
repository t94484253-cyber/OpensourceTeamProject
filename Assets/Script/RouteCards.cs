using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

/// <summary>경로 한 구간 (도보 / 버스 / 지하철)</summary>
public class RouteStep
{
    public int type;            // 1 지하철, 2 버스, 3 도보
    public int minutes;
    public int distance;
    public int stationCount;
    public string startName = "";
    public string endName = "";
    public double startLat, startLon;   // 승차 정류장 좌표 (실시간 도착 조회용)
    public Text arrivalText;            // 실시간 도착 정보를 채울 글자 (버스 구간만)
    public List<string> lines = new List<string>();
    public List<Color> lineColors = new List<Color>();
}

/// <summary>ODsay 경로 하나를 화면 표시용으로 정리한 데이터</summary>
public class RouteData
{
    public int minutes;
    public DateTime leave;
    public DateTime arrive;
    public bool late;
    public List<RouteStep> steps = new List<RouteStep>();

    public static RouteData From(JToken route, DateTime start)
    {
        RouteData d = new RouteData();
        double total = (double?)route["info"]?["totalTime"] ?? 0;
        d.minutes = Mathf.CeilToInt((float)total);
        d.leave = start;
        d.arrive = start.AddMinutes(total);
        d.late = false;

        JArray subs = route["subPath"] as JArray;
        if (subs == null) return d;

        foreach (JToken s in subs)
        {
            RouteStep st = new RouteStep();
            st.type = (int?)s["trafficType"] ?? 0;
            st.minutes = (int?)s["sectionTime"] ?? 0;
            st.distance = Mathf.RoundToInt((float)((double?)s["distance"] ?? 0));
            st.stationCount = (int?)s["stationCount"] ?? 0;
            st.startName = (string)s["startName"] ?? "";
            st.endName = (string)s["endName"] ?? "";
            st.startLat = (double?)s["startY"] ?? 0;
            st.startLon = (double?)s["startX"] ?? 0;

            JArray lanes = s["lane"] as JArray;
            if (lanes != null)
            {
                foreach (JToken lane in lanes)
                {
                    if (st.type == 2)
                    {
                        string no = ((string)lane["busNo"] ?? "").Split('(')[0].Trim();
                        if (no.Length == 0) continue;
                        st.lines.Add(no);
                        st.lineColors.Add(BusColor((int?)lane["type"] ?? 0));
                    }
                    else if (st.type == 1)
                    {
                        string nm = (string)lane["name"] ?? "지하철";
                        st.lines.Add(nm.Replace("수도권 ", ""));
                        st.lineColors.Add(SubwayColor((int?)lane["subwayCode"] ?? 0));
                    }
                }
            }
            d.steps.Add(st);
        }
        return d;
    }

    static Color Hex(int rgb)
    {
        return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    // ODsay 버스 종류 → 색 (간선=파랑, 지선=초록, 광역/급행=빨강 ...)
    public static Color BusColor(int type)
    {
        switch (type)
        {
            case 6: case 11: return Hex(0x3B6FE0);
            case 12: case 3: case 20: return Hex(0x2EAA5C);
            case 2: case 4: case 14: case 15: case 5: return Hex(0xD9473F);
            case 13: return Hex(0xD9A100);
            default: return Hex(0x2EAA5C);
        }
    }

    public static Color SubwayColor(int code)
    {
        switch (code)
        {
            case 1: return Hex(0x0052A4);
            case 2: return Hex(0x00A84D);
            case 3: return Hex(0xEF7C1C);
            case 4: return Hex(0x00A5DE);
            case 5: return Hex(0x996CAC);
            case 6: return Hex(0xCD7C2F);
            case 7: return Hex(0x747F00);
            case 8: return Hex(0xE6186C);
            case 9: return Hex(0xBDB092);
            default: return Hex(0x3B6FE0);
        }
    }

    /// <summary>카드를 쓸 수 없을 때(씬에 연결 안 됨) 쓰는 글자 형태</summary>
    public string ToText(int index)
    {
        StringBuilder b = new StringBuilder();
        b.AppendLine("\n[경로 " + index + "] 예상 " + minutes + "분");
        b.AppendLine("출발 " + leave.ToString("MM/dd HH:mm") + " → 도착 " + arrive.ToString("HH:mm"));
        if (late) b.AppendLine("주의: 계산된 출발 시각이 이미 지났어요.");
        foreach (RouteStep s in steps)
        {
            if (s.type == 3) { b.AppendLine("도보 " + s.minutes + "분 · 약 " + s.distance + "m"); continue; }
            string names = s.lines.Count == 0 ? "노선 정보 없음" : string.Join(" / ", s.lines.ToArray());
            b.AppendLine((s.type == 2 ? "버스 " : "전철 ") + names + ": " + s.startName + " → " + s.endName + " (" + s.minutes + "분)");
        }
        return b.ToString();
    }
}

/// <summary>환승 앱처럼 보이는 경로 카드를 코드로 만들어 줍니다. (legacy uGUI Image/Text 사용)</summary>
public static class RouteCardView
{
    static readonly Color Ink = new Color32(30, 40, 55, 255);
    static readonly Color Sub = new Color32(110, 120, 135, 255);
    static readonly Color Line = new Color32(228, 232, 238, 255);
    static readonly Color WalkGray = new Color32(214, 219, 227, 255);
    static readonly Color Alert = new Color32(214, 64, 55, 255);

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

    public static void Add(RectTransform root, Font font, RouteData d, int index)
    {
        GameObject card = Box(root, "RouteCard" + index, Color.white).gameObject;
        VLG(card, 28, 14);

        // 1) 큰 소요 시간 + 출발/도착 시각
        GameObject head = Obj("Head", card.transform);
        HLG(head, 12, TextAnchor.LowerLeft, false);
        Text big = Txt(head.transform, font, d.minutes + "분", 64, Ink, TextAnchor.LowerLeft, FontStyle.Bold);
        Le(big.gameObject, -1, -1, 0, -1, -1);
        Text range = Txt(head.transform, font,
            d.leave.ToString("HH:mm") + " 출발 → " + d.arrive.ToString("HH:mm") + " 도착",
            25, Sub, TextAnchor.LowerRight, FontStyle.Normal);
        Le(range.gameObject, -1, -1, 1, -1, -1);

        if (d.late)
        {
            Text warn = Txt(card.transform, font, "계산된 출발 시각이 이미 지났어요", 24, Alert, TextAnchor.UpperLeft, FontStyle.Bold);
            warn.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        // 2) 구간별 색 막대 (너비는 소요 시간에 비례)
        GameObject bar = Obj("Bar", card.transform);
        HorizontalLayoutGroup bh = HLG(bar, 3, TextAnchor.MiddleCenter, true);
        Le(bar, -1, -1, -1, 46, 46);
        foreach (RouteStep s in d.steps)
        {
            if (s.minutes <= 0) continue;
            bool walk = s.type == 3;
            Color c = walk ? WalkGray : (s.lineColors.Count > 0 ? s.lineColors[0] : RouteData.BusColor(0));
            Image seg = Box(bar.transform, walk ? "WalkSeg" : "RideSeg", c);
            Le(seg.gameObject, 64, 0, s.minutes, -1, -1);
            Text label = Txt(seg.transform, font, s.minutes + "분", 22, walk ? Ink : Color.white,
                TextAnchor.MiddleCenter, FontStyle.Bold);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            Stretch(label.rectTransform);
        }

        // 3) 구분선
        Image div = Box(card.transform, "Divider", Line);
        Le(div.gameObject, -1, -1, -1, 2, 2);

        // 4) 단계별 안내
        foreach (RouteStep s in d.steps)
        {
            if (s.type == 3 && s.minutes <= 0) continue;
            AddStepRow(card.transform, font, s);
        }
    }

    static void AddStepRow(Transform parent, Font font, RouteStep s)
    {
        bool walk = s.type == 3;
        GameObject row = Obj("Step", parent);
        HLG(row, 20, TextAnchor.UpperLeft, false);

        // 왼쪽 아이콘 칸
        Color iconColor = walk ? WalkGray : (s.lineColors.Count > 0 ? s.lineColors[0] : RouteData.BusColor(0));
        Image icon = Box(row.transform, "Icon", iconColor);
        Le(icon.gameObject, 84, 84, 0, 84, 84);
        Text it = Txt(icon.transform, font, walk ? "도보" : (s.type == 2 ? "버스" : "지하철"), 22,
            walk ? Ink : Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
        it.horizontalOverflow = HorizontalWrapMode.Overflow;
        Stretch(it.rectTransform);

        // 오른쪽 설명 칸
        GameObject col = Obj("Info", row.transform);
        VLG(col, 0, 6);
        Le(col, -1, -1, 1, -1, -1);

        if (walk)
        {
            Txt(col.transform, font, "도보 " + s.minutes + "분", 30, Ink, TextAnchor.UpperLeft, FontStyle.Bold);
            if (s.distance > 0)
                Txt(col.transform, font, "약 " + s.distance + "m", 24, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
            return;
        }

        Txt(col.transform, font, s.startName + " 승차", 30, Ink, TextAnchor.UpperLeft, FontStyle.Bold);

        // 노선 배지 (402, 1호선 ...)
        if (s.lines.Count > 0)
        {
            GameObject badges = Obj("Badges", col.transform);
            HLG(badges, 10, TextAnchor.MiddleLeft, false);
            Le(badges, -1, -1, -1, 44, 44);
            for (int i = 0; i < s.lines.Count; i++)
            {
                GameObject pill = Box(badges.transform, "Pill", i < s.lineColors.Count ? s.lineColors[i] : RouteData.BusColor(0)).gameObject;
                HorizontalLayoutGroup ph = HLG(pill, 0, TextAnchor.MiddleCenter, true);
                ph.padding = new RectOffset(16, 16, 4, 4);
                Le(pill, -1, -1, 0, -1, -1);
                Txt(pill.transform, font, s.lines[i], 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            }
        }

        // 실시간 도착 칸 (CommuteController 가 값을 채움)
        if (s.type == 2)
        {
            s.arrivalText = Txt(col.transform, font, "실시간 도착 정보 확인 중...", 26, Sub, TextAnchor.UpperLeft, FontStyle.Bold);
        }

        string ride = s.minutes + "분";
        if (s.stationCount > 0) ride += " · " + s.stationCount + "개 " + (s.type == 2 ? "정류장" : "역") + " 이동";
        Txt(col.transform, font, ride, 24, Sub, TextAnchor.UpperLeft, FontStyle.Normal);
        if (!string.IsNullOrEmpty(s.endName))
            Txt(col.transform, font, s.endName + " 하차", 26, Ink, TextAnchor.UpperLeft, FontStyle.Normal);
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

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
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
