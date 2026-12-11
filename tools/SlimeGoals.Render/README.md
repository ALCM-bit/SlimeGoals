# SlimeGoals.Render

Ferramenta de desenvolvimento que renderiza as telas do app sem janela (Avalonia Headless + Skia) e grava PNGs para conferência visual. Fica fora da solução: `dotnet test --solution SlimeGoals.slnx` não a compila.

## Uso

```
dotnet run --project tools/SlimeGoals.Render -- <pasta-saída> [phone|desktop|all|mascot|narrow|time|account|mini|sync-warning|today-filter|today-details|goal-edit-steps|wide|sidebar|loading|today-notifications]
```

```
dotnet run --project tools/SlimeGoals.Render -- <XDG_DATA_HOME de desenvolvimento> seed
```

O modo `seed` não grava PNG: popula `<pasta>/SlimeGoals/slimegoals.db` (criado e migrado se faltar) com a amostra descrita em "Dados", para abrir o app de desenvolvimento com metas. Recusa a pasta de dados real (`~/.local/share`) e um banco que já tem metas.

Sem o segundo argumento, vale `all`. Grava um PNG por tela e tamanho, sempre o `ShellView` inteiro:

- `today-<tamanho>.png`, `goals-<tamanho>.png`, `goal-edit-<tamanho>.png`, `goal-edit-tags-<tamanho>.png` (o quadro de tags, rolado até ele, com um chip marcado e outro recém-criado), `goal-edit-end-<tamanho>.png` (o formulário rolado até o fim),
  `reports-week-<tamanho>.png`, `reports-month-<tamanho>.png`, `settings-<tamanho>.png` (a lista de grupos) e
  `settings-<grupo>-<tamanho>.png` para cada grupo que a plataforma tem (`reminders`, `tags`, `window`, `general`, `about`) e `settings-tags-edit-<tamanho>.png` (Configurações › Tags com uma linha em cada estado: cores, edição com erro, junção, exclusão e o campo de nova tag);
- `<tamanho>` é `phone` (412×915) ou `desktop` (1100×720).

O modo `today-filter` (também incluído no `all`) grava o Hoje com o filtro de tags a 320, 360, 412 e 1100 px, como `<cena>-<largura>.png`: `today-filter-idle` (a linha de chips sem seleção), `today-filter` (duas tags marcadas: "✕ Limpar" fixo e "x de y metas"), `today-filter-single` (uma tag que esconde cartões) e `today-filter-empty` (nenhuma meta de hoje com tag: a linha de filtros some). Só a 1100 px, os balões do desktop (decisão 19), capturados sozinhos porque o balão é outro TopLevel: `today-all-tags` ("Todas as tags" com a busca "s" e "saúde" marcada) `today-more-tags` (o "+N" da primeira meta); e, na janela, `today-bell-paused` (os lembretes pausados pelo sino: o sino cortado). A mensagem "Nenhuma meta de hoje com essas tags." não tem captura: é uma defesa que hoje não se alcança, porque uma tag marcada sempre tem meta na lista (ao sair a última, ela deixa a seleção). O `all` grava só 412 e 1100 px nas demais telas; `narrow` acrescenta 320 e 360. Grava também o Hoje sem metas, numa amostra vazia, a 360 e 1100 px (`today-empty-<largura>.png`): o aviso fica logo abaixo do cabeçalho.

O modo `today-details` (também incluído no `all`) grava os detalhes da "Aula de inglês" (spec Descricao_e_etapas_v1 §4.7) a 320, 360, 412, 900 (a janela mínima do desktop) e 1100 px: `today-details-card` (o cartão, ou a linha, rolado até a vista, com o indicador "1 de 3 etapas"), `today-details` (a folha no celular e a janela no desktop, com a primeira etapa marcada) e `today-details-done` (as três marcadas: "Todas as etapas feitas" e o botão principal em destaque). Depois desmarca as que marcou, e a amostra segue igual.

