using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.App.Converters;
using SlimeGoals.Core.Domain;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Seletor de cor da meta e da tag: as 12 da paleta e a "Personalizada", escolhida numa roda (spec
/// Cores_barra_e_Pomodoro_v1 §5.4). A roda edita um rascunho; só o "Pronto" troca a cor, já clareada para ser legível.
/// </summary>
public sealed partial class ColorChoiceViewModel : ObservableObject
{
    private readonly Action<GoalColor>? _onChosen;

    public ColorChoiceViewModel(GoalColor initial, Action<GoalColor>? onChosen = null)
    {
        _onChosen = onChosen;
        Options = [.. GoalColor.Palette.Select(c => new ColorOption(c, GoalColorTones.NameOf(c)))];
        Selected = initial;
        Draft = initial;
        DraftHex = initial.ToString();
    }

    public IReadOnlyList<ColorOption> Options { get; }

    /// <summary>O que o seletor desenha: as 12 e, por último, a bolinha da personalizada.</summary>
    public IReadOnlyList<object> Swatches => [.. Options, CustomSwatch.Instance];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    public partial GoalColor Selected { get; private set; }

    /// <summary>A cor escolhida não está na paleta: a bolinha "Personalizada" mostra a cor e o anel.</summary>
    public bool IsCustom => !GoalColor.Palette.Contains(Selected);

    [ObservableProperty] public partial bool IsCustomOpen { get; set; }

    /// <summary>A cor na roda, antes do "Pronto"; nunca mais escura que <see cref="GoalColorTones.MinValue"/>.</summary>
    [ObservableProperty] public partial GoalColor Draft { get; set; }

    /// <summary>O campo do hexadecimal: segue a roda; digitado completo (com ou sem "#"), move a roda.</summary>
    [ObservableProperty] public partial string DraftHex { get; set; } = "";

    partial void OnDraftChanged(GoalColor value)
    {
        // O brilho para no mínimo legível já na roda: a amostra mostra a cor que o "Pronto" grava
        var legible = GoalColorTones.Legible(value);
        if (legible != value)
        {
            Draft = legible;
            return;
        }
        if (!GoalColor.TryParse(Normalized(DraftHex), out var typed) || typed != value)
            DraftHex = value.ToString();
    }

    partial void OnDraftHexChanged(string value)
    {
        if (GoalColor.TryParse(Normalized(value), out var color))
            Draft = color;
    }

    private static string Normalized(string text)
    {
        var trimmed = text.Trim();
        return trimmed.StartsWith('#') ? trimmed : "#" + trimmed;
    }

    partial void OnSelectedChanged(GoalColor value)
    {
        foreach (var option in Options)
            option.IsSelected = option.Color == value;
    }

    [RelayCommand]
    private void Pick(ColorOption option)
    {
        IsCustomOpen = false;
        Choose(option.Color);
    }

    [RelayCommand]
    private void OpenCustom()
    {
        Draft = Selected;
        IsCustomOpen = true;
    }

    [RelayCommand]
    private void ConfirmCustom()
    {
        IsCustomOpen = false;
        Choose(GoalColorTones.Legible(Draft));
    }

    [RelayCommand]
    private void CancelCustom() => IsCustomOpen = false;

    private void Choose(GoalColor color)
    {
        Selected = color;
        _onChosen?.Invoke(color);
    }
}

/// <summary>A 13ª bolinha do seletor, que abre a roda de cores.</summary>
public sealed class CustomSwatch
{
    public static CustomSwatch Instance { get; } = new();

    private CustomSwatch()
    {
    }
}
