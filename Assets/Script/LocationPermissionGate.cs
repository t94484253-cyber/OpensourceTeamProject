using System.Collections;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

/// <summary>
/// 위치 권한을 "한 번에 하나씩만" 요청하게 해 주는 도우미입니다.
/// 앱이 켜질 때 메인 화면(날씨)과 등교 알림이 동시에 권한 창을 띄우면
/// 안드로이드에서 서로 꼬일 수 있어서, 먼저 요청한 쪽이 끝날 때까지 다른 쪽이 기다립니다.
/// </summary>
public static class LocationPermissionGate
{
    static bool busy;

    /// <summary>위치 권한이 이미 허용돼 있는지 (에디터·안드로이드 외에서는 항상 true)</summary>
    public static bool Has()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.FineLocation) ||
               Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);
#else
        return true;
#endif
    }

    /// <summary>권한이 없으면 요청하고, 사용자가 답할 때까지 기다립니다. (최대 60초)</summary>
    public static IEnumerator Ensure()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // 다른 곳에서 권한 창을 띄우는 중이면 끝날 때까지 기다림
        while (busy) yield return null;

        if (Has()) yield break;

        busy = true;

        bool finished = false;
        PermissionCallbacks callbacks = new PermissionCallbacks();
        callbacks.PermissionGranted += _ => finished = true;
        callbacks.PermissionDenied += _ => finished = true;
        callbacks.PermissionDeniedAndDontAskAgain += _ => finished = true;

        Permission.RequestUserPermissions(
            new[] { Permission.CoarseLocation, Permission.FineLocation },
            callbacks
        );

        float until = Time.realtimeSinceStartup + 60f;
        while (!finished && Time.realtimeSinceStartup < until) yield return null;

        busy = false;
#else
        yield break;
#endif
    }
}
