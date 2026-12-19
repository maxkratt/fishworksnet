// Matches Steamworks.NET's own platform check, so this compiles out wherever Steamworks.NET does, and not only when it is missing.
#if FISHWORKS_STEAMWORKS && !DISABLESTEAMWORKS && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define FISHWORKS_STEAMWORKS_ENABLED
#endif
using System;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.Compilation;

namespace Fishworks.NET.Editing
{
    /// <summary>
    /// Reports whether Steamworks.NET is installed and whether Fishworks.NET's Steam support is compiled in, so the inspectors can tell a
    /// missing package from one that is compiled out.
    /// </summary>
    /// <remarks>
    /// Everything here is read from compiler defines, the Package Manager's list or the editor session's state, so the class holds no
    /// state of its own and compiles with Steamworks.NET absent.
    /// </remarks>
    internal static class SteamworksDetector
    {
        /// <summary>
        /// True when the compiler saw the Steamworks.NET package, whether or not its code is compiled in.
        /// </summary>
        public static bool IsInstalled
        {
            get
            {
#if FISHWORKS_STEAMWORKS
                return true;
#else
                return false;
#endif
            }
        }
        /// <summary>
        /// True when Fishworks.NET's Steam support is compiled in: the package is installed, <c>DISABLESTEAMWORKS</c> is not defined and the
        /// build target is one Steamworks.NET supports.
        /// </summary>
        public static bool IsEnabled
        {
            get
            {
#if FISHWORKS_STEAMWORKS_ENABLED
                return true;
#else
                return false;
#endif
            }
        }
        /// <summary>
        /// True when <c>DISABLESTEAMWORKS</c> is defined, which compiles Steamworks.NET and Fishworks.NET's Steam support out.
        /// </summary>
        public static bool IsDisabledByDefine
        {
            get
            {
#if DISABLESTEAMWORKS
                return true;
#else
                return false;
#endif
            }
        }
        /// <summary>
        /// True when the active build target is one Steamworks.NET compiles for.
        /// </summary>
        public static bool IsBuildTargetSupported
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || UNITY_ANDROID || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX
                return true;
#else
                return false;
#endif
            }
        }
        /// <summary>
        /// The Package Manager name of Steamworks.NET.
        /// </summary>
        public const string PackageName = "com.rlabrecque.steamworks.net";
        /// <summary>
        /// The git URL the Package Manager adds Steamworks.NET from, pinned to the newest version Fishworks.NET supports.
        /// </summary>
        public const string PackageUrl = "https://github.com/rlabrecque/Steamworks.NET.git?path=/com.rlabrecque.steamworks.net#2025.165.0";
        /// <summary>
        /// The Steamworks.NET project page, which holds the package's folder for projects that cannot add git packages.
        /// </summary>
        public const string RepositoryUrl = "https://github.com/rlabrecque/Steamworks.NET";
        /// <summary>
        /// The page Git is downloaded from.
        /// </summary>
        public const string GitDownloadUrl = "https://git-scm.com/downloads";
        /// <summary>
        /// The session key recording that a request to add Steamworks.NET was made and has not failed, so no second one starts before the recompile.
        /// </summary>
        public const string AddRequestedSessionKey = "Fishworks.NET.AddRequested";
        /// <summary>
        /// The session key recording that Git was looked for this editor session.
        /// </summary>
        private const string GitCheckedSessionKey = "Fishworks.NET.GitChecked";
        /// <summary>
        /// The session key recording whether Git was found.
        /// </summary>
        private const string GitFoundSessionKey = "Fishworks.NET.GitFound";
        /// <summary>
        /// How long the Git check waits for <c>git --version</c> to answer, in milliseconds.
        /// </summary>
        private const int GitCheckTimeoutMilliseconds = 3000;

        /// <summary>
        /// Reads the installed Steamworks.NET version from the Package Manager.
        /// </summary>
        /// <param name="version">The version, such as <c>2025.164.1</c>, or an empty string when the package is not registered.</param>
        /// <returns><see langword="true"/> when the package is registered.</returns>
        /// <remarks>
        /// The package is found by name rather than by one of its types, since <c>DISABLESTEAMWORKS</c> compiles those types out while the
        /// package stays. The Package Manager's list can still name the package around a removal, so pair this with <see cref="IsInstalled"/>.
        /// </remarks>
        public static bool TryGetInstalledVersion(out string version)
        {
            foreach (UnityEditor.PackageManager.PackageInfo packageInfo in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                if (packageInfo.name != PackageName)
                    continue;

                version = packageInfo.version;

                return true;
            }

            version = string.Empty;

            return false;
        }

        /// <summary>
        /// Looks for a copy of Steamworks.NET that was put under <c>Assets</c> instead of added as a package.
        /// </summary>
        /// <param name="assemblyDefinitionPath">The project path of the copy's assembly definition, or an empty string when there is no copy.</param>
        /// <returns><see langword="true"/> when a copy was found.</returns>
        /// <remarks>
        /// Unity sets version defines for packages only, so such a copy leaves <see cref="IsInstalled"/> false, and it has to go before the
        /// package is added because the two declare the same assembly.
        /// </remarks>
        public static bool TryGetAssetsCopy(out string assemblyDefinitionPath)
        {
            assemblyDefinitionPath = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(PackageName) ?? string.Empty;

            if (assemblyDefinitionPath.StartsWith("Assets/", StringComparison.Ordinal))
                return true;

            assemblyDefinitionPath = string.Empty;

            return false;
        }

        /// <summary>
        /// Checks whether <c>git</c> runs from this editor's path, which is the Git the Package Manager uses.
        /// </summary>
        /// <returns><see langword="true"/> when <c>git --version</c> ran and succeeded.</returns>
        /// <remarks>Git is run once per editor session, and the answer is kept in the session's state for every later call.</remarks>
        public static bool IsGitFound()
        {
            if (SessionState.GetBool(GitCheckedSessionKey, defaultValue: false))
                return SessionState.GetBool(GitFoundSessionKey, defaultValue: false);

            if (!TryRunGit(out bool isGitFound))
                return false;

            SessionState.SetBool(GitFoundSessionKey, isGitFound);
            SessionState.SetBool(GitCheckedSessionKey, value: true);

            return isGitFound;
        }

        /// <summary>
        /// Runs <c>git --version</c> and waits for it to answer.
        /// </summary>
        /// <param name="isGitFound"><see langword="true"/> when Git ran and exited without an error.</param>
        /// <returns><see langword="false"/> when Git did not answer in time, so the answer is not final and a later check can try again.</returns>
        private static bool TryRunGit(out bool isGitFound)
        {
            try
            {
                using Process gitProcess = Process.Start(new ProcessStartInfo("git", "--version")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });

                if (gitProcess is null)
                {
                    isGitFound = false;

                    return true;
                }

                if (!gitProcess.WaitForExit(GitCheckTimeoutMilliseconds))
                {
                    try
                    {
                        gitProcess.Kill();
                    }
                    catch (Exception)
                    {
                        // The process exited on its own between the wait and the kill.
                    }

                    isGitFound = false;

                    return false;
                }

                isGitFound = gitProcess.ExitCode == 0;

                return true;
            }
            catch (Exception)
            {
                // Not found on the path; Process.Start throws rather than returning null for a missing executable.
                isGitFound = false;

                return true;
            }
        }
    }
}
