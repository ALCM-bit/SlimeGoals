# Concluídas no Hoje (v1)

> Desenho curto, aprovado pelo autor em 02/12/2026 ("Perfeito"). Os esboços clicáveis ficaram em `.superpowers/brainstorm/` (fora do repositório). Caminho escolhido pelo autor: A, com os quadros de contagem como única troca ("pode ficar só no quadro de a executar e concluídos como você fez, não precisaria de novos botões"). O que não veio do autor está marcado como *Decisão minha*.

## 1. Para que serve

Pedido do autor: "na tela inicial termos uma página para os concluídos… Quando uma meta é fechada no dia ela vai para lá só para não ocupar todo o espaço… assim que ela é concluída vai para essa página por uma transição/animação".

Hoje as metas cumpridas já vão para o fim da lista, esmaecidas e com o selo de concluída (PR #113), mas continuam ocupando espaço. Com muitas metas, o que falta fazer fica espremido entre o que já foi feito.

## 2. Objetivos, o que fica de fora e o que seria um fracasso

**Objetivos**
- A lista do Hoje mostra uma de duas vistas: **Em andamento** (o padrão) ou **Concluídas**.
- A troca é feita pelos quadros de contagem que já existem, ▷ e ✓, no desktop e no celular (no celular, só com ícone desde a decisão 25 do `Planejamento_v3.md`).
- Quando uma meta passa a cumprida, ela sai da vista com uma animação e entra na outra. Ao desfazer, faz o caminho de volta.

**Fica de fora**
- Nenhum controle novo, como abas ou um seletor (pedido do autor).
- Nenhuma mudança no banco, na sincronização ou no Core. "Concluída" continua sendo o `IsMet` de hoje.
- Uma seção recolhível no fim da lista (opção B, descartada pelo autor).

**Seria um fracasso**
- Uma meta sumir sem a pessoa perceber para onde foi.
- O controle de um cronômetro em andamento sumir da mão de quem está usando.
- Desfazer uma conclusão ficar escondido ou exigir mais de dois toques.

## 3. Caminhos considerados

| Caminho | Como seria | Por que sim ou não |
|---|---|---|
| A com seletor | "Em andamento \| Concluídas" ao lado do título da lista | A primeira versão; o autor achou desnecessário um controle a mais |
| **A pelos quadros (escolhido)** | Os quadros de contagem viram a troca | Nada novo na tela; o número de cada vista já está no quadro |
| B, seção recolhível | "Concluídas hoje (n)" fechada no fim da lista | Descartada pelo autor: ele prefere uma "página" própria |

## 4. Como funciona

**Os quadros**
- Os quadros ▷ (em andamento) e ✓ (concluídas) passam a ser botões, alcançáveis pelo teclado e com o nome para leitores de tela que já têm ("Em andamento", "Concluída" ou "Concluídas").
- O quadro da vista aberta fica marcado: borda e fundo de seleção, sempre visíveis e não só no hover.
- No celular, o quadro da Sequência (🔥) continua só informativo.

**A vista aberta**
- O título da lista acompanha a vista aberta: "Suas metas de hoje" no desktop, "Metas de hoje" no celular, ou "Concluídas hoje" nas duas telas.
- Ao abrir o app, ou ao voltar ao Hoje vindo de outra página, a vista é sempre "Em andamento". *Decisão minha*: o que falta é o motivo de abrir o Hoje.
- O filtro de tags vale para a vista aberta. O aviso "Nenhuma meta de hoje com essas tags." considera só essa vista.
- Avisos de vista vazia:
  - "Em andamento" vazia, com metas concluídas: "Tudo feito por hoje."
  - "Concluídas" vazia: "Nenhuma meta concluída hoje ainda."
  - *Decisão minha* (texto).
- O aviso de quando não há meta nenhuma (`EmptyMessage`) continua como está.

**Quando uma meta cumprida conta como concluída**
- O mesmo `IsMet` de hoje: no dia para as metas diárias, na semana para as semanais. Uma meta semanal já cumprida fica em "Concluídas" pelo resto da semana.
- Cartões concluídos mantêm a aparência atual (esmaecidos, com o selo) e todos os controles:
  - "−" e desfazer: a meta volta para "Em andamento" quando deixa de estar cumprida.
  - "+" numa meta de quantidade: continua registrando além do alvo, sem mudar de vista.
  - O cronômetro e o "⋯" continuam como estão.
- **Cronômetro ligado:** um cartão com o cronômetro ligado (rodando ou parado à espera de decisão) fica na vista em que estava, nas duas direções, até o cronômetro acabar (registrado ou descartado). Sem vista anterior, por exemplo ao abrir o app com o cronômetro já ligado numa meta cumprida, ele fica em "Em andamento". Quando o cronômetro acaba, vale a regra de sempre, com a animação se a vista mudar. *Decisão minha*, para o controle não sumir da mão.
- **Faixa do cronômetro:** quando o cartão do cronômetro não está à vista (na outra vista ou escondido pelo filtro de tags), a faixa do cronômetro, a mesma de uma meta fora da lista de hoje, aparece com Parar e Descartar.
- **Ordem:** em cada vista, a mesma de hoje, por data de criação.

**A animação**, nas duas direções:
1. A barra termina de encher ou esvaziar (a animação do PR #120).
2. Com o cartão ainda no lugar, uma pausa curta (~300 ms) para a pessoa ver o resultado.
3. O cartão esmaece, sobe um pouco e diminui de escala, enquanto a altura dele se fecha (~350 ms). Os cartões de baixo sobem juntos, sem salto.
4. O quadro de destino pulsa uma vez e o número dele se atualiza.

Se a vista de destino estiver aberta, por exemplo ao desfazer dentro de "Concluídas", o cartão entra crescendo no lugar dele. Durações finais: *decisão minha*, a ajustar ao ver no app.

## 5. Restrições

- `TodayPageViewModel.LoadAsync` recria os cartões a cada registro. A animação de saída precisa saber que a meta mudou de estado, comparando o `IsMet` anterior pelo id da meta, como a barra do #120 já faz.
- Os cartões não podem trocar de vista antes do fim da animação de saída.
- Desktop (`today-row`) e celular (`card today`) usam o mesmo comportamento. O Android vem junto, porque usa as mesmas Views.
- **Ordem:** começa depois que o PR #120 (barra animada) e a mudança "celular com os padrões do desktop" (decisão 25) estiverem na `main`. Sem PR empilhado.
- `TreatWarningsAsErrors` está ligado e o desenvolvimento segue TDD.
- Telas conferidas na Render em várias larguras.
- **Versão:** é uma funcionalidade sem mudança de banco. A 0.16.0 já saiu, então entra na 0.17.0, num PR `build/versao-0.17.0` próprio.

## 6. O que fica com quem constrói

- Como a View sabe da troca: estado no ViewModel, por exemplo `IsLeaving` por cartão e `ShowCompleted` na página, com transições de Avalonia ou animações em código.
- A forma exata do pulso no quadro.
- Os testes:
  - a troca de vista;
  - a vista padrão ao voltar ao Hoje;
  - o filtro por vista;
  - o cronômetro ligado segurando o cartão;
  - a meta de quantidade acima do alvo;
  - os avisos de vista vazia.