O modo `today-notifications` (também incluído no `all`) grava o Hoje com o carrossel da próxima notificação (spec Carrossel_de_notificacoes_v1 §4) a 320, 360, 412, 900 (a janela mínima do desktop) e 1100 px: `today-notifications-<largura>.png` (a primeira posição, com a ‹ desligada), `today-notifications-middle-<largura>.png` (a segunda; no desktop, o cartão do mesmo tamanho da primeira) e `today-notifications-long-<largura>.png` (a posição da "Aula de inglês com a professora particular às terças", o título longo, quando ela tem lembrete pela frente). A amostra precisa de mais de uma meta com lembrete; se não tiver, a ferramenta para com erro. Depois volta à primeira posição.

O modo `wide` grava o Hoje numa janela larga, a 1440×900, 1920×1080 e 2544×1358 (`today-wide-<largura>.png`), na `MainWindow` de verdade, com o zoom das janelas grandes (`UiScale`: 1,125×, 1,35× e 1,7×): as metas em linhas e o resumo, com "Esta semana", na coluna da direita (decisão 16). O `desktop` (1100×720) mostra a outra forma do desktop, com o destaque e os blocos numa faixa acima das linhas.

O modo `sidebar` grava a barra lateral aberta e recolhida (decisão 23), no Hoje e nas Metas, a 1100×720 e 1280×800 (`sidebar-<open|collapsed>-<today|goals>-<largura>.png`). A 1100 px, recolhida, o Hoje já mostra o resumo na coluna da direita.

O modo `loading` grava a abertura do Hoje com a conta sincronizando (spec Abertura e sincronização §4), sobre a `SampleAccount` com `Activity = Running`, numa janela 320×800 e 360×800 (celular), 900×720 (forma do topo) e 1440×900 (resumo ao lado). O limite de 1,5 s da espera corre no relógio de verdade:

- `today-skeleton-<largura>.png` (320, 360, 900 e 1440): o esqueleto, logo depois de o Hoje aparecer; só o título e o sino são de verdade. A 360 px, também `today-skeleton-gleam-360.png`, meio segundo antes, com o brilho em outro ponto (as duas juntas mostram que ele corre);
- `today-sync-<largura>.png` (320, 360 e 1440): passado o limite, os dados do aparelho com a faixa "Sincronizando…" no alto da lista (no celular, acima do cartão da próxima notificação);
- `today-sync-failed-<largura>.png` (320, 360 e 1440): o ciclo terminou com falha, e a faixa vira o aviso "Não deu para sincronizar agora", na cor de aviso e sem o spinner.

Uma máquina lenta pode passar do limite antes da captura do esqueleto: a ferramenta avisa no terminal.

O modo `account` grava a seção "Sincronização" de Configurações sobre uma conta falsa (`SampleAccount`, em `Sample.cs`: nenhuma rede, códigos de mentira), a 320×1400, 360×1400, 900×800 e 1100×800, como `account-<tela>-<largura>.png`:

- estados da seção: `signed-out`, `signed-in-error` (com `last_error`), `session-expired`, `vault-locked`, `session-unreadable`, `insecure-session`, `untrusted-app`, `rooted`;
- Sincronizar agora: `sync-running` (ciclo preso, com "Sincronizando…"), `sync-done` e `sync-failed` (a linha e, abaixo, a faixa com o motivo);
- subpáginas: `register`, `recovery-code`, `confirm`, `login`, `login-busy` (operação presa, com a barra de ocupado), `login-error`, `recover`, `recovered-code`, `reauthenticate`, `change-password`, `devices`, `sign-out` (aviso com 3 pendências), `delete-account`.

O cadastro pendente da conta falsa usa o construtor interno de `PendingRegistration` (`InternalsVisibleTo` no `SlimeGoals.Sync.csproj`).

O modo `narrow` grava o editor de meta com a confirmação de exclusão a 320 e 360 px (`goal-edit-delete-<largura>.png`) e o Hoje com um cronômetro rodando a 320, 360, 900 e 1100 px (900 é a janela estreita do desktop, com a data do cabeçalho perto do sino) (`today-timer-<largura>.png`, com o nome gravado; `today-timer-edit-<largura>.png`, com o nome em edição; `today-timer-switch-<largura>.png`, trocando de tarefa; `today-chunks-<largura>.png`, com os trechos de hoje abertos; `today-chunk-edit-<largura>.png`, ajustando um trecho; `today-panel-<largura>.png`, o painel de lançar tempo; `today-timer-stopped-<largura>.png`, a conferência do cronômetro parado): é o cartão mais apertado, com o tempo, o botão de parar e o de mais opções.

