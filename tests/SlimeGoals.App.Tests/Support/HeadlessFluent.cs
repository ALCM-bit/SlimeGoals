using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

namespace SlimeGoals.App.Tests.Support;

/// <summary>
/// Uma só sessão headless (com o tema Fluent) para todos os testes de tela: o Avalonia guarda a plataforma em estado
/// estático, e duas sessões em paralelo se atrapalham ("Unable to locate IWindowingPlatform", janela já registrada).
/// </summary>
public static class HeadlessFluent
{
    public static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(FluentApp));

    private sealed class FluentApp : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());
    }
}
