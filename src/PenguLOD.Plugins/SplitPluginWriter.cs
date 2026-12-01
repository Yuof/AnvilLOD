using System.Globalization;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Translations;
using Mutagen.Bethesda.Skyrim;

namespace PenguLOD.Plugins;

internal static class SplitPluginWriter
{
    internal const int MaxMasters = 254;

    internal static bool IsOcclusion(string name) =>
        name.Equals(OcclusionStage.FileName, StringComparison.OrdinalIgnoreCase) || FragmentNumber(name, OcclusionStage.FileName) > 0;

    private static int FragmentNumber(string name, string fileName)
    {
        var prefix = Path.GetFileNameWithoutExtension(fileName) + "_";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(name).Equals(Path.GetExtension(fileName), StringComparison.OrdinalIgnoreCase)) return 0;
        var suffix = Path.GetFileNameWithoutExtension(name).AsSpan(prefix.Length);
        return !suffix.IsEmpty && suffix[0] != '0' && int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
    }

    internal static IEnumerable<string> Fragments(string folder, string name) =>
        Directory.EnumerateFiles(folder).Select(f => (Path: f, Number: FragmentNumber(Path.GetFileName(f), name)))
            .Where(f => f.Number > 0).OrderBy(f => f.Number).Select(f => f.Path);

    internal static IReadOnlyList<string> Write(SkyrimMod mod, string path, IEnumerable<ModKey> order)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!, name = Path.GetFileName(path);
        Directory.CreateDirectory(folder);
        string work = Path.Combine(folder, ".occlusion-" + Guid.NewGuid().ToString("N"));
        string backup = Path.Combine(work, "previous");
        Directory.CreateDirectory(backup);
        var moved = new List<string>();
        var published = new List<string>();
        bool keepBackup = false;
        try
        {
            var staged = Path.Combine(work, name);
            mod.BeginWrite.ToPath(staged).WithLoadOrder(order).WithNoDataFolder()
                .NoNextFormIDProcessing().WithAutoSplit().Write();
            string[] fresh = [staged, .. Fragments(work, name)];
            foreach (var old in Fragments(folder, name).Prepend(path).Where(File.Exists).ToArray())
            {
                File.Move(old, Path.Combine(backup, Path.GetFileName(old)));
                moved.Add(old);
            }
            foreach (var file in fresh)
            {
                var target = Path.Combine(folder, Path.GetFileName(file));
                File.Move(file, target);
                published.Add(target);
            }
            return published;
        }
        catch
        {
            keepBackup = true;
            foreach (var file in published) File.Delete(file);
            foreach (var file in moved) File.Move(Path.Combine(backup, Path.GetFileName(file)), file);
            keepBackup = false;
            throw;
        }
        finally
        {
            if (!keepBackup) Directory.Delete(work, true);
        }
    }
}
