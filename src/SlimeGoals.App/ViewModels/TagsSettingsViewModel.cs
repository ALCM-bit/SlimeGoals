using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SlimeGoals.Core.Diagnostics;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Validation;

namespace SlimeGoals.App.ViewModels;

/// <summary>
/// Configurações › Tags (spec Tags §4.7): a lista das tags visíveis, cada uma com cor, uso, renomear e excluir, e o
/// campo de "+ Nova tag" no topo. Cada ação grava na hora e relê a lista.
/// </summary>
public sealed partial class TagsSettingsViewModel : ObservableObject
{
    internal const string SaveError = "Não foi possível salvar a tag.";

    private readonly TagService _service;
    private readonly DataChangeNotifier? _changes;
    private SynchronizationContext? _ui;
    private bool _watching;
    private int _version;

    public TagsSettingsViewModel(TagService service, DataChangeNotifier? changes = null)
    {
        _service = service;
        _changes = changes;
        Rows.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(Summary));
        };
    }

    public ObservableCollection<TagRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Com Configurações à vista, uma mudança de fora (sincronização, outro processo) relê a lista: uma tag renomeada ou
    /// excluída em outro aparelho não fica na tela para ser editada. Quem mostra a tela liga e desliga.
    /// </summary>
    public void StartWatching()
    {
        if (_watching || _changes is null)
            return;
        _watching = true;
        _ui ??= SynchronizationContext.Current;
        _changes.Changed += OnDataChanged;
    }

    public void StopWatching()
    {
        if (!_watching)
            return;
        _watching = false;
        _changes!.Changed -= OnDataChanged;
    }

    /// <summary>Pode chegar de qualquer thread; relê na da interface.</summary>
    private void OnDataChanged(object? sender, EventArgs e)
    {
        if (_ui is null)
            LoadCommand.Execute(null);
        else
            _ui.Post(_ => LoadCommand.Execute(null), null);
    }

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyMessage => "Nenhuma tag. Crie uma aqui ou na página de uma meta.";

    /// <summary>Resumo na linha da lista de grupos.</summary>
    public string Summary => Rows.Count switch
    {
        0 => "Nenhuma tag",
        1 => "1 tag",
        var n => $"{n} tags",
    };

    [ObservableProperty] public partial bool IsCreating { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewNameError))]
    public partial string? NewNameError { get; private set; }

    [ObservableProperty] public partial string NewName { get; set; } = "";

    public bool HasNewNameError => NewNameError is not null;

    partial void OnNewNameChanged(string value) => NewNameError = null;

    /// <summary>Relê as tags. Uma leitura que termina depois de outra mais nova é descartada.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    internal async Task LoadAsync()
    {
        var version = ++_version;
        IReadOnlyList<TagSummary> list;
        try
        {
            list = await _service.ListAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao carregar as tags: {TraceText.Types(ex)}");
            return; // fica a lista de antes
        }
        if (version != _version)
            return;

        // A linha que continua na lista mantém o que estava aberto nela (o campo do nome com o texto digitado, a pergunta).
        var previous = Rows.ToDictionary(r => r.Name, StringComparer.Ordinal);
        Rows.Clear();
        foreach (var tag in list)
        {
            var row = new TagRowViewModel(tag, this, _service);
            if (previous.TryGetValue(tag.Name, out var old))
                row.KeepStateOf(old);
            Rows.Add(row);
        }
    }

    [RelayCommand]
    private void BeginCreate()
    {
        NewName = "";
        NewNameError = null;
        IsCreating = true;
    }

    [RelayCommand]
    private void CancelCreate()
    {
        IsCreating = false;
        NewName = "";
        NewNameError = null;
    }

    [RelayCommand]
    private async Task ConfirmCreateAsync()
    {
        try
        {
            await _service.CreateAsync(NewName);
        }
        catch (GoalValidationException ex)
        {
            NewNameError = ex.Errors[0].Message;
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao criar a tag: {TraceText.Types(ex)}");
            NewNameError = SaveError;
            return;
        }
        IsCreating = false;
        NewName = "";
        await LoadAsync();
    }
}

/// <summary>
/// Uma linha da lista de tags. Os estados (cores, edição, junção, exclusão) se excluem: abrir um fecha os outros.
/// </summary>
public sealed partial class TagRowViewModel : ObservableObject
{
    private readonly TagsSettingsViewModel _owner;
    private readonly TagService _service;
    private readonly int _goalCount;

    internal TagRowViewModel(TagSummary summary, TagsSettingsViewModel owner, TagService service)
    {
        _owner = owner;
        _service = service;
        Name = summary.Name;
        DisplayName = TagText.Display(Name);
        Color = summary.Color;
        ColorChoice = new ColorChoiceViewModel(Color, color => PickColorCommand.Execute(color));
        _goalCount = summary.ActiveGoals + summary.ArchivedGoals;
        UsageText = BuildUsage(summary);
        DeleteQuestion = _goalCount switch
        {
            0 => $"Excluir a tag \"{DisplayName}\"?",
            1 => $"Excluir a tag \"{DisplayName}\"? Ela sai de 1 meta.",
            var n => $"Excluir a tag \"{DisplayName}\"? Ela sai de {n} metas.",
        };
    }

