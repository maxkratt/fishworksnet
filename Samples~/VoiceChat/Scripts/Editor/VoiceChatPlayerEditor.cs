using UnityEditor;

namespace Fishworks.NET.Samples.VoiceChat.Editor
{
    /// <summary>
    /// Inspector for <see cref="VoiceChatPlayer"/>: where the voice plays, and what shows that the player is talking.
    /// </summary>
    [CustomEditor(typeof(VoiceChatPlayer))]
    public class VoiceChatPlayerEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_audioSource"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_bodyRenderer"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_playerNameTag"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
