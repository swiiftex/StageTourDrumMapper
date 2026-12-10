using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StageTourDrumMapper.Core;

/// <summary>Stores profiles as JSON files under &lt;root&gt;\profiles, and app settings in &lt;root&gt;\settings.json.</summary>
public sealed class ProfileStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    sealed class Settings { public string? LastProfile { get; set; } }

    /// <summary>%APPDATA%\StageTourDrumMapper, or the STDM_DATA_DIR environment variable if set (used for testing).</summary>
    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("STDM_DATA_DIR") is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StageTourDrumMapper");

    readonly string _root;
    readonly string _profilesDir;

    public ProfileStore(string rootDir)
    {
        _root = rootDir;
        _profilesDir = Path.Combine(rootDir, "profiles");
        Directory.CreateDirectory(_profilesDir);
    }

    public string ProfilesDirectory => _profilesDir;

    /// <summary>Profile names (from the files' contents), sorted.</summary>
    public IReadOnlyList<string> ListNames()
    {
        var names = new List<string>();
        foreach (var file in Directory.GetFiles(_profilesDir, "*.json"))
        {
            var p = TryRead(file);
            if (p != null) names.Add(p.Name);
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Loads a profile by name. Returns null if missing or unreadable (an unreadable file is renamed to *.bad).</summary>
    public Profile? Load(string name)
    {
        var path = FindFile(name) ?? PathFor(name);
        if (!File.Exists(path)) return null;
        var p = TryRead(path);
        if (p == null) return null;
        p.Normalize();
        return p;
    }

    public void Save(Profile profile)
    {
        profile.Normalize();
        var path = FindFile(profile.Name) ?? FreePathFor(profile.Name);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(profile, Json), Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    public void Delete(string name)
    {
        var path = FindFile(name);
        if (path != null) File.Delete(path);
    }

    public void Rename(string oldName, string newName)
    {
        var p = Load(oldName) ?? throw new FileNotFoundException($"Profile '{oldName}' not found.");
        var oldPath = FindFile(oldName);
        p.Name = newName;
        Save(p);
        var newPath = FindFile(newName);
        if (oldPath != null && !string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase)) File.Delete(oldPath);
    }

    /// <summary>Reads a profile file from anywhere, gives it a name not already taken, and saves it.</summary>
    public Profile Import(string path)
    {
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), Json)
                ?? throw new InvalidDataException("The file is not a profile.");
        p.Normalize();
        p.Name = UniqueName(p.Name);
        Save(p);
        return p;
    }

    public void Export(Profile profile, string path) => File.WriteAllText(path, JsonSerializer.Serialize(profile, Json), Encoding.UTF8);

    public string UniqueName(string baseName)
    {
        var taken = new HashSet<string>(ListNames(), StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(baseName)) return baseName;
        for (int i = 2; ; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    public string? LastProfile
    {
        get => ReadSettings().LastProfile;
        set
        {
            var s = ReadSettings();
            s.LastProfile = value;
            File.WriteAllText(Path.Combine(_root, "settings.json"), JsonSerializer.Serialize(s, Json));
        }
    }

    Settings ReadSettings()
    {
        try
        {
            var f = Path.Combine(_root, "settings.json");
            return File.Exists(f) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(f), Json) ?? new() : new();
        }
        catch (Exception) { return new(); }
    }

    string PathFor(string name) => Path.Combine(_profilesDir, SafeFileName(name) + ".json");

    /// <summary>A file path for a new profile that doesn't collide with another profile's file.</summary>
    string FreePathFor(string name)
    {
        var path = PathFor(name);
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(_profilesDir, $"{SafeFileName(name)} ({i}).json");
        return path;
    }

    string? FindFile(string name)
    {
        var direct = PathFor(name);
        if (File.Exists(direct) && string.Equals(TryRead(direct)?.Name, name, StringComparison.OrdinalIgnoreCase)) return direct;
        foreach (var file in Directory.GetFiles(_profilesDir, "*.json"))
            if (string.Equals(TryRead(file)?.Name, name, StringComparison.OrdinalIgnoreCase)) return file;
        return null;
    }

    Profile? TryRead(string path)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), Json);
            if (p == null) throw new JsonException("empty");
            return p;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            try { File.Move(path, Path.ChangeExtension(path, ".bad"), overwrite: true); } catch (IOException) { }
            return null;
        }
        catch (IOException) { return null; }
    }

    static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name) sb.Append(invalid.Contains(ch) ? '_' : ch);
        var s = sb.ToString().Trim().TrimEnd('.');
        return s.Length == 0 ? "profile" : s;
    }
}
