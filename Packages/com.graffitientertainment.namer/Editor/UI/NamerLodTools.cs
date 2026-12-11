using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace GraffitiEntertainment.Namer.Editor
{
    // Keep material processing and existing LOD groups usable without the optional generator.
    internal static class NamerLodTools
    {
        const string Package = "com.graffitientertainment.lod-generator";
        const string GitUrl = "https://github.com/GraffitiEntertainment/ge-lod-generator.git?path=/Packages/" + Package + "#main";
        const string ExecutableKey = "Graffiti.LodGenerator.Executable";
        static AddRequest installing;
        static string failure;

        internal static void Draw(GameObject root)
        {
            var package = PackageInfo.FindForAssetPath("Packages/" + Package + "/package.json");
            if (package == null)
            {
                EditorGUILayout.HelpBox("Install GE LOD from GitHub to generate meshes. Git needs access to GraffitiEntertainment/ge-lod-generator.", MessageType.Info);
                using (new EditorGUI.DisabledScope(installing != null))
                    if (GUILayout.Button(installing == null ? "Install GE LOD Generator" : "Installing…"))
                    {
                        failure = null;
                        installing = Client.Add(GitUrl);
                        EditorApplication.update += CheckInstallation;
                    }
            }
            else
            {
                string path = EditorPrefs.GetString(ExecutableKey);
                if (!File.Exists(path))
                    EditorGUILayout.HelpBox("Build the mesh tool once or choose an existing executable. Material-only levels can reuse the previous mesh.", MessageType.Info);
                else
                    EditorGUILayout.LabelField(new GUIContent("Mesh generator"), new GUIContent(Path.GetFileName(path), path));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(File.Exists(path) ? "Rebuild mesh tool" : "Build mesh tool"))
                        Build(package.resolvedPath);
                    if (GUILayout.Button("Choose executable…"))
                    {
                        string selected = EditorUtility.OpenFilePanel("Choose ge-lod", "", "");
                        if (selected.Length > 0)
                        {
                            EditorPrefs.SetString(ExecutableKey, selected);
                            failure = null;
                        }
                    }
                }
                EditorGUILayout.HelpBox("Choose the level count, mesh settings and materials in the generator. Keep the root selected until generation finishes.", MessageType.None);
                if (GUILayout.Button("Configure and generate LODs…", GUILayout.Height(28)))
                {
                    Selection.activeGameObject = root;
                    if (!EditorApplication.ExecuteMenuItem("Tools/Graffiti/LOD Generator"))
                        failure = "Unity could not open GE LOD Generator. Check the Console for package compilation errors.";
                }
            }
            if (!string.IsNullOrEmpty(failure)) EditorGUILayout.HelpBox(failure, MessageType.Error);
        }

        static void CheckInstallation()
        {
            if (!installing.IsCompleted) return;
            EditorApplication.update -= CheckInstallation;
            if (installing.Status == StatusCode.Failure) failure = installing.Error.message;
            installing = null;
            foreach (var window in Resources.FindObjectsOfTypeAll<NamerLodWindow>()) window.Repaint();
        }

        static void Build(string packageRoot)
        {
            failure = null;
            try
            {
                string source = Path.Combine(packageRoot, "Native~", "main.cpp");
                if (!File.Exists(source)) throw new FileNotFoundException("Missing GE LOD native source", source);
                string folder = Path.GetFullPath("Library/NAMER/LOD");
                Directory.CreateDirectory(folder);
                bool windows = Application.platform == RuntimePlatform.WindowsEditor;
                string output = Path.Combine(folder, windows ? "ge-lod.exe" : "ge-lod");
                string compiler = windows ? "cl.exe" : "/usr/bin/c++";
                var start = new ProcessStartInfo
                {
                    FileName = compiler, WorkingDirectory = folder, UseShellExecute = false,
                    CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                    Arguments = windows
                        ? $"/nologo /EHsc /std:c++17 /O2 \"{source}\" /Fe:\"{output}\""
                        : $"-std=c++17 -O2 \"{source}\" -o \"{output}\""
                };
                EditorUtility.DisplayProgressBar("NAMER LOD", "Compiling the C++17 mesh generator…", 0.5f);
                using var process = Process.Start(start);
                var errors = process.StandardError.ReadToEndAsync();
                var messages = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(120000))
                {
                    process.Kill();
                    throw new TimeoutException("Mesh tool build exceeded two minutes.");
                }
                if (process.ExitCode != 0 || !File.Exists(output))
                    throw new InvalidOperationException(errors.Result + messages.Result);
                EditorPrefs.SetString(ExecutableKey, output);
            }
            catch (Exception e)
            {
                failure = e.Message + "\nInstall the platform C++ tools or select a prebuilt ge-lod executable.";
            }
            finally { EditorUtility.ClearProgressBar(); }
        }
    }
}
