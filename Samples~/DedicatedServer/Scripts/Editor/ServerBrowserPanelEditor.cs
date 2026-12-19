using UnityEditor;

namespace Fishworks.NET.Samples.DedicatedServer.Editor
{
    /// <summary>
    /// Inspector for <see cref="ServerBrowserPanel"/>: the scene objects it drives, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(ServerBrowserPanel))]
    public class ServerBrowserPanelEditor : UnityEditor.Editor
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
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_browseGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_sessionGroup"));

            EditorGUILayout.LabelField("Browsing", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_refreshInternetButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_refreshLanButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_serverList"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_serverAddressField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_joinAddressButton"));

            EditorGUILayout.LabelField("Joined", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButton"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
