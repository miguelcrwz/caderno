using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Caderno;

/// <summary>A subject ("matéria") is a folder inside the notebook root.</summary>
public sealed record Subject(string Name, string Folder);

/// <summary>A class note ("aula"): one Markdown file, "# title" on the first line, then the text.</summary>
public sealed class Note
{
    public required string FilePath { get; set; }
    public DateTime Date { get; init; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    /// <summary>A page that was never written to disk. It only becomes a file once something is typed.</summary>
    public bool IsNew { get; set; }

    /// <summary>Write time of the file as this app last saw it; anything newer came from another program.</summary>
    public DateTime LastWriteUtc { get; set; }

    /// <summary>Where a copy went when saving failed, so retries overwrite one file instead of piling up.</summary>
    public string? RescuePath { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Body);
}

/// <summary>
/// Notes live as plain .md files: root\Matéria\2026-11-26 Título.md.
/// Any editor (Obsidian, VS Code, Notepad) can open them, and OneDrive syncs them like any other file.
/// </summary>
public sealed class NoteStore
{
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    static readonly Regex DatePrefix = new(@"^\d{4}-\d{2}-\d{2}", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // besides what Windows forbids, the characters Obsidian can't link to
    static readonly char[] Forbidden = [.. Path.GetInvalidFileNameChars(), '#', '^', '[', ']', '|'];

    public string Root { get; }
    readonly string _rescueFolder;

    public NoteStore(string root, string rescueFolder)
    {
        Root = Path.GetFullPath(root);
        _rescueFolder = rescueFolder;
        Directory.CreateDirectory(Root);
    }

    // ───────────── subjects ─────────────

    public List<Subject> Subjects() =>
        new DirectoryInfo(Root).EnumerateDirectories()
            // ".obsidian", ".trash" and other hidden folders are not subjects
            .Where(d => !d.Name.StartsWith('.') && !d.Attributes.HasFlag(FileAttributes.Hidden))
            .OrderBy(d => d.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true))
            .Select(d => new Subject(d.Name, d.FullName))
            .ToList();

    /// <summary>Creates the folder, or returns the subject that already has that name.</summary>
    public Subject CreateSubject(string name)
    {
        var clean = CleanName(name, 60);
        if (clean.Length == 0) throw new ArgumentException("O nome da matéria está vazio.", nameof(name));
        if (Reserved.IsMatch(clean)) clean += "_";

        var existing = Subjects().FirstOrDefault(s => string.Equals(s.Name, clean, StringComparison.CurrentCultureIgnoreCase));
        if (existing != null) return existing;

        var folder = Path.Combine(Root, clean);
        Directory.CreateDirectory(folder);
        return new Subject(clean, folder);
    }

    public int Count(Subject subject) => NoteFiles(subject.Folder).Count();

    // ───────────── notes ─────────────

    /// <summary>Newest first.</summary>
    public List<Note> Notes(Subject subject) =>
        NoteFiles(subject.Folder)
            .Select(TryLoad).OfType<Note>()
            .OrderByDescending(n => n.Date).ThenByDescending(n => n.LastWriteUtc)
            .ToList();

    public Note Draft(Subject subject, DateTime date) =>
        new() { FilePath = Path.Combine(subject.Folder, "(nova)"), Date = date.Date, IsNew = true };

    public Note Load(string path)
    {
        var text = File.ReadAllText(path).Replace("\r\n", "\n");
        string title = "", body = text;
        if (text.StartsWith("# "))
        {
            int end = text.IndexOf('\n');
            title = (end < 0 ? text[2..] : text[2..end]).Trim();
            body = end < 0 ? "" : text[(end + 1)..];
            if (body.StartsWith('\n')) body = body[1..];
        }
        return new Note
        {
            FilePath = path,
            Date = DateFromName(path),
            Title = title,
            Body = body.Replace("\n", Environment.NewLine),
            LastWriteUtc = File.GetLastWriteTimeUtc(path),
        };
    }

