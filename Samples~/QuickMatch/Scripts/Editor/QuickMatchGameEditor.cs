using UnityEditor;

namespace Fishworks.NET.Samples.QuickMatch.Editor
{
    /// <summary>
    /// Inspector for <see cref="QuickMatchGame"/>: the scene objects it drives, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(QuickMatchGame))]
    public class QuickMatchGameEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_steamBootstrap"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_networkManager"));

            EditorGUILayout.LabelField("Panel", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_statusLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_playerList"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
