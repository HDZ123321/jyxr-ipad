namespace Game.Application.Mods;

public sealed record ModContext(
    ProjectDataRoot ProjectDataRoot,
    string ModDirectoryPath,
    ModManifest Manifest)
{
    public string ModId => Manifest.Id;
    public string DataDirectoryPath => ModFilePathResolver.ResolveDirectoryOrDefault(ModDirectoryPath, ModManifest.DataDirectoryName);
    public IReadOnlyList<string> PackFilePaths =>
        Manifest.ResolvedPacks
            .Select(path => ModFilePathResolver.ResolveFileOrDefault(ModDirectoryPath, path))
            .ToArray();

    public ModStoragePaths StoragePaths => new(ProjectDataRoot.Path, ModId);
}
