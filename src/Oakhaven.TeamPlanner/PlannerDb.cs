using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.TeamPlanner;

internal sealed class TeamRow
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
}

// TeamAssignment(MemberId, TeamId, Role) from the design, with Coach as the only role so far.
internal sealed class CoachRow
{
    public Guid TeamId { get; set; }
    public Guid MemberId { get; set; }
}

internal sealed class SquadRow
{
    public Guid TeamId { get; set; }
    public Guid PlayerId { get; set; }
}

internal sealed class PracticeRow
{
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public required string Date { get; set; }
    public string? Time { get; set; }
    public required string Focus { get; set; }
    public Guid CreatedBy { get; set; }
}

internal sealed class AttendanceRow
{
    public Guid PracticeId { get; set; }
    public Guid PlayerId { get; set; }
    public required string State { get; set; }
    public Guid ChangedBy { get; set; }
    public long ChangedAt { get; set; }
}

/// <summary>
/// The planner's own persistence context. Each provider has a subclass so its migrations stay separate inside this
/// assembly, recorded in their own history table alongside the CMS schema.
/// </summary>
public abstract class PlannerDb(DbContextOptions options) : DbContext(options)
{
    internal const string History = "__TeamPlannerMigrations";
    internal DbSet<TeamRow> Teams => Set<TeamRow>();
    internal DbSet<CoachRow> Coaches => Set<CoachRow>();
    internal DbSet<SquadRow> Squads => Set<SquadRow>();
    internal DbSet<PracticeRow> Practices => Set<PracticeRow>();
    internal DbSet<AttendanceRow> Attendance => Set<AttendanceRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var teams = model.Entity<TeamRow>();
        teams.ToTable("PlannerTeams");
        teams.Property(t => t.Name).HasMaxLength(80);
        teams.HasIndex(t => t.Name).IsUnique();

        var coaches = model.Entity<CoachRow>();
        coaches.ToTable("PlannerCoaches");
        coaches.HasKey(c => new { c.TeamId, c.MemberId });
        coaches.HasIndex(c => c.MemberId);
        coaches.HasOne<TeamRow>().WithMany().HasForeignKey(c => c.TeamId).OnDelete(DeleteBehavior.Cascade);

        var squads = model.Entity<SquadRow>();
        squads.ToTable("PlannerSquads");
        squads.HasKey(s => new { s.TeamId, s.PlayerId });
        squads.HasOne<TeamRow>().WithMany().HasForeignKey(s => s.TeamId).OnDelete(DeleteBehavior.Cascade);

        var practices = model.Entity<PracticeRow>();
        practices.ToTable("PlannerPractices");
        practices.Property(p => p.Date).HasMaxLength(10);
        practices.Property(p => p.Time).HasMaxLength(5);
        practices.Property(p => p.Focus).HasMaxLength(120);
        practices.HasIndex(p => new { p.TeamId, p.Date });
        practices.HasOne<TeamRow>().WithMany().HasForeignKey(p => p.TeamId).OnDelete(DeleteBehavior.Cascade);

        var attendance = model.Entity<AttendanceRow>();
        attendance.ToTable("PlannerAttendance");
        attendance.HasKey(a => new { a.PracticeId, a.PlayerId });
        attendance.Property(a => a.State).HasMaxLength(8);
        attendance.HasOne<PracticeRow>().WithMany().HasForeignKey(a => a.PracticeId).OnDelete(DeleteBehavior.Cascade);
    }

    internal static PlannerDb Create(ModuleDatabase database)
    {
        var migrations = new ModuleMigrations(typeof(PlannerDb).Assembly, History);
        return database.Provider switch
        {
            "Sqlite" => new SqlitePlannerDb(Options<SqlitePlannerDb>(database, migrations)),
            "SqlServer" => new SqlServerPlannerDb(Options<SqlServerPlannerDb>(database, migrations)),
            "Postgres" => new PostgresPlannerDb(Options<PostgresPlannerDb>(database, migrations)),
            "MySql" => new MySqlPlannerDb(Options<MySqlPlannerDb>(database, migrations)),
            _ => throw new InvalidOperationException($"Team Planner has no migrations for provider '{database.Provider}'.")
        };
    }

    private static DbContextOptions<T> Options<T>(ModuleDatabase database, ModuleMigrations migrations) where T : DbContext
    {
        var options = new DbContextOptionsBuilder<T>();
        database.Configure(options, migrations);
        return options.Options;
    }
}

public sealed class SqlitePlannerDb(DbContextOptions<SqlitePlannerDb> options) : PlannerDb(options);
public sealed class SqlServerPlannerDb(DbContextOptions<SqlServerPlannerDb> options) : PlannerDb(options);
public sealed class PostgresPlannerDb(DbContextOptions<PostgresPlannerDb> options) : PlannerDb(options);
public sealed class MySqlPlannerDb(DbContextOptions<MySqlPlannerDb> options) : PlannerDb(options);

// Scaffolding never opens a real database. Each factory names its provider's migration folder and history table.
public sealed class SqlitePlannerDesignFactory : IDesignTimeDbContextFactory<SqlitePlannerDb>
{
    public SqlitePlannerDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SqlitePlannerDb>()
        .UseSqlite("Data Source=:memory:", o => o.MigrationsHistoryTable(PlannerDb.History)).Options);
}

public sealed class SqlServerPlannerDesignFactory : IDesignTimeDbContextFactory<SqlServerPlannerDb>
{
    public SqlServerPlannerDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SqlServerPlannerDb>()
        .UseSqlServer("Server=localhost;Database=oakhaven_design", o => o.MigrationsHistoryTable(PlannerDb.History)).Options);
}

public sealed class PostgresPlannerDesignFactory : IDesignTimeDbContextFactory<PostgresPlannerDb>
{
    public PostgresPlannerDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<PostgresPlannerDb>()
        .UseNpgsql("Host=localhost;Database=oakhaven_design", o => o.MigrationsHistoryTable(PlannerDb.History)).Options);
}

public sealed class MySqlPlannerDesignFactory : IDesignTimeDbContextFactory<MySqlPlannerDb>
{
    public MySqlPlannerDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<MySqlPlannerDb>()
        .UseMySQL("Server=localhost;Database=oakhaven_design", o => o.MigrationsHistoryTable(PlannerDb.History)).Options);
}

internal sealed class PlannerSchema(PlannerDb db) : IModuleSchema
{
    public string Module => TeamPlannerModule.ModuleKey;
    public void Migrate() => db.Database.Migrate();
    public DbContext Data => db;
}
