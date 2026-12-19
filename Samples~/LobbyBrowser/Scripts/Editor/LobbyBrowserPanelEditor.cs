using UnityEditor;

namespace Fishworks.NET.Samples.LobbyBrowser.Editor
{
    /// <summary>
    /// Inspector for <see cref="LobbyBrowserPanel"/>: the scene objects it drives, the lobby and search sizes, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(LobbyBrowserPanel))]
    public class LobbyBrowserPanelEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The fewest members offered: the host and one player.
        /// </summary>
        private const int MinimumLobbyMembers = 2;
        /// <summary>
        /// The most members Steam lets a lobby hold.
        /// </summary>
        private const int MaximumLobbyMembers = 250;
        /// <summary>
        /// The fewest search results offered.
        /// </summary>
        private const int MinimumSearchResults = 1;
        /// <summary>
        /// The most search results offered.
        /// </summary>
        private const int MaximumSearchResults = 50;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_steamBootstrap"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_networkManager"));

            EditorGUILayout.LabelField("Lobbies", EditorStyles.boldLabel);
            EditorGUILayout.IntSlider(serializedObject.FindProperty("_maximumLobbyMembers"), MinimumLobbyMembers, MaximumLobbyMembers);
            EditorGUILayout.IntSlider(serializedObject.FindProperty("_maximumSearchResults"), MinimumSearchResults, MaximumSearchResults);

            EditorGUILayout.LabelField("Panel", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_statusLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_browseGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyGroup"));

            EditorGUILayout.LabelField("Before a Lobby", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyNameField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_hostButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_distanceTabs"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_searchButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyList"));

            EditorGUILayout.LabelField("In a Lobby", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButton"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
