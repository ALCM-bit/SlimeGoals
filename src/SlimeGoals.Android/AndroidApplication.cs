using System.Diagnostics;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Microsoft.Extensions.DependencyInjection;
using SlimeGoals.App.Hosting;
using SlimeGoals.App.ViewModels;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core.Services;
using SlimeGoals.Infrastructure.Data;

namespace SlimeGoals.Android;

/// <summary>
/// Processo do app: monta o container e migra o banco antes de o Avalonia iniciar. Se falhar, o processo não cai:
/// <see cref="Services"/> fica nulo, a tela vira a de erro e os receivers terminam sem fazer nada.
/// A <c>App</c> não tem construtor sem parâmetros, e <c>AvaloniaAndroidApplication&lt;TApp&gt;</c> exige <c>new()</c>:
/// <see cref="AppConstraintStub"/> só satisfaz a restrição; o builder real é criado em <see cref="CreateAppBuilder"/>.
/// </summary>
#if SYNC_DEV
[Application(NetworkSecurityConfig = "@xml/network_security_config_dev")]
#else
[Application(NetworkSecurityConfig = "@xml/network_security_config")]
#endif
public class AndroidApplication : AvaloniaAndroidApplication<AndroidApplication.AppConstraintStub>
{
    /// <summary>
    /// O container do processo; montado no <see cref="OnCreate"/>, antes de qualquer Activity ou receiver.
    /// Nulo se o banco não abriu.
    /// </summary>
    internal static ServiceProvider? Services { get; private set; }

    /// <summary>Container só com a tela de erro; existe quando o banco não abriu.</summary>
    private static ServiceProvider? _failureServices;

    /// <summary>A tela de erro, quando o banco não abriu; a <see cref="MainActivity"/> atende o pedido de fechar.</summary>
    internal static StartupFailureViewModel? StartupFailure => _failureServices?.GetService<StartupFailureViewModel>();

    /// <summary>Nunca instanciada: existe só para a restrição <c>new()</c> do tipo base.</summary>
    public sealed class AppConstraintStub() : SlimeGoals.App.App(null!);

    protected AndroidApplication(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        // Antes de tudo, para a falha ao abrir o banco também chegar ao logcat.
        AndroidTraceLog.Install();
        // Armazenamento privado do app; desinstalar apaga os dados.
        var databasePath = Path.Combine(FilesDir!.AbsolutePath, "slimegoals.db");
        ServiceProvider? services = null;
        try
        {
            services = AndroidCompositionRoot.Build(this, databasePath);
            using (var connection = services.GetRequiredService<SqliteConnectionFactory>().Open())
                MigrationRunner.Migrate(connection);
            Services = services;
            _ = StartInBackgroundAsync(() => services.GetRequiredService<TimerNotificationSync>().StartAsync(),
                "a notificação do cronômetro");
            _ = StartInBackgroundAsync(() => services.GetRequiredService<FocusAlertHost>().StartAsync(),
                "o aviso do Pomodoro");
        }
        catch (Exception ex)
        {
            // Relançar derrubaria o processo em toda abertura e todo broadcast. O arquivo fica como está.
            Trace.TraceError($"Falha ao montar o container ou migrar o banco: {TraceText.Of(ex)}");
            services?.Dispose();
            _failureServices = StartupFailureServices.Create(databasePath);
        }

        base.OnCreate();
    }

    /// <summary>
    /// A notificação do cronômetro e o aviso do Pomodoro acompanham o banco desde o início do processo: um cronômetro
    /// iniciado pelo "Iniciar" de um lembrete, com a tela fechada, também aparece, e o alarme do fim de bloco fica armado
    /// num processo acordado por um receiver. Sem esperar, fora da thread principal.
    /// </summary>
    private static async Task StartInBackgroundAsync(Func<Task> start, string what)
    {
        try
        {
            await Task.Run(start).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Trace.TraceError($"Falha ao iniciar {what}: {TraceText.Of(e)}");
        }
    }

    /// <summary>Avisa as telas de que os dados podem ter mudado (ao voltar ao app, por exemplo).</summary>
    internal static void NotifyDataChanged() => Services?.GetService<DataChangeNotifier>()?.NotifyChanged();

    protected override AppBuilder CreateAppBuilder()
        => AppBuilder.Configure(() => new SlimeGoals.App.App((Services ?? _failureServices)!)).UseAndroid();
}
