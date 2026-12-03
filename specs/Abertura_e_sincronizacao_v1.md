# Abertura e sincronização (v1)

> Desenho escrito em 03/12/2026, a partir da conversa com o autor. O modelo clicável ficou em `.superpowers/brainstorm/` (fora do repositório). Caminho escolhido pelo autor: C, o misto ("C"). O autor aprovou as propostas e pediu esta spec ("pode seguir com a spec"). Depois da leitura de um revisor, o autor decidiu avisar também a falha rápida (§4, "A faixa"). O que não veio do autor está marcado como *Decisão minha*.

## 1. Para que serve

Pedido do autor: "Precisamos de um spinner ou skeleton no carregamento da aplicação ou quando alguma requisição que demore um tempo é executada." Os momentos em que ele sentiu falta: "Abrindo o app e sincronizando". O que incomoda: "Dados antigos que mudam do nada, o app abrir do nada".

Hoje, ao abrir o app com conta, o Hoje mostra na hora o que está no banco do aparelho. A sincronização da abertura roda em segundo plano e, quando traz algo do outro aparelho, o Hoje se redesenha sem aviso. Por exemplo, o celular mostra "0 de 8 copos" e, um segundo depois, "3 de 8", porque a água foi marcada no Linux. Nada na tela diz que uma sincronização está em andamento: a barra animada só existe na tela Conta, durante as operações que a pessoa pede.

Antes de a primeira leitura do banco terminar, a lista também está vazia, e pode piscar a mensagem "Nenhuma meta para hoje. Crie uma em Metas."

## 2. Objetivos, o que fica de fora e o que seria um fracasso

**Objetivos**
- Na abertura, quando a sincronização é rápida, a pessoa nunca vê dado antigo trocar sozinho na frente dela.
- Quando a sincronização demora ou falha, a abertura não fica presa esperando a rede.
- Enquanto a tela mostra dados que ainda podem mudar, ela diz isso.
- Nenhuma tela mostra a mensagem de vazio antes de saber se está vazia.

