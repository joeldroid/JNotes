namespace JNotes.Contracts.Notes;

/// <summary>Pure facts about a note's text (no clock, no I/O).</summary>
public static class NoteText
{
    /// <summary>The number of whitespace-separated tokens; 0 for null or blank text.</summary>
    public static int CountWords(string? text)
    {
        if (text is null)
        {
            return 0;
        }

        var words = 0;
        var inWord = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return words;
    }
}
