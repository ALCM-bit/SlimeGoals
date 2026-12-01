using System.Xml.Linq;

namespace SlimeGoals.App.Tests.Views;

/// <summary>
/// O NumericUpDown com <c>Maximum</c> descarta em silêncio o dígito que passaria do limite: "90" no campo de minutos
/// virava 9 min, e "120", 12. Os limites ficam nos ViewModels e no domínio, que recusam com mensagem.
/// </summary>
public sealed class NumericFieldLimitTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    [Fact]
    public void No_numeric_field_has_a_maximum_that_cuts_the_typed_digit()
    {
        var views = Path.Combine(RepositoryRoot(), "src", "SlimeGoals.App", "Views");

        var capped = Directory.EnumerateFiles(views, "*.axaml", SearchOption.AllDirectories)
            .SelectMany(f => XDocument.Load(f).Descendants(Avalonia + "NumericUpDown")
                .Where(n => n.Attribute("Maximum") is not null)
                .Select(n => $"{Path.GetFileName(f)}: {(string?)n.Attribute("Value")}"))
            .ToList();

        capped.Should().BeEmpty();
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SlimeGoals.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Não achei a raiz do repositório.");
    }
}
