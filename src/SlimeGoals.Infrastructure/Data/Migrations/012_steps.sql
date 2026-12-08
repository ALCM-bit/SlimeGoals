-- 012: descrição e etapas nas metas (specs/Descricao_e_etapas_v1.md §4.4).
ALTER TABLE goals ADD COLUMN description TEXT;
ALTER TABLE goals ADD COLUMN steps TEXT NOT NULL DEFAULT '[]';  -- [{"id":"…","text":"…"}], na ordem

-- Sem chave estrangeira: a marca pode chegar antes da meta (§4.3.7).
CREATE TABLE step_checks (
  id TEXT PRIMARY KEY,
  goal_id TEXT NOT NULL,
  step_id TEXT NOT NULL,
  period_start TEXT NOT NULL,
  checked INTEGER NOT NULL CHECK (checked IN (0, 1)),
  updated_at TEXT NOT NULL,
  UNIQUE (goal_id, step_id, period_start)
);
CREATE INDEX idx_step_checks_period ON step_checks(goal_id, period_start);

-- O SQLite não altera um CHECK: sync_outbox e sync_records são recriadas aceitando 'step_check'.
CREATE TABLE sync_outbox_new (
  position INTEGER PRIMARY KEY AUTOINCREMENT,  -- ordem da primeira entrada
  record_id TEXT NOT NULL UNIQUE,
  kind TEXT NOT NULL CHECK (kind IN ('goal', 'checkin', 'tag', 'goal_tag', 'step_check')),
  op TEXT NOT NULL CHECK (op IN ('upsert', 'delete')),
  base_seq INTEGER NOT NULL DEFAULT 0,
  revision INTEGER NOT NULL DEFAULT 1,         -- muda a cada substituição
  record_key TEXT                              -- guardada antes do envio: o aceite pode se perder
);
INSERT INTO sync_outbox_new (position, record_id, kind, op, base_seq, revision, record_key)
SELECT position, record_id, kind, op, base_seq, revision, record_key FROM sync_outbox;
-- Mantém o contador do AUTOINCREMENT, inclusive o de posições já usadas e removidas.
DELETE FROM sqlite_sequence WHERE name = 'sync_outbox_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'sync_outbox_new', seq FROM sqlite_sequence WHERE name = 'sync_outbox';
DROP TABLE sync_outbox;
ALTER TABLE sync_outbox_new RENAME TO sync_outbox;
CREATE INDEX idx_sync_outbox_key ON sync_outbox(record_key);

CREATE TABLE sync_records_new (
  record_id TEXT PRIMARY KEY,
  kind TEXT NOT NULL CHECK (kind IN ('goal', 'checkin', 'tag', 'goal_tag', 'step_check')),
  seq INTEGER NOT NULL,
  record_key TEXT NOT NULL DEFAULT '',
  confirmed INTEGER NOT NULL DEFAULT 1 CHECK (confirmed IN (0, 1))
);
INSERT INTO sync_records_new (record_id, kind, seq, record_key, confirmed)
SELECT record_id, kind, seq, record_key, confirmed FROM sync_records;
DROP TABLE sync_records;
ALTER TABLE sync_records_new RENAME TO sync_records;
CREATE INDEX idx_sync_records_key ON sync_records(record_key);
