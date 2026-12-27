using UnityEngine;
using UnityEngine.EventSystems;
#if FISHWORKS_SAMPLES_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// Sits on a sample's panel canvas and gives the scene's EventSystem the input module for the input handling the project uses.
    /// </summary>
    /// <remarks>
    /// The legacy module throws in a project set to the Input System only, and the Input System's module does not exist without that
    /// package, so the sample scenes ship their EventSystem without a module and this adds the one that fits.
    /// </remarks>
    [DisallowMultipleComponent]
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/Shared/README.md")]
    public class SampleCanvas : MonoBehaviour
    {
        /// <summary>
        /// Adds the input module, unless the EventSystem already has one.
        /// </summary>
        /// <remarks>This waits for <c>Start</c> because the EventSystem makes itself current as it is enabled.</remarks>
        private void Start()
        {
            EventSystem eventSystem = EventSystem.current;

            if (eventSystem == null || eventSystem.GetComponent<BaseInputModule>() != null)
                return;

#if FISHWORKS_SAMPLES_INPUT_SYSTEM
            eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
#else
            eventSystem.gameObject.AddComponent<StandaloneInputModule>();
#endif
        }
    }
}
