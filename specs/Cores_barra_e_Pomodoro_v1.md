# Cores personalizadas, barra animada e Pomodoro na tela alta (v1)

> Desenho aprovado pelo autor em 02/12/2026. São três mudanças independentes, entregues nesta ordem e cada uma no seu PR: **barra → Pomodoro → cores**. Caminho escolhido para as cores: **paleta maior + "personalizada"** (A), guardando **toda cor como RGB** (jeito 1). As escolhas que não vieram do autor estão marcadas como *Decisão minha*.

## 1. Para que serve

Pedido do autor (02/12/2026):

- **Cores:** "mais opções de cores para as metas e as tags", com a possibilidade de "montar a específica via um seletor na roda de cores". Hoje são só quatro.
- **Barra:** "a marcação e desmarcação está meio morta, dura". Uma animação da barra enchendo ajuda.
- **Pomodoro:** numa tela vertical, o relógio "fica no começo da tela em vez de ficar centralizado". Ele deveria ficar no meio e crescer com o espaço disponível.

## 2. Objetivos, o que fica de fora e o que seria um fracasso

**Objetivos**
- 12 cores prontas e uma opção **Personalizada** com roda de cores, nas metas e nas tags.
- A barra de progresso do Hoje enche e esvazia com animação quando a pessoa marca ou desmarca.
- O Pomodoro, com a sessão rodando, fica centralizado na vertical em qualquer tela, e o relógio cresce numa tela alta.

**Fica de fora**
- Tema claro: o app só tem o tema escuro, e a conta do fundo suave (§5.3) é feita para ele.
- Animação nos Relatórios, que é uma tela de consulta.
- Mudar o preparo do Pomodoro (a sequência e a meta): ele continua no topo, como um formulário.

**Seria um fracasso se**
- uma meta ou tag que já existe mudasse visivelmente de cor depois da atualização;
- um aparelho antigo perdesse dados ou apagasse cores ao receber o formato novo;
- uma cor personalizada deixasse o ícone ilegível no fundo escuro;
- o seletor ficasse apertado ou cortado a 320 px;
- a barra animasse sozinha ao abrir o Hoje ou ao trocar o filtro de tags, em vez de só quando o valor muda;
- o relógio do Pomodoro ficasse cortado ou empurrasse os controles para fora da tela.

## 3. Barra animada (PR 1)

- `ProgressBar.goal` dos cartões do Hoje e `ProgressBar.hero` (progresso da semana) ganham uma transição no `Value`: **300 ms, desacelerando no fim** (ease-out). Ela vale para encher e para esvaziar. *Decisão minha.*
- **Só a mudança anima.** Ao abrir o Hoje, ao rolar e quando o filtro de tags mostra um cartão de novo, a barra já aparece no valor certo. A barra dos Relatórios usa a mesma classe `goal`. Por isso, a transição entra por uma classe própria (ex.: `animated`) só nas barras do Hoje, ou por outro meio que o construtor achar mais limpo.
- Sem mudança de ViewModel: é só estilo e visual. A verificação é visual (Render e o app aberto), mais um teste de App se houver como observar a transição de forma estável.

### 3.1 A barra anda no toque (05/12/2026)

O autor sentiu um atraso entre o clique e a barra. A animação só começava depois da gravação, de duas leituras do dia (o aviso da própria escrita no `DataChangeNotifier` pedia uma segunda) e da recriação dos cartões. Aprovado pelo autor:

- **Valor esperado na hora.** Em ✓, ✕, +, − e no painel de tempo, o cartão mostra logo no texto e na barra o total que o ajuste vai deixar. A recarga troca o cartão pelo valor gravado. Um ajuste que o serviço vai recusar (abaixo de zero, conclusão acima de 1) não muda nada antes. No erro de validação do painel, que não recarrega, o cartão volta ao valor gravado. O selo "concluída" e a partida para a outra vista continuam esperando a recarga.
- **Uma recarga por toque.** Enquanto a ação da página roda, o aviso da escrita não pede outra recarga, porque a página já recarrega em seguida. Um aviso de fora que chega nesse meio-tempo fica anotado: se a ação terminar sem recarga (erro de validação do painel), a página recarrega mesmo assim.
- **A barra recriada continua a animação.** Se o cartão é recriado no meio dos 300 ms, a barra nova parte do ponto em que a antiga estava e termina o mesmo caminho no tempo que faltava (`ResumedEasing`), em vez de pular para o fim.
- **Retorno do botão.** Os botões de ícone do cartão afundam para 92% enquanto pressionados (80 ms) e voltam ao soltar. É uma compressão, não um bounce: o bounce viria depois do clique, quando a barra já está andando. *Decisão minha.*

## 4. Pomodoro na tela alta (PR 2)

