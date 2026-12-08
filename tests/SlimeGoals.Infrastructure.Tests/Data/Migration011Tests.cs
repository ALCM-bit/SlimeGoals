using Dapper;
using SlimeGoals.Infrastructure.Data;

namespace SlimeGoals.Infrastructure.Tests.Data;

/// <summary>Migração 011: as quatro chaves de cor das metas e das tags viram RGB (spec Cores_barra_e_Pomodoro_v1 §5.3).</summary>
public class Migration011Tests
{
    private static readonly string Now = "2026-12-02T12:00:00.0000000+00:00";

    private static void InsertGoal(Microsoft.Data.Sqlite.SqliteConnection c, string id, string color) => c.Execute("""
        INSERT INTO goals (id, title, recurrence, target, icon, color, reminder_every_min, active_from, active_until,
                           active_days, created_at, updated_at, measure, unit)
        VALUES (@Id, 'Ler', 'daily', 3, 'book', @Color, 45, '09:00', '18:00', '1,2,3', @Now, @Now, 'quantity', 'vezes')
        """, new { Id = id, Color = color, Now });

    [Fact]
    public void Converts_the_four_keys_of_goals_and_tags()
    {
        using var db = new TestDatabase(migrate: false);
        var c = db.Anchor;
        MigrationRunner.Migrate(c, upTo: 10);
        InsertGoal(c, "g1", "purple");
        InsertGoal(c, "g2", "pink");
        InsertGoal(c, "g3", "amber");
        InsertGoal(c, "g4", "green");

        MigrationRunner.Migrate(c).Should().Be(12);

        c.Query<string>("SELECT color FROM goals ORDER BY id").Should().Equal("#B9A3F0", "#F0A3C4", "#E8B86D", "#7FD1AE");
        c.Query<string>("SELECT color FROM tags ORDER BY name").Should().Equal("#B9A3F0", "#7FD1AE", "#E8B86D");
        c.Query<string>("SELECT updated_at FROM goals").Should().AllBe(Now);
        c.Query<string>("SELECT updated_at FROM tags").Should().AllBe("1970-01-01T00:00:00.0000000+00:00");
    }

    [Fact]
    public void Does_not_queue_anything()
    {
        using var db = new TestDatabase(migrate: false);
        var c = db.Anchor;
        MigrationRunner.Migrate(c, upTo: 10);
        c.Execute("UPDATE sync_state SET enabled = 1");
        InsertGoal(c, "g1", "pink");

        MigrationRunner.Migrate(c);

        c.ExecuteScalar<long>("SELECT COUNT(*) FROM sync_outbox").Should().Be(0);
    }
}
