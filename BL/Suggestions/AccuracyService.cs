using BL.Import;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BL.Suggestions
{
    public interface IAccuracyService
    {
        /// <summary>What the signed-in user made of the suggestions in a period.</summary>
        Task<AccuracyResponse> MineAsync(DateOnly from, DateOnly to);

        /// <summary>The suggestions next to the user's own notes. The notes are read, compared and forgotten.</summary>
        Task<NotesResult> CompareAsync(Stream content, string fileName);
    }

    /// <summary>
    /// How accurate Midiora was for the signed-in user, for that user only. Reads nothing of anyone
    /// else and stores nothing.
    /// </summary>
    public sealed class AccuracyService(MaentlDbContext db, ITenantProvider tenant) : IAccuracyService
    {
        private Guid UserId => tenant.UserId ?? throw new InvalidOperationException("No signed-in user for this request.");

        public async Task<AccuracyResponse> MineAsync(DateOnly from, DateOnly to)
        {
            DateRange.Check(from, to);
            if (to.DayNumber - from.DayNumber > NotesReader.MaxDays) throw DomainException.Invalid($"Choose a period of at most {NotesReader.MaxDays} days.");
            var userId = UserId;
            var suggestions = await LoadAsync(from, to);
            var ids = suggestions.Select(s => s.Id).ToList();
            var entries = (await db.TimeEntries.AsNoTracking().Include(t => t.Dossier)
                    .Where(t => t.UserId == userId && t.SuggestionId != null && ids.Contains(t.SuggestionId.Value)).ToListAsync())
                .GroupBy(t => t.SuggestionId!.Value).ToDictionary(g => g.Key, g => g.First());

            var clients = await ClientNamesAsync(suggestions.Select(s => s.ClientId).Concat(entries.Values.Select(e => e.Dossier?.ClientId)));
            var dossierIds = suggestions.Select(s => s.DossierId).Concat(entries.Values.Select(e => e.DossierId)).OfType<Guid>().Distinct().ToList();
            var dossiers = await db.Dossiers.AsNoTracking().Include(d => d.Client).Include(d => d.ServiceType)
                .Where(d => dossierIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, DossierService.Title);
            var origins = await OriginsAsync(suggestions);

            var rows = suggestions.Select(s =>
            {
                var entry = entries.GetValueOrDefault(s.Id);
                var outcome = Accuracy.Outcome(s.Status, s.EditedByUser, (s.ClientId, s.DossierId, s.Minutes),
                    entry is null ? null : (entry.Dossier?.ClientId, entry.DossierId, entry.ActualMinutes));
                return new AccuracyRow(
                    s.Id, s.StartedAt, s.EndedAt, s.Minutes, Name(clients, s.ClientId), Name(dossiers, s.DossierId), s.Reason,
                    origins[s.Id].Sources, origins[s.Id].Title, outcome,
                    entry?.ActualMinutes, Name(clients, entry?.Dossier?.ClientId), Name(dossiers, entry?.DossierId));
            }).ToList();
            return new AccuracyResponse(from, to, rows.Count(r => r.Outcome != SuggestionOutcome.Open), rows.Count(r => r.Outcome == SuggestionOutcome.Unchanged), rows);
        }

        public async Task<NotesResult> CompareAsync(Stream content, string fileName)
        {
            var clients = await db.Clients.AsNoTracking().Select(c => new NotesClient(c.Id, c.ClientNumber, c.Name)).ToListAsync();
            var (notes, problems) = NotesReader.Read(TableReader.Read(content, fileName), clients);
            if (notes.Count == 0) return new NotesResult([], [], [], problems);

            // Only days with notes: a day without them says nothing about what was missed.
            var days = notes.GroupBy(n => FirmClock.LocalDate(n.Start)).ToDictionary(g => g.Key, g => g.ToList());
            var suggestions = (await LoadAsync(days.Keys.Min(), days.Keys.Max()))
                .Where(s => days.ContainsKey(FirmClock.LocalDate(s.StartedAt))).ToList();
            var byId = suggestions.ToDictionary(s => s.Id);
            var origins = await OriginsAsync(suggestions);
            var names = clients.ToDictionary(c => c.Id, c => c.Name);

            NotePart Part(SharedTime shared)
            {
                var s = byId[shared.Suggestion.Id];
                return new NotePart(s.StartedAt, s.EndedAt, shared.Minutes, Name(names, s.ClientId), s.Reason, origins[s.Id].Sources, origins[s.Id].Title);
            }

            var dayRows = new List<NoteDay>();
            var noteRows = new List<NoteRow>();
            var extra = new List<NotePart>();
            foreach (var (day, noted) in days.OrderBy(d => d.Key))
            {
                var suggested = suggestions.Where(s => FirmClock.LocalDate(s.StartedAt) == day)
                    .Select(s => new SuggestedTime(s.Id, s.StartedAt, s.EndedAt, s.Minutes, s.ClientId)).ToList();
                var shared = Accuracy.Compare(noted, suggested);
                var rows = noted.Select(note =>
                {
                    var here = shared.Where(x => x.Note == note).ToList();
                    var right = here.Where(x => x.Suggestion.ClientId == note.ClientId).Sum(x => x.Minutes);
                    var none = here.Where(x => x.Suggestion.ClientId is null && note.ClientId is not null).Sum(x => x.Minutes);
                    var all = here.Sum(x => x.Minutes);
                    return new NoteRow(note.Row, note.Start, note.End, note.Minutes, Name(names, note.ClientId), note.What,
                        right, all - right - none, none, note.Minutes - all, here.Select(Part).ToList());
                }).ToList();
                var outside = shared.Where(x => x.Note is null).ToList();
                noteRows.AddRange(rows);
                extra.AddRange(outside.Select(Part));
                dayRows.Add(new NoteDay(day, rows.Sum(r => r.Minutes), rows.Sum(r => r.Right), rows.Sum(r => r.WrongClient),
                    rows.Sum(r => r.NoClient), rows.Sum(r => r.Missed), outside.Sum(x => x.Minutes), suggested.Count));
            }
            return new NotesResult(dayRows, noteRows, extra, problems);
        }

        private async Task<List<Suggestion>> LoadAsync(DateOnly from, DateOnly to)
        {
            var userId = UserId;
            var (start, end) = (FirmClock.Day(from).From, FirmClock.Day(to).To);
            return await db.Suggestions.AsNoTracking().Where(s => s.UserId == userId && s.StartedAt >= start && s.StartedAt < end)
                .OrderBy(s => s.StartedAt).ThenBy(s => s.Id).Take(5_000).ToListAsync();
        }

        /// <summary>Which sources a suggestion came from, and what it was mostly about; empty once that activity was deleted.</summary>
        private async Task<Dictionary<Guid, (IReadOnlyList<ActivitySource> Sources, string? Title)>> OriginsAsync(IReadOnlyList<Suggestion> suggestions)
        {
            var userId = UserId;
            var ids = suggestions.SelectMany(s => s.ActivityEventIds).Distinct().ToList();
            var activities = await db.ActivityEvents.AsNoTracking().Where(a => a.UserId == userId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
            return suggestions.ToDictionary(s => s.Id, s =>
            {
                var mine = s.ActivityEventIds.Where(activities.ContainsKey).Select(i => activities[i]).ToList();
                var title = mine.GroupBy(a => a.Title ?? a.App)
                    .OrderByDescending(g => g.Sum(a => SuggestionService.Overlap(a, s.StartedAt, s.EndedAt))).FirstOrDefault()?.Key;
                return ((IReadOnlyList<ActivitySource>)mine.Select(a => a.Source).Distinct().Order().ToList(), title);
            });
        }

        private async Task<Dictionary<Guid, string>> ClientNamesAsync(IEnumerable<Guid?> wanted)
        {
            var ids = wanted.OfType<Guid>().Distinct().ToList();
            return await db.Clients.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        }

        private static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } i ? names.GetValueOrDefault(i) : null;
    }
}
