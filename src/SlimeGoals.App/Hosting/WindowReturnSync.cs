using Avalonia.Threading;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Sync;

namespace SlimeGoals.App.Hosting;

/// <summary>
/// No Linux, a janela escondida na bandeja ou minimizada que volta à tela é a volta da pessoa ao app: pede um ciclo de
/// sincronização (se a conta está ociosa) e avisa a página aberta, para o Hoje mostrar a faixa. Com um ciclo rodando ou
/// a conta iniciando, não pede outro, para não encadear uma rodada logo após a da abertura.
/// </summary>
public sealed class WindowReturnSync(IMainWindowPresence presence, ISyncAccount account, ShellViewModel shell)
    : IAppHostedService
{
    private bool _onScreen;

    public Task StartAsync()
    {
        _onScreen = presence.IsOnScreen;
        presence.Changed += OnChanged;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        presence.Changed -= OnChanged;
        return Task.CompletedTask;
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        var was = _onScreen;
        _onScreen = presence.IsOnScreen;
        // Só a borda de falso para verdadeiro é volta; sair da tela e repetições do aviso não fazem nada.
        if (was || !_onScreen)
            return;
        if (account.Activity == SyncActivity.Idle)
            account.SyncNow();
        Dispatcher.UIThread.Post(shell.AppReturned);
    }
}
