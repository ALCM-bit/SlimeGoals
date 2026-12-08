using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using SlimeGoals.Core.Sync;

namespace SlimeGoals.Infrastructure.Data;

/// <summary>Fila local de sincronização. Os repositórios chamam dentro da transação que grava o dado.</summary>
internal static class SyncOutbox
{
    public const string Goal = "goal";
    public const string Checkin = "checkin";
    public const string Tag = "tag";
    public const string GoalTag = "goal_tag";
    public const string StepCheck = "step_check";

    /// <summary>O tipo do registro a partir da coluna <c>kind</c>. O CHECK da tabela só aceita os cinco nomes.</summary>
    public static SyncRecordKind KindOf(string name) => name switch
    {
        Goal => SyncRecordKind.Goal,
        Checkin => SyncRecordKind.Checkin,
        Tag => SyncRecordKind.Tag,
        GoalTag => SyncRecordKind.GoalTag,
        StepCheck => SyncRecordKind.StepCheck,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Tipo de registro desconhecido."),
    };

    /// <summary>O nome da coluna <c>kind</c> para o tipo do registro.</summary>
    public static string NameOf(SyncRecordKind kind) => kind switch
    {
        SyncRecordKind.Goal => Goal,
        SyncRecordKind.Checkin => Checkin,
        SyncRecordKind.Tag => Tag,
        SyncRecordKind.GoalTag => GoalTag,
        SyncRecordKind.StepCheck => StepCheck,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de registro desconhecido."),
    };

    private const string ReplaceOnConflict =
        " ON CONFLICT (record_id) DO UPDATE SET op = excluded.op, base_seq = excluded.base_seq, revision = revision + 1;";

    /// <summary>
    /// Enfileira o registro como upsert. Sem efeito com a sincronização desligada; se já havia
    /// entrada, ela é substituída e mantém a posição.
    /// </summary>
    public static Task EnqueueAsync(SqliteConnection c, IDbTransaction tx, Guid recordId, string kind, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO sync_outbox (record_id, kind, op, base_seq)
            SELECT @Id, @Kind, 'upsert', COALESCE((SELECT seq FROM sync_records WHERE record_id = @Id), 0)
            WHERE (SELECT enabled FROM sync_state) = 1
            """ + ReplaceOnConflict, new { Id = SqlText.Id(recordId), Kind = kind }, tx, cancellationToken: ct));

    /// <summary>
    /// Põe o registro na fila como upsert com a base <paramref name="baseSeq"/>, substituindo a entrada que houver. Só para
    /// quem aplica o que chega do servidor, com a sincronização ligada.
    /// </summary>
    public static Task EnqueueUpsertAsync(SqliteConnection c, IDbTransaction tx, Guid recordId, string kind, long baseSeq,
        CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(
            "INSERT INTO sync_outbox (record_id, kind, op, base_seq) VALUES (@Id, @Kind, 'upsert', @Seq)" + ReplaceOnConflict,
            new { Id = SqlText.Id(recordId), Kind = kind, Seq = baseSeq }, tx, cancellationToken: ct));

    /// <summary>
    /// Leva a exclusão de um registro para a fila. O que o servidor já conhece vira exclusão com a base dele. O que não está
    /// no mapa mas já ganhou chave (envio no ar ou aceite perdido) pode ter chegado ao servidor: vira exclusão com base 0,
    /// senão o <c>pull</c> o traz de volta. Só o que nunca ganhou chave sai da fila. Sem efeito com a sincronização desligada.
    /// </summary>
    public static async Task EnqueueDeletionAsync(SqliteConnection c, IDbTransaction tx, Guid recordId, string kind, CancellationToken ct)
    {
        if (await c.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT enabled FROM sync_state", transaction: tx, cancellationToken: ct)) != 1)
            return;

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO sync_outbox (record_id, kind, op, base_seq)
            SELECT r.record_id, @Kind, 'delete', r.seq FROM sync_records r WHERE r.record_id = @Id
            """ + ReplaceOnConflict + """
            DELETE FROM sync_outbox WHERE record_id = @Id AND record_key IS NULL
              AND record_id NOT IN (SELECT record_id FROM sync_records);
            UPDATE sync_outbox SET op = 'delete', base_seq = 0, revision = revision + 1
            WHERE record_id = @Id AND op = 'upsert' AND record_id NOT IN (SELECT record_id FROM sync_records);
            """, new { Id = SqlText.Id(recordId), Kind = kind }, tx, cancellationToken: ct));
    }

    /// <summary>
    /// Leva a exclusão da meta, de seus registros, de suas ligações com tags e das marcas de etapas para a fila. Chamar antes dos DELETE, com os registros
    /// ainda presentes. O que o servidor já conhece vira exclusão; o que nunca foi enviado só sai da fila.
    /// </summary>
    public static async Task EnqueueGoalDeletionAsync(SqliteConnection c, IDbTransaction tx, Guid goalId, CancellationToken ct)
    {
        var parameters = new { Id = SqlText.Id(goalId) };
        if (await c.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT enabled FROM sync_state", transaction: tx, cancellationToken: ct)) != 1)
            return;

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO sync_outbox (record_id, kind, op, base_seq)
            SELECT t.id, t.kind, 'delete', r.seq
            FROM (SELECT id, 'checkin' AS kind FROM checkins WHERE goal_id = @Id
                  UNION ALL
                  SELECT id, 'goal_tag' AS kind FROM goal_tags WHERE goal_id = @Id
                  UNION ALL
                  SELECT id, 'step_check' AS kind FROM step_checks WHERE goal_id = @Id
                  UNION ALL
                  SELECT id, 'goal' AS kind FROM goals WHERE id = @Id) t
            JOIN sync_records r ON r.record_id = t.id
            WHERE 1
            """ + ReplaceOnConflict + """
            DELETE FROM sync_outbox
            WHERE record_id NOT IN (SELECT record_id FROM sync_records)
              AND (record_id = @Id OR record_id IN (SELECT id FROM checkins WHERE goal_id = @Id)
                   OR record_id IN (SELECT id FROM goal_tags WHERE goal_id = @Id)
                   OR record_id IN (SELECT id FROM step_checks WHERE goal_id = @Id));
            INSERT OR IGNORE INTO sync_tombstones (goal_id) VALUES (@Id);
            DELETE FROM sync_pending WHERE goal_id = @Id;
            """, parameters, tx, cancellationToken: ct));
    }
}
