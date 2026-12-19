using UnityEditor;

namespace Fishworks.NET.Samples.Lobbies.Editor
{
    /// <summary>
    /// Inspector for <see cref="LobbiesPanel"/>: the scene objects it drives, the lobby's size, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(LobbiesPanel))]
    public class LobbiesPanelEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The fewest members offered: the host and one player.
        /// </summary>
        private const int MinimumLobbyMembers = 2;
        /// <summary>
        /// The most members Steam lets a lobby hold.
        /// </summary>
        private const int MaximumLobbyMembers = 250;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_steamBootstrap"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_networkManager"));

            EditorGUILayout.LabelField("Lobby", EditorStyles.boldLabel);
            EditorGUILayout.IntSlider(serializedObject.FindProperty("_maximumLobbyMembers"), MinimumLobbyMembers, MaximumLobbyMembers);

            EditorGUILayout.LabelField("Panel", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_statusLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_startGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyGroup"));

            EditorGUILayout.LabelField("Before a Lobby", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyTypeTabs"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_hostButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_refreshFriendsButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_friendList"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyIdField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_joinLobbyButton"));

            EditorGUILayout.LabelField("In a Lobby", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyDetailsGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_copyLobbyIdButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_inviteFriendsButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyDataEditGroup"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_gameModeField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_mapField"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_applyLobbyDataButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_lobbyDataLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_memberList"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_leaveButton"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
