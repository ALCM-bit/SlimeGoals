using System.Xml.Linq;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// Meta cumprida no Hoje esmaece, no celular (cartão) e no desktop (linha, decisão 16 da spec: "com o fundo e a borda
/// do cartão do celular"). A linha ganhou a classe <c>met</c>, mas ficou sem o estilo, e não esmaecia.
/// </summary>
public sealed class TodayMetFadeTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void The_met_row_of_the_desktop_fades_like_the_met_card_of_the_phone()
    {
        var card = OpacityOf("Border.card.today.met");

        card.Should().NotBeNull("o cartão cumprido do celular esmaece");
        OpacityOf("Border.today-row.met").Should().Be(card, "a linha do desktop esmaece igual ao cartão");
    }

    /// <summary>A opacidade que o estilo com esse seletor (sozinho ou numa lista com vírgula) dá, nos arquivos do Hoje.</summary>
    private static string? OpacityOf(string selector)
    {
        string[] files = [Path.Combine("Styles", "Controls.axaml"), Path.Combine("Views", "TodayView.axaml")];
        return files
            .SelectMany(f => XDocument.Load(Path.Combine(RepositoryRoot(), "src", "SlimeGoals.App", f)).Descendants(Avalonia + "Style"))
            .Where(s => ((string?)s.Attribute("Selector") ?? "").Split(',').Select(p => p.Trim()).Contains(selector))
            .SelectMany(s => s.Elements(Avalonia + "Setter"))
            .Where(s => (string?)s.Attribute("Property") == "Opacity")
            .Select(s => (string?)s.Attribute("Value"))
            .SingleOrDefault();
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SlimeGoals.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Não achei a raiz do repositório.");
    }
}
