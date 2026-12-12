using UnityEditor;

namespace Fishworks.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="SteamBootstrap"/>: the user's App ID or the game server's settings, and while playing whether Steam is up and the SteamID.
    /// </summary>
    [CustomEditor(typeof(SteamBootstrap))]
    public class SteamBootstrapEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            SerializedProperty gameServerEnabledSerializedProperty = serializedObject.FindProperty("_gameServerEnabled");
            EditorGUILayout.PropertyField(gameServerEnabledSerializedProperty);

            using (new EditorGUI.IndentLevelScope())
            {
                if (gameServerEnabledSerializedProperty.boolValue)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameServerPort"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameServerQueryPort"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameServerModDirectory"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameServerDescription"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameServerVersion"));
                }
                else
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("_appId"));
                }
            }

            serializedObject.ApplyModifiedProperties();

            if (!EditorApplication.isPlaying)
                return;

            SteamBootstrap steamBootstrap = (SteamBootstrap)target;

            EditorGUILayout.LabelField("Steam Initialized", steamBootstrap.IsSteamInitialized ? "Yes" : "No");
            EditorGUILayout.LabelField("SteamID", steamBootstrap.OwnSteamId.ToString());
        }
    }
}