**Fica de fora**
- Indicador nos ciclos de fundo: 5 s depois de uma mudança, a cada 15 min e as novas tentativas depois de falha.
- Esqueleto em Metas, Relatórios, Tempo e Configurações.
- O brilho roxo do modelo nos valores que mudaram. *Decisão minha*: as barras já se animam até o valor novo desde a 0.16 (PR #120).
- A tela do slime do Android (splash do sistema): continua como está.
- Mudanças no banco, no formato da sincronização ou no servidor.

**Seria um fracasso**
- A abertura ficar mais lenta para quem não tem conta, ou com a tailnet desligada, do que o limite de espera.
- A faixa ficar piscando a cada ciclo de fundo.
- A tela ficar presa no esqueleto, por exemplo com o cofre esperando o diálogo do chaveiro.
- Um controle sumir da mão: o esqueleto só aparece na primeira exibição do Hoje, nunca por cima de uma tela que já tem dados.

## 3. Caminhos considerados

| Caminho | Como seria | Por que sim ou não |
|---|---|---|
| A, esperar a sincronização | Esqueleto até ela terminar, com limite de 5 s | Nunca mostra dado antigo, mas toda abertura com conta fica mais lenta, e sem a tailnet a pessoa espera o limite inteiro |
| B, mostrar logo e avisar | Dados do aparelho na hora, com a faixa "Sincronizando…" | Abre rápido, mas o dado antigo continua aparecendo e mudando, só sinalizado |
| **C, misto (escolhido)** | Esqueleto por até 1,5 s esperando a sincronização; depois, os dados do aparelho com a faixa | No caso comum (tailnet ligada) os dados novos aparecem direto; no pior caso, a espera é de 1,5 s |

**Como a tela sabe da sincronização** (*Decisão minha*, aprovada pelo autor junto com as propostas):

| Caminho | Por que sim ou não |
|---|---|
| **A conta avisa o começo e o fim de cada ciclo (escolhido)** | Usa o ciclo que já roda na abertura, sem criar outro |
| O Hoje dispara um `FlushAsync` próprio na abertura | Espera o ciclo automático e roda outro inteiro em seguida, segurando a porta das operações de conta (`_ops`) enquanto isso |
| O Hoje consulta `GetStatusAsync` repetidamente | Atrasa a resposta e gasta leituras à toa |

## 4. Como funciona

### O ciclo da abertura

É o ciclo que está rodando ou que começa enquanto o Hoje aparece pela primeira vez no processo. Ele vem do `SyncScheduler.Start` (pelo `SyncHost`) ou, no Android, do `SyncNow` do `MainActivity` ao voltar ao primeiro plano.

**Ciclos encadeados:** um `SyncNow` com um ciclo em andamento marca uma nova rodada para logo depois (`_rerunDelay = 0` no `SyncScheduler.RequestNow`). Isso acontece, por exemplo, na abertura a frio do Android, quando o `OnResume` chega com o ciclo do `Start` já rodando. Para a espera e para a faixa, "o ciclo" é a sequência inteira: começa no primeiro ciclo e só termina quando o laço do `RunAsync` sai sem outra rodada imediata. O resultado que vale é o da última rodada. *Decisão minha*: senão a segunda rodada mudaria os dados na frente da pessoa, que é justamente o que esta spec evita.

O Hoje espera por ele só se a conta pode sincronizar:
- **Espera:** a conta ainda está iniciando (o `StartAsync` não terminou, por exemplo lendo o cofre), ou está em `SignedIn`. Hoje o código não distingue "iniciando" de "sem conta": o `_snapshot` do `SyncCoordinator` começa como `SignedOut` até o `StartAsync` terminar. É preciso um sinal novo para "iniciando".
- **Não espera:** `SignedOut`, `SessionExpired`, `VaultLocked`, `SessionUnreadable`, `InsecureSession` e `UntrustedApp`. Nesses estados não vai haver ciclo.

O limite vale para tudo: a espera da conta iniciando também conta dentro de 1,5 s.

### A primeira exibição do Hoje

1. O Hoje aparece com o **esqueleto**: blocos cinza com brilho que corre (shimmer), no lugar e no tamanho dos elementos da tela. São eles: o cartão da próxima notificação, o destaque do progresso, os três quadros, o título da lista e dois ou três cartões de meta. O cabeçalho ("Hoje" e o sino) e a navegação aparecem de verdade, não em esqueleto.
2. Ao mesmo tempo, o Hoje lê o banco do aparelho, como já faz hoje.
3. O esqueleto sai no primeiro destes casos:
   - **Leitura do banco terminou e não há ciclo a esperar** (sem conta, ou conta parada): mostra os dados.
   - **O ciclo da abertura terminou dentro de 1,5 s:** mostra os dados, já relidos depois do ciclo. A tela mostra o resultado do ciclo, nunca os dados de antes.
   - **Passou 1,5 s:** mostra os dados do aparelho com a faixa "Sincronizando…". Quando o ciclo termina, os dados se atualizam (as barras animam até o valor novo) e a faixa some.
   - **Passou 1,5 s com a conta ainda iniciando** (o cofre esperando a senha do chaveiro, por exemplo): mostra os dados do aparelho sem a faixa, porque nada está sincronizando. Se o ciclo começar depois, a faixa aparece na hora. Decisão do autor, depois da 0.18.0 ("Sim" à pergunta sobre a faixa com o chaveiro esperando).
4. A troca do esqueleto para os dados é um esmaecimento curto (~200 ms). *Decisão minha*: responde ao "abrir do nada" sem atrasar nada.

O limite de 1,5 s conta a partir da primeira exibição do Hoje, não do toque no ícone. *Decisão minha*: o tempo antes disso (processo, splash, migração) não depende do app.

"Primeira exibição" é a primeira vez que o Hoje fica de fato visível na janela. Não é o `Activate` do construtor do `ShellViewModel`, que roda mesmo com `--background` e a janela escondida. Esse gancho ainda não existe e precisa ser criado.

### A faixa "Sincronizando…"

- Fica no alto da lista do Hoje, abaixo do cabeçalho: no celular, acima do cartão da próxima notificação; no desktop, no alto da coluna principal. Tem um spinner pequeno e o texto "Sincronizando…".
- Entra e sai abrindo e fechando a altura, sem empurrar a tela de uma vez.
- **Quando aparece:**
  - na abertura, depois do limite de 1,5 s, se o ciclo ainda estiver rodando;
  - ao voltar ao app, só se o ciclo passar de ~0,5 s, para não piscar num ciclo rápido. Os 0,5 s contam do começo do ciclo, não do `Resume()` da página: no Android o `Resume()` chega ~1 s depois do `OnResume` (`ResumeSettle`). *Decisão minha*.
- **Quando o ciclo termina:**
  - `Done` ou `Incomplete`: a faixa some.
  - `Failed`: a faixa vira "Não deu para sincronizar agora", na cor de aviso e sem spinner, e some depois de ~4 s. *Decisão minha* (texto e tempo).
  - **Falha rápida:** o aviso aparece mesmo se a faixa ainda não estava na tela. Por exemplo, com a tailnet desligada a falha chega antes de 1,5 s na abertura, ou antes de 0,5 s na volta ao app. Vale na abertura e na volta, e nunca nos ciclos de fundo. Decisão do autor ("pode seguir com o recomendado"): a pessoa sempre sabe que pode estar vendo dado antigo, mesmo que o aviso se repita enquanto a tailnet estiver desligada.
  - `Unauthorized`, ou conta que mudou de estado: a faixa some. O aviso de conta que já existe no Hoje (`SyncWarning`) assume.
  - `Disabled`, `Paused`, `Skipped` ou cancelado: a faixa some, sem aviso.
- Ciclos de fundo não mostram a faixa. Se um ciclo de fundo estiver rodando quando a pessoa volta ao app, ele conta como o ciclo da volta.

### Voltar ao app

- **Android:** a volta ao primeiro plano já pede um ciclo (`SyncNow`, no `OnResume`). O Hoje, se estiver à vista, mostra a faixa pela regra acima. Não há esqueleto: a tela já tem dados. A tela que acende para um alarme também passa pelo `OnResume`, mas não é uma volta (o código já trata assim): não mostra a faixa. O `NotifyDataChanged` do `OnResume` recarrega com os dados do aparelho antes do ciclo, o que está certo, porque a faixa sinaliza que eles ainda podem mudar.
- **Linux:** quando a janela passa de escondida para visível (aberta pela bandeja, ou o app aberto de novo com ele já rodando escondido), o app pede um ciclo e o Hoje segue a mesma regra do Android. Trocar o foco entre janelas não conta. O `PageViewModel.Resume()` do desktop não serve: ele vem do `window.Activated` (`ShellView.axaml.cs`), que dispara a cada troca de foco. *Decisão minha*: no Linux o app costuma ficar aberto escondido pelo autostart, e sem isso a janela mostraria dados de até 15 min atrás.
- **Linux aberto já com a janela** (sem `--background`): é uma abertura, com esqueleto, igual ao celular.

### Telas largas

O esqueleto segue a forma do Hoje em cada largura:
- **phone:** cartões;
- **top:** faixa acima das linhas, página com menos de 980 px;
- **side:** lista com a coluna de 320 px à direita.

A faixa "Sincronizando…" fica no alto da coluna da lista nas três formas.

### Mensagens de vazio

No Hoje, em Metas e em Relatórios, a mensagem de vazio (`EmptyMessage`) só aparece depois de a primeira leitura da página terminar. Antes disso, a área fica em branco em Metas e Relatórios, e com o esqueleto no Hoje. O mesmo vale para os avisos de vista vazia do Hoje ("Tudo feito por hoje.", "Nenhuma meta concluída hoje ainda.").

### Acessibilidade

- O esqueleto tem o nome "Carregando" para leitores de tela, e os blocos cinza não são lidos um a um.
- O texto da faixa é anunciado quando muda.
- Respeitar a preferência de animações reduzidas do sistema fica fora: o app ainda não trata essa preferência em lugar nenhum. *Decisão minha*.

## 5. Restrições

- **Arquitetura:** o aviso de ciclo nasce no `SyncScheduler` (Core) ou no `SyncCoordinator` (Sync) e chega à tela pela `ISyncAccount`. O Core continua sem depender de UI. O `TodayPageViewModel` já recebe `ISyncAccount? account`: com `null` (testes, sem sincronização), não há espera.
- **Tempo:** a espera de 1,5 s, os ~0,5 s da volta e os ~4 s do aviso de falha usam o `TimeProvider` injetado, para os testes andarem no relógio falso como os do #125.
- **Eventos fora da thread:** o aviso de ciclo pode chegar de qualquer thread (como o `StatusChanged`). O ViewModel volta à thread da interface antes de mexer no estado (`OnUi`).
- **Recargas:** um ciclo que baixa algo dispara o `DataChangeNotifier`, e o Hoje recarrega sozinho (já é assim). A saída do esqueleto pode recarregar uma vez depois do fim do ciclo, mas nunca mostra a carga de antes do ciclo depois da de depois (o `_loadVersion` já cuida de cargas sobrepostas).
- **Nada de esqueleto depois da primeira exibição:** recargas, troca de vista (#125), filtro de tags e volta de outra página nunca mostram o esqueleto.
- **Plataformas:** desktop e celular usam as mesmas Views. O Android vem junto.
- `TreatWarningsAsErrors` está ligado, e o desenvolvimento segue TDD.
- Telas conferidas na Render em várias larguras (phone 320/360/412, desktop 900/1100/1440), com modos novos para o esqueleto e a faixa.
- **Versão:** é uma funcionalidade sem mudança de banco nem de formato de sincronização. Entra na 0.18.0, num PR `build/versao-0.18.0` próprio.

## 6. O que fica com quem constrói

- A forma do aviso de ciclo na `ISyncAccount`: um evento com começo e fim e o `SyncCycleResult`, uma propriedade `IsSyncing` com evento, ou outra forma equivalente. Também como representar "a conta ainda está iniciando".
- Como o ViewModel guarda a fase da primeira exibição (esqueleto, dados) e o estado da faixa (escondida, sincronizando, falhou).
- O desenho do esqueleto em XAML (controle próprio ou estilos) e a animação do brilho.
- Como o Linux percebe que a janela passou de escondida para visível.
- Os testes:
  - sem conta, o esqueleto sai assim que o banco é lido;
  - ciclo rápido: os dados aparecem já com o resultado do ciclo;
  - ciclo lento: os dados do aparelho aparecem aos 1,5 s com a faixa, e a faixa some no fim;
  - falha: o aviso aparece e some;
  - falha rápida, antes do limite na abertura e antes de 0,5 s na volta: o aviso aparece mesmo assim;
  - `Unauthorized`: a faixa some;
  - conta iniciando além do limite: a tela não fica presa;
  - volta ao app com ciclo curto: sem faixa;
  - volta ao app com ciclo longo: com faixa;
  - ciclo de fundo: sem faixa;
  - recarga e troca de vista: sem esqueleto;
  - mensagem de vazio só depois da primeira leitura (Hoje, Metas e Relatórios).
