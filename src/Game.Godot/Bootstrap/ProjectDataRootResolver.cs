using System.Runtime.InteropServices;
using Game.Application.Mods;
using Godot;

namespace Game.Godot;

internal static class ProjectDataRootResolver
{
    private const string CoreFoundationLibrary =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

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
        => ProbeBundledModsDirectory(projectDataRoot).ResolvedPath;

    public static BundledModsProbeResult ProbeBundledModsDirectory(ProjectDataRoot projectDataRoot)
    {
        if (OS.HasFeature("editor"))
        {
            return new BundledModsProbeResult(null, []);
        }

        var candidateBaseDirectories = new List<string?>(8);
        var siblingModBaseDirectories = new List<string?>(4);
        string? diagnosticError = null;

        if (OperatingSystem.IsIOS())
        {
            try
            {
                foreach (var bundleDir in GetIosBundleBaseDirectories())
                {
                    candidateBaseDirectories.Add(bundleDir);
                }
            }
            catch (Exception exception)
            {
                diagnosticError = $"CoreFoundation bundle lookup failed: {exception.Message}";
            }
        }

        candidateBaseDirectories.Add(AppContext.BaseDirectory);

        var processDirectory = TryGetRootedParentDirectory(System.Environment.ProcessPath);
        candidateBaseDirectories.Add(processDirectory);
        siblingModBaseDirectories.Add(processDirectory);

        var executableDirectory = TryGetRootedParentDirectory(OS.GetExecutablePath());
        candidateBaseDirectories.Add(executableDirectory);
        siblingModBaseDirectories.Add(executableDirectory);

        try
        {
            candidateBaseDirectories.Add(Directory.GetCurrentDirectory());
        }
        catch
        {
            // Ignore current directory lookup failures in restricted sandboxes.
        }

        var resRoot = ProjectSettings.GlobalizePath("res://");
        candidateBaseDirectories.Add(resRoot);

        var resBundledMods = ProjectSettings.GlobalizePath("res://bundled_mods");

        return BundledModInstaller.ProbeBundledModsDirectory(
            projectDataRoot,
            candidateBaseDirectories,
            siblingModBaseDirectories,
            directCandidatePaths: [resBundledMods],
            diagnosticError: diagnosticError);
    }

    private static string? TryGetRootedParentDirectory(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathRooted(filePath))
        {
            return null;
        }

        return Path.GetDirectoryName(filePath);
    }

    private static IReadOnlyList<string> GetIosBundleBaseDirectories()
    {
        var results = new List<string>(2);
        var mainBundle = CFBundleGetMainBundle();
        if (mainBundle == IntPtr.Zero)
        {
            return results;
        }

        var bundleUrl = CFBundleCopyBundleURL(mainBundle);
        if (bundleUrl != IntPtr.Zero)
        {
            try
            {
                var bundlePath = CopyPathFromCFUrl(bundleUrl);
                if (!string.IsNullOrWhiteSpace(bundlePath))
                {
                    results.Add(bundlePath);
                }
            }
            finally
            {
                CFRelease(bundleUrl);
            }
        }

        var resourcesUrl = CFBundleCopyResourcesDirectoryURL(mainBundle);
        if (resourcesUrl != IntPtr.Zero)
        {
            try
            {
                var resourcesPath = CopyPathFromCFUrl(resourcesUrl);
                if (!string.IsNullOrWhiteSpace(resourcesPath))
                {
                    results.Add(resourcesPath);
                }
            }
            finally
            {
                CFRelease(resourcesUrl);
            }
        }

        return results;
    }

    private static string? CopyPathFromCFUrl(IntPtr url)
    {
        const int maxPathBytes = 4096;
        var buffer = Marshal.AllocHGlobal(maxPathBytes);
        try
        {
            if (CFURLGetFileSystemRepresentation(url, 1, buffer, maxPathBytes) == 0)
            {
                return null;
            }

            var path = Marshal.PtrToStringUTF8(buffer);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFBundleGetMainBundle();

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFBundleCopyBundleURL(IntPtr bundle);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFBundleCopyResourcesDirectoryURL(IntPtr bundle);

    [DllImport(CoreFoundationLibrary)]
    private static extern byte CFURLGetFileSystemRepresentation(
        IntPtr url,
        byte resolveAgainstBase,
        IntPtr buffer,
        nint maxBufLen);

    [DllImport(CoreFoundationLibrary)]
    private static extern void CFRelease(IntPtr cf);
}
