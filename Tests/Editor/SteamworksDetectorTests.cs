using Fishworks.NET.Editing;
using NUnit.Framework;

namespace Fishworks.NET.Tests
{
    /// <summary>
    /// Covers how <see cref="SteamworksDetector"/> reads this project.
    /// </summary>
    public class SteamworksDetectorTests
    {
        /// <summary>
        /// Steam support is compiled in exactly when no check blocks it, so the inspector always has a cause to name.
        /// </summary>
        [Test]
        public void IsEnabled_AgreesWithTheChecks()
        {
            bool isUnblocked = SteamworksDetector.IsInstalled && !SteamworksDetector.IsDisabledByDefine && SteamworksDetector.IsBuildTargetSupported;

            Assert.That(SteamworksDetector.IsEnabled, Is.EqualTo(isUnblocked));
        }

        /// <summary>
        /// The Package Manager names a version exactly when the compiler saw the package.
        /// </summary>
        [Test]
        public void TryGetInstalledVersion_AgreesWithTheCompiler()
        {
            Assert.That(SteamworksDetector.TryGetInstalledVersion(out string version), Is.EqualTo(SteamworksDetector.IsInstalled));
            Assert.That(string.IsNullOrEmpty(version), Is.EqualTo(!SteamworksDetector.IsInstalled));
        }

        /// <summary>
        /// The installed package is not taken for a copy under Assets.
        /// </summary>
        [Test]
        public void TryGetAssetsCopy_IgnoresThePackage()
        {
            if (!SteamworksDetector.IsInstalled)
                Assert.Ignore("Steamworks.NET is not installed as a package.");

            Assert.That(SteamworksDetector.TryGetAssetsCopy(out string assemblyDefinitionPath), Is.False);
            Assert.That(assemblyDefinitionPath, Is.Empty);
        }

        /// <summary>
        /// The URL the inspector installs from names the package it looks for and pins a version.
        /// </summary>
        [Test]
        public void PackageUrl_NamesThePackageAndAVersion()
        {
            Assert.That(SteamworksDetector.PackageUrl, Does.Contain($"/{SteamworksDetector.PackageName}#"));
            Assert.That(SteamworksDetector.PackageUrl, Does.Match(@"#\d+\.\d+\.\d+$"));
        }
    }
}
