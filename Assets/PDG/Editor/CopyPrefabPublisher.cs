using System;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    internal static class CopyPrefabPublisher
    {
        // GUID-named references survive asset moves. Different published worlds cannot overwrite each other's binding.
        internal static void Publish(GameObject prefab, string guid)
        {
            if (!prefab || !Guid.TryParseExact(guid,"N",out _) || AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)) != guid)
                throw new ArgumentException("CopyToPoints: reassign the Prefab using its node's asset picker before baking.");
            const string folder = "Assets/Resources/" + CopyPrefabBinding.Folder;
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets","Resources");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Resources",CopyPrefabBinding.Folder);
            var path = folder + "/" + guid + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<CopyPrefabBinding>(path);
            if (existing && existing.prefab == prefab) return;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Occupied prefab binding path: " + path);
            var asset = ScriptableObject.CreateInstance<CopyPrefabBinding>(); asset.prefab = prefab;
            AssetDatabase.CreateAsset(asset,path); AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
