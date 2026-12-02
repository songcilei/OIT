using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow
    {
        static bool IsPrefabPath(string path) => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
        static bool IsPrefabFile(Object obj) => obj is GameObject && EditorUtility.IsPersistent(obj) && IsPrefabPath(AssetDatabase.GetAssetPath(obj));
        static bool IsProjectFolder(Object obj)
        {
            if (!(obj is DefaultAsset)) return false;
            string path = AssetDatabase.GetAssetPath(obj);
            return (path == "Assets" || path.StartsWith("Assets/", StringComparison.Ordinal)) && AssetDatabase.IsValidFolder(path);
        }

        string prefabPageOwner;
        int prefabPage;
        const int PageSize = 12;
        void DrawPrefabSet(SerializedProperty list, string id)
        {
            if (id != prefabPageOwner) { prefabPageOwner = id; prefabPage = 0; }
            int pages = Mathf.Max(1, (list.arraySize + PageSize - 1) / PageSize);
            prefabPage = Mathf.Clamp(prefabPage, 0, pages - 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"Prefabs ({list.arraySize})", EditorStyles.boldLabel);
                if (pages > 1)
                {
                    using (new EditorGUI.DisabledScope(prefabPage == 0))
                        if (GUILayout.Button("<", GUILayout.Width(22))) prefabPage--;
                    GUILayout.Label($"{prefabPage + 1}/{pages}");
                    using (new EditorGUI.DisabledScope(prefabPage + 1 == pages))
                        if (GUILayout.Button(">", GUILayout.Width(22))) prefabPage++;
                }
            }
            if (list.arraySize == 0) EditorGUILayout.HelpBox("Add prefab entries, or drop a Project folder onto the canvas to create a populated GetAssets.", MessageType.Info);
            if (list.arraySize > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Prefab", EditorStyles.miniLabel);
                    GUILayout.Label("Weight", EditorStyles.miniLabel, GUILayout.Width(54));
                    GUILayout.Space(26);
                }
            for (int i = prefabPage * PageSize; i < Mathf.Min(list.arraySize, (prefabPage + 1) * PageSize); i++)
            {
                var row = list.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var asset = row.FindPropertyRelative("prefab");
                    var next = EditorGUILayout.ObjectField(asset.objectReferenceValue, typeof(GameObject), false);
                    if (next != asset.objectReferenceValue && (!next || IsPrefabFile(next))) asset.objectReferenceValue = next;
                    var weight = row.FindPropertyRelative("weight");
                    EditorGUILayout.PropertyField(weight, GUIContent.none, GUILayout.Width(54));
                    if (GUILayout.Button("−", GUILayout.Width(22))) { list.DeleteArrayElementAtIndex(i); break; }
                }
            }
            if (GUILayout.Button("Add Prefab / Weight"))
            {
                int i = list.arraySize++;
                var row = list.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("prefab").objectReferenceValue = null;
                row.FindPropertyRelative("weight").floatValue = 1;
                prefabPage = i / PageSize;
            }
        }
    }
}
