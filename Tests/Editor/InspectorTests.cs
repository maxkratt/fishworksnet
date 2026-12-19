using System;
using System.Collections;
using Fishworks.NET.Editing;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers the Fishworks.NET inspectors.
    /// </summary>
    public class InspectorTests
    {
        /// <summary>
        /// The object carrying the inspected component.
        /// </summary>
        private GameObject _gameObject;
        /// <summary>
        /// The inspector under test, or <see langword="null"/> when the case has none.
        /// </summary>
        private UnityEditor.Editor _inspector;
        /// <summary>
        /// The window an inspector is drawn in, or <see langword="null"/> when the case draws none.
        /// </summary>
        private InspectorWindow _inspectorWindow;
        /// <summary>
        /// The most editor updates a window is given to draw itself.
        /// </summary>
        private const int MaximumDrawUpdates = 100;

        /// <summary>
        /// Creates the object.
        /// </summary>
        [SetUp]
        public void SetUp() => _gameObject = new(nameof(InspectorTests));

        /// <summary>
        /// Closes the window and destroys the object.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_inspectorWindow != null)
                _inspectorWindow.Close();

            if (_inspector != null)
                UnityEngine.Object.DestroyImmediate(_inspector);

            UnityEngine.Object.DestroyImmediate(_gameObject);
        }

        /// <summary>
        /// The transport's inspector draws under every addressing, since each shows a different set of settings.
        /// </summary>
        /// <param name="fishworksAddressing">The addressing.</param>
        /// <returns>The coroutine driving the case.</returns>
        /// <remarks>An exception while drawing is logged, which fails the case, so a field renamed on the transport alone shows up here.</remarks>
        [UnityTest]
        public IEnumerator TransportInspector_Draws([Values] FishworksAddressing fishworksAddressing)
        {
            FishworksTransport transport = _gameObject.AddComponent<FishworksTransport>();
            transport.Addressing = fishworksAddressing;
            transport.SimulatedConditionsEnabled = true;

            yield return Draw(transport, typeof(FishworksTransportEditor));
        }

        /// <summary>
        /// The ticket authenticator's inspector draws.
        /// </summary>
        /// <returns>The coroutine driving the case.</returns>
        [UnityTest]
        public IEnumerator AuthenticatorInspector_Draws()
        {
            yield return Draw(_gameObject.AddComponent<SteamTicketAuthenticator>(), typeof(SteamTicketAuthenticatorEditor));
        }

        /// <summary>
        /// A byte count reads in the largest whole unit.
        /// </summary>
        /// <param name="bytes">The count.</param>
        /// <returns>The text.</returns>
        [TestCase(512L, ExpectedResult = "512 B")]
        [TestCase(256L * 1024L, ExpectedResult = "256 KiB")]
        [TestCase(1536L * 1024L, ExpectedResult = "1536 KiB")]
        [TestCase(4L * 1024L * 1024L, ExpectedResult = "4 MiB")]
        public string FormatBytes_UsesTheLargestWholeUnit(long bytes) => FishworksTransportEditor.FormatBytes(bytes);

        /// <summary>
        /// A zero timeout reads as Steam's own.
        /// </summary>
        /// <param name="seconds">The timeout.</param>
        /// <returns>The text.</returns>
        [TestCase(15, ExpectedResult = "15 s")]
        [TestCase(0, ExpectedResult = "10 s")]
        public string FormatSeconds_ReadsZeroAsSteamsDefault(int seconds) => FishworksTransportEditor.FormatSeconds(seconds);

        /// <summary>
        /// Draws a component's inspector in a window of its own.
        /// </summary>
        /// <param name="component">The component.</param>
        /// <param name="expectedInspectorType">The inspector Unity has to pick for it.</param>
        /// <returns>The coroutine driving the draw.</returns>
        private IEnumerator Draw(Component component, Type expectedInspectorType)
        {
            _inspector = UnityEditor.Editor.CreateEditor(component);

            Assert.That(_inspector, Is.TypeOf(expectedInspectorType));

            if (Application.isBatchMode)
                Assert.Ignore("The editor draws no windows in batch mode.");

            _inspectorWindow = ScriptableObject.CreateInstance<InspectorWindow>();
            _inspectorWindow.Inspector = _inspector;
            _inspectorWindow.Show();

            for (int i = 0; i < MaximumDrawUpdates && !_inspectorWindow.IsDrawn; i++)
            {
                _inspectorWindow.Repaint();

                yield return null;
            }

            Assert.That(_inspectorWindow.IsDrawn, Is.True, "The inspector never finished a repaint.");
        }

        /// <summary>
        /// A window holding one inspector.
        /// </summary>
        private sealed class InspectorWindow : EditorWindow
        {
            /// <summary>
            /// The inspector drawn.
            /// </summary>
            public UnityEditor.Editor Inspector;
            /// <summary>
            /// True once the inspector has finished a repaint.
            /// </summary>
            public bool IsDrawn { get; private set; }

            /// <summary>
            /// Draws the inspector.
            /// </summary>
            private void OnGUI()
            {
                Inspector.OnInspectorGUI();

                if (Event.current.type is EventType.Repaint)
                    IsDrawn = true;
            }
        }
    }
}
