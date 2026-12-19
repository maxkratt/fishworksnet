using UnityEditor;

namespace Fishworks.NET.Samples.QuickStart.Editor
{
    /// <summary>
    /// Inspector for <see cref="QuickStartPanel"/>: the scene objects it drives, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(QuickStartPanel))]
    public class QuickStartPanelEditor : UnityEditor.Editor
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
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_startGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_sessionGroup"));

            EditorGUILayout.LabelField("Before a Session", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_hostButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_hostSteamIdField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_pasteButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_joinButton"));

            EditorGUILayout.LabelField("During a Session", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_copySteamIdButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButtonLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_playerList"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
