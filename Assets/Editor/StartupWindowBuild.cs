#if UNITY_EDITOR_WIN
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Callbacks;

internal static class StartupWindowBuild
{
    [PostProcessBuild(999)]
    private static void BuildPlayerEntry(BuildTarget target, string path)
    {
        if (target != BuildTarget.StandaloneWindows64 ||
            EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server)
        {
            return;
        }

        string source = Path.Combine(EditorApplication.applicationContentsPath,
            "PlaybackEngines/WindowsStandaloneSupport/Source/WindowsPlayer/WindowsPlayer");
        var start = new ProcessStartInfo("cmd.exe",
            $"/d /c WindowsPlayer\\Build.cmd \"{source}\" \"{Path.GetFullPath(path)}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        using (var build = Process.Start(start))
        {
            string output = build.StandardOutput.ReadToEnd();
            build.WaitForExit();
            if (build.ExitCode == 2)
            {
                UnityEngine.Debug.LogWarning("MSVC x64 unavailable. Keeping the standard Unity startup window.");
                return;
            }
            if (build.ExitCode != 0)
            {
                throw new BuildFailedException("Windows player entry build failed.\n" + output);
            }
            UnityEngine.Debug.Log("Built Windows player with startup window cloaking.");
        }
    }
}
#endif
