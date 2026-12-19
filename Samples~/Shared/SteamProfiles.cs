using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace Fishworks.NET.Samples
{
    /// <summary>
    /// Reads players' Steam names and small avatars, and tells when Steam sends one it did not have yet.
    /// </summary>
    /// <remarks>
    /// Steam knows friends and recently met players at once, and fetches a stranger when asked. Create one while Steam is up, and dispose it,
    /// which destroys the avatar textures.
    /// </remarks>
    public sealed class SteamProfiles : IDisposable
    {
        /// <summary>
        /// Raised when a player's name or avatar may have changed, which includes arriving for the first time.
        /// </summary>
        public event ProfileChangedHandler ProfileChanged;
        /// <summary>
        /// Handler for the <see cref="ProfileChanged"/> event.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        public delegate void ProfileChangedHandler(ulong steamId);
        /// <summary>
        /// The avatars read so far, by SteamID64.
        /// </summary>
        private readonly Dictionary<ulong, Texture2D> _avatarsBySteamId = new();
        /// <summary>
        /// The callback that reports a player's profile changing, held so it is not collected.
        /// </summary>
        private readonly Callback<PersonaStateChange_t> _personaStateChangeCallback;
        /// <summary>
        /// The bytes of one RGBA pixel.
        /// </summary>
        private const int PixelBytes = 4;

        /// <summary>
        /// Creates a new instance, listening to Steam.
        /// </summary>
        public SteamProfiles()
        {
            _personaStateChangeCallback = Callback<PersonaStateChange_t>.Create(OnPersonaStateChange);
        }

        /// <summary>
        /// Gets a player's Steam name, asking Steam to fetch it when it is not known yet.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        /// <returns>The name, or the SteamID until <see cref="ProfileChanged"/> tells that the name arrived.</returns>
        public string GetName(ulong steamId) => IsFetching(steamId) ? steamId.ToString() : SteamFriends.GetFriendPersonaName(new(steamId));

        /// <summary>
        /// Gets a player's small avatar, asking Steam to fetch it when it is not known yet.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        /// <returns>The avatar, or <see langword="null"/> when the player has none or until <see cref="ProfileChanged"/> tells that it arrived.</returns>
        public Texture2D GetAvatar(ulong steamId)
        {
            if (_avatarsBySteamId.TryGetValue(steamId, out Texture2D avatar))
                return avatar;

            if (IsFetching(steamId) || !TryReadAvatar(steamId, out avatar))
                return null;

            _avatarsBySteamId.Add(steamId, avatar);

            return avatar;
        }

        /// <summary>
        /// Stops listening to Steam and destroys the avatars.
        /// </summary>
        public void Dispose()
        {
            _personaStateChangeCallback.Dispose();

            foreach (Texture2D avatar in _avatarsBySteamId.Values)
                UnityEngine.Object.Destroy(avatar);

            _avatarsBySteamId.Clear();
        }

        /// <summary>
        /// Drops a changed avatar and passes the change on.
        /// </summary>
        /// <param name="personaStateChange">Steam's notice.</param>
        private void OnPersonaStateChange(PersonaStateChange_t personaStateChange)
        {
            ulong steamId = personaStateChange.m_ulSteamID;

            if ((personaStateChange.m_nChangeFlags & EPersonaChange.k_EPersonaChangeAvatar) != 0 && _avatarsBySteamId.Remove(steamId, out Texture2D avatar))
                UnityEngine.Object.Destroy(avatar);

            ProfileChanged?.Invoke(steamId);
        }

        /// <summary>
        /// Asks Steam for a player's name and avatar.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        /// <returns><see langword="true"/> when Steam has to fetch them, and reports back later; <see langword="false"/> when it has them.</returns>
        private static bool IsFetching(ulong steamId) => SteamFriends.RequestUserInformation(new(steamId), bRequireNameOnly: false);

        /// <summary>
        /// Copies a player's small avatar from Steam into a texture.
        /// </summary>
        /// <param name="steamId">The player's SteamID64.</param>
        /// <param name="avatar">The texture.</param>
        /// <returns><see langword="true"/> when the player has an avatar.</returns>
        private static bool TryReadAvatar(ulong steamId, out Texture2D avatar)
        {
            avatar = null;

            int imageHandle = SteamFriends.GetSmallFriendAvatar(new(steamId));

            if (!SteamUtils.GetImageSize(imageHandle, out uint width, out uint height))
                return false;

            int rowBytes = (int)width * PixelBytes;
            byte[] steamBytes = new byte[rowBytes * (int)height];

            if (!SteamUtils.GetImageRGBA(imageHandle, steamBytes, steamBytes.Length))
                return false;

            // Steam's rows run top to bottom and a texture's bottom to top, so the rows are reversed.
            byte[] textureBytes = new byte[steamBytes.Length];

            for (int i = 0; i < height; i++)
                Buffer.BlockCopy(steamBytes, i * rowBytes, textureBytes, ((int)height - 1 - i) * rowBytes, rowBytes);

            avatar = new((int)width, (int)height, TextureFormat.RGBA32, mipChain: false);
            avatar.LoadRawTextureData(textureBytes);
            avatar.Apply();

            return true;
        }
    }
}