O modo `time` (também incluído no `narrow`) grava a aba Tempo (Pomodoro) a 320×640, 360×760, 412×915, 1100×720 e 1080×1920 (monitor de pé: a sessão no meio da altura e o relógio maior), como `<cena>-<largura>.png`, numa sessão de exemplo (plano 40/20/60/30 min, 2 rodadas, meta Leitura) que o relógio de cena (`SceneClock`, em `Sample.cs`) avança:

- preparo: `time-prepare` (a sequência montada) e `time-block-edit` (o terceiro bloco aberto para editar);
- sessão: `time-running` (foco com a subatividade), `time-switch` (trocando de subatividade), `time-paused`, `time-waiting` (foco acabou, esperando o toque), `time-waiting-break` (pausa acabou), `time-review` (conferência depois de mais de 30 min parado), `time-confirm-end` (✕ na pausa) e `time-confirm-end-focus` (✕ no foco, com "Encerrar sem contar este foco");
- fim: `time-end-linked` (com meta), `time-end-unassigned` (sem meta, com dois trechos), `time-discard` (confirmação de descartar) e `time-create-goal` (o editor de meta aberto pela aba Tempo);
- `today-focus-band`: o Hoje com a faixa da sessão terminada sem meta ("Pomodoro concluído"), a 915 px de altura no celular.

O modo `mini` grava a janelinha do cronômetro (a `MiniTimerWindow` de verdade, sobre um fundo cinza com 24 px de folga em volta do cartão para os cantos aparecerem), rodando há 23 min 51 s: `mini-timer.png` com a meta "Leitura", `mini-timer-long.png` com o título longo de exemplo, para ver o corte com reticências, e `mini-timer-hover.png` com o "×" de esconder à vista, como fica com o mouse sobre a janelinha. Compare com `specs/design/cronometro-janelinha-prototipo.png` (opção A).

O modo `mascot` grava só `mascot.png`: as quatro poses do slime (dormindo, parado, feliz, comemorando), lado a lado em 160×160 sobre o `HeroBrush`, com o nome acessível embaixo. O quadro é capturado cerca de 0,8 s depois de montar a tela, com as animações já em andamento.

## Tema

O app só tem o tema escuro (`RequestedThemeVariant="Dark"` em `App.axaml`, sem paleta clara), então as telas saem só nele.

## Dados

Um banco SQLite temporário (`slimegoals-render-<guid>.db` em `Path.GetTempPath()`), apagado ao final; nunca toca o banco do app.
Quatro metas de exemplo (Beber água, Leitura, Treino, Aula de inglês, esta com descrição e três etapas, a primeira marcada), com tags (as três padrão e mais algumas, uma delas, "trabalho", sem meta) e registros dos últimos 10 dias. O relógio é o do sistema, menos no Pomodoro (`FocusService` e a aba Tempo), que usa um relógio de cena parado (`SceneClock`) que só anda quando a cena manda.

## Observações

- A variação `phone` monta o shell com as capacidades do Android (`PlatformCapabilities(true, false, false, false)` e uma porta de permissões falsa com tudo negado, para o aviso aparecer): lembretes em Hoje, sem as seções Geral e Janela nas Configurações e sem "Sair"; a `desktop`, com `PlatformCapabilities.Desktop`.
- A `RenderApp` espelha os `DataTemplates` do `App.axaml`: ao criar uma página nova, registre-a nos dois lugares. Os modelos casam só com uma instância do tipo (como o `DataType` do XAML): um `FuncDataTemplate<T>` simples também casaria com nulo, e um ComboBox sem seleção desenharia uma página inteira dentro dele.
- O slime sai no quadro parado da pose (partes da pose visíveis, sem movimento): a janela headless não fica ativa, então a pseudo-classe `:live` não liga. É o esperado; a captura não precisa da animação.
