using System;
using System.Collections;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public class LocalWeatherController : MonoBehaviour
{
    [Header("화면에 표시할 텍스트")]
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_Text locationText;
    [SerializeField] private TMP_Text weatherText;

    [Header("아산 신창")]
    [SerializeField] private double testLatitude = 36.7929;
    [SerializeField] private double testLongitude = 126.9401;

    private bool isLoading;
    private string placeName = "현재 위치";
    private bool startedLocationService;

    // 날씨 씬이 열리면 자동 실행
    private void Start()
    {
        RefreshWeather();
    }

    // 새로고침 버튼에도 연결할 수 있는 함수
    public void RefreshWeather()
    {
        if (!isLoading)
        {
            StartCoroutine(LoadLocalWeather());
        }
    }

    private IEnumerator LoadLocalWeather()
    {
        isLoading = true;

        SetText(statusText, "현재 위치를 확인하는 중...");
        SetText(locationText, "");
        SetText(weatherText, "");

        double latitude;
        double longitude;

#if UNITY_EDITOR
        // 에디터에서는 휴대전화 위치 대신 테스트 좌표 사용
        latitude = testLatitude;
        longitude = testLongitude;

        SetText(
            locationText,
            "아산시 신창면"
        );
#else

#if UNITY_ANDROID
        // 안드로이드 위치 권한 확인
        bool hasLocationPermission =
            Permission.HasUserAuthorizedPermission(Permission.FineLocation) ||
            Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);

        if (!hasLocationPermission)
        {
            SetText(statusText, "위치 접근 권한을 허용해 주세요.");

            bool permissionFinished = false;

            var callbacks = new PermissionCallbacks();

            callbacks.PermissionGranted += _ =>
            {
                permissionFinished = true;
            };

            callbacks.PermissionDenied += _ =>
            {
                permissionFinished = true;
            };

            callbacks.PermissionDeniedAndDontAskAgain += _ =>
            {
                permissionFinished = true;
            };

            // 안드로이드에서는 정확한 위치와 대략적인 위치를 함께 요청
            Permission.RequestUserPermissions(
                new[]
                {
                    Permission.CoarseLocation,
                    Permission.FineLocation
                },
                callbacks
            );

            float permissionDeadline =
                Time.realtimeSinceStartup + 60f;

            while (!permissionFinished &&
                   Time.realtimeSinceStartup < permissionDeadline)
            {
                yield return null;
            }

            hasLocationPermission =
                Permission.HasUserAuthorizedPermission(Permission.FineLocation) ||
                Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);

            if (!hasLocationPermission)
            {
                Fail(
                    "위치 권한이 없어 날씨를 불러올 수 없어요.\n" +
                    "휴대전화 설정에서 이 앱의 위치 권한을 허용한 뒤 " +
                    "새로고침해 주세요."
                );

                yield break;
            }
        }
#endif

        if (!Input.location.isEnabledByUser)
        {
            Fail(
                "위치 기능을 사용할 수 없어요.\n" +
                "휴대전화의 위치 기능과 앱의 위치 권한을 확인해 주세요."
            );

            yield break;
        }

        SetText(statusText, "현재 위치를 찾는 중...");

        // 약 1km 정확도를 요청: 지역 날씨 확인용
        Input.location.Start(1000f, 1000f);
        startedLocationService = true;

        float locationDeadline =
            Time.realtimeSinceStartup + 25f;

        // 초기화가 시작될 시간을 한 프레임 확보
        yield return null;

        while (Input.location.status ==
                   LocationServiceStatus.Initializing &&
               Time.realtimeSinceStartup < locationDeadline)
        {
            yield return null;
        }

        if (Input.location.status != LocationServiceStatus.Running)
        {
            StopLocationService();

            Fail(
                "현재 위치를 확인하지 못했어요.\n" +
                "위치 기능을 확인하고 잠시 후 다시 시도해 주세요."
            );

            yield break;
        }

        LocationInfo currentLocation = Input.location.lastData;

        latitude = currentLocation.latitude;
        longitude = currentLocation.longitude;

        // 위치를 한 번 얻으면 중지해 배터리 소모 줄이기
        StopLocationService();

        SetText(
            locationText,
            "현재 위치"
        );
