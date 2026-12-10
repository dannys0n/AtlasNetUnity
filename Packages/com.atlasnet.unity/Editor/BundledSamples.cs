using System.IO;
using System.Linq;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEditor.PackageManager.UI;
using UnityEngine;

namespace AtlasNet.Editor
{
    internal static class BundledSamples
    {
        private const string PackageName = "com.atlasnet.unity";

        [InitializeOnLoadMethod]
        private static void ScheduleInstall() => EditorApplication.delayCall += Install;

        private static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var package = PackageInfo.FindForAssetPath("Packages/" + PackageName + "/package.json");
            if (package == null) return;

            foreach (var sample in Sample.FindByPackage(PackageName, package.version))
            {
                if (sample.isImported || HasExistingCopy(sample.importPath)) continue;

                if (!sample.Import(Sample.ImportOptions.HideImportWindow))
                    Debug.LogWarning($"AtlasNet could not install '{sample.displayName}'. Retry from Package Manager.");
            }
        }

        private static bool HasExistingCopy(string importPath)
        {
            var destination = new DirectoryInfo(importPath);
            if (destination.Exists) return true;

            var samplesRoot = destination.Parent?.Parent;
            return samplesRoot?.Exists == true && samplesRoot
                .EnumerateDirectories()
                .Any(version => Directory.Exists(Path.Combine(version.FullName, destination.Name)));
        }
    }
}
