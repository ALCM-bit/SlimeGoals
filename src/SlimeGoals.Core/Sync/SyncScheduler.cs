using System.Diagnostics;
using SlimeGoals.Core.Services;

namespace SlimeGoals.Core.Sync;

/// <summary>
/// Aviso do agendador: uma sequência de ciclos começou (<paramref name="Result"/> nulo) ou terminou (resultado do
/// último ciclo, ou nulo se ele foi cancelado ou o agendador parou).
/// </summary>
public sealed record SyncRunning(bool IsRunning, SyncCycleResult? Result);

/// <summary>
/// Decide quando o ciclo de sincronização roda (spec de sincronização §4, "Quando sincroniza"): ao iniciar,
/// 5 s depois da última mudança, a cada 15 min e sob pedido. Falha espera 30 s, 60 s, 120 s... até 15 min, e um ciclo
/// pulado (outro segurava o motor) tenta de novo em 5 s. Um temporizador só reprograma o próximo ciclo, e nunca há dois
/// ciclos ao mesmo tempo.
/// </summary>
public sealed class SyncScheduler : IDisposable
{
    public static readonly TimeSpan ChangeDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(15);

    private readonly Func<CancellationToken, Task<SyncCycleResult>> _runCycle;
    private readonly DataChangeNotifier _changes;
    private readonly ITimer _timer;
    private readonly Lock _lock = new();

    private bool _started;
    private bool _cycleRunning;
    private TimeSpan? _rerunDelay; // pedido que chegou com um ciclo em andamento
    private int _failures;
    private CancellationTokenSource? _cts;
    private bool _disposed;
    private bool _isRunning;

    public SyncScheduler(Func<CancellationToken, Task<SyncCycleResult>> runCycle, DataChangeNotifier changes, TimeProvider time)
    {
        _runCycle = runCycle;
        _changes = changes;
        _timer = time.CreateTimer(_ => _ = RunAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _changes.Changed += OnChanged;
    }

    /// <summary>
    /// Avisa o começo e o fim de uma sequência de ciclos (rodadas encadeadas contam como uma só). Disparado fora do
    /// lock, na thread que rodou o ciclo.
    /// </summary>
    public event EventHandler<SyncRunning>? RunningChanged;

    /// <summary>Há uma sequência de ciclos em andamento.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _isRunning;
        }
    }

    /// <summary>Começa a agendar e roda um ciclo agora.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _started = true;
        }
        RequestNow();
    }

    /// <summary>Cancela o ciclo em andamento (sem esperar), apaga o agendamento e passa a ignorar mudanças.</summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_lock)
        {
            _started = false;
            _rerunDelay = null;
            _failures = 0;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            cts = _cts;
        }
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // o ciclo acabou entre a leitura e o cancelamento
        }
    }

    /// <summary>Pede um ciclo imediato (por exemplo, ao voltar ao primeiro plano).</summary>
    public void RequestNow()
    {
        lock (_lock)
        {
            if (!_started)
                return;
            if (_cycleRunning)
            {
                _rerunDelay = TimeSpan.Zero;
                return;
            }
        }
        _ = RunAsync();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _changes.Changed -= OnChanged;
        Stop();
        _timer.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            if (!_started)
                return;
            if (_cycleRunning)
            {
                _rerunDelay ??= ChangeDelay;
                return;
            }
            _timer.Change(ChangeDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task RunAsync()
    {
        var reported = false;
        while (true)
        {
            CancellationToken token = default;
            var stoppedBetween = false;
            lock (_lock)
            {
                if (!reported)
                {
                    if (!_started || _cycleRunning)
                        return;
                    _cycleRunning = true;
                }
                else if (!_started)
                {
                    // Stop() chegou entre duas rodadas encadeadas: a sequência já avisou o começo, então avisa o fim
                    _cycleRunning = false;
                    _isRunning = false;
                    stoppedBetween = true;
                }
                if (!stoppedBetween)
                {
                    _isRunning = true;
                    _rerunDelay = null;
                    _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    _cts = new CancellationTokenSource();
                    token = _cts.Token;
                }
            }
            if (stoppedBetween)
            {
                Raise(new SyncRunning(false, null));
                return;
            }
            if (!reported)
            {
                reported = true;
                Raise(new SyncRunning(true, null));
            }

            SyncCycleResult? result;
            try
            {
                result = await _runCycle(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result = null;
            }
            catch (Exception e)
            {
                Trace.TraceError($"Ciclo de sincronização falhou: {SyncErrorText.ForTrace(e)}");
                result = SyncCycleResult.Failed;
            }

            lock (_lock)
            {
                _cts?.Dispose();
                _cts = null;
                if (!_started)
                {
                    _cycleRunning = false;
                    _isRunning = false;
                    result = null;
                }
                else
                {
                    var next = NextWait(result);
                    if (_rerunDelay is { } rerun)
                    {
                        // _cycleRunning continua ligado: nada (temporizador, RequestNow) entra entre as rodadas
                        if (rerun == TimeSpan.Zero)
                            continue;
                        next = rerun < next ? rerun : next;
                    }
                    _cycleRunning = false;
                    _isRunning = false;
                    _timer.Change(next, Timeout.InfiniteTimeSpan);
                }
            }
            Raise(new SyncRunning(false, result));
            return;
        }
    }

    /// <summary>Um assinante que lança não derruba o agendador nem os outros assinantes.</summary>
    private void Raise(SyncRunning running)
    {
        if (RunningChanged is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<SyncRunning>>())
        {
            try
            {
                handler(this, running);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Assinante do agendador falhou: {SyncErrorText.ForTrace(e)}");
            }
        }
    }

    private TimeSpan NextWait(SyncCycleResult? result)
    {
        switch (result)
        {
            case SyncCycleResult.Failed:
                _failures++;
                var seconds = FirstRetry.TotalSeconds * Math.Pow(2, Math.Min(_failures - 1, 10));
                var wait = TimeSpan.FromSeconds(seconds);
                return wait < MaxRetry ? wait : MaxRetry;
            case SyncCycleResult.Done:
            case SyncCycleResult.Incomplete:
                _failures = 0;
                return Period;
            // Outro ciclo (o do botão Sincronizar agora, o do Sair) segurava o motor e logo termina. Esperar o período
            // deixaria por 15 min uma mudança feita durante ele. Não conta como sucesso nem como falha.
            case SyncCycleResult.Skipped:
                return ChangeDelay;
            default: // Disabled, Paused e cancelado: não contam como sucesso nem como falha
                return Period;
        }
    }
}
