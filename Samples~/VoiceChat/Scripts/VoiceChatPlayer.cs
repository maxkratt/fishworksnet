using System;
using FishNet.Object;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
#if FISHWORKS_SAMPLES_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Fishworks.NET.Samples.VoiceChat
{
    /// <summary>
    /// One player's voice. The peer that owns it records through Steam while V is held and sends each compressed chunk to the server, which
    /// relays it to every other player. They decompress it and play it on this object's <see cref="AudioSource"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Voice goes unreliable: a lost chunk is a short gap, while a resent one would arrive too late to play. The capsule lights up and its
    /// name tag shows a speaking icon while its player talks.
    /// </para>
    /// <para>
    /// The key is read from the Input System when the package is installed, otherwise from the legacy Input Manager.
    /// </para>
    /// </remarks>
    [HelpURL("https://github.com/maxkratt/fishworksnet/blob/master/Samples~/VoiceChat/README.md")]
    public class VoiceChatPlayer : NetworkBehaviour
    {
        /// <summary>
        /// The source received voice plays on.
        /// </summary>
        [SerializeField]
        [Tooltip("The source received voice plays on. Raise its spatial blend for positional voice.")]
        private AudioSource _audioSource;
        /// <summary>
        /// The renderer lit while the player talks.
        /// </summary>
        [SerializeField]
        [Tooltip("The renderer lit while the player talks.")]
        private Renderer _bodyRenderer;
        /// <summary>
        /// The name tag that shows the speaking icon.
        /// </summary>
        [SerializeField]
        [Tooltip("The name tag that shows the speaking icon.")]
        private PlayerNameTag _playerNameTag;
        /// <summary>
        /// The voice Steam recorded, read into the same buffer each frame. Only the owner's peer has one.
        /// </summary>
        private byte[] _recordedVoice;
        /// <summary>
        /// A received chunk, copied to the start of a buffer, which is where Steam reads it from.
        /// </summary>
        private byte[] _receivedVoice;
        /// <summary>
        /// A chunk Steam decompressed, as 16 bit samples.
        /// </summary>
        private byte[] _decompressedVoice;
        /// <summary>
        /// Guards the ring, which the main thread writes and the audio thread reads.
        /// </summary>
        private readonly object _ringLock = new();
        /// <summary>
        /// A ring holding one second of samples waiting to be played.
        /// </summary>
        private float[] _ring;
        /// <summary>
        /// Where the next sample is written in <see cref="_ring"/>.
        /// </summary>
        private int _ringWriteIndex;
        /// <summary>
        /// Where the next sample is read from in <see cref="_ring"/>.
        /// </summary>
        private int _ringReadIndex;
        /// <summary>
        /// The samples waiting in <see cref="_ring"/>.
        /// </summary>
        private int _bufferedSampleCount;
        /// <summary>
        /// True while playback waits for enough samples to start.
        /// </summary>
        private bool _isPrebuffering = true;
        /// <summary>
        /// The rate voice is decompressed and played at, in samples per second.
        /// </summary>
        private uint _sampleRate;
        /// <summary>
        /// The streamed clip that plays the ring, made with the first chunk received.
        /// </summary>
        private AudioClip _voiceClip;
        /// <summary>
        /// This capsule's own copy of its material, so lighting it leaves the shared one alone.
        /// </summary>
        private Material _bodyMaterial;
        /// <summary>
        /// The capsule's colour while its player is silent.
        /// </summary>
        private Color _silentColor;
        /// <summary>
        /// True while Steam records for this player.
        /// </summary>
        private bool _isRecording;
        /// <summary>
        /// When voice was last sent or received, in seconds of unscaled time.
        /// </summary>
        private float _lastVoiceTime = float.NegativeInfinity;
        /// <summary>
        /// True while the capsule shows that its player is talking.
        /// </summary>
        private bool _isTalkingShown;
        /// <summary>
        /// The most recorded voice read at once, in bytes, as Steam recommends.
        /// </summary>
        private const int RecordedVoiceBytes = 8 * 1024;
        /// <summary>
        /// How long the capsule stays lit after the last voice, in seconds.
        /// </summary>
        private const float TalkingHoldSeconds = 0.25f;
        /// <summary>
        /// How much voice is gathered before playback starts, and again after it runs dry, in seconds.
        /// </summary>
        private const float PrebufferSeconds = 0.1f;

        /// <summary>
        /// Gives the capsule a material of its own.
        /// </summary>
        public override void OnStartClient()
        {
            base.OnStartClient();

            if (_bodyMaterial != null)
                return;

            _bodyMaterial = _bodyRenderer.material;
            _silentColor = _bodyMaterial.color;
        }

        /// <summary>
        /// Stops recording and drops the voice still waiting, so a pooled capsule starts its next life silent.
        /// </summary>
        public override void OnStopClient()
        {
            base.OnStopClient();

            SetRecording(false);
            _lastVoiceTime = float.NegativeInfinity;
            ShowTalking(false);

            lock (_ringLock)
            {
                _bufferedSampleCount = 0;
                _ringReadIndex = _ringWriteIndex;
                _isPrebuffering = true;
            }
        }

        /// <summary>
        /// Stops recording, and destroys the clip and the material.
        /// </summary>
        private void OnDestroy()
        {
            SetRecording(false);

            if (_voiceClip != null)
                Destroy(_voiceClip);

            if (_bodyMaterial != null)
                Destroy(_bodyMaterial);
        }

        /// <summary>
        /// Records while the owner holds the key, and shows whether the player is talking.
        /// </summary>
        /// <remarks>Steam has no callback for recorded voice, so it is asked every frame.</remarks>
        private void Update()
        {
            if (IsOwner && SteamBootstrap.IsSteamAvailable())
            {
                SetRecording(IsTalkKeyHeld());
                SendRecordedVoice();
            }

            ShowTalking(Time.unscaledTime - _lastVoiceTime < TalkingHoldSeconds);
        }

        /// <summary>
        /// Starts or stops Steam's recording.
        /// </summary>
        /// <param name="isRecording">Whether to record.</param>
        /// <remarks>
        /// Telling Steam that the player speaks in game mutes their microphone in Steam's own voice chat for as long, so friends there do
        /// not hear them twice. Steam is left alone once it has shut down.
        /// </remarks>
        private void SetRecording(bool isRecording)
        {
            if (isRecording == _isRecording)
                return;

            _isRecording = isRecording;

            if (!SteamBootstrap.IsSteamAvailable())
                return;

            if (isRecording)
                SteamUser.StartVoiceRecording();
            else
                SteamUser.StopVoiceRecording();

            SteamFriends.SetInGameVoiceSpeaking(SteamUser.GetSteamID(), isRecording);
        }

        /// <summary>
        /// Sends the voice Steam has recorded since the last frame.
        /// </summary>
        /// <remarks>Steam goes on recording for a moment after it is told to stop, so this runs whether or not the key is held.</remarks>
        private void SendRecordedVoice()
        {
            _recordedVoice ??= new byte[RecordedVoiceBytes];

            if (SteamUser.GetVoice(bWantCompressed: true, _recordedVoice, (uint)_recordedVoice.Length, out uint recordedByteCount) is not EVoiceResult.k_EVoiceResultOK || recordedByteCount == 0)
                return;

            // FishNet writes the call as it is made, so the buffer is free again once it returns.
            ServerRelayVoice(new(_recordedVoice, 0, (int)recordedByteCount));
            _lastVoiceTime = Time.unscaledTime;
        }

        /// <summary>
        /// Relays the owner's voice to the other players.
        /// </summary>
        /// <param name="compressedVoice">The compressed voice.</param>
        /// <param name="channel">The channel it is sent on.</param>
        [ServerRpc]
        private void ServerRelayVoice(ArraySegment<byte> compressedVoice, Channel channel = Channel.Unreliable) => ObserversPlayVoice(compressedVoice);

        /// <summary>
        /// Plays the owner's voice on every peer but the owner's, so nobody hears themselves.
        /// </summary>
        /// <param name="compressedVoice">The compressed voice, in FishNet's buffer and valid only during this call.</param>
        /// <param name="channel">The channel it is sent on.</param>
        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversPlayVoice(ArraySegment<byte> compressedVoice, Channel channel = Channel.Unreliable)
        {
            if (compressedVoice.Count == 0 || !SteamBootstrap.IsSteamAvailable())
                return;

            if (_voiceClip == null)
                StartPlayback();

            if (_receivedVoice is null || _receivedVoice.Length < compressedVoice.Count)
                _receivedVoice = new byte[Mathf.Max(RecordedVoiceBytes, compressedVoice.Count)];

            Buffer.BlockCopy(compressedVoice.Array, compressedVoice.Offset, _receivedVoice, 0, compressedVoice.Count);
            EVoiceResult voiceResult = SteamUser.DecompressVoice(_receivedVoice, (uint)compressedVoice.Count, _decompressedVoice, (uint)_decompressedVoice.Length, out uint decompressedByteCount, _sampleRate);

            if (voiceResult is not EVoiceResult.k_EVoiceResultOK)
            {
                Debug.LogWarning($"[{nameof(VoiceChatPlayer)}] could not decompress [{compressedVoice.Count}] bytes of voice: [{voiceResult}].");

                return;
            }

            QueueSamples((int)decompressedByteCount);
            _lastVoiceTime = Time.unscaledTime;
        }

        /// <summary>
        /// Makes the ring and the clip that plays it, at the sample rate Steam decompresses voice to with the least work.
        /// </summary>
        private void StartPlayback()
        {
            _sampleRate = SteamUser.GetVoiceOptimalSampleRate();
            int samplesPerSecond = (int)_sampleRate;

            _decompressedVoice = new byte[samplesPerSecond * sizeof(short)];
            _ring = new float[samplesPerSecond];

            _voiceClip = AudioClip.Create($"{name} Voice", samplesPerSecond, channels: 1, samplesPerSecond, stream: true, OnAudioRead);
            _audioSource.clip = _voiceClip;
            _audioSource.loop = true;
            _audioSource.Play();
        }

        /// <summary>
        /// Adds the decompressed chunk to the ring, dropping what does not fit.
        /// </summary>
        /// <param name="byteCount">The bytes of <see cref="_decompressedVoice"/> that the chunk fills.</param>
        private void QueueSamples(int byteCount)
        {
            int prebufferSampleCount = (int)(_sampleRate * PrebufferSeconds);

            lock (_ringLock)
            {
                for (int i = 0; i + 1 < byteCount && _bufferedSampleCount < _ring.Length; i += sizeof(short))
                {
                    short sample = (short)(_decompressedVoice[i] | (_decompressedVoice[i + 1] << 8));
                    _ring[_ringWriteIndex] = sample / 32768f;
                    _ringWriteIndex = (_ringWriteIndex + 1) % _ring.Length;
                    _bufferedSampleCount++;
                }

                if (_bufferedSampleCount >= prebufferSampleCount)
                    _isPrebuffering = false;
            }
        }

        /// <summary>
        /// Fills the clip's next block from the ring, on Unity's audio thread, with silence while the ring gathers voice.
        /// </summary>
        /// <param name="data">The block to fill.</param>
        private void OnAudioRead(float[] data)
        {
            lock (_ringLock)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    if (_bufferedSampleCount == 0)
                        _isPrebuffering = true;

                    if (_isPrebuffering)
                    {
                        data[i] = 0f;

                        continue;
                    }

                    data[i] = _ring[_ringReadIndex];
                    _ringReadIndex = (_ringReadIndex + 1) % _ring.Length;
                    _bufferedSampleCount--;
                }
            }
        }

        /// <summary>
        /// Lights the capsule and shows the speaking icon, or puts both back.
        /// </summary>
        /// <param name="isTalking">Whether the player is talking.</param>
        private void ShowTalking(bool isTalking)
        {
            if (isTalking == _isTalkingShown)
                return;

            _isTalkingShown = isTalking;
            _bodyMaterial.color = isTalking ? Color.green : _silentColor;
            _playerNameTag.IsSpeaking = isTalking;
        }

        /// <summary>
        /// Reads whether V is held this frame.
        /// </summary>
        /// <returns><see langword="true"/> while it is held.</returns>
        private static bool IsTalkKeyHeld()
        {
#if FISHWORKS_SAMPLES_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;

            return keyboard is not null && keyboard.vKey.isPressed;
#else
            return Input.GetKey(KeyCode.V);
#endif
        }
    }
}
