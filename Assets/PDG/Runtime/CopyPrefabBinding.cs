using System;
using UnityEngine;

namespace PdgWorld
{
    // Small Resources dependency generated at publish time. Point pages contain no GameObjects.
    public sealed class CopyPrefabBinding : ScriptableObject
    {
        public GameObject prefab;
        public const string Folder = "PDGCopyBindings";
        internal static GameObject Load(string guid)
        {
            var binding = Resources.Load<CopyPrefabBinding>(Folder + "/" + guid);
            if (!binding || !binding.prefab) throw new InvalidOperationException("Missing baked CopyToPoints prefab: " + guid + ". Republish with Bake world and include its generated Resources binding.");
            return binding.prefab;
        }
        internal static void MeshPrototype(GameObject source, out Mesh mesh, out Material material)
        {
            var filter = source.GetComponent<MeshFilter>();
            var renderer = source.GetComponent<MeshRenderer>();
            mesh = filter ? filter.sharedMesh : null;
            material = renderer ? renderer.sharedMaterial : null;
            if (!mesh || !material || !renderer.enabled || !source.activeSelf || mesh.subMeshCount != 1 || renderer.sharedMaterials.Length != 1 || source.transform.childCount != 0 ||
                source.transform.localScale != Vector3.one || source.transform.localRotation != Quaternion.identity)
                throw new ArgumentException("Mesh instances only needs an active single root MeshRenderer, one submesh/material, identity rotation/scale and no children. Disable it for a complete Prefab.");
        }
    }
}
