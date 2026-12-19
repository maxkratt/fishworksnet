using UnityEngine;

namespace Fishworks.NET
{
    public partial class FishworksTransport
    {
        /// <summary>
        /// True to hold Steam's simulated network conditions on, so outgoing packets are delayed, lost, reordered and duplicated as set below.
        /// </summary>
        /// <remarks>
        /// Steam keeps these values for the whole process, so the conditions apply to every Steam link in it, including links other code
        /// owns. They affect outgoing packets only, and the host's own client, which is paired in process, is unaffected. They stack with
        /// FishNet's LatencySimulator when both are on. Turning this off, or shutting the transport down, returns Steam's values to its own defaults.
        /// </remarks>
        public bool SimulatedConditionsEnabled
        {
            get => _simulatedConditionsEnabled;
            set
            {
                _simulatedConditionsEnabled = value;
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// The delay added to every outgoing packet, in milliseconds.
        /// </summary>
        public uint SimulatedLatencyMilliseconds
        {
            get => _simulatedLatencyMilliseconds;
            set
            {
                _simulatedLatencyMilliseconds = value;
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// The most extra delay added to an outgoing packet, in milliseconds.
        /// </summary>
        /// <remarks>The added delay averages half this value and never exceeds it.</remarks>
        public uint SimulatedJitterMilliseconds
        {
            get => _simulatedJitterMilliseconds;
            set
            {
                _simulatedJitterMilliseconds = value;
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// The chance that an outgoing packet is lost, from 0 to 1.
        /// </summary>
        public float SimulatedPacketLossChance
        {
            get => _simulatedPacketLossChance;
            set
            {
                _simulatedPacketLossChance = Mathf.Clamp01(value);
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// The chance that an outgoing packet is held back and sent out of order, from 0 to 1.
        /// </summary>
        /// <remarks>A held packet waits <see cref="SimulatedReorderDelayMilliseconds"/> milliseconds.</remarks>
        public float SimulatedOutOfOrderChance
        {
            get => _simulatedOutOfOrderChance;
            set
            {
                _simulatedOutOfOrderChance = Mathf.Clamp01(value);
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// The chance that an outgoing packet is sent twice, from 0 to 1.
        /// </summary>
        public float SimulatedDuplicateChance
        {
            get => _simulatedDuplicateChance;
            set
            {
                _simulatedDuplicateChance = Mathf.Clamp01(value);
                ApplySimulatedConditions();
            }
        }

        /// <summary>
        /// How long a packet held back for <see cref="SimulatedOutOfOrderChance"/> waits, in milliseconds.
        /// </summary>
        public const int SimulatedReorderDelayMilliseconds = 100;
        /// <summary>
        /// True to simulate network conditions on outgoing packets.
        /// </summary>
        /// <remarks>
        /// The conditions apply to every Steam link in the process, including links other code owns. They affect outgoing packets only,
        /// and the host's own client, which is paired in process, is unaffected. They stack with FishNet's LatencySimulator if both are on.
        /// </remarks>
        [SerializeField]
        [Tooltip("Simulate network conditions on outgoing packets. They apply to every Steam link in the process, including links other code owns, but not to the host's own client, and they stack with FishNet's LatencySimulator if both are on.")]
        private bool _simulatedConditionsEnabled;
        /// <summary>
        /// The delay added to every outgoing packet, in milliseconds.
        /// </summary>
        [SerializeField]
        [Tooltip("The delay added to every outgoing packet, in milliseconds.")]
        private uint _simulatedLatencyMilliseconds;
        /// <summary>
        /// The most extra delay added to an outgoing packet, in milliseconds.
        /// </summary>
        /// <remarks>The added delay averages half this value and never exceeds it.</remarks>
        [SerializeField]
        [Tooltip("The most extra delay added to an outgoing packet, in milliseconds. The added delay averages half this value.")]
        private uint _simulatedJitterMilliseconds;
        /// <summary>
        /// The chance that an outgoing packet is lost, from 0 to 1.
        /// </summary>
        [SerializeField]
        [Tooltip("The chance that an outgoing packet is lost, from 0 to 1.")]
        private float _simulatedPacketLossChance;
        /// <summary>
        /// The chance that an outgoing packet is held back and sent out of order, from 0 to 1.
        /// </summary>
        [SerializeField]
        [Tooltip("The chance that an outgoing packet is held back and sent out of order, from 0 to 1.")]
        private float _simulatedOutOfOrderChance;
        /// <summary>
        /// The chance that an outgoing packet is sent twice, from 0 to 1.
        /// </summary>
        [SerializeField]
        [Tooltip("The chance that an outgoing packet is sent twice, from 0 to 1.")]
        private float _simulatedDuplicateChance;

        /// <summary>
        /// Keeps the chances within range and hands an edited setting to Steam while playing.
        /// </summary>
        private void OnValidate()
        {
            _simulatedPacketLossChance = Mathf.Clamp01(_simulatedPacketLossChance);
            _simulatedOutOfOrderChance = Mathf.Clamp01(_simulatedOutOfOrderChance);
            _simulatedDuplicateChance = Mathf.Clamp01(_simulatedDuplicateChance);

            if (Application.isPlaying)
                ApplySimulatedConditions();
        }

        /// <summary>
        /// Hands the simulated network conditions to Steam, once they have changed.
        /// </summary>
        /// <remarks>Without Steamworks.NET there is no Steam to hand them to, so the call compiles away.</remarks>
        partial void ApplySimulatedConditions();
    }
}
