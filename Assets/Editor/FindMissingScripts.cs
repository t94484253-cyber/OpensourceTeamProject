using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FindMissingScripts
{
    [MenuItem("Tools/현재 씬 Missing 스크립트 찾기")]
    static void Find()
    {
        int count = 0;
        foreach (var go in Object.FindObjectsOfType<GameObject>(true))
        {
            int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            if (n > 0)
            {
                count += n;
                Debug.LogWarning("Missing " + n + "개: " + go.name, go);
            }
        }
        Debug.Log("총 " + count + "개 발견");
    }

    [MenuItem("Tools/현재 씬 Missing 스크립트 제거")]
    static void Remove()
    {
        int count = 0;
        foreach (var go in Object.FindObjectsOfType<GameObject>(true))
            count += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Debug.Log(count + "개 제거. Ctrl+S로 저장하세요.");
    }
}