#endif

        SetText(statusText, "날씨 정보를 불러오는 중...");

        // 좌표 → "아산시 신창면" 같은 지역 이름 (실패하면 기존 문구 유지)
        string fallbackPlace = locationText != null && !string.IsNullOrEmpty(locationText.text)
            ? locationText.text : "현재 위치";
        placeName = fallbackPlace;
        yield return ResolvePlaceName(latitude, longitude);
        SetText(locationText, placeName);

        // 소수점이 기기 언어에 따라 쉼표로 바뀌지 않도록 처리
        string latitudeString =
            latitude.ToString(CultureInfo.InvariantCulture);

        string longitudeString =
            longitude.ToString(CultureInfo.InvariantCulture);

        string url =
            "https://api.open-meteo.com/v1/forecast" +
            $"?latitude={latitudeString}" +
            $"&longitude={longitudeString}" +
            "&current=temperature_2m,relative_humidity_2m," +
            "apparent_temperature,weather_code,wind_speed_10m" +
            "&temperature_unit=celsius" +
            "&wind_speed_unit=ms" +
            "&timezone=auto";

        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            request.timeout = 20;

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning(
                    $"날씨 요청 실패: {request.responseCode}, {request.error}"
                );

                Fail(
                    "날씨 정보를 불러오지 못했어요.\n" +
                    "인터넷 연결을 확인하고 다시 시도해 주세요."
                );

                yield break;
            }

            WeatherResponse response;

            try
            {
                response = JsonUtility.FromJson<WeatherResponse>(
                    request.downloadHandler.text
                );
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception.Message);

                Fail("날씨 정보를 해석하지 못했어요.");
                yield break;
            }

            if (response == null ||
                response.current == null ||
                string.IsNullOrEmpty(response.current.time))
            {
                Fail("날씨 응답에 필요한 정보가 없어요.");
                yield break;
            }

            CurrentWeather weather = response.current;

            // [UI] send the values to the new weather screen (WeatherSceneUI)
            WeatherUIBridge.Publish(
                GetWeatherDescription(weather.weather_code),
                weather.temperature_2m,
                weather.apparent_temperature,
                weather.relative_humidity_2m,
                weather.wind_speed_10m,
                weather.time.Replace("T", " "),
                latitude,
                longitude,
                placeName
            );

            SetText(
                weatherText,
                $"날씨: {GetWeatherDescription(weather.weather_code)}\n" +
                $"현재 기온: {weather.temperature_2m:F1}℃\n" +
                $"체감온도: {weather.apparent_temperature:F1}℃\n" +
                $"습도: {weather.relative_humidity_2m}%\n" +
                $"풍속: 초속 {weather.wind_speed_10m:F1}미터"
            );

            SetText(
                statusText,
                $"날씨 기준 시각: {weather.time.Replace("T", " ")}"
            );
        }

        isLoading = false;
    }

    // 좌표를 한국어 지역 이름으로 바꿉니다. (OpenStreetMap Nominatim, 키 필요 없음)
    private IEnumerator ResolvePlaceName(double latitude, double longitude)
    {
        string url =
            "https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=14&addressdetails=1" +
            "&accept-language=ko" +
            "&lat=" + latitude.ToString(CultureInfo.InvariantCulture) +
            "&lon=" + longitude.ToString(CultureInfo.InvariantCulture);

        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            request.timeout = 8;
            // Nominatim 이용 규칙: 앱을 알아볼 수 있는 User-Agent 필수
            request.SetRequestHeader("User-Agent", "oSSWShare/0.1 (campus app)");

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("지역 이름 조회 실패: " + request.error);
                yield break;
            }

            try
            {
                GeoResponse geo = JsonUtility.FromJson<GeoResponse>(request.downloadHandler.text);
                string name = BuildPlaceName(geo != null ? geo.address : null);
                if (!string.IsNullOrEmpty(name)) placeName = name;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(exception.Message);
            }
        }
    }

    // 아산시 신창면 / 서울시 강남구 / 천안시 서북구 형태로 만들기
    private static string BuildPlaceName(GeoAddress a)
    {
        if (a == null) return null;

        string top = First(a.city, a.county, a.state);
        top = ShortenCity(top);

        string detail = First(a.borough, a.city_district, a.town, a.village, a.suburb, a.quarter, a.neighbourhood);

        if (string.IsNullOrEmpty(top)) return detail;
        if (string.IsNullOrEmpty(detail) || detail == top) return top;
        return top + " " + detail;
    }

    private static string First(params string[] values)
    {
        foreach (string v in values)
            if (!string.IsNullOrEmpty(v)) return v;
        return null;
    }

    // 서울특별시 → 서울시, 부산광역시 → 부산시, 세종특별자치시 → 세종시
    private static string ShortenCity(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        return name.Replace("특별자치시", "시").Replace("특별시", "시").Replace("광역시", "시");
    }

    private static string GetWeatherDescription(int code)
    {
        switch (code)
        {
            case 0:
                return "맑음";

            case 1:
                return "대체로 맑음";

            case 2:
                return "구름 조금";

            case 3:
                return "흐림";

            case 45:
            case 48:
                return "안개";

            case 51:
            case 53:
            case 55:
                return "이슬비";

            case 56:
            case 57:
                return "어는 이슬비";

            case 61:
                return "약한 비";

            case 63:
                return "비";

            case 65:
                return "강한 비";

            case 66:
            case 67:
                return "어는 비";

            case 71:
                return "약한 눈";

            case 73:
                return "눈";

            case 75:
                return "강한 눈";

            case 77:
                return "싸락눈";

            case 80:
            case 81:
            case 82:
                return "소나기";

            case 85:
            case 86:
                return "눈 소나기";

            case 95:
                return "뇌우";

            case 96:
            case 99:
                return "우박을 동반한 뇌우";

            default:
                return "확인되지 않은 날씨";
        }
    }

    private void Fail(string message)
    {
        SetText(statusText, message);
        isLoading = false;
    }

    private static void SetText(TMP_Text target, string message)
    {
        if (target != null)
        {
            target.text = message;
        }
    }

    private void StopLocationService()
    {
        if (!startedLocationService)
        {
            return;
        }

        Input.location.Stop();
        startedLocationService = false;
    }

    private void OnDestroy()
    {
        StopLocationService();
    }

    [Serializable]
    private class GeoResponse
    {
        public GeoAddress address;
    }

    [Serializable]
    private class GeoAddress
    {
        public string state;
        public string county;
        public string city;
        public string borough;
        public string city_district;
        public string town;
        public string village;
        public string suburb;
        public string quarter;
        public string neighbourhood;
    }

    [Serializable]
    private class WeatherResponse
    {
        public CurrentWeather current;
    }

    [Serializable]
    private class CurrentWeather
    {
        public string time;
        public float temperature_2m;
        public int relative_humidity_2m;
        public float apparent_temperature;
        public int weather_code;
        public float wind_speed_10m;
    }
}