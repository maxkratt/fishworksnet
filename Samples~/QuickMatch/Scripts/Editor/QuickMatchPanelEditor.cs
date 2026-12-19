using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Fishworks.NET.Samples.QuickMatch.Editor
{
    /// <summary>
    /// Inspector for <see cref="QuickMatchPanel"/>: its settings, the parts of the panel, and a button that adds the sample's scenes to the
    /// build while they are missing from it.
    /// </summary>
    [CustomEditor(typeof(QuickMatchPanel))]
    public class QuickMatchPanelEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The paths of the sample's scenes that the build leaves out, the menu first.
        /// </summary>
        private readonly List<string> _missingScenePaths = new();
        /// <summary>
        /// The fewest players that make a match.
        /// </summary>
        private const int MinimumPlayerCount = 2;
        /// <summary>
        /// The most players the slider offers.
        /// </summary>
        private const int MaximumPlayerCount = 16;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.LabelField("Match", EditorStyles.boldLabel);
            EditorGUILayout.IntSlider(serializedObject.FindProperty("_playerCount"), MinimumPlayerCount, MaximumPlayerCount);

            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_steamBootstrap"));

            EditorGUILayout.LabelField("Panel", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_statusLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_playerCountLabel"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_findMatchButton"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_cancelButton"));
            serializedObject.ApplyModifiedProperties();

            if (_missingScenePaths.Count == 0)
                return;

            EditorGUILayout.HelpBox("Quick Match loads its two scenes by name, and importing a sample does not add them to the build.", MessageType.Warning);

            if (GUILayout.Button("Add both scenes to the build"))
                AddMissingScenes();
        }

        /// <summary>
        /// Looks for missing scenes, and again whenever the build's scene list changes.
        /// </summary>
        private void OnEnable()
        {
            EditorBuildSettings.sceneListChanged += FindMissingScenes;
            FindMissingScenes();
        }

        /// <summary>
        /// Stops listening to the build's scene list.
        /// </summary>
        private void OnDisable() => EditorBuildSettings.sceneListChanged -= FindMissingScenes;

        /// <summary>
        /// Lists the sample's scenes that the build leaves out.
        /// </summary>
        private void FindMissingScenes()
        {
            _missingScenePaths.Clear();
            AddIfMissing(QuickMatchSession.MenuSceneName);
            AddIfMissing(QuickMatchSession.GameSceneName);
            Repaint();
        }

        /// <summary>
        /// Lists a scene if the build leaves it out.
        /// </summary>
        /// <param name="sceneName">The scene's name.</param>
        private void AddIfMissing(string sceneName)
        {
            foreach (string sceneGuid in AssetDatabase.FindAssets($"{sceneName} t:Scene"))
            {
                string scenePath = AssetDatabase.GUIDToAssetPath(sceneGuid);

                // The search also returns names that only contain this one.
                if (Path.GetFileNameWithoutExtension(scenePath) == sceneName && !IsSceneInBuild(scenePath))
                    _missingScenePaths.Add(scenePath);
            }
        }

        /// <summary>
        /// Adds the missing scenes to the end of the build's list, enabling any that is there but disabled.
        /// </summary>
        private void AddMissingScenes()
        {
            List<EditorBuildSettingsScene> buildScenes = new();

            foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
            {
                if (!_missingScenePaths.Contains(buildScene.path))
                    buildScenes.Add(buildScene);
            }

            foreach (string scenePath in _missingScenePaths)
                buildScenes.Add(new(scenePath, enabled: true));

            EditorBuildSettings.scenes = buildScenes.ToArray();
        }

        /// <summary>
        /// Says whether the build has a scene, enabled.
        /// </summary>
        /// <param name="scenePath">The scene's path.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        private static bool IsSceneInBuild(string scenePath)
        {
            foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
            {
                if (buildScene.path == scenePath && buildScene.enabled)
                    return true;
            }

            return false;
        }
    }
}
