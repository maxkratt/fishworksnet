using UnityEditor;

namespace Fishworks.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="PlayerNameTag"/>: how high above the object the name is shown.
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
            serializedObject.ApplyModifiedProperties();
        }
    }
}
