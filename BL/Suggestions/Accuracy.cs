using Enums;

namespace BL.Suggestions
{
    /// <summary>One line of someone's own notes: this time was for this client; no client is internal work.</summary>
    public sealed record NotedTime(int Row, DateTime Start, DateTime End, Guid? ClientId, string? What)
    {
        public int Minutes => Accuracy.Minutes(Start, End);
    }

    /// <summary>What Midiora made of a stretch of time, before the user decided on it.</summary>
    public sealed record SuggestedTime(Guid Id, DateTime Start, DateTime End, int Minutes, Guid? ClientId);

    /// <summary>Minutes of one suggestion that fall in one note; without a note they were not in the notes at all.</summary>
    public sealed record SharedTime(NotedTime? Note, SuggestedTime Suggestion, int Minutes);

    /// <summary>How well suggestions fit, as plain calculations: nothing here reads or stores anything.</summary>
    public static class Accuracy
    {
        internal static int Minutes(DateTime from, DateTime to) =>
            to > from ? (int)Math.Round((to - from).TotalMinutes, MidpointRounding.AwayFromZero) : 0;

        /// <summary>What the user made of a suggestion. The largest correction counts: another client says more than other minutes.</summary>
        public static SuggestionOutcome Outcome(
            SuggestionStatus status, bool split, (Guid? Client, Guid? Dossier, int Minutes) suggested, (Guid? Client, Guid? Dossier, int Minutes)? booked)
        {
            if (status is SuggestionStatus.Rejected) return SuggestionOutcome.NotWork;
            if (status is not SuggestionStatus.Accepted || booked is not { } b) return SuggestionOutcome.Open;
            if (split) return SuggestionOutcome.Split;
            if (suggested.Client != b.Client) return suggested.Client is null ? SuggestionOutcome.ClientMissing : SuggestionOutcome.ClientChanged;
            if (suggested.Dossier != b.Dossier) return suggested.Dossier is null ? SuggestionOutcome.DossierMissing : SuggestionOutcome.DossierChanged;
            return suggested.Minutes == b.Minutes ? SuggestionOutcome.Unchanged : SuggestionOutcome.TimeChanged;
        }

        /// <summary>
        /// Lays suggestions next to notes. A suggestion can span more time than it counts (work for
        /// someone else in between), so its minutes go first to notes for the same client, and only what
        /// is left to other notes in that time. No minute counts twice, and no note gets more than it holds.
        /// Notes may not overlap each other.
        /// </summary>
        public static IReadOnlyList<SharedTime> Compare(IReadOnlyList<NotedTime> notes, IReadOnlyList<SuggestedTime> suggestions)
        {
            var result = new List<SharedTime>();
            var room = notes.ToDictionary(n => n, n => n.Minutes);
            var left = suggestions.ToDictionary(s => s, s => s.Minutes);
            var pairs = (from s in suggestions
                         from n in notes
                         let overlap = Minutes(s.Start > n.Start ? s.Start : n.Start, s.End < n.End ? s.End : n.End)
                         where overlap > 0
                         orderby s.ClientId == n.ClientId descending, n.Start, s.Start
                         select (Suggestion: s, Note: n, Overlap: overlap)).ToList();
            foreach (var (suggestion, note, overlap) in pairs)
            {
                var minutes = Math.Min(overlap, Math.Min(left[suggestion], room[note]));
                if (minutes <= 0) continue;
                left[suggestion] -= minutes;
                room[note] -= minutes;
                result.Add(new SharedTime(note, suggestion, minutes));
            }
            result.AddRange(suggestions.Where(s => left[s] > 0).Select(s => new SharedTime(null, s, left[s])));
            return result;
        }
    }
}
