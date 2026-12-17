using System.Globalization;
using DubStemMix.Core.Projects;

namespace DubStemMix.App.ViewModels;

/// <summary>One row of the .dubset playlist. Availability is resolved once when the list is built.</summary>
public sealed class LibrarySongViewModel : ObservableObject
{
    public LibrarySongViewModel(LegacyLibraryEntry entry, int number)
    {
        Entry = entry;
        Number = number;
        HasStems = entry.HasStems;
        SourceExists = entry.SourceExists;
    }

    public LegacyLibraryEntry Entry { get; }
    public int Number { get; }
    public bool HasStems { get; }
    public bool SourceExists { get; }

    public bool CanLoad => HasStems;
    public bool CanSplit => !HasStems && SourceExists;
    public bool IsMissing => !HasStems && !SourceExists;

    public string NumberText => Number.ToString("00", CultureInfo.InvariantCulture);
    public string Title => string.IsNullOrEmpty(Entry.Title) ? Entry.SourceFileName : Entry.Title;
    public string Artist => Entry.Artist;
    public string DurationText => FormatClock(Entry.Duration);
    public string Detail => (Artist.Length > 0 ? Artist + " · " : string.Empty) + DurationText;
    public string Status => HasStems ? "STEMS" : SourceExists ? "SPLIT" : "MISSING";

    public string ToolTipText
    {
        get
        {
            string text = Entry.DisplayTitle + "\n" + Entry.SourcePath;
            if (HasStems)
            {
                text += "\nStems: " + Entry.StemsFolder;
            }

            return text;
        }
    }

    private static string FormatClock(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return "0:00";
        }

        TimeSpan time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalMinutes}:{time.Seconds.ToString("00", CultureInfo.InvariantCulture)}";
    }
}
