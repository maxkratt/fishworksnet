using UnityEditor;

namespace Fishworks.NET.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="SampleListRow"/>: the avatar, the texts and the buttons.
    /// </summary>
    [CustomEditor(typeof(SampleListRow))]
    public class SampleListRowEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_avatar"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_emptyAvatarColor"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_labels"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_badge"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_button"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_buttonLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_moreButtons"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_moreButtonLabels"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
