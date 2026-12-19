using UnityEditor;

namespace Fishworks.NET.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="SampleTabs"/>: the tabs, then their label colours.
    /// </summary>
    [CustomEditor(typeof(SampleTabs))]
    public class SampleTabsEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_toggles"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_labels"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_labelColor"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_selectedLabelColor"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
