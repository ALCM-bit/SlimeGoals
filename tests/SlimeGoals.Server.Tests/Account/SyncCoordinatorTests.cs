using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Extensions.Time.Testing;
using SlimeGoals.Core;
using SlimeGoals.Core.Abstractions;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Sync;
using SlimeGoals.Infrastructure.Data;
using SlimeGoals.Infrastructure.Tests;
using SlimeGoals.Sync;
using SlimeGoals.Sync.Account;
using SlimeGoals.Sync.Integrity;
using SlimeGoals.Testing;

namespace SlimeGoals.Server.Tests.Account;

/// <summary>
/// O coordenador contra o servidor de verdade: cada aparelho tem banco SQLite, cofre, relógio falso e rede próprios. O
/// relógio falso só anda quando o teste manda, então o único ciclo automático é o que o agendador roda ao ligar; o
/// resto vem de <see cref="ISyncAccount.SyncNow"/> ou <see cref="ISyncAccount.FlushAsync"/>. Ninguém dorme: quem
/// espera um ciclo espera o <see cref="ISyncAccount.StatusChanged"/>.
/// </summary>
public sealed class SyncCoordinatorTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Password = "senha Pwqzx ação longa";
    private const string NewPassword = "outra senha Mnbvc maçã";
    private const string Expired = "A sessão deste aparelho foi encerrada. Entre de novo.";

    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    private readonly ServerFactory _factory = new(postgres);
    private readonly List<Device> _devices = [];
    private readonly string _email = $"user{Guid.NewGuid():N}@exemplo.com";

    private Uri Server => _factory.Server.BaseAddress;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var device in _devices)
            await device.DisposeAsync();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Start_without_session_is_SignedOut_and_makes_no_request()
    {
        var a = NewDevice();
        await a.Goals.CreateAsync(Draft("Ler"));

        await a.Account.StartAsync();
        a.Account.SyncNow();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedOut);
        status.Email.Should().BeNull();
        (await a.Account.FlushAsync()).Should().Be(0);
        (await a.Account.SyncNowAsync()).Should().Be(SyncCycleResult.Disabled);
        a.Net.ClientsCreated.Should().Be(0);
        a.Net.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Login_starts_syncing_and_reports_status()
    {
        await CreateAccountAsync();
        var a = NewDevice();
        await a.Goals.CreateAsync(Draft("Ler"));

        await a.Account.LoginAsync(Server, _email, Password, "pc");
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedIn);
        status.Email.Should().Be(_email);
        status.Server.Should().Be(Server);
        status.LastSyncAt.Should().Be(T0);
        status.Pending.Should().Be(0);
        status.LastError.Should().BeNull();
        a.Net.Calls.Should().Contain(c => c.StartsWith("POST /sync/push", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_with_session_resumes_sync()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        await a.Account.StopAsync();

        var b = NewDevice();
        await b.Account.LoginAsync(Server, _email, Password, "celular");
        await b.Goals.CreateAsync(Draft("Correr"));
        (await b.Account.FlushAsync()).Should().Be(0);

        // Outro coordenador sobre o mesmo banco e cofre, como o app aberto de novo.
        await a.ReplaceAccountAsync();
        await a.Account.StartAsync();
        await WaitUntilAsync(a.Account, _ => a.GoalTitles().Contains("Correr"));

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Start_with_locked_vault_is_VaultLocked_and_retry_recovers()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        a.Vault.Available = false;
        var clientsBefore = a.Net.ClientsCreated;

        await a.Account.StartAsync();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.VaultLocked);
        status.Email.Should().BeNull();
        a.Net.ClientsCreated.Should().Be(clientsBefore, "sem cofre não há sessão, e sem sessão não há rede");

        a.Vault.Available = true;
        await a.Account.RetryVaultAsync();

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
        (await a.Account.FlushAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Activity_starts_as_Starting_and_goes_Idle_without_session()
    {
        var a = NewDevice();
        var changes = new ConcurrentQueue<SyncActivityChange>();
        a.Account.ActivityChanged += (_, change) => changes.Enqueue(change);
        a.Account.Activity.Should().Be(SyncActivity.Starting);

        await a.Account.StartAsync();

        a.Account.Activity.Should().Be(SyncActivity.Idle);
        changes.Should().Equal(new SyncActivityChange(SyncActivity.Idle, null));
    }

    [Fact]
    public async Task Activity_reports_the_opening_cycle()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        await a.Account.StopAsync();
        await a.ReplaceAccountAsync();
        var changes = new ConcurrentQueue<SyncActivityChange>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Account.ActivityChanged += (_, change) =>
        {
            changes.Enqueue(change);
            if (change.Activity == SyncActivity.Idle)
                finished.TrySetResult();
        };

        await a.Account.StartAsync();
        await finished.Task.WaitAsync(WaitLimit);

        changes.Should().Equal(new SyncActivityChange(SyncActivity.Running, null),
            new SyncActivityChange(SyncActivity.Idle, SyncCycleResult.Done));
        a.Account.Activity.Should().Be(SyncActivity.Idle);
    }

    [Fact]
    public async Task Activity_events_are_raised_outside_the_gate()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        await a.Account.StopAsync();
        await a.ReplaceAccountAsync();
        var account = a.Account;
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        account.ActivityChanged += (_, change) =>
        {
            // Bloqueia de propósito: com o portão na mão, o StopAsync nunca entraria e o teste falharia por tempo.
            if (change.Activity == SyncActivity.Running)
                stopped.TrySetResult(account.StopAsync().Wait(TimeSpan.FromSeconds(10)));
        };

        await account.StartAsync();

        (await stopped.Task.WaitAsync(WaitLimit)).Should().BeTrue("o aviso sai com o portão livre");
    }

    [Fact]
    public async Task Locked_vault_goes_Idle_without_a_cycle()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        a.Vault.Available = false;
        var changes = new ConcurrentQueue<SyncActivityChange>();
        a.Account.ActivityChanged += (_, change) => changes.Enqueue(change);

        await a.Account.StartAsync();

        a.Account.Activity.Should().Be(SyncActivity.Idle);
        changes.Should().NotContain(c => c.Activity == SyncActivity.Running);
    }

    [Fact]
    public async Task Start_with_unreadable_secret_is_SessionUnreadable_and_sign_out_clears()
    {
        var a = NewDevice();
        await a.Goals.CreateAsync(Draft("Ler"));
        await a.State.EnableAsync();
        await a.Vault.SetAsync("sync-session", "{ não é json"u8.ToArray());

        await a.Account.StartAsync();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SessionUnreadable);

        await a.Account.SignOutAsync();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedOut);
        status.Pending.Should().Be(0);
        a.Vault.Names.Should().BeEmpty();
        (await a.State.GetAsync()).Enabled.Should().BeFalse();
        a.Net.ClientsCreated.Should().Be(0, "sem segredo legível não há servidor a quem falar");
    }

    // O cofre do Android lança InvalidDataException quando o segredo existe mas não abre (chave do Keystore perdida).
    [Fact]
    public async Task Start_with_a_vault_that_cannot_open_the_secret_is_SessionUnreadable_and_sign_out_clears()
    {
        var a = NewDevice();
        await a.Goals.CreateAsync(Draft("Ler"));
        await a.State.EnableAsync();
        await a.Vault.SetAsync("sync-session", "cifrado com uma chave que sumiu"u8.ToArray());
        a.Vault.FailReadsWith = new InvalidDataException();

        await a.Account.StartAsync();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SessionUnreadable);

        await a.Account.SignOutAsync();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedOut);
        a.Vault.Names.Should().BeEmpty();
        (await a.State.GetAsync()).Enabled.Should().BeFalse();
        a.Net.ClientsCreated.Should().Be(0);
    }

    [Fact]
    public async Task Sign_out_clears_even_when_reading_the_secret_fails_unexpectedly()
    {
        // Uma exceção que o cofre não traduziu (no Android, um erro do Keystore vindo do Java) não pode prender a
        // pessoa: "Tentar de novo" repete o erro, e "Sair" tem de limpar sem precisar ler a sessão.
        var a = NewDevice();
        await a.State.EnableAsync();
        await a.Vault.SetAsync("sync-session", "ilegível"u8.ToArray());
        a.Vault.FailReadsWith = new InvalidOperationException();
        await a.Account.StartAsync();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.VaultLocked);

        await a.Account.SignOutAsync();

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedOut);
        a.Vault.Names.Should().BeEmpty();
        (await a.State.GetAsync()).Enabled.Should().BeFalse();
        a.Net.ClientsCreated.Should().Be(0);
    }

    [Fact]
    public async Task Sign_out_with_the_vault_unavailable_fails_and_keeps_the_account()
    {
        var a = NewDevice();
        await a.State.EnableAsync();
        await a.Vault.SetAsync("sync-session", "trancado"u8.ToArray());
        a.Vault.FailReadsWith = new SecretVaultUnavailableException("trancado");
        await a.Account.StartAsync();

        var act = () => a.Account.SignOutAsync();

        await act.Should().ThrowAsync<SecretVaultUnavailableException>();
        a.Vault.Names.Should().ContainSingle();
        (await a.State.GetAsync()).Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task Revocation_moves_to_SessionExpired_and_reauth_sends_the_queue()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        var goal = await a.Goals.CreateAsync(Draft("Ler"));
        (await a.Account.FlushAsync()).Should().Be(0);
        // Um ciclo que só envia não avança o last_seq: é o ciclo seguinte que recebe o próprio registro de volta. Sem
        // este segundo ciclo, o seq dependia de o agendador ter rodado um antes da troca de senha (falhava no CI).
        (await a.Account.FlushAsync()).Should().Be(0);
        var seqBefore = (await a.State.GetAsync()).LastSeq;
        seqBefore.Should().BeGreaterThan(0);

        var b = NewDevice();
        await b.Account.LoginAsync(Server, _email, Password, "celular");
        (await b.Account.FlushAsync()).Should().Be(0);
        b.GoalTitles().Should().Equal("Ler");

        // B troca a senha: o token de A morre. A não sabe e edita offline.
        await b.Account.ChangePasswordAsync(Password, NewPassword);
        a.Time.Advance(TimeSpan.FromSeconds(1)); // só o ciclo pedido abaixo; o aviso de mudança espera 5 s
        await a.Goals.UpdateAsync(goal.Id, Draft("Ler mais"));
        (await a.Account.GetStatusAsync()).Pending.Should().Be(1);

        a.Account.SyncNow();
        await WaitUntilAsync(a.Account, s => s.State == AccountState.SessionExpired);

        var expired = await a.Account.GetStatusAsync();
        expired.Pending.Should().Be(1, "a fila sobrevive à revogação");
        expired.LastError.Should().Be(Expired);
        expired.Email.Should().Be(_email);
        expired.Server.Should().Be(Server);
        (await a.State.GetAsync()).Enabled.Should().BeTrue();
        var seq = (await a.State.GetAsync()).LastSeq;
        seq.Should().Be(seqBefore, "a revogação não perde o ponto da leitura");
        (await a.Account.FlushAsync()).Should().Be(1, "sem motor, só conta a fila");

        a.Net.Calls.Clear();
        await a.Account.ReauthenticateAsync(NewPassword, "pc");
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
        (await a.Account.FlushAsync()).Should().Be(0);
        a.Net.Calls.Should().Contain(c => c.StartsWith($"GET /sync/pull?after={seq}&", StringComparison.Ordinal));
        a.Net.Calls.Should().NotContain(c => c.Contains("after=0&", StringComparison.Ordinal), "entrar de novo não baixa tudo");

        (await b.Account.FlushAsync()).Should().Be(0);
        b.GoalTitles().Should().Equal("Ler mais");
        a.GoalTitles().Should().Equal("Ler mais");
        (await a.Account.ListDevicesAsync()).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("http://exemplo.com/")]
    [InlineData("http://192.168.0.10:8080/")]
    public async Task Plain_http_to_a_non_loopback_server_is_refused(string address)
    {
        var a = NewDevice();

        var register = () => a.Account.RegisterAsync(new Uri(address), _email, Password, null);
        var login = () => a.Account.LoginAsync(new Uri(address), _email, Password, "pc");

        await register.Should().ThrowAsync<ArgumentException>();
        await login.Should().ThrowAsync<ArgumentException>();
        a.Net.Calls.Should().BeEmpty("nada sai pela rede");
    }

    [Fact]
    public async Task Start_with_an_http_session_outside_loopback_is_InsecureSession_and_does_not_sync()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        await RewriteSessionServerAsync(a, new Uri("http://192.0.2.10:8080/"));
        var clientsBefore = a.Net.ClientsCreated;

        await a.Account.StartAsync();
        a.Account.SyncNow();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.InsecureSession);
        status.Server.Should().Be(new Uri("http://192.0.2.10:8080/"));
        status.Email.Should().Be(_email);
        a.Net.ClientsCreated.Should().Be(clientsBefore);
    }

    [Fact]
    public async Task Sign_out_from_an_insecure_session_makes_no_request()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.Goals.CreateAsync(Draft("Ler"));
        await a.ReplaceAccountAsync();
        await RewriteSessionServerAsync(a, new Uri("http://192.0.2.10:8080/"));
        var clientsBefore = a.Net.ClientsCreated;
        await a.Account.StartAsync();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.InsecureSession);

        await a.Account.SignOutAsync();

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedOut);
        a.Vault.Names.Should().BeEmpty();
        (await a.State.GetAsync()).Enabled.Should().BeFalse();
        a.Net.ClientsCreated.Should().Be(clientsBefore, "o token iria em texto puro");
    }

    [Theory]
    [InlineData(IntegrityIssue.ForeignSignature)]
    [InlineData(IntegrityIssue.Debugger)]
    public async Task Start_on_an_untrusted_app_is_UntrustedApp_without_reading_the_vault(IntegrityIssue issue)
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        a.Integrity.Issues = [issue];
        a.Vault.FailReadsWith = new InvalidOperationException("o cofre não pode ser lido");
        var clientsBefore = a.Net.ClientsCreated;

        await a.Account.StartAsync();
        a.Account.SyncNow();

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.UntrustedApp);
        status.Email.Should().BeNull();
        a.Net.ClientsCreated.Should().Be(clientsBefore);
    }

    [Fact]
    public async Task Untrusted_app_refuses_to_log_in_without_touching_the_network()
    {
        await CreateAccountAsync();
        var a = NewDevice();
        a.Integrity.Issues = [IntegrityIssue.ForeignSignature];
        await a.Account.StartAsync();

        var login = () => a.Account.LoginAsync(Server, _email, Password, "pc");

        await login.Should().ThrowAsync<UntrustedAppException>();
        a.Net.ClientsCreated.Should().Be(0);
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.UntrustedApp);
    }

    [Fact]
    public async Task Rooted_device_still_syncs()
    {
        var a = NewDevice();
        a.Integrity.Issues = [IntegrityIssue.Rooted];

        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Retry_after_the_debugger_leaves_resumes_sync()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        a.Integrity.Issues = [IntegrityIssue.Debugger];
        await a.Account.StartAsync();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.UntrustedApp);

        a.Integrity.Issues = [];
        await a.Account.RetryVaultAsync();

        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Start_with_an_http_loopback_session_still_syncs()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await a.ReplaceAccountAsync();
        await RewriteSessionServerAsync(a, new Uri("http://127.0.0.1:8080/"));

        await a.Account.StartAsync();
        a.Account.SyncNow();

        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Reauth_refuses_a_stored_plain_http_server()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        var b = NewDevice();
        await b.Account.LoginAsync(Server, _email, Password, "celular");
        await b.Account.ChangePasswordAsync(Password, NewPassword);
        a.Account.SyncNow();
        await WaitUntilAsync(a.Account, s => s.State == AccountState.SessionExpired);

        // Sessão gravada por uma versão antiga, com http:// fora do loopback.
        var secret = JsonNode.Parse((await a.Vault.GetAsync("sync-session"))!)!.AsObject();
        secret["server"] = "http://exemplo.com/";
        await a.Vault.SetAsync("sync-session", JsonSerializer.SerializeToUtf8Bytes(secret));
        a.Net.Calls.Clear();

        await FluentActions.Awaiting(() => a.Account.ReauthenticateAsync(NewPassword, "pc")).Should().ThrowAsync<ArgumentException>();

        a.Net.Calls.Should().BeEmpty("a senha não sai por http");
    }

    [Fact]
    public async Task SignOut_waits_for_the_running_cycle_before_disabling()
    {
        var a = NewDevice();
        await a.Goals.CreateAsync(Draft("Ler"));
        var hold = a.Net.HoldNextPull();

        await SignUpAsync(a); // o primeiro ciclo fica preso no pull, com a meta na fila
        await hold.Held.Task.WaitAsync(WaitLimit);
        (await a.Account.GetStatusAsync()).Pending.Should().Be(1);

        var signOut = a.Account.SignOutAsync();
        await hold.Cancelled.Task.WaitAsync(WaitLimit);
        // A espera só dá tempo para um coordenador errado avançar; o certo nunca termina antes do Finish.
        (await Task.WhenAny(signOut, Task.Delay(TimeSpan.FromMilliseconds(500)))).Should().NotBeSameAs(signOut,
            "sair espera o ciclo cancelado terminar");
        a.Net.Events.Should().NotContain("disable");
        a.Net.Calls.Should().NotContain(c => c.StartsWith("POST /auth/logout", StringComparison.Ordinal));

        hold.Finish.SetResult();
        await signOut.WaitAsync(WaitLimit);

        a.Net.Events.Should().Equal("pull cancelado terminou", "disable");
        (await a.Account.GetStatusAsync()).Should().Match<AccountStatus>(s => s.State == AccountState.SignedOut && s.Pending == 0);
        a.Vault.Names.Should().BeEmpty();
        a.Net.ClientsDisposed.Should().Be(a.Net.ClientsCreated);

        // Depois de sair, nada mais vai à rede, nem pedido, nem relógio, nem mudança de dado.
        var calls = a.Net.Calls.Count;
        a.Account.SyncNow();
        await a.Goals.CreateAsync(Draft("Correr"));
        a.Time.Advance(TimeSpan.FromHours(1));
        a.Net.Calls.Should().HaveCount(calls);
        (await a.Account.GetStatusAsync()).Pending.Should().Be(0);
    }

    [Fact]
    public async Task Concurrent_logins_create_one_device()
    {
        await CreateAccountAsync();
        var a = NewDevice();

        var first = a.Account.LoginAsync(Server, _email, Password, "pc");
        var second = a.Account.LoginAsync(Server, _email, Password, "pc");
        var outcomes = await Task.WhenAll(Outcome(first), Outcome(second));

        outcomes.Count(e => e is null).Should().Be(1);
        outcomes.Single(e => e is not null).Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("Saia da conta antes de entrar em outra.");
        (await a.Account.ListDevicesAsync()).Should().ContainSingle().Which.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task Flush_reports_pending_left_when_server_is_down()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        (await a.Account.FlushAsync()).Should().Be(0);

        a.Net.Down = true;
        var goal = await a.Goals.CreateAsync(Draft("Ler"));
        await a.Checkins.AdjustAsync(goal.Id, 2);

        (await a.Account.FlushAsync()).Should().Be(2);
        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedIn);
        status.LastError.Should().Be("Sem conexão com o servidor.");
    }

    [Fact]
    public async Task SyncNow_sends_the_queue_and_brings_what_other_devices_sent()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        var b = NewDevice();
        await b.Account.LoginAsync(Server, _email, Password, "celular");
        await WaitUntilAsync(b.Account, s => s.LastSyncAt is not null);

        await a.Goals.CreateAsync(Draft("Ler"));
        a.Time.Advance(TimeSpan.FromSeconds(1)); // o aviso da mudança só roda em 5 s: o ciclo abaixo é o do botão

        (await a.Account.SyncNowAsync()).Should().Be(SyncCycleResult.Done);
        var status = await a.Account.GetStatusAsync();
        status.Pending.Should().Be(0);
        status.LastSyncAt.Should().Be(T0 + TimeSpan.FromSeconds(1));

        (await b.Account.SyncNowAsync()).Should().Be(SyncCycleResult.Done);
        b.GoalTitles().Should().Equal("Ler");
    }

    [Fact]
    public async Task SyncNow_waits_for_the_scheduler_cycle_and_runs_its_own()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        var hold = a.Net.HoldNextRequest("/sync/pull");
        a.Account.SyncNow();
        await hold.Held.Task.WaitAsync(WaitLimit); // o ciclo do agendador está parado no pull
        var pulls = Pulls(a);

        var sync = a.Account.SyncNowAsync();
        // A espera só dá tempo para um coordenador errado devolver o pulo; o certo nunca termina antes de soltar o pull.
        (await Task.WhenAny(sync, Task.Delay(TimeSpan.FromMilliseconds(500)))).Should().NotBeSameAs(sync,
            "o botão espera o ciclo que está rodando");
        hold.Release.SetResult();

        (await sync.WaitAsync(WaitLimit)).Should().Be(SyncCycleResult.Done);
        Pulls(a).Should().Be(pulls + 1, "depois do ciclo do agendador, o botão roda o seu");
    }

    [Fact]
    public async Task SyncNow_with_the_server_down_fails_and_keeps_the_queue()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        a.Net.Down = true;
        await a.Goals.CreateAsync(Draft("Ler"));

        (await a.Account.SyncNowAsync()).Should().Be(SyncCycleResult.Failed);

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SignedIn);
        status.Pending.Should().Be(1);
        status.LastError.Should().Be("Sem conexão com o servidor.");
    }

    [Fact]
    public async Task SyncNow_with_a_revoked_token_ends_the_session_and_keeps_the_queue()
    {
        var a = NewDevice();
        await SignUpAsync(a);
        await WaitUntilAsync(a.Account, s => s.LastSyncAt is not null);
        var b = NewDevice();
        await b.Account.LoginAsync(Server, _email, Password, "celular");
        await b.Account.ChangePasswordAsync(Password, NewPassword); // o token de A morre
        await a.Goals.CreateAsync(Draft("Ler"));

        (await a.Account.SyncNowAsync()).Should().Be(SyncCycleResult.Unauthorized);

        var status = await a.Account.GetStatusAsync();
        status.State.Should().Be(AccountState.SessionExpired, "o botão só devolve depois de encerrar a sessão");
        status.Pending.Should().Be(1, "a fila sobrevive à revogação");
        status.LastError.Should().Be(Expired);
    }

    private static int Pulls(Device device) =>
        device.Net.Calls.Count(c => c.StartsWith("GET /sync/pull", StringComparison.Ordinal));

    [Fact]
    public async Task Revoking_the_current_device_is_refused()
    {
        var a = NewDevice();
        await FluentActions.Awaiting(() => a.Account.ListDevicesAsync())
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Entre na conta antes.");
        await FluentActions.Awaiting(() => a.Account.RevokeDeviceAsync(Guid.NewGuid()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Entre na conta antes.");

        await SignUpAsync(a);
        var current = (await a.Account.ListDevicesAsync()).Single(d => d.IsCurrent);

        await FluentActions.Awaiting(() => a.Account.RevokeDeviceAsync(current.Id))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Para desconectar este aparelho, use Sair.");
        (await a.Account.ListDevicesAsync()).Should().ContainSingle(d => d.Id == current.Id);
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Failed_login_leaves_nothing_on()
    {
        await CreateAccountAsync();
        var a = NewDevice();

        await FluentActions.Awaiting(() => a.Account.LoginAsync(Server, _email, "senha errada e longa", "pc"))
            .Should().ThrowAsync<AccountApiException>();

        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedOut);
        a.Vault.Names.Should().BeEmpty();
        (await a.State.GetAsync()).Enabled.Should().BeFalse();
        a.Net.ClientsCreated.Should().Be(1);
        a.Net.ClientsDisposed.Should().Be(1, "o cliente da operação que falhou também é descartado");

        // Sem agendador: nem pedido, nem mudança de dado, nem relógio levam a um pedido.
        var calls = a.Net.Calls.Count;
        a.Account.SyncNow();
        await a.Goals.CreateAsync(Draft("Ler"));
        a.Time.Advance(TimeSpan.FromHours(1));
        a.Net.Calls.Should().HaveCount(calls);
        a.Net.Calls.Should().NotContain(c => c.Contains("/sync/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancel_after_the_server_accepted_still_opens_the_session()
    {
        await CreateAccountAsync();
        var a = NewDevice();
        using var cancel = new CancellationTokenSource();
        a.RecordingState.AfterEnable = cancel.Cancel; // o servidor já aceitou, o cofre e o estado já estão ligados

        await a.Account.LoginAsync(Server, _email, Password, "pc", cancel.Token);

        cancel.IsCancellationRequested.Should().BeTrue();
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn, "a foto acompanha o que ficou ligado");
        (await a.State.GetAsync()).Enabled.Should().BeTrue();
        (await a.Account.FlushAsync()).Should().Be(0);
        (await a.Account.ListDevicesAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Account_operations_run_off_the_caller_thread()
    {
        await CreateAccountAsync();
        var a = NewDevice();
        var context = new UiContext();

        Task login;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            login = a.Account.LoginAsync(Server, _email, Password, "pc");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await login.WaitAsync(WaitLimit);
        context.Uses.Should().Be(0, "nada da operação volta à thread da interface");
        (await a.Account.GetStatusAsync()).State.Should().Be(AccountState.SignedIn);
    }

    [Fact]
    public async Task Dispose_does_not_wait_for_an_operation_stuck_on_the_network()
    {
        // Fechar o app com uma entrada presa (rede lenta, diálogo do chaveiro aberto) não pode segurar o encerramento.
        await CreateAccountAsync();
        var a = NewDevice();
        var hold = a.Net.HoldNextRequest("/auth/prelogin");
        var login = a.Account.LoginAsync(Server, _email, Password, "pc");
        await hold.Held.Task.WaitAsync(WaitLimit);

        var dispose = a.Account.DisposeAsync().AsTask();
        var finished = await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(10)));

        hold.Release.TrySetResult();
        await Outcome(login);
        finished.Should().BeSameAs(dispose, "o descarte tem prazo próprio e não espera a operação presa");
        await dispose;
    }

    private Device NewDevice()
    {
        var device = new Device(_factory);
        _devices.Add(device);
        return device;
    }

    /// <summary>Troca o servidor gravado na sessão do cofre, como uma versão antiga teria gravado.</summary>
    private static async Task RewriteSessionServerAsync(Device device, Uri server)
    {
        var secret = JsonNode.Parse((await device.Vault.GetAsync("sync-session"))!)!.AsObject();
        secret["server"] = server.AbsoluteUri;
        await device.Vault.SetAsync("sync-session", JsonSerializer.SerializeToUtf8Bytes(secret));
    }

    /// <summary>Cadastra e confirma pelo coordenador do aparelho, que fica com a conta ligada.</summary>
    private async Task SignUpAsync(Device device)
    {
        using var pending = await device.Account.RegisterAsync(Server, _email, Password, null);
        await device.Account.ConfirmAsync(pending, await _factory.Email.WaitForTokenAsync(pending.Email), "pc");
    }

    /// <summary>Conta pronta no servidor, sem aparelho nenhum ligado a ela.</summary>
    private async Task CreateAccountAsync()
    {
        var owner = NewDevice();
        await SignUpAsync(owner);
        await owner.Account.SignOutAsync();
    }

    private static async Task<Exception?> Outcome(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    /// <summary>Reconfere a condição a cada aviso do coordenador; o limite só existe para o teste falhar em vez de travar.</summary>
    private static async Task WaitUntilAsync(ISyncAccount account, Func<AccountStatus, bool> condition)
    {
        using var limit = new CancellationTokenSource(WaitLimit);
        while (true)
        {
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, EventArgs e) => signal.TrySetResult();
            account.StatusChanged += OnChanged;
            try
            {
                if (condition(await account.GetStatusAsync()))
                    return;
                await signal.Task.WaitAsync(limit.Token);
            }
            finally
            {
                account.StatusChanged -= OnChanged;
            }
        }
    }

    private static GoalDraft Draft(string title) => new(title, Recurrence.Weekly, 10, "book", GoalColor.Purple, 60,
        new TimeOnly(8, 0), new TimeOnly(22, 0), WeekDays.All, null, null, Measure.Quantity, "vezes");

    /// <summary>Um aparelho: banco, cofre, relógio, rede e o coordenador, que pode ser trocado como num app aberto de novo.</summary>
    private sealed class Device : IAsyncDisposable
    {
        private readonly TestDatabase _db = new();
        private readonly ServerFactory _factory;
        private readonly DataChangeNotifier _changes = new();
        private readonly ReminderService _reminders;
        private readonly SyncLocalStore _store;

        public Device(ServerFactory factory)
        {
            _factory = factory;
            Time = new FakeTimeProvider(T0);
            RecordingState = new RecordingState(new SyncStateRepository(_db.Factory), Net);
            State = RecordingState;
            _store = new SyncLocalStore(_db.Factory);
            var goals = new GoalRepository(_db.Factory);
            var checkins = new CheckinRepository(_db.Factory);
            var timers = new TimerRepository(_db.Factory);
            _reminders = new ReminderService(goals, checkins, timers, new ReminderLogRepository(_db.Factory),
                new FakeNotificationService(), new PlainFormatter(), Time);
            Goals = new GoalService(goals, checkins, timers, Time, _changes, _reminders);
            Checkins = new CheckinService(goals, checkins, Time, _changes);
            Account = NewCoordinator();
        }

        public FakeTimeProvider Time { get; }
        public InMemorySecretVault Vault { get; } = new();
        public FakeIntegrity Integrity { get; } = new();
        public Network Net { get; } = new();
        public ISyncStateStore State { get; }
        public RecordingState RecordingState { get; }
        public GoalService Goals { get; }
        public CheckinService Checkins { get; }
        public SyncCoordinator Account { get; private set; }

        public IReadOnlyList<string> GoalTitles() => _db.Anchor.Query<string>("SELECT title FROM goals ORDER BY title").ToList();

        /// <summary>Descarta o coordenador e cria outro sobre o mesmo banco e cofre.</summary>
        public async Task ReplaceAccountAsync()
        {
            await Account.DisposeAsync();
            Account = NewCoordinator();
        }

        public async ValueTask DisposeAsync()
        {
            await Account.DisposeAsync();
            _db.Dispose();
        }

        private SyncCoordinator NewCoordinator() => new(Vault, State, _store, _reminders, _changes, Time, server =>
        {
            Interlocked.Increment(ref Net.ClientsCreated);
            return _factory.CreateDefaultClient(server, new NetworkHandler(Net));
        }, Integrity);
    }

    /// <summary>A conferência de integridade, com o resultado que o teste escolhe.</summary>
    private sealed class FakeIntegrity : IAppIntegrity
    {
        public HashSet<IntegrityIssue> Issues { get; set; } = [];

        public IntegrityReport Check() => new(Issues);
    }

    /// <summary>A rede de um aparelho: o que saiu, a queda simulada e um pull que fica preso até o teste soltar.</summary>
    private sealed class Network
    {
        private PullHold? _hold;

        public int ClientsCreated;
        public int ClientsDisposed;

        /// <summary>Cada pedido como "MÉTODO caminho?consulta", na ordem em que saiu.</summary>
        public ConcurrentQueue<string> Calls { get; } = new();

        /// <summary>Marcos que o teste precisa pôr em ordem: o fim do pull preso e o desligar.</summary>
        public ConcurrentQueue<string> Events { get; } = new();

        public volatile bool Down;

        public PullHold HoldNextPull() => _hold = new PullHold();

        private RequestHold? _requestHold;

        /// <summary>Segura o próximo pedido para <paramref name="path"/> até o teste soltar, sem olhar o cancelamento.</summary>
        public RequestHold HoldNextRequest(string path) => _requestHold = new RequestHold(path);

        public RequestHold? TakeRequestHold(string path)
        {
            var hold = _requestHold;
            return hold?.Path == path ? Interlocked.CompareExchange(ref _requestHold, null, hold) : null;
        }

        public PullHold? TakeHold() => Interlocked.Exchange(ref _hold, null);
    }

    /// <summary>
    /// O pull preso: <see cref="Held"/> quando chega, <see cref="Cancelled"/> quando o ciclo é cancelado, e só termina
    /// (cancelado) quando o teste completa <see cref="Finish"/>.
    /// </summary>
    private sealed class PullHold
    {
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Um pedido preso: <see cref="Held"/> quando chega; só segue quando o teste completa <see cref="Release"/>.</summary>
    private sealed class RequestHold(string path)
    {
        public string Path { get; } = path;
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class NetworkHandler(Network net) : DelegatingHandler
    {
        private int _disposed;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            net.Calls.Enqueue($"{request.Method} {request.RequestUri!.PathAndQuery}");
            if (net.Down)
                throw new HttpRequestException("Servidor fora do ar (simulado).");
            if (net.TakeRequestHold(request.RequestUri.AbsolutePath) is { } requestHold)
            {
                requestHold.Held.TrySetResult();
                await requestHold.Release.Task;
            }
            if (request.RequestUri.AbsolutePath == "/sync/pull" && net.TakeHold() is { } hold)
            {
                hold.Held.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    hold.Cancelled.TrySetResult();
                    await hold.Finish.Task;
                    net.Events.Enqueue("pull cancelado terminou");
                    throw;
                }
            }
            return await base.SendAsync(request, ct);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
                Interlocked.Increment(ref net.ClientsDisposed);
            base.Dispose(disposing);
        }
    }

    /// <summary>O estado de verdade, anotando quando desliga.</summary>
    private sealed class RecordingState(ISyncStateStore inner, Network net) : ISyncStateStore
    {
        public Task<SyncState> GetAsync(CancellationToken ct = default) => inner.GetAsync(ct);

        /// <summary>Roda depois de ligar, já com a conta aceita pelo servidor.</summary>
        public Action? AfterEnable { get; set; }

        public async Task EnableAsync(CancellationToken ct = default)
        {
            await inner.EnableAsync(ct);
            AfterEnable?.Invoke();
        }

        public async Task DisableAsync(CancellationToken ct = default)
        {
            net.Events.Enqueue("disable");
            await inner.DisableAsync(ct);
        }
    }

    /// <summary>Thread de interface que conta cada uso; nada da operação pode passar por aqui.</summary>
    private sealed class UiContext : SynchronizationContext
    {
        private int _uses;

        public int Uses => Volatile.Read(ref _uses);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _uses);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _uses);
            d(state);
        }
    }

    private sealed class PlainFormatter : IReminderFormatter
    {
        public ReminderText Format(Goal goal, int periodTotal) => new(goal.Title, "", "Feito!");
    }
}
