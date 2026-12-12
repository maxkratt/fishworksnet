using UnityEditor;

namespace Fishworks.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="SteamBootstrap"/>: the App ID, and while playing whether Steam is up and the local SteamID.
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

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_appId"));
            serializedObject.ApplyModifiedProperties();

            if (!EditorApplication.isPlaying)
                return;

            SteamBootstrap steamBootstrap = (SteamBootstrap)target;

            EditorGUILayout.LabelField("Steam Initialized", steamBootstrap.IsSteamInitialized ? "Yes" : "No");
            EditorGUILayout.LabelField("SteamID", steamBootstrap.OwnSteamId.ToString());
        }
    }
}
