using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    [CustomEditor(typeof(SceneSopHost)), CanEditMultipleObjects]
    internal sealed class SceneSopHostInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var host = (SceneSopHost)target;
            bool single = targets.Length == 1;
            using (new EditorGUI.DisabledScope(!single || !host.graph))
                if (GUILayout.Button("Open Scene SOP Graph"))
                    SceneSopWindow.OpenForHost(host);

            if (!single || !host.graph)
                EditorGUILayout.HelpBox(single ? "Assign a Scene SOP Graph in the Graph field to open it."
                    : "Select one Scene SOP Host to open its graph.", MessageType.Info);
        }
    }
}
