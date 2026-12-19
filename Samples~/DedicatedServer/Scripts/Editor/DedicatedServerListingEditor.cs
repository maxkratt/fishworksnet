using UnityEditor;

namespace Fishworks.NET.Samples.DedicatedServer.Editor
{
    /// <summary>
    /// Inspector for <see cref="DedicatedServerListing"/>: the scene objects it drives, what the server lists, then the parts of the panel.
    /// </summary>
    [CustomEditor(typeof(DedicatedServerListing))]
    public class DedicatedServerListingEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The fewest players offered.
        /// </summary>
        private const int MinimumPlayers = 1;
        /// <summary>
        /// The most players offered, the transport's own default limit.
        /// </summary>
        private const int MaximumPlayers = 250;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_steamBootstrap"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_networkManager"));

            EditorGUILayout.LabelField("Listing", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_serverName"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_mapName"));
            EditorGUILayout.IntSlider(serializedObject.FindProperty("_maximumPlayers"), MinimumPlayers, MaximumPlayers);

            EditorGUILayout.LabelField("Panel", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_statusLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_detailList"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
