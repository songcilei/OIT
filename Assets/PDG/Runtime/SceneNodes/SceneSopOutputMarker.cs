using UnityEngine;

namespace PdgWorld.Sop
{
    // Temporary SOP outputs must not become live inputs when the bound source is an ancestor.
    [AddComponentMenu("")]
    internal sealed class SceneSopOutputMarker : MonoBehaviour { }
}
