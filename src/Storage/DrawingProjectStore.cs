using Blueprint.Rendering;

namespace Blueprint.Storage;

sealed class DrawingProjectStore(ProfileStorage profile)
{
    const string Extension = ".pawprint";
    string Folder => Path.Combine(profile.Root, "PawPrints", "Drawings");

    public string[] List() => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder, "*" + Extension).Select(Path.GetFileName).OfType<string>()
            .Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];

    string PathFor(string name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.IndexOfAny(['/','\\',':']) >= 0 ||
            !name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid drawing filename.");
        return Path.Combine(Folder, name);
    }

    public DrawingProject Read(string name) => Read(name, out _);

    public DrawingProject Read(string name, out string digest)
    {
        using var file = File.OpenRead(PathFor(name));
        DrawingProjectCodec.RequireSize(file.Length);
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        return DrawingProjectCodec.Read(bytes);
    }

    public static string FileName(string input)
    {
        string stem = input.Trim();
        if (stem.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) stem = stem[..^Extension.Length];
        if (stem.Length is 0 or > 100 || stem.EndsWith('.') || stem.EndsWith(' ') ||
            stem.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) ||
            System.Text.RegularExpressions.Regex.IsMatch(stem.Split('.')[0], "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new InvalidDataException("Choose a valid drawing filename of up to 100 characters.");
        return stem + Extension;
    }

    public string Save(DrawingProject project, string? existing, string? newName = null)
    {
        var bytes = DrawingProjectCodec.Write(project);
        string name = existing ?? (newName == null ? $"{PrintFiles.SafeStem(project.Title)}-{Guid.NewGuid():N}{Extension}" : FileName(newName));
        string target = PathFor(name);
        Directory.CreateDirectory(Folder);
        string temporary = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, target, overwrite: existing != null);
            return name;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
