using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BearoundProof.Editor
{
    /// <summary>Batch-mode entry points: -executeMethod BearoundProof.Editor.ProofBuild.BuildAndroid and friends.</summary>
    public static class ProofBuild
    {
        const string Tag = "[BearoundProofBuild]";
        const string ScenePath = "Assets/Proof/Proof.unity";
        const string AppId = "io.bearound.unity.proof";
        const string PackageRoot = "Packages/io.bearound.sdk/Runtime/Plugins/";

        public static void Prepare()
        {
            EnsureScene();

            PlayerSettings.companyName = "BeAround";
            PlayerSettings.productName = "BearoundProof";
            foreach (var target in new[] { NamedBuildTarget.Android, NamedBuildTarget.iOS })
            {
                PlayerSettings.SetApplicationIdentifier(target, AppId);
                PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.High);
            }

            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minifyRelease = true;
            var minSdk = Math.Max(25, (int)PlayerSettings.Android.minSdkVersion);
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)minSdk;
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            // The native SDK requests When In Use authorization through the Unity bridge.
            PlayerSettings.iOS.locationUsageDescription = "Location is used to detect nearby beacons.";

            ConfigurePlugin(PackageRoot + "Android/bearound-unity-bridge.aar", BuildTarget.Android, false);
            ConfigurePlugin(PackageRoot + "iOS/BearoundSDK.xcframework", BuildTarget.iOS, true);
            ConfigurePlugin(PackageRoot + "iOS/BearoundUnityBridge.xcframework", BuildTarget.iOS, true);
            ConfigurePlugin(PackageRoot + "iOS/BearoundUnityNative.mm", BuildTarget.iOS, false);
            ConfigurePlugin("Assets/Plugins/iOS/ProofNative.mm", BuildTarget.iOS, false, "CoreLocation;BackgroundTasks");
            ConfigurePlugin("Assets/Plugins/iOS/ProofQueue.swift", BuildTarget.iOS, false, "UIKit");
            AssetDatabase.SaveAssets();
            Debug.Log($"{Tag} Prepare done. androidMinSdk={minSdk} iosTarget=15.0 appId={AppId}");
        }

        public static void BuildAndroid() => Run(() =>
        {
            Prepare();
            EnsureGradleTemplates();
            ResolveAndroidDependencies();
            return Build(BuildTarget.Android, "Builds/android/proof.apk");
        });

        public static void BuildIosSimulator() => Run(() =>
        {
            Prepare();
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.SimulatorSDK;
            PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
            return Build(BuildTarget.iOS, "Builds/ios-sim");
        });

        public static void BuildIosDevice() => Run(() =>
        {
            Prepare();
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            return Build(BuildTarget.iOS, "Builds/ios-device");
        });

        // Helpers

        static void Run(Func<BuildReport> build)
        {
            // The empty proof scene creates every behaviour at runtime. Engine stripping can
            // remove MonoScript (class 115) and break IMGUI on both platforms. Keep managed
            // stripping and Android R8 enabled, and restore the setting after the test build.
            bool stripEngineCode = PlayerSettings.stripEngineCode;
            int exitCode = 1;
            try
            {
                PlayerSettings.stripEngineCode = false;
                var report = build();
                var s = report.summary;
                Debug.Log($"{Tag} result={s.result} platform={s.platform} output={s.outputPath} sizeBytes={s.totalSize} " +
                          $"errors={s.totalErrors} warnings={s.totalWarnings} seconds={s.totalTime.TotalSeconds:F0}");
                exitCode = s.result == BuildResult.Succeeded ? 0 : 1;
            }
            catch (Exception e)
            {
                Debug.LogError($"{Tag} build failed: {e}");
            }
            finally
            {
                PlayerSettings.stripEngineCode = stripEngineCode;
            }
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }

        static BuildReport Build(BuildTarget target, string output)
        {
            EditorUserBuildSettings.development = false;
            var dir = target == BuildTarget.Android ? Path.GetDirectoryName(output) : output;
            Directory.CreateDirectory(dir);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                options = BuildOptions.None
            };
            if (target == BuildTarget.Android) EditorUserBuildSettings.buildAppBundle = false;
            return BuildPipeline.BuildPlayer(options);
        }

        static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
                Debug.Log($"{Tag} created {ScenePath}");
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        static void ConfigurePlugin(string path, BuildTarget only, bool embed, string frameworks = null)
        {
            var importer = AssetImporter.GetAtPath(path) as PluginImporter;
            if (importer == null)
            {
                Debug.LogError($"{Tag} plugin importer not found for {path}");
                return;
            }
            importer.SetCompatibleWithAnyPlatform(false);
            importer.SetCompatibleWithEditor(false);
            foreach (var target in new[] { BuildTarget.Android, BuildTarget.iOS })
                importer.SetCompatibleWithPlatform(target, target == only);
            if (embed) importer.SetPlatformData(only, "AddToEmbeddedBinaries", "true");
            if (frameworks != null) importer.SetPlatformData(only, "FrameworkDependencies", frameworks);
            importer.SaveAndReimport();
            Debug.Log($"{Tag} plugin settings applied: {path} platform={only} embed={embed}");
        }

        static void EnsureGradleTemplates()
        {
            var engine = BuildPipeline.GetPlaybackEngineDirectory(BuildTarget.Android, BuildOptions.None);
            var source = Path.Combine(engine, "Tools", "GradleTemplates");
            var destination = "Assets/Plugins/Android";
            Directory.CreateDirectory(destination);
            foreach (var name in new[] { "mainTemplate.gradle", "settingsTemplate.gradle", "gradleTemplate.properties" })
            {
                var target = Path.Combine(destination, name);
                if (File.Exists(target)) continue;
                File.Copy(Path.Combine(source, name), target);
                Debug.Log($"{Tag} copied {name} from {source}");
            }
            AssetDatabase.Refresh();
        }

        // The External Dependency Manager patches the Gradle templates from the *Dependencies.xml files.
        // GooglePlayServices.PlayServicesResolver.ResolveSync(bool) is public in Google.JarResolver.dll, but the
        // precompiled assembly is not referenced by this project, so it is called through reflection.
        static void ResolveAndroidDependencies()
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("GooglePlayServices.PlayServicesResolver", false))
                .FirstOrDefault(t => t != null);
            if (type == null) throw new InvalidOperationException("GooglePlayServices.PlayServicesResolver was not found. Is the External Dependency Manager installed?");

            var method = type.GetMethod("ResolveSync", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(bool) }, null);
            if (method == null) throw new InvalidOperationException("PlayServicesResolver.ResolveSync(bool) was not found.");

            Debug.Log($"{Tag} invoking GooglePlayServices.PlayServicesResolver.ResolveSync(forceResolution: true)");
            var ok = (bool)method.Invoke(null, new object[] { true });
            Debug.Log($"{Tag} PlayServicesResolver.ResolveSync returned {ok}");
            if (!ok) throw new InvalidOperationException("Android dependency resolution failed.");
        }
    }
}