    /// <summary>
    /// Writes the note and renames the file when the title changed.
    /// The text goes to a temporary file first, so a crash mid-write never leaves half a note behind.
    /// </summary>
    public void Save(Note note)
    {
        var folder = Path.GetDirectoryName(note.FilePath)!;
        Directory.CreateDirectory(folder);
        var wanted = Path.Combine(folder, FileName(note.Date, note.Title));

        if (note.IsNew || !File.Exists(note.FilePath))
        {
            note.FilePath = Unique(wanted, current: null);
        }
        else if (!string.Equals(wanted, note.FilePath, StringComparison.Ordinal))
        {
            var target = Unique(wanted, note.FilePath);
            if (!string.Equals(target, note.FilePath, StringComparison.Ordinal))
            {
                try
                {
                    File.Move(note.FilePath, target);
                    note.FilePath = target;
                }
                catch (IOException)
                {
                    // open in another program: keep the old name, the text is still saved below
                }
            }
        }

        var temp = Path.Combine(folder, "." + Path.GetFileName(note.FilePath) + ".tmp");
        File.WriteAllText(temp, Compose(note), Utf8);
        File.Move(temp, note.FilePath, overwrite: true);
        note.IsNew = false;
        note.LastWriteUtc = File.GetLastWriteTimeUtc(note.FilePath);
    }

    /// <summary>Sends the file to the Recycle Bin (never a permanent delete).</summary>
    public void Delete(Note note)
    {
        if (!note.IsNew && File.Exists(note.FilePath)) RecycleBin.Send(note.FilePath);
    }

    /// <summary>Last resort when the notes folder can't be written: a copy in the app's own folder.</summary>
    public string Rescue(Note note)
    {
        Directory.CreateDirectory(_rescueFolder);
        note.RescuePath ??= Path.Combine(_rescueFolder,
            $"{DateTime.Now:yyyy-MM-dd HHmmss} {CleanName(Path.GetFileName(Path.GetDirectoryName(note.FilePath) ?? ""))}.md");
        File.WriteAllText(note.RescuePath, Compose(note), Utf8);
        return note.RescuePath;
    }

    // ───────────── file names ─────────────

    public static string CleanName(string text, int max = 80)
    {
        var chars = text.Select(c => Array.IndexOf(Forbidden, c) >= 0 ? ' ' : c).ToArray();
        var clean = Spaces.Replace(new string(chars), " ").Trim().Trim('.').Trim();
        if (clean.Length > max) clean = clean[..max].TrimEnd(' ', '.');
        return clean;
    }

    static string FileName(DateTime date, string title)
    {
        var clean = CleanName(title);
        return clean.Length == 0 ? $"{date:yyyy-MM-dd}.md" : $"{date:yyyy-MM-dd} {clean}.md";
    }

    /// <summary>The wanted name, or "name (2).md", "(3)"… when another note already has it.</summary>
    static string Unique(string wanted, string? current)
    {
        string folder = Path.GetDirectoryName(wanted)!, stem = Path.GetFileNameWithoutExtension(wanted);
        for (int n = 1; ; n++)
        {
            var candidate = n == 1 ? wanted : Path.Combine(folder, $"{stem} ({n}).md");
            if (current != null && string.Equals(candidate, current, StringComparison.OrdinalIgnoreCase)) return candidate;
            if (!File.Exists(candidate)) return candidate;
        }
    }

    static string Compose(Note note)
    {
        var body = note.Body.Replace("\r\n", "\n");
        var title = note.Title.Trim();
        return title.Length == 0 ? body : $"# {title}\n\n{body}";
    }

    static DateTime DateFromName(string path)
    {
        var match = DatePrefix.Match(Path.GetFileName(path));
        return match.Success && DateTime.TryParseExact(match.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : File.GetCreationTime(path).Date;
    }

    static IEnumerable<string> NoteFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Where(f =>
                f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).StartsWith('.'))
            : [];

    Note? TryLoad(string path)
    {
        try { return Load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

static class RecycleBin
{
    const uint Delete = 3;
    const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref FileOperation operation);

    public static void Send(string path)
    {
        var operation = new FileOperation
        {
            Function = Delete,
            From = path + "\0", // the list ends with a double null
            // if the Recycle Bin can't take it, Windows asks before deleting for good
            Flags = (ushort)(AllowUndo | NoConfirmation | Silent | NoErrorUi | WantNukeWarning),
        };
        int result = SHFileOperation(ref operation);
        if (result != 0 || operation.Aborted) throw new IOException($"A lixeira recusou o arquivo (código {result}).");
    }
}
