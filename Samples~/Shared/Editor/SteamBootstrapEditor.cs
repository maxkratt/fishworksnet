using UnityEditor;
using UnityEngine;

namespace Fishworks.NET.Samples.Editor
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
                    DrawGameServerProperty("_gameServerPort", "Port");
                    DrawGameServerProperty("_gameServerQueryPort", "Query Port");
                    DrawGameServerProperty("_gameServerModDirectory", "Mod Directory");
                    DrawGameServerProperty("_gameServerDescription", "Description");
                    DrawGameServerProperty("_gameServerVersion", "Version");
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

        /// <summary>
        /// Draws a game server setting under a label without the "Game Server" prefix, which the toggle above it already says.
        /// </summary>
        /// <param name="propertyName">The serialized property to draw.</param>
        /// <param name="label">The label to draw it under.</param>
        private void DrawGameServerProperty(string propertyName, string label)
        {
            SerializedProperty serializedProperty = serializedObject.FindProperty(propertyName);

            EditorGUILayout.PropertyField(serializedProperty, new GUIContent(label, serializedProperty.tooltip));
        }
    }
}
