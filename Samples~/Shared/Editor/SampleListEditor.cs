using UnityEditor;

namespace Fishworks.NET.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="SampleList"/>: how the list grows, then the objects it is made of.
    /// </summary>
    [CustomEditor(typeof(SampleList))]
    public class SampleListEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Layout", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_visibleRowCount"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_isHiddenWhenEmpty"));

            EditorGUILayout.LabelField("Parts", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_headerLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_viewport"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_content"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_rowTemplate"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
