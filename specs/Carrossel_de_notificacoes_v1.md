# Carrossel de notificações (v1)

> Desenho curto, ainda não aprovado pelo autor. Escolhas do autor em 08/12/2026: um item por meta ("A, um por meta") e o carrossel com setas ("A 1, carrossel com setas"). O que não veio do autor está marcado como *Decisão minha*.

## 1. Para que serve

Pedido do autor: a área no alto do Hoje que mostra a próxima notificação "deveria ser um carrossel talvez, que liste todas, com a mais próxima sempre na frente, mas se o meu usuário quiser ele consegue ver as próximas ali".

Hoje o cartão "Próxima notificação" mostra um lembrete só, o mais próximo entre todas as metas. Fica ao lado do sino no desktop e abaixo do título no celular. Para saber quando vem o lembrete de outra meta, é preciso abrir cada meta.

## 2. Objetivos, o que fica de fora e o que seria um fracasso

**Objetivos**
- O cartão passa a ter uma posição para cada meta com lembrete. Cada posição mostra o próximo disparo daquela meta, e as posições seguem a ordem de horário.
- A primeira posição é sempre a mais próxima, e é ela que aparece ao abrir o Hoje.
- Setas ‹ › passam de uma posição para outra. No celular também dá para deslizar o dedo.

**Fica de fora**
- Vários disparos da mesma meta. Uma meta de hora em hora aparece uma vez, com o próximo horário (escolha do autor).
- Lista aberta por cima da página (caminho 2, descartado pelo autor).
- Passar sozinho de uma posição para outra.
- Mudanças no Core, no banco ou na sincronização: `ReminderService.UpcomingAsync` já devolve o próximo disparo de cada meta, até 14 dias à frente, em ordem de horário.

**Seria um fracasso**
- O cartão mostrar outra meta que não a mais próxima sem a pessoa ter pedido.
- As setas pularem de lugar enquanto se passa pelas posições.
- Algo cortado no celular a 320 px.

## 3. Caminhos considerados

| Caminho | Como seria | Por que sim ou não |
|---|---|---|
| **1. Carrossel com setas (escolhido)** | O mesmo cartão, com ‹ › e "1 de N" | Ocupa o mesmo espaço; a mais próxima fica na frente e as outras a um toque |
| 2. Cartão que abre uma lista | Um toque mostra todas por cima da página | Vê tudo de uma vez, mas deixa de ser um carrossel e cobre a tela; descartado pelo autor |
| Todos os disparos de hoje | Cada horário vira uma posição | Uma meta de hora em hora enche o carrossel; descartado pelo autor |

## 4. Como funciona

```
┌───────────────────────────────────────────┐
│ 🔔 Próxima notificação         1 de 4      │
│ ‹  Beber água                   em 2 h   › │
│    Hoje às 13:42                           │
└───────────────────────────────────────────┘
```

**O cartão**
- Cada posição mostra, como hoje:
  - o título da meta;
  - o horário: "Hoje às 13:42", "Amanhã às 08:00", "Sábado às 08:00" ou "11 de novembro às 08:00";
  - o "em X min", só quando o disparo é hoje.
- O rótulo continua "Próxima notificação" em todas as posições. *Decisão minha:* trocar o rótulo por posição ("Depois") confundiria mais do que ajuda, e o "1 de N" já diz onde se está.
- "1 de N" fica no alto, à direita do rótulo, só quando há mais de uma meta.

**As setas**
- ‹ volta uma posição, e › avança uma.
- Ficam sempre à vista, sem depender do mouse em cima.
- Na primeira posição a ‹ fica desligada, e na última a ›. *Decisão minha:* sem dar a volta do fim para o começo, para a primeira posição continuar sendo "a mais próxima".
- Nomes para leitores de tela: "Ver notificação anterior" e "Ver notificação seguinte".
- Com o foco no cartão, as teclas ← e → fazem o mesmo. *Decisão minha.*
- Com uma meta só, não há setas nem "1 de N": o cartão fica como é hoje.

**Deslizar no celular**
- Arrastar para a esquerda avança, e para a direita volta. O toque curto não faz nada novo.

**Volta para a mais próxima** (*decisão minha*, para cumprir "a mais próxima sempre na frente")
- Ao entrar no Hoje, o cartão começa na primeira posição.
- Quem está na primeira posição continua nela quando a lista muda. Assim, quando a da frente dispara e o próximo horário dela vai para o fim, a nova mais próxima aparece sozinha.
- Quem passou para outra posição continua vendo a mesma meta enquanto ela estiver na lista, mesmo que a ordem mude. Se ela sair da lista, o cartão volta para a primeira posição.

**O que não muda**
- Com os lembretes pausados, o cartão mostra "Lembretes pausados" e "Retomar", sem setas.
- A bolinha do sino continua dizendo se ainda há lembrete hoje.
- O cartão segue no mesmo lugar: ao lado do sino no desktop e abaixo do título no celular.

**Largura**
- *Decisão minha:* no desktop o cartão tem largura fixa enquanto se passa pelas posições, a do item mais largo, com o mesmo limite de hoje. Assim as setas não mudam de lugar.
- No celular o cartão ocupa a largura da página, e o título termina em reticências como hoje.

## 5. Para quem vai construir

- Só App, nas Views e nos ViewModels do Hoje. `_upcoming` já tem a lista e `UpdateNextNotification` já roda a cada 30 s. A posição atual passa a ser guardada pelo id da meta mostrada.
- Testes:
  - ordem por horário;
  - setas desligadas nas pontas;
  - "1 de N" e nada de setas com uma meta só;
  - as regras de volta para a primeira posição;
  - pausa sem setas.
- Render: o cartão com várias metas a 320, 360, 412 e 1100, na primeira posição e numa do meio.
- Versão: funcionalidade nova, 0.X.0. Pode entrar junto com a 0.19.0 de descrição e etapas, num PR de versão próprio.
- Ordem: o PR #137 (descrição e etapas) também mexe em `TodayView.axaml` e `TodayPageViewModel.cs`. Esta mudança começa da `main`, sem PR empilhado, e acerta os conflitos depois do merge do #137.
