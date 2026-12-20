using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Oakhaven.TeamPlanner;

public sealed record PlannerTeam(Guid Id, string Name, IReadOnlyList<Guid> Coaches, IReadOnlyList<Guid> Squad);
public sealed record Practice(Guid Id, Guid TeamId, DateOnly Date, TimeOnly? Time, string Focus);
public sealed record PracticeSummary(Practice Practice, string Team, int In, int Out);
public enum Attendance { In, Out }

/// <summary>
/// Planner business rules. Every member-facing operation names the acting member and checks the team assignment
/// itself, so a coach group grant alone never authorizes another team's practice.
/// </summary>
public sealed class PlannerStore(PlannerDb db, TimeProvider clock)
{
    public const int MaxFocus = 120;
    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Practice Map(PracticeRow row) => new(row.Id, row.TeamId,
        DateOnly.ParseExact(row.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        row.Time is { } time ? TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture) : null, row.Focus);

    public IReadOnlyList<PlannerTeam> Teams()
    {
        var teams = db.Teams.AsNoTracking().OrderBy(t => t.Name).ToList();
        var coaches = db.Coaches.AsNoTracking().ToList().ToLookup(c => c.TeamId, c => c.MemberId);
        var squads = db.Squads.AsNoTracking().ToList().ToLookup(s => s.TeamId, s => s.PlayerId);
        return teams.Select(t => new PlannerTeam(t.Id, t.Name, coaches[t.Id].ToList(), squads[t.Id].ToList())).ToList();
    }

    public PlannerTeam? Team(Guid id) => Teams().SingleOrDefault(t => t.Id == id);

    public Guid? CreateTeam(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || db.Teams.Any(t => t.Name == name)) return null;
        var row = new TeamRow { Id = Guid.NewGuid(), Name = name };
        db.Teams.Add(row);
        try { db.SaveChanges(); }
        catch (DbUpdateException) { return null; }
        return row.Id;
    }

    /// <summary>Replaces the coach assignments and squad of a team in one transaction.</summary>
    public bool Assign(Guid team, IReadOnlyCollection<Guid> coaches, IReadOnlyCollection<Guid> squad)
    {
        if (coaches.Count > 50 || squad.Count > 200) return false;
        using var transaction = db.Database.BeginTransaction();
        if (!db.Teams.Any(t => t.Id == team)) return false;
        db.Coaches.RemoveRange(db.Coaches.Where(c => c.TeamId == team));
        db.Squads.RemoveRange(db.Squads.Where(s => s.TeamId == team));
        db.SaveChanges();
        db.Coaches.AddRange(coaches.Distinct().Select(m => new CoachRow { TeamId = team, MemberId = m }));
        db.Squads.AddRange(squad.Distinct().Select(p => new SquadRow { TeamId = team, PlayerId = p }));
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<PlannerTeam> CoachedBy(Guid member)
    {
        var ids = db.Coaches.AsNoTracking().Where(c => c.MemberId == member).Select(c => c.TeamId).ToList();
        return Teams().Where(t => ids.Contains(t.Id)).ToList();
    }

    public bool Coaches(Guid member, Guid team) => db.Coaches.Any(c => c.MemberId == member && c.TeamId == team);

    public Practice? Find(Guid id) => db.Practices.AsNoTracking().SingleOrDefault(p => p.Id == id) is { } row ? Map(row) : null;

    public IReadOnlyList<Practice> Practices(Guid team) => db.Practices.AsNoTracking()
        .Where(p => p.TeamId == team).OrderBy(p => p.Date).ThenBy(p => p.Time).ThenBy(p => p.Id)
        .ToList().Select(Map).ToList();

    public Guid? Schedule(Guid member, Guid team, DateOnly date, TimeOnly? time, string focus)
    {
        focus = focus.Trim();
        if (focus.Length is 0 or > MaxFocus || focus.Any(char.IsControl) || !Coaches(member, team)) return null;
        var row = new PracticeRow
        {
            Id = Guid.NewGuid(), TeamId = team, Date = Day(date), Focus = focus, CreatedBy = member,
            Time = time?.ToString("HH:mm", CultureInfo.InvariantCulture)
        };
        db.Practices.Add(row);
        db.SaveChanges();
        return row.Id;
    }

    public IReadOnlyDictionary<Guid, Attendance> AttendanceFor(Guid practice) => db.Attendance.AsNoTracking()
        .Where(a => a.PracticeId == practice).ToList()
        .ToDictionary(a => a.PlayerId, a => a.State == "in" ? Attendance.In : Attendance.Out);

    /// <summary>Records or clears a player's attendance. The player must be in the practice's team squad.</summary>
    public bool Mark(Guid member, Guid practice, Guid player, Attendance? state)
    {
        using var transaction = db.Database.BeginTransaction();
        var team = db.Practices.Where(p => p.Id == practice).Select(p => (Guid?)p.TeamId).SingleOrDefault();
        if (team is not Guid id || !Coaches(member, id) || !db.Squads.Any(s => s.TeamId == id && s.PlayerId == player))
            return false;
        var row = db.Attendance.SingleOrDefault(a => a.PracticeId == practice && a.PlayerId == player);
        if (state == null)
        {
            if (row != null) db.Attendance.Remove(row);
        }
        else
        {
            if (row == null) db.Attendance.Add(row = new AttendanceRow { PracticeId = practice, PlayerId = player, State = "" });
            row.State = state == Attendance.In ? "in" : "out";
            row.ChangedBy = member;
            row.ChangedAt = clock.GetUtcNow().ToUnixTimeSeconds();
        }
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    /// <summary>Aggregate counts for the staff report. It discloses no member identities.</summary>
    public IReadOnlyList<PracticeSummary> Report(int count = 100)
    {
        var teams = db.Teams.AsNoTracking().ToDictionary(t => t.Id, t => t.Name);
        var practices = db.Practices.AsNoTracking().OrderByDescending(p => p.Date).ThenByDescending(p => p.Time)
            .ThenBy(p => p.Id).Take(count).ToList();
        var ids = practices.Select(p => p.Id).ToList();
        var counts = db.Attendance.AsNoTracking().Where(a => ids.Contains(a.PracticeId))
            .GroupBy(a => new { a.PracticeId, a.State }).Select(g => new { g.Key.PracticeId, g.Key.State, Count = g.Count() })
            .ToList();
        int Count(Guid id, string state) => counts.Where(c => c.PracticeId == id && c.State == state).Sum(c => c.Count);
        return practices.Select(p => new PracticeSummary(Map(p), teams.GetValueOrDefault(p.TeamId, "?"),
            Count(p.Id, "in"), Count(p.Id, "out"))).ToList();
    }
}
