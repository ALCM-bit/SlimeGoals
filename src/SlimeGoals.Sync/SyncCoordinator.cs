using System.Diagnostics;
using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Sync;
using SlimeGoals.Sync.Account;
using SlimeGoals.Sync.Contracts;
using SlimeGoals.Sync.Integrity;

namespace SlimeGoals.Sync;

/// <summary>
/// Dono da sessão, do motor e do agendador (decisões 6 a 13 da 9.5a). Toda operação, o início e a parada passam por um
/// único portão (<c>_ops</c>) e rodam fora da thread de quem chama. Parar é sempre: cancelar o agendador, esperar o
/// ciclo em andamento e só então descartar agendador, sessão e cliente HTTP.
/// </summary>
/// <remarks>
/// <para>Sem sessão no cofre, nada de rede é criado (RS02): <paramref name="createHttp"/> só é chamado com uma sessão
/// aberta ou numa operação de conta pedida pela pessoa, e cada cliente criado é descartado pelo coordenador.</para>
/// <para><see cref="StatusChanged"/> nunca dispara com o portão na mão: um assinante pode chamar qualquer operação de
/// dentro do aviso sem travar. <see cref="GetStatusAsync"/> e <see cref="SyncNow"/> não passam pelo portão: só leem
/// uma foto imutável do estado, e a tela não espera um Argon2id para mostrar o status.</para>
/// </remarks>
/// <param name="createHttp">Cliente com <c>BaseAddress</c> no servidor pedido; o coordenador fica dono dele.</param>
/// <param name="integrity">Conferência de integridade do app; nula (Linux, builds de desenvolvimento) não confere.</param>
public sealed class SyncCoordinator(ISecretVault vault, ISyncStateStore state, ISyncLocalStore store,
    IRemoteDeletionGate gate, DataChangeNotifier changes, TimeProvider time, Func<Uri, HttpClient> createHttp,
    IAppIntegrity? integrity = null)
    : ISyncAccount, IAsyncDisposable
{
    private const string SignInFirst = "Entre na conta antes.";
    private const int FlushAttempts = 3;
    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _ops = new(1, 1);
    private volatile Snapshot _snapshot = new(AccountState.SignedOut, null, null);
    private volatile EngineRun? _run; // só muda com _ops na mão

    private readonly Lock _activityLock = new();
    private volatile SyncActivity _activity = SyncActivity.Starting;
    private readonly Queue<SyncActivityChange> _pendingActivity = new(); // com _activityLock
    private int _heldOps; // com _activityLock: operações com o portão na mão; nenhuma entrega de atividade enquanto > 0
    private bool _draining; // com _activityLock: uma thread já está entregando a fila

    public event EventHandler? StatusChanged;

    public SyncActivity Activity => _activity;

    public event EventHandler<SyncActivityChange>? ActivityChanged;

    public Task<AccountStatus> GetStatusAsync(CancellationToken ct = default) => Task.Run(async () =>
    {
        var snapshot = _snapshot;
        var local = await store.GetStatusAsync(ct).ConfigureAwait(false);
        return new AccountStatus(snapshot.State, snapshot.Email, snapshot.Server, local.LastSyncAt, local.Pending, local.LastError);
    }, ct);

    public async Task StartAsync(CancellationToken ct = default)
    {
        try
        {
            await RunOpAsync(async () =>
            {
                if (_run is null)
                    await OpenAsync(ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            // Abrir sem ciclo (sem conta, cofre fechado, app não confiável): ninguém mais vai tirar a atividade de Starting.
            ChangeActivity(SyncActivity.Idle, null, onlyIfStarting: true);
        }
    }

    public Task StopAsync() => RunOpAsync(async () =>
    {
        if (_run is { } run)
            await StopRunAsync(run).ConfigureAwait(false);
    }, CancellationToken.None);

    /// <summary>
    /// Para como <see cref="StopAsync"/>, mas com prazo: uma operação de conta presa (rede lenta, diálogo do chaveiro
    /// aberto) não segura o encerramento do app. Passado o prazo, a parada fica na fila do portão e roda quando a
    /// operação terminar; o cliente HTTP da operação é descartado por ela mesma.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var stop = StopAsync();
        try
        {
            await stop.WaitAsync(DisposeTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Trace.TraceWarning($"A sincronização não parou em {DisposeTimeout.TotalSeconds} s; o descarte segue sem esperar.");
            _ = stop.ContinueWith(t => Trace.TraceError($"Falha ao parar a sincronização: {t.Exception!.InnerException?.GetType().Name}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    public Task<PendingRegistration> RegisterAsync(Uri server, string email, string password, string? inviteCode, CancellationToken ct = default) =>
        RunOpAsync(() => WithAccountAsync(RequireServer(server), a => a.RegisterAsync(email, password, inviteCode, ct)), ct);

    public Task ConfirmAsync(PendingRegistration pending, string code, string deviceName, CancellationToken ct = default) =>
        RunOpAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(pending);
            await WithAccountAsync(pending.Server, a => a.ConfirmAsync(pending, code, deviceName, ct)).ConfigureAwait(false);
            await OpenAfterServerAsync().ConfigureAwait(false);
        }, ct);

    public Task LoginAsync(Uri server, string email, string password, string deviceName, CancellationToken ct = default) =>
        RunOpAsync(async () =>
        {
            await WithAccountAsync(RequireServer(server), a => a.LoginAsync(email, password, deviceName, ct)).ConfigureAwait(false);
            await OpenAfterServerAsync().ConfigureAwait(false);
        }, ct);

    public Task<string> RecoverAsync(Uri server, string email, string recoveryCode, string newPassword, string deviceName,
        CancellationToken ct = default) => RunOpAsync(async () =>
        {
            var code = await WithAccountAsync(RequireServer(server),
                a => a.RecoverAsync(email, recoveryCode, newPassword, deviceName, ct)).ConfigureAwait(false);
            await OpenAfterServerAsync().ConfigureAwait(false);
            return code;
        }, ct);

    /// <summary>
    /// Só em <see cref="AccountState.SessionExpired"/>. O serviço de conta nasce com o servidor gravado na sessão do
    /// cofre: a senha nunca vai a outro endereço.
    /// </summary>
    public Task ReauthenticateAsync(string password, string deviceName, CancellationToken ct = default) => RunOpAsync(async () =>
    {
        if (_snapshot.State != AccountState.SessionExpired)
            throw new InvalidOperationException("A sessão deste aparelho não foi encerrada.");
        Uri server;
        using (var session = await AccountService.OpenSessionAsync(vault, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException(SignInFirst))
        {
            server = session.Server;
        }

        await WithAccountAsync(RequireServer(server), a => a.ReauthenticateAsync(password, deviceName, ct)).ConfigureAwait(false);
        await OpenAfterServerAsync().ConfigureAwait(false);
    }, ct);

    public Task RetryVaultAsync(CancellationToken ct = default) => RunOpAsync(async () =>
    {
        if (_run is null && _snapshot.State is AccountState.VaultLocked or AccountState.UntrustedApp)
            await OpenAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default) =>
        RunOpAsync(() =>
        {
            var run = RequireRun();
            RequireServer(run.Session.Server);
            return run.Account.ChangePasswordAsync(currentPassword, newPassword, ct);
        }, ct);

    public Task<int> FlushAsync(CancellationToken ct = default) => RunOpAsync(async () =>
    {
        if (_run is { } run)
            await RunCycleNowAsync(run, ct).ConfigureAwait(false);
        return (await store.GetStatusAsync(ct).ConfigureAwait(false)).Pending;
    }, ct);

    /// <summary>
    /// Um ciclo pedido por uma operação (o envio do Sair, o botão Sincronizar agora), com o portão na mão. Pulado, o
    /// agendador está no meio de um ciclo, que pode ter lido a fila antes da última mudança: espera ele e roda de novo.
    /// Token recusado encerra a sessão antes de devolver.
    /// </summary>
    private async Task<SyncCycleResult> RunCycleNowAsync(EngineRun run, CancellationToken ct)
    {
        var result = await run.Engine.RunCycleAsync(ct).ConfigureAwait(false);
        for (var attempt = 1; result == SyncCycleResult.Skipped && attempt < FlushAttempts; attempt++)
        {
            await WaitQuietlyAsync(run.CurrentCycle).ConfigureAwait(false);
            result = await run.Engine.RunCycleAsync(ct).ConfigureAwait(false);
        }

        if (result == SyncCycleResult.Unauthorized)
            await ExpireCoreAsync(run).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Para o motor e espera o ciclo antes de sair: nenhum pedido do ciclo sai depois de limpar a fila. Com o segredo
    /// ilegível (ou faltando, ou com uma falha inesperada do cofre ao ler, ou com servidor http:// fora do loopback, ou com
    /// o app reprovado na conferência de integridade), não há servidor nem token: só a limpeza local, sem rede. Só o cofre
    /// indisponível (trancado) impede sair.
    /// </summary>
    public Task SignOutAsync(CancellationToken ct = default) => RunOpAsync(async () =>
    {
        var run = _run;
        var hadRun = run is not null;
        if (run is not null)
            await StopRunAsync(run).ConfigureAwait(false);
        try
        {
            Uri? server = null;
            try
            {
                // App não confiável: nem lê a sessão; sai só com a limpeza local, e o token vence sozinho no servidor.
                if (!IsUntrusted())
                {
                    using var session = await AccountService.OpenSessionAsync(vault, ct).ConfigureAwait(false);
                    server = session?.Server;
                }
            }
            catch (InvalidDataException)
            {
            }
            catch (Exception e) when (e is not SecretVaultUnavailableException and not OperationCanceledException)
            {
                // Falha que o cofre não traduziu: a sessão não serve para nada, e "Sair" é a única saída que sobra.
                Trace.TraceWarning($"Sessão ilegível ao sair; só a limpeza local: {TraceText.Types(e)}");
            }

            // http:// fora do loopback: o token iria em texto puro, então sai sem rede, como com o segredo ilegível.
            if (server is not null && ServerUrlRules.Check(server) is null)
            {
                await WithAccountAsync(server, a => a.SignOutAsync(ct)).ConfigureAwait(false);
            }
            else
            {
                await vault.DeleteAsync(SessionSecret.Name, ct).ConfigureAwait(false);
                await state.DisableAsync(ct).ConfigureAwait(false);
            }
        }
        catch when (hadRun)
        {
            // Não saiu: a sessão continua, e o motor volta a rodar.
            await OpenAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        SetState(AccountState.SignedOut);
    }, ct);

    public Task DeleteAccountAsync(string password, CancellationToken ct = default) => RunOpAsync(async () =>
    {
        var run = RequireRun();
        var server = RequireServer(run.Session.Server);
        await StopRunAsync(run).ConfigureAwait(false);
        try
        {
            await WithAccountAsync(server, a => a.DeleteAccountAsync(password, ct)).ConfigureAwait(false);
        }
        catch
        {
            await OpenAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        SetState(AccountState.SignedOut);
    }, ct);

    public Task<IReadOnlyList<DeviceDto>> ListDevicesAsync(CancellationToken ct = default) =>
        RunOpAsync(() => RequireRun().Account.ListDevicesAsync(ct), ct);

    public Task RevokeDeviceAsync(Guid id, CancellationToken ct = default) => RunOpAsync(async () =>
    {
        var run = RequireRun();
        if (id == run.Session.DeviceId)
            throw new InvalidOperationException("Para desconectar este aparelho, use Sair.");
        await run.Account.RevokeDeviceAsync(id, ct).ConfigureAwait(false);
    }, ct);

    public void SyncNow() => _run?.Scheduler.RequestNow();

    /// <summary>Como o ciclo do agendador, não refaz a conferência de integridade: ela barra a abertura e as operações de conta.</summary>
    public Task<SyncCycleResult> SyncNowAsync(CancellationToken ct = default) => RunOpAsync(
        () => _run is { } run ? RunCycleNowAsync(run, ct) : Task.FromResult(SyncCycleResult.Disabled), ct);

    /// <summary>
    /// Portão e thread de cada operação: o corpo roda num <see cref="Task.Run(Func{Task})"/> com <c>_ops</c> na mão, e o
    /// aviso sai depois de soltar o portão, com sucesso ou falha.
    /// </summary>
    private async Task<T> RunOpAsync<T>(Func<Task<T>> op, CancellationToken ct)
    {
        try
        {
            return await Task.Run(async () =>
            {
                await _ops.WaitAsync(ct).ConfigureAwait(false);
                lock (_activityLock)
                    _heldOps++;
                try
                {
                    return await op().ConfigureAwait(false);
                }
                finally
                {
                    _ops.Release();
                    lock (_activityLock)
                        _heldOps--;
                    // Os avisos da atividade que nasceram com o portão na mão saem só agora, em ordem.
                    FlushActivity();
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            RaiseStatusChanged();
        }
    }

    private Task RunOpAsync(Func<Task> op, CancellationToken ct) => RunOpAsync<bool>(async () =>
    {
        await op().ConfigureAwait(false);
        return true;
    }, ct);

    /// <summary>Um serviço de conta com cliente próprio, descartado no fim, com sucesso ou falha.</summary>
    private async Task<T> WithAccountAsync<T>(Uri server, Func<AccountService, Task<T>> action)
    {
        RequireTrusted();
        using var http = createHttp(server);
        return await action(new AccountService(new HttpAccountApi(http), vault, state, server)).ConfigureAwait(false);
    }

    private Task WithAccountAsync(Uri server, Func<AccountService, Task> action) => WithAccountAsync<bool>(server, async a =>
    {
        await action(a).ConfigureAwait(false);
        return true;
    });

    /// <summary>
    /// Decide o estado pelo estado local e pelo cofre e, havendo sessão, liga o motor. Com a sincronização desligada, o
    /// cofre nem é consultado: quem nunca entrou não vê pedido do chaveiro. Só o cancelamento de quem chama lança.
    /// </summary>
    private async Task OpenAsync(CancellationToken ct)
    {
        try
        {
            // Antes do cofre: com o app alterado ou depurado, o token e a chave nem chegam à memória.
            if (IsUntrusted())
            {
                SetState(AccountState.UntrustedApp);
                return;
            }

            if (!(await state.GetAsync(ct).ConfigureAwait(false)).Enabled)
            {
                SetState(AccountState.SignedOut);
                return;
            }

            SyncSession? session;
            try
            {
                session = await AccountService.OpenSessionAsync(vault, ct).ConfigureAwait(false);
            }
            catch (SecretVaultUnavailableException)
            {
                SetState(AccountState.VaultLocked);
                return;
            }
            catch (InvalidDataException)
            {
                SetState(AccountState.SessionUnreadable);
                return;
            }

            if (session is null)
            {
                SetState(AccountState.SessionUnreadable);
                return;
            }

            if (ServerUrlRules.Check(session.Server) is not null)
            {
                // Sessão de uma versão antiga: o token e a chave iriam em texto puro. O motor não liga.
                var email = session.Email;
                var server = session.Server;
                session.Dispose();
                SetState(AccountState.InsecureSession, email, server);
                return;
            }

            StartRun(session);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Falha inesperada (banco, cofre): nada fica ligado, e "Tentar de novo" refaz a abertura.
            Trace.TraceError($"Não foi possível abrir a sessão de sincronização: {e.GetType().Name}");
            SetState(AccountState.VaultLocked);
        }
    }

    /// <summary>
    /// Depois que o servidor aceitou, a conta já está ligada no cofre e no estado: o cancelamento de quem chamou não
    /// pode mais deixar a foto desencontrada (e uma nova tentativa criaria outro aparelho).
    /// </summary>
    private Task OpenAfterServerAsync() => OpenAsync(CancellationToken.None);

    private void StartRun(SyncSession session)
    {
        HttpClient? http = null;
        SyncScheduler? scheduler = null;
        try
        {
            http = createHttp(session.Server);
            var engine = new SyncEngine(state, store, new HttpSyncTransport(http, session.Token), session.Crypto, gate, changes, time);
            var run = new EngineRun(session, http, new AccountService(new HttpAccountApi(http), vault, state, session.Server), engine);
            run.Scheduler = scheduler = new SyncScheduler(ct => RunCycle(run, ct), changes, time);
            // Antes do Start: o primeiro ciclo já avisa (true, null) de forma síncrona.
            scheduler.RunningChanged += (_, running) => OnRunningChanged(run, running);
            _run = run;
            SetState(AccountState.SignedIn, session.Email, session.Server);
            // O primeiro ciclo nasce aqui; a reação a um token recusado espera o portão, que só solta depois daqui.
            scheduler.Start();
        }
        catch
        {
            _run = null;
            scheduler?.Dispose();
            http?.Dispose();
            session.Dispose();
            throw;
        }
    }

    /// <summary>Um motor trocado por outro não mexe na atividade do novo: só vale o aviso do motor atual (ou de nenhum, já parado).</summary>
    private void OnRunningChanged(EngineRun run, SyncRunning running)
    {
        var current = _run;
        if (current is not null && current != run)
            return;
        ChangeActivity(running.IsRunning ? SyncActivity.Running : SyncActivity.Idle, running.IsRunning ? null : running.Result);
    }

    private void ChangeActivity(SyncActivity activity, SyncCycleResult? result, bool onlyIfStarting = false)
    {
        lock (_activityLock)
        {
            if (onlyIfStarting && _activity != SyncActivity.Starting)
                return;
            _activity = activity;
            _pendingActivity.Enqueue(new SyncActivityChange(activity, result));
        }

        FlushActivity();
    }

    /// <summary>
    /// Entrega a fila em ordem, uma thread por vez e nunca com o portão das operações na mão: quem chega com outra
    /// entrega em andamento (ou com uma operação rodando) só enfileira, e a entrega ativa ou o fim da operação esvazia.
    /// </summary>
    private void FlushActivity()
    {
        lock (_activityLock)
        {
            if (_draining || _heldOps > 0)
                return;
            _draining = true;
        }

        while (true)
        {
            SyncActivityChange change;
            lock (_activityLock)
            {
                if (_heldOps > 0 || !_pendingActivity.TryDequeue(out change!))
                {
                    _draining = false;
                    return;
                }
            }

            RaiseActivityChanged(change);
        }
    }

    /// <summary>
    /// O ciclo do agendador: roda fora da thread de quem pediu (decisão 9) e fica guardado para a parada esperar. Depois
    /// de começar a parar, nenhum ciclo novo nasce.
    /// </summary>
    private Task<SyncCycleResult> RunCycle(EngineRun run, CancellationToken ct)
    {
        Task<SyncCycleResult> cycle;
        lock (run.Lock)
        {
            if (run.Stopping)
                return Task.FromResult(SyncCycleResult.Disabled);
            cycle = Task.Run(() => run.Engine.RunCycleAsync(ct), ct);
            run.Cycle = cycle;
        }

        _ = cycle.ContinueWith(t => AfterCycle(run, t), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return cycle;
    }

    /// <summary>
    /// Token recusado: a reação vai para outra tarefa, que espera o portão. Esperar aqui travaria uma parada que está
    /// com o portão na mão esperando justamente este ciclo.
    /// </summary>
    private void AfterCycle(EngineRun run, Task<SyncCycleResult> cycle)
    {
        if (cycle.IsCompletedSuccessfully && cycle.Result == SyncCycleResult.Unauthorized)
        {
            // Sem esperar o portão: até a reação chegar, nenhum ciclo novo sai com o token morto.
            run.Scheduler.Stop();
            _ = ExpireAsync(run);
        }
        else
            RaiseStatusChanged();
    }

    private async Task ExpireAsync(EngineRun run)
    {
        await _ops.WaitAsync().ConfigureAwait(false);
        try
        {
            // Outra operação já parou ou trocou o motor: nada a fazer.
            if (_run == run)
                await ExpireCoreAsync(run).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Trace.TraceError($"Falha ao encerrar a sessão recusada: {e.GetType().Name}");
        }
        finally
        {
            _ops.Release();
        }

        RaiseStatusChanged();
    }

    /// <summary>A fila, <c>last_seq</c> e o segredo ficam: entrar de novo envia o que estava esperando (decisão 6).</summary>
    private async Task ExpireCoreAsync(EngineRun run)
    {
        var email = run.Session.Email;
        var server = run.Session.Server;
        await StopRunAsync(run).ConfigureAwait(false);
        SetState(AccountState.SessionExpired, email, server);
    }

    /// <summary>Decisão 10: cancela, espera o ciclo (ignorando cancelamento e falha) e só então descarta.</summary>
    private async Task StopRunAsync(EngineRun run)
    {
        Task? cycle;
        lock (run.Lock)
        {
            run.Stopping = true;
            cycle = run.Cycle;
        }

        try
        {
            run.Scheduler.Stop();
            await WaitQuietlyAsync(cycle).ConfigureAwait(false);
            run.Scheduler.Dispose();
        }
        finally
        {
            // Mesmo se o agendador falhar ao parar, a chave é zerada e o cliente some.
            try
            {
                run.Session.Dispose();
            }
            finally
            {
                run.Http.Dispose();
                if (_run == run)
                    _run = null;
            }
        }
    }

    private static async Task WaitQuietlyAsync(Task? cycle)
    {
        if (cycle is null)
            return;
        try
        {
            await cycle.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Cancelado ou falhou: o motor já gravou o que precisava; aqui só importa que terminou.
        }
    }

    private EngineRun RequireRun()
    {
        RequireTrusted();
        return _run ?? throw new InvalidOperationException(SignInFirst);
    }

    private bool IsUntrusted() => integrity?.Check().BlocksSync == true;

    /// <summary>
    /// Toda operação de conta com rede passa aqui: um depurador conectado depois da abertura também barra. O estado só muda
    /// na abertura; o motor já ligado continua até a próxima.
    /// </summary>
    private void RequireTrusted()
    {
        if (IsUntrusted())
            throw new UntrustedAppException();
    }

    /// <summary>
    /// Só endereço absoluto https, ou http em loopback, sem credenciais, consulta nem fragmento. Vale também para o
    /// servidor gravado numa sessão antiga: nenhuma chave derivada da senha vai por http a outro endereço.
    /// </summary>
    private static Uri RequireServer(Uri server) =>
        ServerUrlRules.Check(server) is { } error ? throw new ArgumentException(error, nameof(server)) : server;

    private void SetState(AccountState accountState, string? email = null, Uri? server = null) =>
        _snapshot = new Snapshot(accountState, email, server);

    /// <summary>Cada assinante isolado: a falha de um não chega aos outros nem a quem operou.</summary>
    private void RaiseStatusChanged()
    {
        if (StatusChanged is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler>())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Falha num assinante do status da conta: {e.GetType().Name}");
            }
        }
    }

    /// <summary>Fora do portão, cada assinante isolado como em <see cref="RaiseStatusChanged"/>.</summary>
    private void RaiseActivityChanged(SyncActivityChange change)
    {
        if (ActivityChanged is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<SyncActivityChange>>())
        {
            try
            {
                handler(this, change);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Falha num assinante da atividade da sincronização: {e.GetType().Name}");
            }
        }
    }

    private sealed record Snapshot(AccountState State, string? Email, Uri? Server);

    /// <summary>Um motor ligado: sessão, cliente, serviço de conta, motor e agendador, descartados juntos.</summary>
    private sealed class EngineRun(SyncSession session, HttpClient http, AccountService account, SyncEngine engine)
    {
        public Lock Lock { get; } = new();
        public SyncSession Session { get; } = session;
        public HttpClient Http { get; } = http;
        public AccountService Account { get; } = account;
        public SyncEngine Engine { get; } = engine;
        public SyncScheduler Scheduler { get; set; } = null!;

        /// <summary>Com <see cref="Lock"/>: a parada começou e nenhum ciclo novo nasce.</summary>
        public bool Stopping { get; set; }

        /// <summary>Com <see cref="Lock"/>: o último ciclo do agendador; os anteriores já terminaram.</summary>
        public Task? Cycle { get; set; }

        public Task? CurrentCycle
        {
            get
            {
                lock (Lock)
                    return Cycle;
            }
        }
    }
}
