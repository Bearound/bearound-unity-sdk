#if UNITY_IOS
using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
using UnityEditor.iOS.Xcode.Extensions;
using UnityEngine;

namespace BearoundSDK.Editor
{
    /// <summary>Prepares the generated Xcode project: Info.plist keys and framework embedding.</summary>
    internal static class BearoundIosPostProcessor
    {
        const string Prefix = "[Bearound]";
        static readonly string[] Frameworks = { "BearoundSDK.xcframework", "BearoundUnityBridge.xcframework" };
        static readonly string[] BackgroundModes = { "bluetooth-central", "location", "fetch", "processing" };
        static readonly string[] TaskIdentifiers = { "io.bearound.sdk.sync", "io.bearound.sdk.processing" };
        static readonly string[] RunpathEntries = { "@executable_path/Frameworks", "@loader_path/Frameworks" };

        [PostProcessBuild(100)]
        static void OnPostProcessBuild(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            try
            {
                var projectPath = PBXProject.GetPBXProjectPath(path);
                var project = new PBXProject();
                project.ReadFromFile(projectPath);
                var mainTarget = project.GetUnityMainTargetGuid();
                var frameworkTarget = project.GetUnityFrameworkTargetGuid();

                PatchInfoPlist(path, project, mainTarget);
                PatchFrameworks(project, mainTarget, frameworkTarget);

                project.WriteToFile(projectPath);
                Debug.Log($"{Prefix} Xcode project updated: {projectPath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"{Prefix} iOS post-process failed: {e}");
            }
        }

        // Info.plist

        static void PatchInfoPlist(string buildPath, PBXProject project, string mainTarget)
        {
            var relative = project.GetBuildPropertyForAnyConfig(mainTarget, "INFOPLIST_FILE");
            var plistPath = Path.Combine(buildPath, string.IsNullOrEmpty(relative) ? "Info.plist" : relative);
            if (!File.Exists(plistPath))
                plistPath = Path.Combine(buildPath, "Info.plist");
            if (!File.Exists(plistPath))
            {
                Debug.LogError($"{Prefix} Info.plist not found (looked for '{relative}' and 'Info.plist' under {buildPath}).");
                return;
            }

            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            var root = plist.root;

            foreach (var mode in BackgroundModes)
                AddToArray(root, "UIBackgroundModes", mode);
            foreach (var id in TaskIdentifiers)
                AddToArray(root, "BGTaskSchedulerPermittedIdentifiers", id);

            SetStringIfAbsent(root, "NSBluetoothAlwaysUsageDescription",
                "Bluetooth is used to detect nearby beacons.");
            SetStringIfAbsent(root, "NSLocationWhenInUseUsageDescription",
                "Location is used to detect nearby beacons.");
            SetStringIfAbsent(root, "NSLocationAlwaysAndWhenInUseUsageDescription",
                "Location is used to detect nearby beacons while the app is in the background.");
            SetStringIfAbsent(root, "NSMotionUsageDescription",
                "Motion data is used to improve beacon detection.");

            if (!root.values.ContainsKey("BearoundAppDelegateProxyEnabled"))
            {
                root.SetBoolean("BearoundAppDelegateProxyEnabled", false);
                Debug.Log($"{Prefix} Info.plist: BearoundAppDelegateProxyEnabled = false");
            }

            plist.WriteToFile(plistPath);
            Debug.Log($"{Prefix} Info.plist written: {plistPath}");
        }

        static void AddToArray(PlistElementDict root, string key, string value)
        {
            PlistElementArray array;
            if (root.values.TryGetValue(key, out var existing) && existing is PlistElementArray current)
                array = current;
            else
            {
                array = root.CreateArray(key);
                Debug.Log($"{Prefix} Info.plist: created {key}");
            }

            foreach (var item in array.values)
                if (item is PlistElementString s && s.value == value) return;

            array.AddString(value);
            Debug.Log($"{Prefix} Info.plist: {key} += {value}");
        }

        static void SetStringIfAbsent(PlistElementDict root, string key, string value)
        {
            if (root.values.ContainsKey(key)) return;
            root.SetString(key, value);
            Debug.Log($"{Prefix} Info.plist: {key} set");
        }

        // Frameworks

        static void PatchFrameworks(PBXProject project, string mainTarget, string frameworkTarget)
        {
            var guids = new string[Frameworks.Length];

            // Evidence first: report the state before any change.
            for (int i = 0; i < Frameworks.Length; i++)
            {
                guids[i] = FindFileGuid(project, Frameworks[i]);
                LogFrameworkState("before", project, Frameworks[i], guids[i], mainTarget, frameworkTarget);
            }

            for (int i = 0; i < Frameworks.Length; i++)
            {
                if (guids[i] == null)
                {
                    Debug.LogError($"{Prefix} {Frameworks[i]} is not in the Xcode project; it cannot be embedded.");
                    continue;
                }
                if (IsEmbedded(project, mainTarget, guids[i]))
                    continue;
                project.AddFileToEmbedFrameworks(mainTarget, guids[i], mainTarget);
                Debug.Log($"{Prefix} {Frameworks[i]} added to Embed Frameworks of the app target");
            }

            foreach (var entry in RunpathEntries)
            {
                var current = project.GetBuildPropertyForAnyConfig(frameworkTarget, "LD_RUNPATH_SEARCH_PATHS") ?? string.Empty;
                if (Array.IndexOf(current.Split(' '), entry) >= 0) continue;
                project.AddBuildProperty(frameworkTarget, "LD_RUNPATH_SEARCH_PATHS", entry);
                Debug.Log($"{Prefix} UnityFramework LD_RUNPATH_SEARCH_PATHS += {entry}");
            }

            for (int i = 0; i < Frameworks.Length; i++)
                LogFrameworkState("after", project, Frameworks[i], guids[i], mainTarget, frameworkTarget);
        }

        static string FindFileGuid(PBXProject project, string fileName)
        {
            foreach (PBXSourceTree tree in Enum.GetValues(typeof(PBXSourceTree)))
            {
                try
                {
                    foreach (var real in project.GetRealPathsOfAllFiles(tree))
                    {
                        if (real == fileName || real.EndsWith("/" + fileName, StringComparison.Ordinal))
                        {
                            var guid = project.FindFileGuidByRealPath(real, tree);
                            if (!string.IsNullOrEmpty(guid)) return guid;
                        }
                    }
                }
                catch (Exception)
                {
                    // Some source trees are not enumerable; try the next one.
                }
            }
            return null;
        }

        static void LogFrameworkState(string when, PBXProject project, string name, string fileGuid, string mainTarget, string frameworkTarget)
        {
            if (fileGuid == null)
            {
                Debug.Log($"{Prefix} frameworks {when}: {name} inProject=false");
                return;
            }
            bool linked = IsInPhase(project, project.GetFrameworksBuildPhaseByTarget(frameworkTarget), fileGuid);
            bool embedded = IsEmbedded(project, mainTarget, fileGuid);
            Debug.Log($"{Prefix} frameworks {when}: {name} inProject=true linkedToUnityFramework={linked} inAppEmbedFrameworks={embedded}");
        }

        static bool IsEmbedded(PBXProject project, string mainTarget, string fileGuid)
        {
            foreach (var phase in project.GetAllBuildPhasesForTarget(mainTarget))
                if (project.GetBuildPhaseName(phase) == "Embed Frameworks" && IsInPhase(project, phase, fileGuid))
                    return true;
            return false;
        }

        // The Xcode extension has no query for build phase membership, so read the serialized project.
        static bool IsInPhase(PBXProject project, string phaseGuid, string fileGuid)
        {
            if (string.IsNullOrEmpty(phaseGuid)) return false;
            var text = project.WriteToString();

            var phaseStart = text.IndexOf(phaseGuid + " /*", StringComparison.Ordinal);
            if (phaseStart < 0) return false;
            var filesStart = text.IndexOf("files = (", phaseStart, StringComparison.Ordinal);
            var filesEnd = filesStart < 0 ? -1 : text.IndexOf(");", filesStart, StringComparison.Ordinal);
            if (filesEnd < 0) return false;
            var files = text.Substring(filesStart, filesEnd - filesStart);

            foreach (Match m in Regex.Matches(text, @"([0-9A-Fa-f]{24}) /\*[^*]*\*/ = \{isa = PBXBuildFile; fileRef = " + fileGuid))
                if (files.Contains(m.Groups[1].Value)) return true;
            return false;
        }
    }
}
#endif
