namespace Caderno;

/// <summary>A line in the subjects list.</summary>
public sealed record SubjectRow(Subject Subject, int Count)
{
    public string Name => Subject.Name;
}

/// <summary>A line in the classes list. Date is already formatted ("26.11").</summary>
public sealed record NoteRow(string Path, string Date, string Title);
