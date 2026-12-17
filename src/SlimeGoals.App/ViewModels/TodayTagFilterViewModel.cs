using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// O filtro por tags da lista "Metas de hoje" (spec Tags §4.8). Muda só quais cartões aparecem (<see cref="TodayGoalViewModel.IsShown"/>);
/// o resto da tela segue contando todas as metas. Seleção múltipla com OU. A seleção vive só aqui, em memória: sobrevive às
/// recargas e não é gravada.
/// </summary>
public sealed partial class TodayTagFilterViewModel : ObservableObject
{
    public const string FilteredEmptyMessage = "Nenhuma meta de hoje com essas tags.";

    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private IReadOnlyList<TodayGoalViewModel> _goals = [];

    /// <summary>Tags de alguma meta de hoje, das mais usadas para as menos; no empate, por nome.</summary>
    public ObservableCollection<TagChipViewModel> Chips { get; } = [];

    /// <summary>A linha some quando nenhuma meta de hoje tem tag.</summary>
    [ObservableProperty] public partial bool IsVisible { get; private set; }

    [ObservableProperty] public partial bool HasSelection { get; private set; }

    /// <summary>
    /// A vista aberta do Hoje: false, "Em andamento"; true, "Concluídas". O cartão só aparece na vista que mostra
    /// (<see cref="TodayGoalViewModel.ShowsInCompleted"/>). Os chips e as contagens deles seguem sobre o dia inteiro, para a
    /// seleção não se perder ao trocar de vista.
    /// </summary>
    public bool ShowCompleted
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                Apply();
        }
    }

    /// <summary>"5 de 9 metas" (da vista aberta), só com seleção.</summary>
    [ObservableProperty] public partial string? SummaryText { get; private set; }

    /// <summary>Há seleção e nenhum cartão passa por ela.</summary>
    [ObservableProperty] public partial bool IsFilteredEmpty { get; private set; }

    /// <summary>Busca de "Todas as tags" (desktop, decisão 19): parte do nome, sem diferença de maiúscula nem acento.</summary>
    [ObservableProperty] public partial string SearchText { get; set; } = "";

    /// <summary>Os chips da linha que casam com a busca, na mesma ordem; marcar um deles marca o chip da linha.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoSearchResults))]
    public partial IReadOnlyList<TagChipViewModel> SearchResults { get; private set; } = [];

    public bool HasNoSearchResults => SearchResults.Count == 0;

    private static readonly CompareInfo PtBr = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;

    partial void OnSearchTextChanged(string value) => Search();

    private void Search()
    {
        var text = SearchText.Trim();
        SearchResults = text.Length == 0 ? Chips.ToList()
            : Chips.Where(c => PtBr.IndexOf(c.Name, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                .ToList();
    }

    /// <summary>
    /// Pede à view que deixe à vista um dos chips dados: os marcados, depois de uma recarga (os chips são outros); o
    /// tocado, quando o toque fez o "Limpar" aparecer e estreitou a linha. Os outros toques não mexem na rolagem: a
    /// pessoa rolou até o chip que tocou.
    /// </summary>
    public event EventHandler<IReadOnlyList<TagChipViewModel>>? RevealRequested;

    [RelayCommand]
    private void Toggle(TagChipViewModel? chip)
    {
        if (chip is null)
            return;
        var hadSelection = _selected.Count > 0;
        if (!_selected.Remove(chip.Name))
            _selected.Add(chip.Name);
        chip.IsSelected = _selected.Contains(chip.Name);
        Apply();
        if (!hadSelection && chip.IsSelected)
            RevealRequested?.Invoke(this, [chip]);
    }

    [RelayCommand]
    private void Clear()
    {
        _selected.Clear();
        foreach (var chip in Chips)
            chip.IsSelected = false;
        Apply();
    }

    /// <summary>Remonta a linha com a lista de hoje. Tag marcada que não aparece mais sai da seleção.</summary>
    public void Refresh(IReadOnlyList<TodayGoalViewModel> goals)
    {
        _goals = goals;
        var rows = goals.SelectMany(g => g.Tags).GroupBy(t => t.Name, StringComparer.Ordinal)
            .Select(g => (Name: g.Key, Color: g.First().Color, Count: g.Count()))
            .OrderByDescending(r => r.Count).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();
        _selected.IntersectWith(rows.Select(r => r.Name));
        // A mesma linha (cada marcação recarrega o Hoje): os chips ficam, com a seleção e a rolagem como estavam.
        if (Chips.Select(c => (c.Name, c.Color, c.Count)).SequenceEqual(rows.Select(r => (r.Name, r.Color, (int?)r.Count))))
        {
            Apply();
            return;
        }
        Chips.Clear();
        foreach (var row in rows)
            Chips.Add(new TagChipViewModel(row.Name, row.Color, _selected.Contains(row.Name), row.Count));
        Search();
        Apply();
        if (Chips.Where(c => c.IsSelected).ToList() is { Count: > 0 } selected)
            RevealRequested?.Invoke(this, selected);
    }

    /// <summary>
    /// Reaplica a vista e a seleção aos cartões. A vista de cada cartão é a que ele mostra
    /// (<see cref="TodayGoalViewModel.ShowsInCompleted"/>): durante a partida, a de onde está saindo.
    /// </summary>
    public void Apply()
    {
        var any = _selected.Count > 0;
        foreach (var goal in _goals)
            goal.IsShown = goal.ShowsInCompleted == ShowCompleted && (!any || goal.Tags.Any(t => _selected.Contains(t.Name)));
        var inView = _goals.Count(g => g.ShowsInCompleted == ShowCompleted);
        var shown = _goals.Count(g => g.IsShown);
        IsVisible = Chips.Count > 0;
        HasSelection = any;
        SummaryText = any ? $"{shown} de {inView} metas" : null;
        IsFilteredEmpty = any && shown == 0;
        Applied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Depois de cada aplicação (seleção, vista ou recarga): a página confere se o cartão do cronômetro continua à vista.
    /// </summary>
    public event EventHandler? Applied;
}