    /// <summary>O nome gravado (normalizado, em minúsculas): é o que vai para o serviço.</summary>
    public string Name { get; }

    /// <summary>O nome como aparece: "Saúde" (decisão 22).</summary>
    public string DisplayName { get; }

    public GoalColor Color { get; }

    public string UsageText { get; }

    public string DeleteQuestion { get; }

    /// <summary>O seletor aberto pelo botão da cor: escolher grava na hora (<see cref="PickColorAsync"/>).</summary>
    public ColorChoiceViewModel ColorChoice { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsPickingColor { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsEditing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditError))]
    public partial string? EditError { get; private set; }

    [ObservableProperty] public partial string EditText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsConfirmingDelete { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsConfirmingMerge { get; private set; }

    [ObservableProperty] public partial string MergeQuestion { get; private set; } = "";

    public bool HasEditError => EditError is not null;

    /// <summary>Nenhum estado aberto: a linha mostra nome, uso e os botões ✎ e 🗑.</summary>
    public bool IsIdle => !IsEditing && !IsConfirmingDelete && !IsConfirmingMerge;

    partial void OnEditTextChanged(string value) => EditError = null;

    /// <summary>Copia os estados abertos da linha de antes da recarga, com a mesma tag.</summary>
    internal void KeepStateOf(TagRowViewModel old)
    {
        EditText = old.EditText;
        EditError = old.EditError;
        MergeQuestion = old.MergeQuestion;
        IsPickingColor = old.IsPickingColor;
        ColorChoice.Draft = old.ColorChoice.Draft;
        ColorChoice.IsCustomOpen = old.ColorChoice.IsCustomOpen;
        IsEditing = old.IsEditing;
        IsConfirmingDelete = old.IsConfirmingDelete;
        IsConfirmingMerge = old.IsConfirmingMerge;
    }

    [RelayCommand]
    private void TogglePicker()
    {
        IsPickingColor = !IsPickingColor;
        if (!IsPickingColor)
            ColorChoice.CancelCustomCommand.Execute(null); // reabrir mostra a paleta, e não a roda de antes
    }

    /// <summary>Grava a cor escolhida e fecha as cores.</summary>
    [RelayCommand]
    private async Task PickColorAsync(GoalColor color)
    {
        IsPickingColor = false;
        try
        {
            await _service.ChangeColorAsync(Name, color);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao trocar a cor da tag: {TraceText.Types(ex)}");
        }
        await _owner.LoadAsync();
    }

    [RelayCommand]
    private void BeginEdit()
    {
        IsPickingColor = false;
        IsConfirmingDelete = false;
        EditText = DisplayName; // ao gravar, a normalização volta às minúsculas
        EditError = null;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        EditError = null;
    }

    /// <summary>✓: valida e renomeia; se o nome novo já existe, pede a confirmação de juntar.</summary>
    [RelayCommand]
    private async Task ConfirmEditAsync()
    {
        try
        {
            if (await _service.RenameNeedsMergeAsync(Name, EditText))
            {
                MergeQuestion = $"Já existe a tag \"{TagText.Display(TagName.Normalize(EditText))}\". Juntar as duas?";
                IsEditing = false;
                IsConfirmingMerge = true;
                return;
            }
            await _service.RenameAsync(Name, EditText);
        }
        catch (GoalValidationException ex)
        {
            EditError = ex.Errors[0].Message;
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao renomear a tag: {TraceText.Types(ex)}");
            EditError = TagsSettingsViewModel.SaveError;
            return;
        }
        IsEditing = false;
        await _owner.LoadAsync();
    }

    [RelayCommand]
    private async Task ConfirmMergeAsync()
    {
        try
        {
            await _service.RenameAsync(Name, EditText);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao juntar as tags: {TraceText.Types(ex)}");
            IsConfirmingMerge = false;
            EditError = TagsSettingsViewModel.SaveError;
            IsEditing = true;
            return;
        }
        IsConfirmingMerge = false;
        await _owner.LoadAsync();
    }

    /// <summary>Volta ao campo, com o texto que a pessoa digitou.</summary>
    [RelayCommand]
    private void CancelMerge()
    {
        IsConfirmingMerge = false;
        IsEditing = true;
    }

    [RelayCommand]
    private void BeginDelete()
    {
        IsPickingColor = false;
        IsEditing = false;
        IsConfirmingDelete = true;
    }

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        try
        {
            await _service.DeleteAsync(Name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceError($"Falha ao excluir a tag: {TraceText.Types(ex)}");
        }
        IsConfirmingDelete = false;
        await _owner.LoadAsync();
    }

    private static string BuildUsage(TagSummary tag)
    {
        var total = tag.ActiveGoals + tag.ArchivedGoals;
        if (total == 0)
            return "nenhuma meta";
        var text = total == 1 ? "usada em 1 meta" : $"usada em {total} metas";
        return tag.ArchivedGoals switch
        {
            0 => text,
            1 => $"{text} (1 arquivada)",
            var a => $"{text} ({a} arquivadas)",
        };
    }
}