Hoje, só o layout estreito (`compact`, celular) centraliza a sessão. No desktop, `DockPanel.focus-page` fica com `VerticalAlignment="Top"` e o relógio tem 96 px fixos.

1. **Centralizar:** com a sessão rodando, esperando o toque ou na tela de fim, o bloco inteiro (relógio, subatividade e controles) fica no meio da altura visível também no desktop. Os controles continuam logo abaixo do conteúdo no desktop e presos embaixo no celular, como hoje. O preparo continua no topo.
2. **Crescer:** o relógio grande (minutos sobre segundos) aumenta com a altura visível, de **96 px até 192 px**, em proporção linear à altura que sobra. A versão de uma linha (`focus-digits small`) e os controles não mudam de tamanho. A coluna (`focus-column`, até 560 px) não muda, porque 192 px ainda cabem nela. *Decisão minha:* o limite de 192 px e a proporção serão ajustados vendo a Render.
3. **Sem corte:** numa janela baixa, o conteúdo continua rolando a partir do topo, como hoje. Centralizar não pode esconder a parte de cima.
4. **Verificação:** o modo `time` da Render ganha um tamanho de desktop vertical (ex.: 1080 × 1920) além dos quatro atuais. Os PNGs de antes e depois são conferidos.

## 5. Cores (PR 3)

### 5.1 Modelo

- `GoalColor` deixa de ser `enum` e vira um `readonly record struct` do Core com o RGB (três bytes, sempre opaco). É usado pela meta (`Goal.Color`) e pela tag (`Tag.Color`).
- **Texto canônico:** `#RRGGBB`, com letras maiúsculas, devolvido por `ToString()`. `GoalColor.Parse` aceita `#` seguido de seis dígitos hexadecimais, em maiúsculas ou minúsculas. Entrada inválida dá `FormatException`, como nos outros valores do banco e da sincronização.
- **Paleta:** uma lista fixa de 12 cores no Core (`GoalColor.Palette`), na ordem abaixo. As quatro primeiras são as de hoje, com o mesmo tom de ícone. Os nomes são usados no tooltip e na acessibilidade.

  | # | Nome     | Ícone     | Origem |
  |---|----------|-----------|--------|
  | 1 | Roxo     | `#B9A3F0` | atual (`purple`) |
  | 2 | Rosa     | `#F0A3C4` | atual (`pink`) |
  | 3 | Âmbar    | `#E8B86D` | atual (`amber`) |
  | 4 | Verde    | `#7FD1AE` | atual (`green`) |
  | 5 | Azul     | `#8FB4F0` | nova |
  | 6 | Ciano    | `#7FC9D6` | nova |
  | 7 | Coral    | `#F2A391` | nova |
  | 8 | Amarelo  | `#E6D47A` | nova |
  | 9 | Lima     | `#B5D67F` | nova |
  | 10 | Magenta | `#D9A3F0` | nova |
  | 11 | Areia   | `#D6C2A3` | nova |
  | 12 | Cinza   | `#B4B0C2` | nova |

  *Decisão minha:* os oito tons novos são uma proposta. Eles têm a mesma luminosidade pastel das quatro atuais e foram espalhados pela roda. Os valores finais são acertados vendo a Render, mas as quatro primeiras não mudam.
- `GoalColor.Purple`, `Pink`, `Amber` e `Green` continuam existindo como propriedades estáticas, para os usos fixos: `RunningTimerWatcher.SessionColor`, `DefaultTags` e o padrão de meta nova.
- **Cor das tags novas:** `TagService.PickColor` passa a percorrer as 12 cores e, com todas em uso, usa a da posição `visíveis mod 12`. Uma cor personalizada em uso não ocupa lugar da paleta.

### 5.2 Banco e sincronização

- **Migração** (próximo número em `Migrations/`): em `goals.color` e `tags.color`, `purple` vira `#B9A3F0`, `pink` vira `#F0A3C4`, `amber` vira `#E8B86D` e `green` vira `#7FD1AE`. A coluna continua `TEXT NOT NULL`. A `sync_outbox` não guarda conteúdo, por isso não precisa de migração.
- `GoalRow` e `TagRows` passam a ler e gravar com `GoalColor.Parse`/`ToString()`.
- **Formato 4** da sincronização (`SyncCodec.FormatVersion = 4`): a meta e a tag levam a cor como `#RRGGBB`. Fora a cor, nada muda nos outros registros.
- **Leitura dos formatos 1 a 3:** a cor chega como o nome do antigo `enum` (`Purple`, `Pink`, `Amber`, `Green`, com maiúscula: o codec gravava `ToString()`; o banco é que usava minúsculas) e é convertida pela mesma tabela da migração. Isso cobre um aparelho que ainda não atualizou e os registros guardados como ilegíveis ou pendentes. `SyncCodec.DecodeTag` passa a receber a versão, como `DecodeGoal`.
- **Aparelho antigo** (≤ 0.15.x) que recebe o formato 4 pausa a sincronização com "atualize o app", sem perder nada. É o mesmo caminho do formato 3 (Tags_v1 §4.4.2). Por isso, o Linux e o Galaxy são atualizados juntos.
- O servidor guarda o conteúdo cifrado e não olha a cor: nada muda nele.

