using UnityEditor;

namespace Fishworks.NET.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="PlayerNameTag"/>: how high above the object the name is shown, and its speaking icon.
    /// </summary>
    [CustomEditor(typeof(PlayerNameTag))]
    public class PlayerNameTagEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_height"));

            SerializedProperty speakingIconSerializedProperty = serializedObject.FindProperty("_speakingIcon");
            EditorGUILayout.PropertyField(speakingIconSerializedProperty);

            if (speakingIconSerializedProperty.objectReferenceValue != null)
            {
                using (new EditorGUI.IndentLevelScope())
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_speakingIconSize"));
            }

            serializedObject.ApplyModifiedProperties();
        }
    }
}
