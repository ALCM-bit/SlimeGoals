-- 011: a cor das metas e das tags passa das quatro chaves para #RRGGBB (specs/Cores_barra_e_Pomodoro_v1.md §5.3).
-- UPDATEs simples: updated_at não muda e nada entra na fila de sincronização (não há gatilhos). Os outros aparelhos
-- leem as chaves antigas pelos formatos 1 a 3 e chegam à mesma cor.
UPDATE goals SET color = CASE color
  WHEN 'purple' THEN '#B9A3F0'
  WHEN 'pink' THEN '#F0A3C4'
  WHEN 'amber' THEN '#E8B86D'
  WHEN 'green' THEN '#7FD1AE'
  ELSE color
END;

UPDATE tags SET color = CASE color
  WHEN 'purple' THEN '#B9A3F0'
  WHEN 'pink' THEN '#F0A3C4'
  WHEN 'amber' THEN '#E8B86D'
  WHEN 'green' THEN '#7FD1AE'
  ELSE color
END;