### 5.3 Os dois tons na tela

- **Ícone (Fg):** a própria cor.
- **Fundo suave (Bg):** uma conta única para todas as cores, no App (no conversor, com cache por cor). Ela usa o mesmo matiz da cor, saturação `min(0,33; saturação da cor)` e luminosidade `0,18` (HSL). Os fundos atuais foram medidos e estão perto disso (L de 0,16 a 0,20, S de 0,27 a 0,37). Um teste confere que os quatro fundos calculados ficam perto dos atuais (ex.: até 12 por canal) e que um cinza dá um fundo cinza. *Decisão minha.*
- `GoalColorToBrushConverter` deixa de procurar `Goal{Cor}Bg/Fg` no tema e passa a calcular os dois tons. Os oito tokens `Goal*Bg/Fg` saem de `Theme.axaml`. Hoje, `focus-digits.break` usa `GoalGreenFg`: ele passa a usar um token próprio do Pomodoro com o mesmo valor.
- `TagChipBrushConverter` usa a mesma conta.

### 5.4 O seletor

Um controle reaproveitável (ex.: `ColorChoice`) é usado na edição da meta e em Configurações › Tags:

```
 Cor
 ●  ●  ●  ●  ●  ●  ●  ●
 ●  ●  ●  ●  ◐            ← ◐ = Personalizada
 ┌──────────────────────────────┐
 │        (  roda de cores  )   │  ← só com "Personalizada" aberta
 │  #7FB2E5                     │
 │                     [Pronto] │
 └──────────────────────────────┘
```

- **12 bolinhas e a 13ª, "Personalizada"**, num `WrapPanel` que quebra a linha a 320 px. A 13ª mostra um anel com o espectro. Com uma cor personalizada escolhida, ela mostra essa cor e o anel de selecionada.
- **Tocar na Personalizada** abre, logo abaixo, um painel com o `ColorView` do pacote `Avalonia.Controls.ColorPicker` (12.2.0, mesma versão do Avalonia, entra em `AvaloniaVersion`). O espectro é em anel, com um campo de texto `#RRGGBB` e um botão "Pronto". A cor escolhida vale na hora: na meta, só ao salvar o formulário, como as outras escolhas; na tag, ao tocar em "Pronto", como a troca de cor de hoje. Os outros controles do `ColorView` ficam ocultos (abas, alfa, paleta própria).
- **Legibilidade:** o espectro fica limitado a **valor (HSV) ≥ 0,70**. O campo de texto aplica o mesmo limite: um tom escuro digitado sobe até o mínimo. O limite é só do seletor: o Core aceita qualquer `#RRGGBB`, porque a cor é um dado que vem do banco e da sincronização. *Decisão minha.*
- **Uma cor personalizada que é igual a uma da paleta** aparece como essa bolinha da paleta.
- Sem controles que só aparecem com o mouse por cima (regra do projeto).
- O `ColorView` precisa funcionar no Android (toque) e caber a 320 px. Se não couber, o anel encolhe até caber.

### 5.5 O que mais muda

- `ColorOption` passa a ter nome e `GoalColor`. As listas de cores de `GoalEditViewModel` e `TagsSettingsViewModel` vêm de `GoalColor.Palette`.
- **Render:** a amostra ganha uma meta com cor personalizada e uma tag com cor nova. O modo que mostra a edição da meta e as Configurações › Tags passa a mostrar também o painel Personalizada aberto.
- `specs/Planejamento_v3.md` §11: a tabela da paleta aponta para esta spec.
- Testes que usam `GoalColor.X` continuam compilando com as propriedades estáticas. Os testes de codec ganham o formato 4 e a leitura das chaves antigas. Os de migração ganham a conversão.

## 6. Versão

O autor pediu que a versão acompanhe o impacto. A versão é trocada num PR `build/versao-…` próprio, como nas anteriores.

- **Barra e Pomodoro:** acabamento visual, sem dado novo. **0.15.5**, depois que os dois PRs entrarem.
- **Cores:** muda o banco, a sincronização (formato 4) e obriga a atualizar os dois aparelhos juntos. **0.16.0**.

## 7. Fica para o construtor

- Como restringir a transição da barra às do Hoje e como evitar a animação na primeira exibição (§3).
- A fórmula exata do tamanho do relógio, entre 96 e 192 px (§4.2).
- Os valores finais dos oito tons novos, mantendo as quatro primeiras (§5.1).
- Como restringir o valor mínimo no `ColorView` (propriedades do espectro ou ajuste ao gravar).
