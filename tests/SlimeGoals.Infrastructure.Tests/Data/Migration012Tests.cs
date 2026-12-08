using Dapper;
using Microsoft.Data.Sqlite;
using SlimeGoals.Infrastructure.Data;

namespace SlimeGoals.Infrastructure.Tests.Data;

/// <summary>Migração 012: descrição e etapas na meta, marcas das etapas e as tabelas de sincronização recriadas.</summary>
public class Migration012Tests
{
    [Fact]
    public void Existing_goals_get_null_description_and_empty_steps()
    {
        using var db = new TestDatabase(migrate: false);
        var c = db.Anchor;
        MigrationRunner.Migrate(c, upTo: 11);
        c.Execute("""
            INSERT INTO goals (id, title, recurrence, target, measure, icon, color, reminder_every_min, active_from,
                               active_until, active_days, created_at, updated_at)
            VALUES ('g1', 'Água', 'daily', 1, 'completion', 'water', '#7FD1AE', 60, '08:00', '20:00', '1,2,3',
                    '2026-11-02T12:00:00.0000000+00:00', '2026-11-02T12:00:00.0000000+00:00')
            """);

        MigrationRunner.Migrate(c, upTo: 12).Should().Be(12);

        var row = c.QuerySingle("SELECT description IS NULL AS no_description, steps FROM goals WHERE id = 'g1'");
        ((long)row.no_description).Should().Be(1);
        ((string)row.steps).Should().Be("[]");
    }

    [Fact]
    public void Outbox_and_records_survive_and_accept_step_check()
    {
        using var db = new TestDatabase(migrate: false);
        var c = db.Anchor;
        MigrationRunner.Migrate(c, upTo: 11);
        c.Execute("""
            INSERT INTO sync_outbox (position, record_id, kind, op, base_seq, revision, record_key)
            VALUES (7, 'r-out', 'goal_tag', 'delete', 4, 3, 'key-1')
            """);
        c.Execute("INSERT INTO sync_records (record_id, kind, seq, record_key, confirmed) VALUES ('r-rec', 'tag', 12, 'key-2', 0)");

        MigrationRunner.Migrate(c);

        var outbox = c.QuerySingle("SELECT position, record_id, kind, op, base_seq, revision, record_key FROM sync_outbox");
        ((long)outbox.position).Should().Be(7);
        ((string)outbox.record_id).Should().Be("r-out");
        ((string)outbox.kind).Should().Be("goal_tag");
        ((string)outbox.op).Should().Be("delete");
        ((long)outbox.base_seq).Should().Be(4);
        ((long)outbox.revision).Should().Be(3);
        ((string)outbox.record_key).Should().Be("key-1");
        var rec = c.QuerySingle("SELECT record_id, kind, seq, record_key, confirmed FROM sync_records");
        ((string)rec.record_id).Should().Be("r-rec");
        ((string)rec.kind).Should().Be("tag");
        ((long)rec.seq).Should().Be(12);
        ((string)rec.record_key).Should().Be("key-2");
        ((long)rec.confirmed).Should().Be(0);

        c.Execute("INSERT INTO sync_outbox (record_id, kind, op) VALUES ('s1', 'step_check', 'upsert')");
        c.Execute("INSERT INTO sync_records (record_id, kind, seq) VALUES ('s2', 'step_check', 1)");
        c.ExecuteScalar<long>("SELECT position FROM sync_outbox WHERE record_id = 's1'").Should().Be(8);
        ((Action)(() => c.Execute("INSERT INTO sync_outbox (record_id, kind, op) VALUES ('x', 'x', 'upsert')")))
            .Should().Throw<SqliteException>();
        ((Action)(() => c.Execute("INSERT INTO sync_records (record_id, kind, seq) VALUES ('x', 'x', 1)")))
            .Should().Throw<SqliteException>();
        c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'index'").Should().Contain(
            ["idx_sync_outbox_key", "idx_sync_records_key", "idx_step_checks_period"]);
    }

    [Fact]
    public void Step_checks_unique_per_goal_step_period()
    {
        using var db = new TestDatabase();
        var c = db.Anchor;
        const string insert = """
            INSERT INTO step_checks (id, goal_id, step_id, period_start, checked, updated_at)
            VALUES (@Id, 'g', 's', '2026-12-08', 1, '2026-12-08T12:00:00.0000000+00:00')
            """;
        c.Execute(insert, new { Id = "a" });

        ((Action)(() => c.Execute(insert, new { Id = "b" }))).Should().Throw<SqliteException>();
        c.Execute("""
            INSERT INTO step_checks (id, goal_id, step_id, period_start, checked, updated_at)
            VALUES ('c', 'g', 's', '2026-12-09', 0, '2026-12-08T12:00:00.0000000+00:00')
            """);
    }
}
