using System.IO;
using System.Text.Json;

namespace Caderno;

/// <summary>Window and editor preferences, kept in %APPDATA%\Caderno\settings.json. The notes themselves never go here.</summary>
public sealed class Settings
{
    /// <summary>Where the subject folders live. Empty = Documents\Caderno.</summary>
    public string? NotesRoot { get; set; }
    public string? LastSubject { get; set; }
    public string? LastNote { get; set; }

    public bool AlwaysOnTop { get; set; } = true;
    /// <summary>How visible the window stays while you work in another one (1 = solid).</summary>
    public double InactiveOpacity { get; set; } = 1;
    public double FontSize { get; set; } = 15;

    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Json) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(); // a broken settings file only costs the window position
        }
    }

    public void Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // preferences are not worth an error message
        }
    }
}
