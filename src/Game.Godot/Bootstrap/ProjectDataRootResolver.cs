using Game.Application.Mods;
using Godot;

namespace Game.Godot;

internal static class ProjectDataRootResolver
{
    public static ProjectDataRoot Resolve()
    {
        if (OS.HasFeature("editor"))
        {
            // The Godot host lives at <repository>/src/Game.Godot.
            return ProjectDataRoot.FromPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "../.."));
        }

        if (OS.HasFeature("android") || OS.HasFeature("web_android"))
        {
            return ProjectDataRoot.FromPath("/storage/emulated/0/JYXR");
        }

        if (OS.HasFeature("ios") || OS.HasFeature("web_ios"))
        {
            // On iOS/iPadOS, OS.GetUserDataDir() maps to the app sandbox Documents/ directory (user://),
            // which is directly accessible in the Files app when UIFileSharingEnabled is enabled.
            return ProjectDataRoot.FromPath(OS.GetUserDataDir());
        }

        return ProjectDataRoot.FromPath(Path.GetDirectoryName(OS.GetExecutablePath()) ?? OS.GetUserDataDir());
    }

    public static string? ResolveBundledModsDirectoryPath(ProjectDataRoot projectDataRoot)
    {
        if (OS.HasFeature("editor"))
        {
            return null;
        }

        var executableDirectory = Path.GetDirectoryName(OS.GetExecutablePath());
        var candidates = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(executableDirectory))
        {
            candidates.Add(Path.Combine(executableDirectory, "bundled_mods"));
            var siblingMods = Path.Combine(executableDirectory, "mods");
            if (!string.Equals(
                    Path.GetFullPath(siblingMods),
                    Path.GetFullPath(projectDataRoot.ModsDirectoryPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(siblingMods);
            }
        }

        var resBundledMods = ProjectSettings.GlobalizePath("res://bundled_mods");
        if (!string.IsNullOrWhiteSpace(resBundledMods))
        {
            candidates.Add(resBundledMods);
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }
}
